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
    /// <summary>绘画依赖的宿主界面、看图工具和本地凭据。离线测试替换这部分。</summary>
    internal sealed partial class PaintModule
    {
        /// <summary>学画画第一次出图失败（预算用完不算）：记下原因并弹一次右下角卡片，不重复打扰。</summary>
        private void NotifyFirstFailure(Exception err)
        {
            bool paidLost = err is PaidImageLostException;
            string why = err is HttpRequestException { StatusCode: not null } || err is InvalidOperationException || paidLost
                ? Txt.Brief(err.Message, 100)
                : LineGuard.Reason(err);
            why = Log.Redact(why);
            bool notify;
            lock (_sync)
            {
                _state.Value.LastError = why;
                notify = !_state.Value.ErrorNotified;
                _state.Value.ErrorNotified = true;
                _state.Save();
            }
            if (!notify) return;
            const string tail = "，这张画没有完成。";
            string head = paidLost ? "学画画 · 图片未能保存" : "学画画 · 首次出图失败";
            string msg = paidLost
                ? $"学画画时{why}{tail}接口已出图，并计入花费。之后不再弹出提示。请检查网络，以及「学画画 · 画作保存位置」里填的文件夹。"
                : $"学画画时出图失败：{why}{tail}之后不再弹出提示。可以到「连接与花费 · 绘画接口」修改或试画，不想用接口时，把「她的画」改成「预设仓库」或「不产出」。";
            try
            {
                _host.MW.Dispatcher.BeginInvoke(new Action(() => CornerCards.Show(new CornerCard
                {
                    Key = "paint:failed",
                    Head = head,
                    Body = () => PaperCard.Body(msg),
                    LinkText = paidLost ? "打开学画画设置" : "打开绘画接口设置",
                    Link = () => MainPanel.OpenSettings(_host,
                        paidLost ? LolisChat.Kernel.Settings.SettingsPages.Life : LolisChat.Kernel.Settings.SettingsPages.Connection,
                        paidLost ? "学画画" : "绘画接口"),
                })));
            }
            catch (Exception ex) { Log.Write("画画：弹失败提示卡片失败 " + ex.Message); }
        }

        /// <summary>画好了：放上展台（他看得见时在气泡里举出来，不花钱、不调模型；最多等 6 小时），实况里挂「刚画完」。</summary>
        private void Present(PaintConfig cfg, string shown, string path, string how, bool asked)
        {
            _host.Agent?.ToolGate?.Pin("see_image", 3);   // 她可能想自己看看画
            bool copied = how != null && how.StartsWith("临摹");
            string caption = (how == Hobbies.Doodle ? "随手涂了一张～" : copied ? "临摹了一张～" : how == "分三步" ? "画完啦，成品在这～" : "画好啦～") + Txt.Brief(shown, 60);
            lock (_sync)
            {
                _asked = null;
                _done = (how == Hobbies.Doodle ? "刚随手涂了一张：" : "刚画完：") + shown + (copied ? "（照着他放的参考图临摹的）" : "") + $"（存在 {path}，{ShowMark}{LookMark}）";
                _doneUntil = _k.Clock.Now.AddMinutes(Math.Max(1, cfg.AnnounceMinutes));
            }
            _k.Showcase.Add(new Exhibit { Kind = "picture", Source = Name, Title = Txt.Brief(shown, 40), Caption = caption, File = path, Mood = "闪亮", Asked = asked });
        }

        /// <summary>设置页「看参考图，写风格提示词」：看图模型逐张看画风（最多 6 张），再让对话模型合成一份模板。不替换文件，交给设置页填进框里。</summary>
        internal async Task<(bool ok, string text)> WriteStyleAsync()
        {
            var cfg = Cfg;
            string dir = RefDir(cfg);
            var refs = PaintLogic.ImageFiles(dir);
            if (refs.Count == 0) return (false, "参考图文件夹是空的：" + dir);
            var see = _host.Vision;
            if (see == null) return (false, "看图功能没有准备好，原因见日志");
            var pick = refs.OrderBy(_ => _rng.Next()).Take(6).ToList();
            var styles = new List<string>();
            string firstErr = null;
            foreach (var f in pick)
            {
                var (ok, text) = await see.SeeAsync(f, PaintLogic.StyleAsk, CancellationToken.None).ConfigureAwait(false);
                if (ok) styles.Add(Txt.Brief(text.Replace("\r", " ").Replace("\n", " "), 500));
                else firstErr ??= text;
            }
            if (styles.Count == 0) return (false, "参考图都没有识别成功：" + firstErr);
            var r = await _k.Muse.AskAsync(MuseRequest.Errand(TurnTag, "你帮忙写给绘画模型用的提示词模板。", PaintLogic.StyleWriterUser(styles), 900, byUser: true)).ConfigureAwait(false);
            if (!r.Ok) return (false, "生成提示词失败：" + r.Error);
            string t = PaintLogic.FinishStyleTemplate(r.Text, _k.Clock.Now, styles.Count);
            if (t == null) return (false, "模型没有返回内容");
            Log.Write($"画画：看了 {styles.Count} 张参考图，写了一份风格提示词（{t.Length} 字）");
            return (true, t);
        }

        /// <summary>往哪发、用哪个密钥（<see cref="PaintLogic.Route"/>）。typedKey：他刚在框里打的，先用它。</summary>
        internal static PaintRoute Route(LolisChatPlugin host, PaintConfig cfg, string typedKey = null) =>
            PaintLogic.Route(cfg, host.Config, host.Models().Items, address =>
            {
                if (!string.IsNullOrWhiteSpace(typedKey)) return (typedKey.Trim(), null);
                string key = OwnKeys.For(LolisChatPlugin.DataFile("paint.key"), address, out string other);
                return (key, other);
            });

        private PaintRoute Route(PaintConfig cfg) => Route(_host, cfg);

        /// <summary>隐私防护不让往那边传图：不临摹、不分步（都要把图一起发过去），只按文字画。</summary>
        private bool NoUpload(PaintConfig cfg) => LolisChat.Core.DeepSeekClient.Privacy?.BlockImagesFor(Route(cfg).Endpoint) == true;
    }
}
