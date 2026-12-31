using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Voice;
using LolisChat.Features.Dialogue;

namespace LolisChat.Plugin
{
    /// <summary>画画模块的一部分：他点名要的、谢礼、画完举给他看，以及给她调的 draw_picture 工具。</summary>
    internal sealed partial class PaintModule
    {
        /// <summary>他点名要的（她调 draw_picture）：后台去画，画好举给他看。返回给她看的一句。</summary>
        internal string Ask(string what)
        {
            var cfg = Cfg;
            if (!cfg.OnRequest) return "这个在设置里关着，现在画不了，跟他直说。";
            if (cfg.Source != PaintSource.Model) return Who.T("现在画不了：设置「她的生活 · 学画画」里「她的画」没选「模型画」，跟他直说。");
            if (Route(cfg).Why is string skipWhy)
                return Who.T("现在画不了：" + skipWhy + "。让他到设置 → 连接与花费 → 绘画接口单独填一个支持出图的地址。");
            string idea = PaintLogic.CleanIdea(what, 120);
            if (idea == null) return "没说画什么：idea 里写一句。";
            int n = CountToday(cfg, _k.Clock.Now);
            if (cfg.MaxPerDay > 0 && n >= cfg.MaxPerDay) return $"今天已经出了 {n} 张图，到上限了，明天再画。";
            if (_k.Budget.Remaining(CostKind.Image) <= 0) return "今天出图的额度用完了（设置里的预算档位管着），明天再画。";
            if (!_brush.Wait(0)) return "手上正画着一张，等那张画好再画这个。";
            lock (_sync) { _asked = idea; _done = null; }
            Log.Write("画画：他点名要「" + idea + "」");
            _host.Note("life", $"点名作画 · {Txt.Brief(idea, 20)}");
            _ = Task.Run(async () =>
            {
                try { await PaintAsync(cfg, idea, asked: true).ConfigureAwait(false); }
                finally { _brush.Release(); }
            });
            return "开始画了，半分钟左右画好，会自动在气泡里举给他看。现在先回他一句，别说已经画好了。";
        }

        /// <summary>小委托的谢礼（连续完成满 7 天）：跟点名作画一样后台去画、画好举给他看；不看「点名就画」开关（谢礼有自己的开关），照样受每天上限管。</summary>
        internal string Gift(string idea)
        {
            var cfg = Cfg;
            idea = PaintLogic.CleanIdea(idea, 200);
            if (idea == null) return "没说画什么";
            if (cfg.Source != PaintSource.Model) return "「她的画」没选「模型画」";
            if (Route(cfg).Why is string skipWhy) return skipWhy;
            int n = CountToday(cfg, _k.Clock.Now);
            if (cfg.MaxPerDay > 0 && n >= cfg.MaxPerDay) return $"今天已经出了 {n} 张图，到上限了";
            if (_k.Budget.Remaining(CostKind.Image) <= 0) return "今天出图的额度用完了";
            if (!_brush.Wait(0)) return "手上正画着一张";
            lock (_sync) { _asked = idea; _done = null; }
            Log.Write("画画：画谢礼「" + Txt.Brief(idea, 60) + "」");
            _host.Note("life", "谢礼作画");
            _ = Task.Run(async () =>
            {
                try { await PaintAsync(cfg, idea, asked: true).ConfigureAwait(false); }
                finally { _brush.Release(); }
            });
            return null;
        }

        // 只有明确拒绝带图请求才改用普通出图。断线和超时不能判断是否已扣费。
        private static bool EditsRejected(HttpRequestException ex) => ex.StatusCode is
            System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound
            or System.Net.HttpStatusCode.MethodNotAllowed or System.Net.HttpStatusCode.UnsupportedMediaType;

