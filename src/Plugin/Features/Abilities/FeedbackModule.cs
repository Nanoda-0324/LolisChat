using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 发言本（打分闭环）。本子默认 VPet\mod\LolisChat\workspace\发言蒸馏本.md，手改的内容都保留。
    ///   /5 8       —— 给她最近一句打分（原话 + 处境进「二、打分记录」），她不说话；下一轮实况里告诉她一次
    ///   /5 8 一句话 —— 分数照记，那句话当平常聊天发给她；跟分数有关她才接打分的茬（可 note_takeaway 写收获）
    ///   主动搭话那轮：提示后面只追加"他嫌过的地方"（病灶）。
    /// </summary>
    internal sealed class FeedbackModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private string _notebook => _host.NotebookPath();
        private RecentOpenings _openings;
        private readonly object _sync = new object();
        private string _pendingNote;

        public string Name => "发言本";

        public void RegisterTools(ToolRegistry tools) => tools.Add(new NoteTakeawayTool(this));

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _openings = new RecentOpenings(LolisChatPlugin.DataFile("recent_openings.json"));
            host.Events.TurnCompleted += t =>
            {
                if (!t.Failed && t.Tag != null && t.Tag.StartsWith("proactive") && !Speech.IsSilent(t.Reply)) _openings.Add(t.Reply);
            };
            host.InputInterceptors.Add(TryHandle);
            host.ProactiveHints.Add(() => SpeechNotebook.Guidance(ReadNotebook(), _openings.Items));
            host.State.AddOneShot(TakePending);

            var md = ReadNotebook();
            Log.Write($"发言本就绪：{_notebook}（{(md.Length == 0 ? "还没有" : "打分 " + SpeechNotebook.ParseScores(md).Count + " 条、意见 " + SpeechNotebook.ParseOpinions(md).Count + " 条")}）；/5 只打分");
        }

        private bool TryHandle(string text)
        {
            if (!FeedbackCommand.TryParse(text, out int? score, out string talk)) return false;
            if (score is not int sc) { _host.Say("（用法：/5 8 表示打 8 分。分数后面的话会当作普通聊天发给她）"); return true; }
            var line = LastLine();
            if (line == null) { _host.Say("（还没有可以打分的话）"); return true; }

            if (!Append(md => SpeechNotebook.InsertScore(md, _host.Now, sc, line.Text, line.Situation()))) return true;
            Log.Write($"发言本：{sc} 分 ←「{Txt.Brief(line.Text, 30)}」");
            var morale = _host.ProactiveConfig.Morale;
            if (morale.Enabled && _host.Morale != null)
            {
                _host.Morale.Scored(sc, morale);
                if (sc <= 4 || sc >= 8) LolisChat.Features.Companion.SpeakLog.Write($"心气：被打了 {sc} 分，{_host.Morale.Value:0}");
            }
            _host.Agent.ToolGate.Pin("note_takeaway", 3);   // 打完分可能要记收获：直接挂上，不靠关键词
            string scored = $"他刚用 /5 给你那句「{Txt.Brief(line.Text, 30)}」打了 {sc} 分";
            if (string.IsNullOrWhiteSpace(talk))
            {
                // 只打分：不回话，下一轮实况里告诉她一次
                lock (_sync) _pendingNote = scored + "，记进发言本了；照平常接他这句就好";
                _host.Say($"（已记录：{sc} 分）");
                return true;
            }

            // 分数后面接了话：分数照记，那句话当平常聊天；只有他说的跟这个分数有关才接打分的茬
            lock (_sync) _pendingNote = scored + "；他这句要是在说这个分数就顺着聊，不是就照常接他的话";
            var box = _host.TalkBox;
            if (box == null) { _host.Say($"（已记录：{sc} 分）"); return true; }
            box.Chat(talk.Trim());
            return true;
        }

        internal bool WriteTakeaway(string text, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(text)) { error = "空的"; return false; }
            bool ok = Append(md => SpeechNotebook.InsertTakeaway(md, _host.Now, text));
            if (ok) Log.Write("发言本：她写了收获「" + Txt.Brief(text, 30) + "」");
            else error = "写不进去";
            return ok;
        }

        private ScoredLine LastLine()
        {
            try { return ScoredLine.LastFrom(_host.History.Messages); }
            catch (Exception ex) { Log.Write("发言本：读历史失败 " + ex.Message); return null; }
        }

        private string ReadNotebook()
        {
            try { return File.Exists(_notebook) ? File.ReadAllText(_notebook, Encoding.UTF8) : ""; }
            catch (Exception ex) { Log.Write("发言本读不出来：" + ex.Message); return ""; }
        }

        /// <summary>改本子，上一版留成 .bak。这会儿读不出来就不记：当成空的写回去，攒下的打分和意见就全没了。</summary>
        private bool Append(Func<string, string> edit)
        {
            try
            {
                lock (_sync)
                {
                    string md = File.Exists(_notebook) ? AtomicFile.Read(_notebook) : "";
                    if (md.Length == 0) md = "# " + Who.Name + "发言蒸馏本\n";
                    AtomicFile.Write(_notebook, edit(md), keepBackup: true);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("发言本写入失败：" + ex.Message);
                _host.Say("（没能记录：" + ex.Message + "）");
                return false;
            }
        }

        private string TakePending()
        {
            lock (_sync) { var s = _pendingNote; _pendingNote = null; return s; }
        }

        public void Dispose() { }
    }

    /// <summary>她把从打分里聊出来的收获写进发言本「五、我自己的收获」。</summary>
    internal sealed class NoteTakeawayTool : ITool
    {
        private readonly FeedbackModule _m;
        public NoteTakeawayTool(FeedbackModule m) { _m = m; }

        public string Name => "note_takeaway";
        public bool AlwaysInChat => true;
        public string Description => "把你从他的打分、意见里聊出来、自己真心认的一条收获写进发言本（一条一句，写味道，不写句式模板）。只在他评过你的话之后用。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""text"":{""type"":""string"",""description"":""一句话的收获""}},""required"":[""text""]}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string text = ToolRegistry.Str(args, "text");
            return Task.FromResult(_m.WriteTakeaway(text, out string err) ? "写进发言本了。" : "没写上：" + err);
        }
    }
}
