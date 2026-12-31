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
    /// <summary>画画模块的一部分：学画画这门手艺的几步：挂在哪些活上、什么时候出草稿涂色成品、开工收工、问她想画什么。</summary>
    internal sealed partial class PaintModule
    {
        // ---------------- 手艺的三步：开工、过程（草稿、涂色）、收工 ----------------

        public bool TryReady(CraftJob job)
        {
            // 成品已经保存时复用文件，不依赖画画计数。
            if (job.Ended && _host.FindOutput(job.Get("final")) != null) return true;
            lock (_sync) return _state.TryReload();
        }

        /// <summary>模型画才花钱；从仓库里拿的不花。</summary>
        Matter ICraft.Matter => Cfg.Source == PaintSource.Model ? Matter.Paint : Matter.Always;

        public bool Wants(string work)
        {
            var cfg = Cfg;
            if (cfg.Source == PaintSource.None || !PaintLogic.IsPaintWork(cfg, work)) return false;
            if (cfg.Source == PaintSource.Own) return true;
            string why = Route(cfg).Why;
            if (why == null) { lock (_sync) _lastSkipReason = null; return true; }
            bool log = false;
            lock (_sync) { if (_lastSkipReason != why) { _lastSkipReason = why; log = true; } }
            if (log) Log.Write("画画：这次不真的画——" + why + "（学画画照常进行）");
            return false;
        }

        /// <summary>开工那一刻（从仓库拿的到收工才拿，这里什么都不定）：抽题材、定这张要不要临摹、要不要分三步（分步画要接着画，接口最近不支持就只出成品）。</summary>
        public IReadOnlyList<double> Plan(CraftJob job)
        {
            var cfg = Cfg;
            var now = _k.Clock.Now;
            if (cfg.Source != PaintSource.Model)
            {
                lock (_sync) _done = null;
                Log.Write($"画画：开始「{job.Work}」，完成后从{(Hobbies.Is(job.Work) ? "涂鸦" : "")}仓库拿一张");
                return Array.Empty<double>();
            }
            PaintTopic topic;
            string copyRef;
            bool staged;
            var today = TodayTopics();
            bool noUpload = NoUpload(cfg), plain = noUpload || Hobbies.Is(job.Work);   // 随手画画一次涂完：不临摹、不分步
            lock (_sync)
            {
                if (!_state.TryReload()) throw new IOException("画画状态暂时读不到，先不开工");
                _done = null;
                topic = PaintTopics.Pick(PaintTopics.Directions(cfg.Themes), today, _state.Value, now, f => _host.HasHeart?.Invoke(f) == true, _rng);
                if (topic != null) { PaintTopics.Remember(_state.Value, topic, now); _state.Save(); }
                var refs = plain ? new List<string>() : PaintLogic.ImageFiles(RefDir(cfg));
                copyRef = PaintLogic.ShouldCopy(cfg, _state.Value.Count, refs.Count, _state.Value.EditsFailedAt, now) ? refs[_rng.Next(refs.Count)] : null;
                staged = cfg.Stages && !plain && (now - _state.Value.EditsFailedAt).TotalDays >= 7;
            }
            job.Set("theme", topic?.Text);
            job.Set("topicKind", topic?.Kind.ToString());
            job.Set("topicGroup", topic?.Group);
            job.Set("copyRef", copyRef);
            Log.Write($"画画：开始「{job.Work}」" + (topic != null ? $"，题材「{topic.Text}」" : "") + (cfg.AskIdea ? "，问她画什么" : "")
                + (copyRef != null ? "，这张临摹 " + Path.GetFileName(copyRef) : "") + (staged ? $"，分三步画（约 {job.Minutes:0} 分钟）" : "")
                + (Hobbies.Is(job.Work) ? "，画张简单的涂鸦" : noUpload ? "（已禁止传图，不临摹、不分步）" : ""));
            if (!staged) return Array.Empty<double>();
            var (s1, s2) = PaintLogic.StageTimes(job.Minutes);
            return new[] { s1, s2 };
        }

        /// <summary>开工：问她想画什么（问不出来就到时随手画，不影响画）。从仓库拿的不问：拿哪张和想画什么没关系，那次请求是要花钱的。</summary>
        public async Task<bool> BeginAsync(CraftJob job)
        {
            lock (_sync) if (!_state.TryReload()) return false;
            if (Cfg is { AskIdea: true, Source: PaintSource.Model }) await AskIdeaAsync(job).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// 过程：第 0 步草稿（新画，临摹时带参考图）、第 1 步涂色（带草稿接着画）。用过程质量，存进「过程」，插带图的小标签，人在就在气泡里给他瞄一眼。
        /// 接口不收带图的请求就记下，一周内不再分步；额度用完只是这步不画。排队等笔时活已经结束：这步不画了，收工直接用已有的稿。
        /// </summary>
        public async Task StepAsync(CraftJob job, int step)
        {
            string stage = step == 0 ? "sketch" : "color";
            string idea = job.Get("idea"), copyRef = job.Get("copyRef");
            bool copy = stage == "sketch" && copyRef != null;
            string input = stage == "sketch" ? copyRef : job.Get("sketch");
            if (stage == "color" && input == null) return;   // 没草稿就不涂色
            await _brush.WaitAsync().ConfigureAwait(false);   // 正画着他点的那张就排着
            try
            {
                var cfg = Cfg;
                lock (_sync) if (!_state.TryReload()) return;
                if (job.Ended || !AutoPaint.Allowed(cfg, process: true) || (input != null && NoUpload(cfg))) return;
                if (!AutoPaint.TryReserve(_host.Crafts, job, stage, out string reasonText))
                {
                    Log.Write("画画：" + reasonText);
                    _host.Note("down", reasonText);
                    return;
                }
                lock (_sync) _stage = stage;
                string path = await GenerateAsync(cfg, idea, reference: input, copy: copy, stage: stage).ConfigureAwait(false);
                job.Set(stage, path);
                string word = PaintLogic.StageWord(stage);
                _host.Note("paint", $"{word} · {Txt.Brief(idea ?? "随手画的", 20)}", path);
                if (!job.Ended) Peek(PaintLogic.StageSay(stage, _rng), path, CraftBench.His(job));
                Log.Write($"画画：{word}好了 {path}");
            }
            catch (OverBudgetException ex) { Log.Write($"画画：{PaintLogic.StageWord(stage)}这步不画了（{ex.Message}）"); }
            catch (Exception ex)
            {
                Log.Write($"画画：{PaintLogic.StageWord(stage)}没画成（{Txt.Brief(ex.Message, 120)}）");
                if (input != null && ex is HttpRequestException no && EditsRejected(no))
                {
                    // 接口不收带图的请求：一周内不再分步、不再临摹。断线、超时不算，下回照样试
                    lock (_sync) { _state.Value.EditsFailedAt = _k.Clock.Now; _state.Save(); }
                    if (stage == "sketch") job.Set("copyRef", null);
                    Log.Write("画画：接口不收带图的请求，一周内只出成品");
                }
            }
            finally
            {
                lock (_sync) _stage = null;
                _brush.Release();
            }
        }

        /// <summary>收工：干完了就画成品（分步画就在涂色稿上画）；中途停了按 onlyWhenFinished 决定画不画。成品重启前已经画好的直接拿出来。</summary>
        public async Task FinishAsync(CraftJob job, bool finished, string reason)
        {
            var cfg = Cfg;
            string wip = job.Get("color") ?? job.Get("sketch"), copyRef = job.Get("copyRef"), idea = job.Get("idea");
            if (cfg.OnlyWhenFinished && !finished)
            {
                Log.Write($"画画：「{job.Work}」中途停了（{reason}），这张不画" + (wip != null ? "（过程图留在「过程」里）" : ""));
                if (wip != null) _host.Note("down", "画到一半停了");
                return;
            }
            string final = _host.FindOutput(job.Get("final"));
            if (final != null)
            {
                Log.Write("画画：这张的成品重启前已经画好了，直接拿出来 " + final);
                Present(cfg, idea ?? "随手画的", final, job.Get("how"), CraftBench.His(job));
                return;
            }
            await _brush.WaitAsync().ConfigureAwait(false);   // 正画着他点的那张，就排着
            try
            {
                lock (_sync) if (!_state.TryReload()) return;
                cfg = Cfg;
                if (!AutoPaint.Allowed(cfg, process: false) || (cfg.OnlyWhenFinished && !finished)) return;
                await PaintAsync(cfg, idea, asked: false, wip: wip, copyRef: wip == null ? copyRef : null, copied: copyRef != null, job: job).ConfigureAwait(false);
            }
            finally { _brush.Release(); }
        }

        /// <summary>过程图：他看得见就在气泡里给他瞄一眼；一分钟内没机会就算了（不排队等）。</summary>
        private void Peek(string text, string path, bool asked)
        {
            _k.Voice.Offer(new Utterance("作画过程", _ => Task.FromResult<SpokenLine>(new SpokenLine(text) { ImagePath = path, Mood = "认真", Tag = "paint-stage" }))
            {
                Key = "paint:stage",
                Priority = VoicePriority.Normal,
                Expires = _k.Clock.Now.AddMinutes(1),
                NeedsPresence = true,
                Asked = asked,
                AllowInQuiet = true,
            });
        }

        /// <summary>问她想画什么：灵感服务的办事请求（不出声、不进历史）。只有「聊过的事」才看最近的聊天（不然总画刚聊到的、吃的）。</summary>
        private async Task AskIdeaAsync(CraftJob job)
        {
            try
            {
                // 看不看聊天只认种类：歌名、书名里带「聊」字的不算。升级前开的工没记种类，那时只有固定方向
                string theme = job.Get("theme");
                var kind = Enum.TryParse(job.Get("topicKind"), out PaintTopicKind k) ? k : PaintTopics.NeedsChat(theme) ? PaintTopicKind.Chat : PaintTopicKind.Direction;
                if (theme != null && !MayUse(kind, theme, Cfg)) { Log.Write("画画：抽中的题材来源关掉了，这张随她想"); theme = null; }
                bool chat = theme != null && kind == PaintTopicKind.Chat;
                var recent = chat ? _host.RecentChat(6, 60) : null;
                List<string> ideas;
                lock (_sync) ideas = _state.Value.RecentIdeas.ToList();
                var r = await _k.Muse.AskAsync(MuseRequest.Errand(TurnTag, PaintLogic.IdeaSystem(theme, job.Work), PaintLogic.IdeaUser(_k.Clock.Now, recent, ideas), 400, matter: Matter.Always)).ConfigureAwait(false);
                if (!r.Ok) { Log.Write("画画：问她画什么失败，到时随手画：" + r.Error); return; }
                string idea = PaintLogic.CleanIdea(r.Text);
                job.Set("idea", idea);
                if (idea != null) lock (_sync) { PaintLogic.PushRecent(_state.Value.RecentIdeas, idea, 8); _state.Save(); }
                Log.Write("画画：她想画「" + (idea ?? "（没想出来，随手画）") + "」");
                _host.Note("life", idea != null ? $"构思 · {Txt.Brief(idea, 20)}" : "构思 · 随手画");
            }
            catch (Exception ex) { Log.Write("画画：问她画什么失败，到时随手画：" + ex.Message); }
        }
    }
}