        /// <summary>她干完「学画画」，或他点名要的（asked）：出图，举给他看，实况里挂「刚画完」。</summary>
        /// <param name="wip">分步画时的涂色稿（或草稿）：在它上面画成成品。</param>
        /// <param name="copyRef">没分步时要临摹的参考图。</param>
        /// <param name="copied">这张是临摹的（分步时草稿已经照着参考图打了）。</param>
        /// <param name="job">学画画这一份（他点名要的、谢礼没有）：成品画好就记进去，断在举出来之前重启也不重画。</param>
        private async Task PaintAsync(PaintConfig cfg, string idea, bool asked, string wip = null, string copyRef = null, bool copied = false, CraftJob job = null)
        {
            string path = null, title = idea, how = null;
            Exception err = null;
            bool stock = !asked && cfg.Source == PaintSource.Own, doodle = job != null && Hobbies.Is(job.Work);
            if (!stock)
            {
                try
                {
                    if (job != null && !AutoPaint.TryReserve(_host.Crafts, job, "final", out string reasonText))
                    {
                        Log.Write("画画：" + reasonText);
                        _host.Note("down", reasonText);
                        return;
                    }
                    bool staged = wip != null && File.Exists(wip);
                    string reference = staged ? wip : copyRef;
                    if (reference != null && File.Exists(reference) && !NoUpload(cfg))
                    {
                        try
                        {
                            path = await GenerateAsync(cfg, idea, reference: reference, copy: !staged, stage: staged ? "final" : null).ConfigureAwait(false);
                            how = staged ? (copied ? "临摹（分三步）" : "分三步") : "临摹「" + Path.GetFileNameWithoutExtension(reference) + "」";
                        }
                        catch (HttpRequestException ex) when (EditsRejected(ex))
                        {
                            Log.Write("画画：接口拒绝带图请求（" + Txt.Brief(ex.Message, 120) + "），一周内只出成品");
                            lock (_sync) { _state.Value.EditsFailedAt = _k.Clock.Now; _state.Save(); }
                        }
                    }
                    // 回退是一次新的付费请求。等带图响应时可能已改成不产出或者用仓库。
                    if (path == null && job != null)
                    {
                        cfg = Cfg;
                        if (!AutoPaint.Allowed(cfg, process: false) || (cfg.OnlyWhenFinished && !job.Finished)) return;
                        stock = cfg.Source == PaintSource.Own;
                    }
                    if (!stock)
                    {
                        path ??= await (doodle ? GenerateAsync(cfg, idea, prefix: Hobbies.Doodle + "_", stage: PaintLogic.DoodleStage) : GenerateAsync(cfg, idea)).ConfigureAwait(false);
                        if (!asked) lock (_sync) { if (!doodle) _state.Value.Count++; PaintTopics.Finished(_state.Value, path, job?.Get("topicGroup")); _state.Save(); }
                    }
                }
                catch (Exception ex)
                {
                    err = ex;
                    Log.Write("画画：没画成 " + ex.Message);
                }
            }
            if (stock)
            {
                (path, title) = TakeFromStock(cfg, doodle);
                if (path == null) return;   // 用尽了，小字已经留了
                how = "仓库里的";
            }
            if (doodle && path != null) how = Hobbies.Doodle;

            if (!asked && err != null && err is not OverBudgetException) NotifyFirstFailure(err);

            if (path == null)
            {
                const string why = "出图接口出错";
                lock (_sync)
                {
                    _asked = null;
                    _done = asked ? $"他点名要的那张「{idea}」没画出来（{why}）" : $"刚才那张画没画出来（{why}）";
                    _doneUntil = _k.Clock.Now.AddMinutes(30);
                }
                // 他点的那张他在等着，得说一声；学画画的不打扰
                if (asked && err != null)
                {
                    string line = "（这张没有画成：" + (err is HttpRequestException { StatusCode: not null } || err is OverBudgetException or InvalidOperationException ? Txt.Brief(err.Message, 80) : LineGuard.Reason(err)) + "）";
                    _k.Voice.Offer(new Utterance("作画失败", _ => Task.FromResult(new SpokenLine(line) { Tag = "paint-failed" }))
                    {
                        Key = "paint:failed", Priority = VoicePriority.High, Expires = _k.Clock.Now.AddMinutes(10),
                        NeedsPresence = false, Asked = true, AllowInQuiet = true, AllowWhileBusy = true,
                    });
                }
                return;
            }

            if (how != null) Log.Write($"画画：这张是{how}：{path}");
            if (job != null) { job.Set("final", path); job.Set("how", how); _host.Crafts?.Checkpoint(); }   // 断在举出来之前，重启后直接拿这张
            Present(cfg, title ?? "随手画的", path, how, asked || CraftBench.His(job));
        }

        /// <summary>马上回话，画在后台；画好自动举出来。</summary>
        private sealed class DrawTool : ITool
        {
            private readonly PaintModule _m;
            public DrawTool(PaintModule m) { _m = m; }
            public string Name => "draw_picture";
            public bool AlwaysInChat => true;
            public string Description => "真的画一张给他看。他让你画东西时用；半分钟左右画好，会自动在气泡里举给他看。";
            public string ParametersSchema =>
@"{""type"":""object"",""properties"":{""idea"":{""type"":""string"",""description"":""画什么，一句话：主体、场景、气氛，100 字内""}},""required"":[""idea""]}";
            public Task<string> ExecuteAsync(System.Text.Json.JsonElement args, CancellationToken ct) => Task.FromResult(_m.Ask(ToolRegistry.Str(args, "idea")));
        }
    }
}
