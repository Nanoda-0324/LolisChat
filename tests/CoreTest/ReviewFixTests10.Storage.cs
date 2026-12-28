#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixWorkLog()
    {
        const string header = "[2026-12-26 10:00:00] 工作台这一轮失败：";
        foreach (string echo in new[] { "项目甲", "{\"input\":\"项目甲\"}", "项目甲\n第二行" })
        {
            var ex = new HttpRequestException(echo, null, HttpStatusCode.BadRequest);
            Check(Diagnosis.WorkFailure(ex) == "工作台这一轮失败：接口请求 HTTP 400" && ex.Message == echo,
                "工作台日志不带回显，界面仍能取原文");
            string old = header + "System.Net.Http.HttpRequestException: API 400：" + echo;
            Check(Diagnosis.IsProblemEntry(old) && Diagnosis.Scrub(old) == header + "接口请求 HTTP 400", "工作台旧错误只导出阶段和状态码");
        }
    }

    private static void FixThinkingHistory()
    {
        using var temp = new PaintSandbox();
        string path = Path.Combine(temp.Next(), "history.json");
        var store = new HistoryStore(path);
        var running = new Msg { Role = "assistant", Reasoning = "private-live",
            ToolCalls = new() { new ToolCall { Id = "t", Name = "test", Arguments = "{}" } } };
        store.Add(Msg.User("问题"));
        store.Add(running);
        store.Save();
        store.Save();
        Check(new[] { path, path + ".bak" }.All(f => !File.ReadAllText(f).Contains("private-live"))
            && DeepSeekClient.ToJson(running)["reasoning_content"]!.ToString() == "private-live", "退出时主备不存思考，同轮工具仍能回传");
        const string legacy = """[{"Role":"assistant","Content":"回答","Reasoning":"private-old"}]""";
        File.WriteAllText(path, legacy);
        store.LoadOrEmpty();
        Check(store.Messages.Single().Reasoning == null && store.Messages.Single().Content == "回答", "读旧历史丢弃思考、保留回答");
        File.WriteAllText(path + ".bak", legacy);
        File.WriteAllText(path, "{");
        var again = new HistoryStore(path);
        Check(again.LoadOrEmpty() == ReadState.FromBackup && again.Messages.Single().Reasoning == null,
            "从旧备份恢复也不带思考");
    }

    private static void FixLateHistory()
    {
        using var temp = new PaintSandbox();
        const string complete = """[{"Role":"user","Content":"原来"}]""";
        foreach (string mode in new[] { "共享写", "已留底", "备份未写回" })
        {
            string path = Path.Combine(temp.Next(), "history.json");
            File.WriteAllText(path, "[");
            var h = new HistoryStore(path);
            if (mode == "共享写")
            {
                using var writing = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                Check(h.LoadOrEmpty() == ReadState.Unavailable, "共享写入没结束时不判坏");
            }
            else if (mode == "备份未写回")
            {
                File.WriteAllText(path + ".bak", """[{"Role":"user","Content":"旧备份"}]""");
                using var hold = Hold(path, FileShare.ReadWrite);
                Check(h.LoadOrEmpty() == ReadState.FromBackup, "暂用上一版历史");
            }
            else h.LoadOrEmpty();
            h.Add(Msg.User("新说"));
            File.WriteAllText(path, complete);
            h.Save();
            var saved = new HistoryStore(path);
            saved.LoadOrEmpty();
            Check(saved.Messages.Select(m => m.Content).SequenceEqual(new[] { "原来", "新说" })
                && File.ReadAllText(path + ".bak") == complete, "换掉坏档前重读合并 " + mode);
        }
        string moved = Path.Combine(temp.Next(), "moved.json");
        File.WriteAllText(moved, "[");
        AtomicFile.ReadJson<int[]>(moved, null);
        File.Move(moved, moved + ".old");
        Check(AtomicFile.TryWrite(moved, "[2]", true, out _) && File.ReadAllText(moved) == "[2]",
            "坏文件已被移走时允许新建，不被旧标记卡住");
        string other = Path.Combine(temp.Next(), "other.json");
        File.WriteAllText(other, "[");
        AtomicFile.ReadJson<int[]>(other, null);
        File.WriteAllText(other, "[1]");
        Check(!AtomicFile.TryWrite(other, "[]", true, out _) && File.ReadAllText(other) == "[1]", "非历史文件也拒绝覆盖已恢复的主档");
    }

    private static void FixBadStructure()
    {
        using var temp = new PaintSandbox();
        foreach (bool backup in new[] { true, false })
        {
            string path = Path.Combine(temp.Next(), "history.json");
            File.WriteAllText(path, """[{"Role":"user","Content":"保留"},{"Role":"assistant","ToolCalls":[null]}]""");
            if (backup) File.WriteAllText(path + ".bak", """[{"Role":"user","Content":"备份"}]""");
            var history = new HistoryStore(path);
            try
            {
                history.LoadOrEmpty();
                history.Add(Msg.User("新"));
                history.Save();
                var again = new HistoryStore(path);
                again.LoadOrEmpty();
                Check(again.Messages.Select(m => m.Content).SequenceEqual(new[] { backup ? "备份" : "保留", "新" }),
                    "历史工具项为空，先用备份，没有时保留可用消息");
            }
            catch (NullReferenceException) { Check(false, "历史工具项为空时启动异常"); }
        }
        string legacy = Path.Combine(temp.Next(), "history.json");
        File.WriteAllText(legacy, """[{"role":"user","content":"旧的"},null]""");
        var older = new HistoryStore(legacy);
        Check(older.LoadOrEmpty() == ReadState.Ok && older.Messages.Single().Content == "旧的", "小写历史键和空行仍能读");
        foreach (string bad in new[] { """{"x":{"a":1,"a":2}}""", """{"x":{"list":[{"a":1,"a":2}]}}""" })
        {
            string path = Path.Combine(temp.Next(), "settings.json");
            File.WriteAllText(path, bad);
            File.WriteAllText(path + ".bak", """{"x":{"a":3}}""");
            try
            {
                var settings = new SettingsStore(path, new ManualClock(new DateTime(2026, 1, 2)));
                Check(!settings.Sure && settings.ReadSection("x")["a"]?.GetValue<int>() == 3, "重复键未污染设置，启动能用备份");
            }
            catch (ArgumentException) { Check(false, "重复键导致启动异常"); }
        }
    }

    private static void FixShopReopen()
    {
        var start = new DateTime(2026, 1, 30, 8, 0, 0);
        var now = start.AddDays(20);
        JournalEntry Earn(int day, string id) => new JournalEntry { Kind = JournalKinds.QuestDone, At = start.AddDays(day),
            Data = new() { [JournalKeys.QuestId] = id, [JournalKeys.Quest] = "daily" } };
        JournalEntry Switch(int day, string state) => new JournalEntry { Kind = JournalKinds.Shop, At = start.AddDays(day),
            Data = new() { [Stars.SwitchKey] = state } };
        var log = new[] { Earn(1, "before"), Switch(2, "off"), Earn(5, "closed"), Switch(19, "on"), Earn(20, "after") };
        var book = new StarState();
        Stars.Open(book, 0, start);
        book.From = start.AddDays(19);
        var rows = log.Where(e => e.At >= Stars.ReadFrom(book, now)).ToArray();
        Stars.Settle(book, rows, now);
        Check(book.Got.Select(g => g.Key).SequenceEqual(new[] { "daily:before", "daily:after" })
            && Stars.Settle(book, rows, now).got.Count == 0, "跨月重开恢复关前漏账，不补关店时的，不重复");
        var partial = new StarState();
        Stars.Open(partial, 0, start);
        partial.From = book.From;
        Check(Stars.Settle(partial, log.Skip(2), now).got.Single().Key == "daily:after", "只读到重开标记，之前的关店期仍不补");
    }

    private static async Task FixPictureAndKey()
    {
        using var temp = new PaintSandbox();
        foreach (string body in new[] { "AQID", "iVBORw0KGgoAAAANSUhEUg==", "download" })
        {
            string dir = temp.Next();
            using var beat = new Heartbeat(new ManualClock(new DateTime(2026, 1, 2)));
            using var m = new PaintModule(dir, beat, new GateSpeaker());
            m.Api.Result = body == "download" ? """{"data":[{"url":"https://paint.invalid/image"}]}"""
                : "{\"data\":[{\"b64_json\":\"" + body + "\"}]}";
            m.Api.Reply.SetResult(HttpStatusCode.OK);
            bool failed = false;
            try { await m.DrawForTest(); } catch (Exception ex) { failed = ex.GetType().Name == "PaidImageLostException"; }
            Check(failed && !Directory.EnumerateFiles(dir, "*.png").Any() && m.Charged == 1
                && m.Budget.Used(CostKind.Image) == 1 && m.Api.Paths.Count == 1, "无效图片不算成品也不重发 " + body);
        }
        string folder = temp.Next();
        string path = Path.Combine(folder, "models.json");
        File.WriteAllText(path, """{"items":[{"apiKey":"one\u002Btwo"},{"apiKey":"a\"b\\c"}]}""");
        Secret.ProtectFolder(folder);
        try
        {
            var items = JsonNode.Parse(File.ReadAllText(path))!["items"]!;
            Check(Secret.Reveal(items[0]!["apiKey"]!.ToString()) == "one+two" && Secret.Reveal(items[1]!["apiKey"]!.ToString()) == "a\"b\\c"
                && Secret.ProtectFolder(folder).Count == 0, "手填密钥转义按 JSON 还原，重复启动不再改");
        }
        catch (JsonException) { Check(false, "手填密钥转换破坏了 JSON"); }
    }
}
