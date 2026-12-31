using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Showcase;
using LolisChat.Features.Dialogue;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 研究（手艺台上的一门手艺，outputs.json，默认关）：她干「研究」这类活时真的研究一个题目，分三步推进。
    ///   开工：选题。书架上在读的书 / 他最近提过的事 / 她自己好奇的，三处轮着来（轮到的那处没东西就跳下一处）
    ///   干到四成多：查资料、记要点。书的题目读接下来几页；别的题目开了 web 就上网搜一下（先问账房）；都没有就凭她知道的
    ///   收工：把要点写成研究笔记，存进「萝莉斯的笔记」，放上展台，他看得见时在气泡里举一张笔记卡片
    /// 「翻资料」是简单的那种：中间不停下来记要点，收工时查一下、直接记两三句小记（文件名「小记_…」）。
    /// 每步在聊天记录里插一个小标签；实况里挂「正在研究 / 刚研究完」，提不提由她。都是灵感服务的办事请求（带人设、不开思考），不进对话历史。
    /// 研究到哪由手艺台存盘（VPet 重启后还在干同一件就接着做）。调试台「研究」：不管开关、不等活，马上把三步走一遍。
    /// </summary>
    internal sealed class ResearchModule : ILolisModule, ICraft
    {
        private const string Craft = "研究";
        private const string JobKey = "research";
        private const string DebugWork = "研究（调试）";   // 调试命令起的，不看开关
        private LolisChatPlugin _host;
        private KernelHost _k;
        private OutputsConfig Cfg => _host.Settings.Outputs.Value;
        private StateFile<ResearchState> _state;
        private string _statePath;
        private readonly object _sync = new object();
        private string _done; private DateTime _doneUntil;
        private readonly HttpClient _web = new HttpClient(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(25) };

        public string Name => "成果";
        string ICraft.Name => Craft;
        Matter ICraft.Matter => Matter.Research;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，研究不启动");
            _statePath = LolisChatPlugin.DataFile("research_state.json");
            ResearchState.MigrateStray(Path.Combine(LolisChatPlugin.DataDir, "research_state.Value.json"), _statePath);
            _state = ResearchState.Open(_statePath);
            host.State.AddFragment(Fragment);
            host.Crafts.Add(this);
            _k.Showcase.Shown += e => { if (e.Source == Craft) Log.Write("成果：笔记举给他看了 " + e.File); };
            _k.Console.Register("研究", "研究：正在研究就马上做完；没在研究就不管开关、马上走一遍三步（会真的写笔记）",
                _ => host.Crafts.FastForward(Craft, startIfIdle: true, idleWork: DebugWork));
            var c = Cfg;
            Log.Write($"成果就绪：{(c.Enabled ? "开" : "关")}，研究的活 {string.Join("/", c.Works ?? new List<string>())}，选题轮着 {string.Join("→", (c.Sources ?? new List<string>()).Select(Research.SourceWord))}，上网查 {(c.Web ? "开" : "关")}，笔记存到 {OutDir(c)}");
        }

        internal static string OutDir(OutputsConfig c) => LolisChatPlugin.Notes(c).Home;

        /// <summary>这一份研究的进度整份记在手艺台的 job 里（存盘、重启接着做）。</summary>
        private static ResearchJob Load(CraftJob job) =>
            job.Get(JobKey) is string s ? JsonSerializer.Deserialize<ResearchJob>(s) ?? new ResearchJob() : new ResearchJob { Work = job.Work, StartedAt = job.StartedAt, ExpectedMinutes = Math.Max(1, job.Minutes) };

        private static void Store(CraftJob job, ResearchJob r) => job.Set(JobKey, JsonSerializer.Serialize(r));

        private string Fragment()
        {
            var job = _host.Crafts?.Current(Craft);
            var r = job == null ? null : Load(job);
            if (r?.Topic != null)
                return $"正在{(Hobbies.Is(r.Work) ? "翻资料" : "研究")}：{r.Topic}" + (r.Points.Count > 0 ? "（已经弄明白：" + string.Join("；", r.Points.Take(3)) + "）" : "");
            lock (_sync)
            {
                if (_done != null && _k.Clock.Now < _doneUntil)
                    return _done + (_k.Showcase.Waiting.Any(e => e.Source == Craft) ? "（笔记还没给他看，等他回到电脑前）" : "（笔记已经在气泡里给他看了）");
                return null;
            }
        }

        // ---------------- 手艺的三步 ----------------

        public bool Wants(string work)
        {
            var cfg = Cfg;
            return cfg.Enabled && Research.IsResearchWork(cfg, work);
        }

        public IReadOnlyList<double> Plan(CraftJob job)
        {
            var r = new ResearchJob { Work = job.Work, StartedAt = job.StartedAt, ExpectedMinutes = Math.Max(1, job.Minutes) };
            Store(job, r);
            Log.Write($"成果：开始「{job.Work}」（约 {r.ExpectedMinutes:0} 分钟），先选题");
            if (Hobbies.Is(job.Work)) return Array.Empty<double>();   // 翻资料中间没有这一步
            return new[] { Math.Clamp(r.ExpectedMinutes * 0.45, 0.2, 60) };   // 干到四成多记要点
        }

        /// <summary>做到一半他把「研究」关了：不再搜、不再问，已经记下的留在手艺台里（做完之前又打开就接着做）。</summary>
        private bool Off(CraftJob job)
        {
            if (Cfg.Enabled || job.Work == DebugWork) return false;
            Log.Write($"成果：「研究」关着，「{job.Work}」这次不往下做");
            return true;
        }

        public async Task<bool> BeginAsync(CraftJob job)
        {
            if (Off(job)) return false;
            var r = Load(job);
            try { await ChooseTopicAsync(r).ConfigureAwait(false); }
            catch (Exception ex) { Log.Write("成果：选题失败 " + ex.Message); return false; }
            Store(job, r);
            return r.Topic != null;
        }

        public async Task StepAsync(CraftJob job, int step)
        {
            if (Off(job)) return;
            var r = Load(job);
            await PointsAsync(r).ConfigureAwait(false);
            Store(job, r);
        }

        public async Task FinishAsync(CraftJob job, bool finished, string reason)
        {
            if (Off(job)) return;
            var r = Load(job);
            // 笔记一写成就把文件名存进手艺台的存盘（不等收工流程走完）：中间被关掉，重启接着收工时就知道写过了
            await WriteNoteAsync(r, finished, his: CraftBench.His(job), () => { Store(job, r); _host.Crafts?.Checkpoint(); }).ConfigureAwait(false);
            Store(job, r);
        }

        /// <summary>灵感服务的办事请求：人设 + 「做功课」的规矩，不开思考；回复拆掉表情标签。没成抛异常（各步自己接）。</summary>
        private async Task<string> AskAsync(string instruction, int maxTokens)
        {
            var r = await _k.Muse.AskAsync(MuseRequest.Errand(Research.TurnTag, Research.Task, instruction, maxTokens, withPersona: true, matter: Matter.Always)).ConfigureAwait(false);
            if (!r.Ok) throw new InvalidOperationException(r.Error ?? "没回话");
            return MoodTag.Parse(r.Text).text;
        }

        /// <summary>第一步：轮到哪处就从哪处选题。</summary>
        private async Task ChooseTopicAsync(ResearchJob job)
        {
            var cfg = Cfg;
            var book = _host.CurrentBook?.Invoke() ?? (null, -1);
            var chat = _host.RecentChat(10, 80, Who.He);
            bool HasChat() => chat.Count(l => l.StartsWith(Who.He)) >= 2;
            int next; List<string> recent;
            lock (_sync)
            {
                if (!_state.TryReload()) { Log.Write("成果：研究状态暂时读不到，先不选题"); return; }
                next = _state.Value.NextSource;
                recent = _state.Value.RecentTopics.ToList();
            }
            var (source, after) = Research.PickSource(cfg.Sources, next, s => s switch
            {
                "book" => book.file != null,
                "chat" => HasChat(),
                _ => true,
            });
            if (source == null) { Log.Write("成果：三处都没东西可选题，这次不研究"); return; }
            lock (_sync) { _state.Value.NextSource = after; _state.Save(); }

            string material = null;
            if (source == "book")
            {
                var pages = Bookshelf.Pages(File.ReadAllText(book.file));
                material = Research.BookMaterial(pages, book.page, 600).text;
                job.BookFile = book.file; job.BookPage = book.page;
            }
            else if (source == "chat") material = string.Join("\n", chat);

            var past = recent.Concat((_host.Lore?.Invoke() ?? Array.Empty<Lore>()).OrderByDescending(l => l.At).Select(l => l.Topic)).Distinct().ToList();
            string reply = await AskAsync(Research.TopicAsk(source, material, past), 300).ConfigureAwait(false);
            var offered = Research.ParseTopics(reply);
            if (offered.Count == 0) { Log.Write("成果：选题没选出来：" + Txt.Brief(reply, 60)); return; }
            var (topic, why, subject) = Lores.Fresh(offered, o => o.topic, past);
            if (topic != offered[0].topic) Log.Write($"成果：「{offered[0].topic}」研究过了，换一个");
            job.Topic = topic; job.Why = why; job.Subject = subject; job.Source = source;
            lock (_sync) { PaintLogic.PushRecent(_state.Value.RecentTopics, topic, ResearchState.KeepTopics); _state.Save(); }
            Log.Write($"成果：选题（{Research.SourceWord(source)}）「{topic}」" + (why != null ? "：" + why : ""));
            _host.Note("life", Hobbies.Is(job.Work) ? $"翻资料 · 翻到：{topic}" : $"研究 · 选题：{topic}");
        }

        /// <summary>第二步：查资料、记要点。只做一次（到点做，或者收工时还没做就先补上）。上网查先问账房。</summary>
        private async Task PointsAsync(ResearchJob job)
        {
            if (job.Stage2Done || job.Topic == null) return;
            if (_k.Muse.Resting is string rest) { Log.Write("成果：" + rest + "，要点先不记，收工时再补"); return; }   // 别白花一次搜索
            job.Stage2Done = true;
            try
            {
                var (material, from) = await MaterialAsync(job, 1500, 2500).ConfigureAwait(false);
                string reply = await AskAsync(Research.PointsAsk(job.Topic, material, from), 500).ConfigureAwait(false);
                var points = Research.ParsePoints(reply);
                job.Points = points; job.MaterialFrom = from;
                Log.Write($"成果：「{job.Topic}」记了 {points.Count} 条要点（{from}）");
                if (points.Count > 0) _host.Note("life", $"研究 · 进展：{Txt.Brief(points[0], 28)}");
            }
            catch (Exception ex) { Log.Write("成果：记要点失败 " + ex.Message); }
        }

        /// <summary>查资料：书的题目读接下来几页，别的开了 web 就上网搜一下（先问账房）；都没有就是空的，凭她知道的来。</summary>
        private async Task<(string material, string from)> MaterialAsync(ResearchJob job, int bookChars, int webChars)
        {
            if (job.Source == "book" && job.BookFile != null && File.Exists(job.BookFile))
            {
                var pages = Bookshelf.Pages(File.ReadAllText(job.BookFile));
                var (text, last) = Research.BookMaterial(pages, job.BookPage, bookChars);
                return (text, $"书《{Path.GetFileNameWithoutExtension(job.BookFile)}》第 {job.BookPage + 1}~{last + 1} 页");
            }
            if (Cfg.Web)
            {
                if (!_k.Budget.TryUse(CostKind.Search, "研究·查资料", out string over, out string searchDay)) Log.Write("成果：" + over + "，凭她知道的记");
                else
                {
                    var run = ToolRun.Begin();
                    try
                    {
                        var search = new SearchWebTool(_web, _host.SearchTarget);
                        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { query = job.Topic }));
                        string r = await search.ExecuteAsync(doc.RootElement, CancellationToken.None).ConfigureAwait(false);
                        if (Research.SearchUsable(r)) return (Txt.Cut(r, webChars), $"网上搜了「{job.Topic}」");
                        Log.Write("成果：搜索没结果，凭她知道的记：" + Txt.Brief(r, 60));
                    }
                    catch (Exception ex) { Log.Write("成果：搜索失败，凭她知道的记：" + ex.GetType().Name); }
                    finally
                    {
                        ToolRun.End();
                        // 搜索服务可能已经收到了请求，备用搜索失败也不能把次数退回去。
                        if (!run.Sent) _k.Budget.Refund(CostKind.Search, searchDay);
                    }
                }
            }
            return (null, "凭她自己知道的");
        }

        /// <summary>翻资料收工：查一下，直接记成两三句的小记。她歇着（灵感服务不接）就不查，返回空的。</summary>
        private async Task<string> JotAsync(ResearchJob job, DateTime now)
        {
            if (_k.Muse.Resting is string rest) { Log.Write("成果：" + rest + "，这次不记"); return null; }
            string material;
            (material, job.MaterialFrom) = await MaterialAsync(job, 700, 1200).ConfigureAwait(false);
            return await AskAsync(Research.JotAsk(job, material, now), 500).ConfigureAwait(false);
        }

        /// <summary>第三步：收工写笔记（中途停了只在 writeWhenStopped 开着时写半份），放上展台。</summary>
        private async Task WriteNoteAsync(ResearchJob job, bool finished, bool his, Action written = null)
        {
            try
            {
                if (job.Topic == null) return;
                var cfg = Cfg;
                bool jot = Hobbies.Is(job.Work);
                if (!finished && (jot || !cfg.WriteWhenStopped))
                {
                    Log.Write($"成果：「{job.Work}」中途停了，「{job.Topic}」这次不写笔记");
                    _host.Note("down", $"{(jot ? "翻资料" : "研究")}中途停了 · {job.Topic}");
                    return;
                }
                if (_host.FindOutput(job.NoteFile) != null) { Log.Write($"成果：「{job.Topic}」的笔记重启前已经写好了（{job.NoteFile}），不再写"); return; }
                if (!jot && !job.Stage2Done) await PointsAsync(job).ConfigureAwait(false);
                if (!jot && job.Points.Count == 0) { Log.Write($"成果：「{job.Topic}」没记下要点，不写笔记"); return; }
                var now = _k.Clock.Now;
                string note = jot ? await JotAsync(job, now).ConfigureAwait(false) : await AskAsync(Research.NoteAsk(job, now, !finished, _host.Settings.Growth.Value.Enabled ? _host.Skills?.Invoke().research.Level ?? 0 : 0), 1200).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(note) || note.Length < (jot ? 20 : 40)) { Log.Write("成果：笔记没写出来：" + Txt.Brief(note, 60)); return; }
                string dir = OutDir(cfg);
                Directory.CreateDirectory(dir);
                string path = Research.NotePath(dir, now, job.Topic, jot);
                File.WriteAllText(path, Research.NoteFile(note, job), new UTF8Encoding(false));
                job.NoteFile = path;
                try { written?.Invoke(); } catch (Exception ex) { Log.Write("成果：笔记写好了但进度没存上 " + ex.Message); }
                string title = Research.NoteTitle(note, job.Topic);
                string kind = jot ? Hobbies.Jot : "研究笔记";
                Log.Write($"成果：写好{kind} {path}");
                _host.Note("ok", $"{kind} · {title}");
                lock (_sync)
                {
                    _done = jot ? $"刚翻完资料：{job.Topic}（小记存在 {path}；记的是：{Research.Preview(note)}）" : $"刚研究完：{job.Topic}（笔记存在 {path}；要点：{string.Join("；", job.Points.Take(3))}）";
                    _doneUntil = now.AddMinutes(Math.Max(1, cfg.AnnounceMinutes));
                }
                _k.Showcase.Add(new Exhibit
                {
                    Kind = "note", Source = Craft, Title = title, File = path, Preview = Research.Preview(note), Mood = "闪亮", Asked = his,
                    Caption = (jot ? "翻到个有意思的～" : finished ? "研究完啦～" : "研究到一半，先记下来了～") + Txt.Brief(job.Topic, 30),
                });
            }
            catch (Exception ex) { Log.Write("成果：写笔记失败 " + ex.Message); }
        }

        public void Dispose() => _web.Dispose();
    }
}
