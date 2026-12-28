using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Memory
{
    /// <summary>
    /// 记一条 / 更正一条 / 忘一条。写进记忆库，但不改本次会话的 system（改了会让整段缓存失效）；
    /// 这条工具调用本身留在历史里，本次会话照样"记得"，下次重建 system 时才进对应的层。
    /// </summary>
    public sealed class RememberTool : ITool
    {
        /// <summary>按关键词一次最多删几条；再多就让她按编号挑。</summary>
        public const int MaxForget = 3;
        private readonly MemoryStore _mem;
        private readonly Func<int> _coreLimit;
        public RememberTool(MemoryStore mem, Func<int> coreLimit = null) { _mem = mem; _coreLimit = coreLimit ?? (() => 2000); }

        public string Name => "remember";
        public bool AlwaysInChat => true;
        public string Description =>
            "记、改、删长期记忆，一条一件事。tier：core=他是谁和你们的默契（每次全文带，很重要才放）；common=他的近况和在意的事（每次带摘要）；archive=细节和结论（用时 recall）。"
            + "过几天就没用的话、自己的说话规矩和内务不记。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{
""action"":{""type"":""string"",""enum"":[""add"",""forget""],""description"":""不填就是 add；forget 是删""},
""tier"":{""type"":""string"",""enum"":[""core"",""common"",""archive""]},
""content"":{""type"":""string"",""description"":""记的全文""},""summary"":{""type"":""string"",""description"":""30 字内""},""topic"":{""type"":""string"",""description"":""2-6 字""},
""replaces"":{""type"":""integer"",""description"":""改旧的：那条的编号""},""id"":{""type"":""integer"",""description"":""删哪条""},""keywords"":{""type"":""string"",""description"":""不知道编号时，按这几个词删""}}}";

        /// <summary>这次要记什么、删什么，给他看的说法（工作台里动手前先问时用）。</summary>
        public string Describe(JsonElement args)
        {
            string Old(int id) => $"#{id}：" + (_mem.Get(id) is { } e ? Txt.Brief(e.Content, 300) : "（没有这条）");
            string content = ToolRegistry.Str(args, "content", "");
            if (ToolRegistry.Str(args, "action") == "forget" || ToolRegistry.Str(args, "type") == "forget")
                return ToolRegistry.Int(args, "id", 0) is int id and > 0 ? "删掉 " + Old(id) : "删掉同时包含这些字的：" + (ToolRegistry.Str(args, "keywords") ?? content);
            return "记下：" + Txt.Brief(content, 600) + (ToolRegistry.Int(args, "replaces", 0) is int was and > 0 ? "\n换掉 " + Old(was) : "");
        }

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string action = ToolRegistry.Str(args, "action", "add");
            // 兼容旧写法：type=forget，content 当关键词
            if (ToolRegistry.Str(args, "type") == "forget") action = "forget";

            if (action == "forget")
            {
                int id = ToolRegistry.Int(args, "id", 0);
                if (id > 0) return Task.FromResult(_mem.ForgetId(id) ? $"删了 #{id}。" : $"没有 #{id} 这条。");
                string keys = ToolRegistry.Str(args, "keywords") ?? ToolRegistry.Str(args, "content", "");
                var hit = _mem.Forget(keys, MaxForget, out bool deleted);
                if (hit.Count == 0) return Task.FromResult("没有同时包含这些关键词的记忆。");
                if (!deleted) Log.Write($"记忆：按「{keys}」删会命中 {hit.Count} 条，太多了，没删");
                var sb = new StringBuilder(deleted ? "删了 " + hit.Count + " 条：\n" : $"没删：命中 {hit.Count} 条，太多了。挑准要删的，用 id 一条条删：\n");
                foreach (var e in hit.Take(10)) sb.Append("- #").Append(e.Id).Append(' ').AppendLine(Txt.Cut(e.Summary ?? e.Content, 60));
                return Task.FromResult(sb.ToString());
            }

            string content = ToolRegistry.Str(args, "content", "");
            if (string.IsNullOrWhiteSpace(content)) return Task.FromResult("content 是空的。");
            string tier = ToolRegistry.Str(args, "tier");
            string type = ToolRegistry.Str(args, "type");   // 旧参数，可省
            if (!MemoryTier.Valid(tier) && type != null) tier = MemoryStore.DefaultTier(type);
            int replaces = ToolRegistry.Int(args, "replaces", 0);
            // 要替换的那条不在：不新记（不然会多一条一样的，还说「替换了」）
            if (replaces > 0 && _mem.Get(replaces) == null) return Task.FromResult($"没记：没有 #{replaces} 这条（或者已经删了），没法替换。要新记一条就别填 replaces。");
            string summary = ToolRegistry.Str(args, "summary"), topic = ToolRegistry.Str(args, "topic");
            string effTier = MemoryTier.Valid(tier) ? tier : (replaces > 0 ? _mem.Get(replaces)?.Tier : null) ?? MemoryStore.DefaultTier(type);
            var live = _mem.Live.ToList();
            string reject = MemoryGate.Check(live, effTier, ref content, ref summary, topic, replaces, _coreLimit(), DateTime.Now);
            if (reject != null) { Log.Write("记忆：拒收 —— " + reject); return Task.FromResult(reject); }
            string hint = MemoryGate.TopicHint(live, topic);
            MemoryEntry e2;
            try { e2 = _mem.Add(tier, type, content, summary, topic, replaces); }
            catch (ArgumentException ex) { return Task.FromResult("没记：" + ex.Message + "。"); }
            return Task.FromResult($"记下了 #{e2.Id}（{MemoryTier.Name(e2.Tier)}{(string.IsNullOrEmpty(e2.Topic) ? "" : "·" + e2.Topic)}）"
                + (replaces > 0 ? $"，替换了 #{replaces}" : "") + "。下次重建时进对应的层。" + hint);
        }
    }

    /// <summary>取记忆全文：按编号（常用层摘要里的 #12），或按关键词 / 主题查档案。</summary>
    public sealed class RecallTool : ITool
    {
        private readonly MemoryStore _mem;
        public RecallTool(MemoryStore mem) { _mem = mem; }

        public string Name => "recall";
        public bool AlwaysInChat => true;
        public string Description => "取长期记忆的全文。常用记忆只给了摘要，要细节就填 id（编号）；档案按 topic（主题）或 query（关键词，空格分隔）查。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{
""id"":{""type"":""integer"",""description"":""记忆编号""},
""query"":{""type"":""string"",""description"":""关键词，空格分隔""},
""topic"":{""type"":""string"",""description"":""档案主题""},
""max"":{""type"":""integer"",""description"":""最多返回几条，默认 5""}}}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            int id = ToolRegistry.Int(args, "id", 0);
            if (id > 0)
            {
                var e = _mem.Get(id);
                if (e == null) return Task.FromResult($"没有 #{id} 这条（可能已删）。");
                _mem.MarkUsed(new[] { e }, System.DateTime.Now);
                return Task.FromResult(Format(e));
            }
            var hits = _mem.Search(ToolRegistry.Str(args, "query", ""), System.Math.Clamp(ToolRegistry.Int(args, "max", 5), 1, 20), ToolRegistry.Str(args, "topic"));
            if (hits.Count == 0) return Task.FromResult("档案里没查到。");
            return Task.FromResult(string.Join("\n\n", hits.Select(Format)));
        }

        private static string Format(MemoryEntry e) =>
            $"#{e.Id} [{e.Timestamp:yyyy-MM-dd} · {MemoryTier.Name(e.Tier)}{(string.IsNullOrEmpty(e.Topic) ? "" : " · " + e.Topic)}] {e.Content}";
    }
}
