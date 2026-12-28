using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Memory;

/// <summary>记忆、导入、归档。</summary>
internal static partial class Program
{
    private static async Task MemoryTool()
    {
        Console.WriteLine("[记忆工具] remember / forget / recall");
        var mem = new MemoryStore(null);
        var rt = new RememberTool(mem);
        await rt.ExecuteAsync(JsonDocument.Parse("{\"type\":\"fact\",\"content\":\"PortTool 端口 4322\"}").RootElement, CancellationToken.None);
        await rt.ExecuteAsync(JsonDocument.Parse("{\"type\":\"fact\",\"content\":\"ChatBot 在 D:\\\\Tools\"}").RootElement, CancellationToken.None);
        string r = await new RecallTool(mem).ExecuteAsync(JsonDocument.Parse("{\"query\":\"PortTool 端口\"}").RootElement, CancellationToken.None);
        Check(r.Contains("4322") && !r.Contains("ChatBot"), "recall 按关键词命中");
        string f = await rt.ExecuteAsync(JsonDocument.Parse("{\"type\":\"forget\",\"content\":\"PortTool\"}").RootElement, CancellationToken.None);
        Check(f.Contains("删了 1 条") && mem.Live.Count() == 1, "forget 软删除");
    }

    private static void Archive()
    {
        Console.WriteLine("[聊天归档] 裁剪时归档被砍的那段；按月分文件、只追加；可读版同聊天记录过滤");
        string dir = Path.Combine(Path.GetTempPath(), "lolis_arc_" + Guid.NewGuid().ToString("N"));
        var arc = new ChatArchive(dir, "chat");
        var hs = new HistoryStore(null);
        hs.Trimmed = ms => arc.Append(ms) >= 0;
        var nov = new DateTime(2026, 11, 30, 22, 5, 0);
        var dec = new DateTime(2026, 12, 1, 9, 30, 0);
        hs.Add(new Msg { Role = "user", Content = "［实况 11-30 22:05］\n晚安", At = nov });
        hs.Add(new Msg { Role = "assistant", Content = "晚安喵", At = nov.AddSeconds(5), Reasoning = "不该落盘" });
        hs.Add(new Msg { Role = "user", Content = "［自理］挑个活", At = dec });
        hs.Add(new Msg { Role = "assistant", Content = "学书法", At = dec.AddSeconds(3) });
        hs.Add(new Msg { Role = "user", Content = new string('长', 400), At = dec.AddMinutes(5) });
        hs.Add(new Msg { Role = "assistant", Content = "嗯", At = dec.AddMinutes(6) });
        Check(hs.TrimIfNeeded(300, 0.5), "超预算裁剪");
        var novMsgs = arc.ReadMonth("2026-11");
        var decMsgs = arc.ReadMonth("2026-12");
        Check(novMsgs.Count == 2 && decMsgs.Count == 2 && hs.Messages.Count == 2, "被砍的 4 条按月进归档，留下的不进");
        Check(novMsgs[1].Reasoning == null && novMsgs[0].At == nov, "不存思考，保留时间");
        string txt = File.ReadAllText(Path.Combine(dir, "chat_2026-11.txt"));
        Check(txt.Contains("11-30 22:05 主人：晚安") && txt.Contains("萝莉斯：晚安喵") && !txt.Contains("实况"), "可读版去掉实况行，标出谁说的");
        Check(!File.ReadAllText(Path.Combine(dir, "chat_2026-12.txt")).Contains("自理"), "系统发起的轮不进可读版");
        arc.Append(new[] { new Msg { Role = "user", Content = "再来一条", At = nov } });
        Check(arc.ReadMonth("2026-11").Count == 3, "只追加，不覆盖");
        Check(arc.Append(new Msg[0]) == 0 && arc.Append(null) == 0, "空的不写");
        Directory.Delete(dir, true);
    }

    private static void Patch()
    {
        Console.WriteLine("[记忆补丁] 改、删、合并；坏 JSON 不动任何条目");
        var mem = new MemoryStore(null);
        var a1 = mem.Add("common", "preference", "旧口吻一", "旧摘要一", "说话方式");
        var a2 = mem.Add("archive", "fact", "可以并进第一条", null, "说话方式");
        var a3 = mem.Add("core", "user_info", "不动", null, "画像");
        var t1 = a1.Timestamp;
        var (up, del) = mem.ApplyPatch("[{\"id\":" + a1.Id + ",\"content\":\"新口吻\",\"summary\":\"新摘要\",\"tier\":\"core\",\"pinned\":true},{\"id\":" + a2.Id + ",\"delete\":true},{\"id\":999,\"delete\":true},{\"id\":" + a3.Id + "}]");
        var n1 = mem.Get(a1.Id);
        Check(up == 2 && del == 1, "改 2 条（只有 id 的也算找到）、删 1 条，不存在的 id 不算");
        Check(n1.Content == "新口吻" && n1.Summary == "新摘要" && n1.Tier == "core" && n1.Pinned && n1.Timestamp == t1, "改内容/层/钉住，保留原时间戳");
        Check(mem.Get(a2.Id) == null && mem.Get(a3.Id).Content == "不动", "删的软删除，没写字段的不动");
        bool threw = false;
        try { mem.ApplyPatch("[{\"id\":" + a3.Id + ",\"delete\":true}, oops"); } catch { threw = true; }
        Check(threw && mem.Get(a3.Id) != null, "坏 JSON 抛异常，先解析完才动手，一条都不删");
        int before = mem.Entries.Count;
        var (u2, d2) = mem.ApplyPatch("[{\"id\":" + a2.Id + ",\"purge\":true}]");
        Check(d2 == 1 && u2 == 0 && mem.Entries.Count == before && mem.Entries.Where(x => x.Id == a2.Id).All(x => x.Type == "purged" && x.Content == "" && x.Deleted), "purge 连已软删的原文一起抹掉（只留编号空壳）");
    }

    private static async Task Gate()
    {
        Console.WriteLine("[记忆把关] 说话方式/内务/一时状态/重复/核心超额拒收；常用补日期、摘要截断、新主题提示");
        var mem = new MemoryStore(null);
        var rt = new RememberTool(mem, () => 80);
        async Task<string> R(string json) => await rt.ExecuteAsync(JsonDocument.Parse(json).RootElement, CancellationToken.None);
        Check((await R("{\"tier\":\"core\",\"content\":\"以后主动搭话别用省略号开头\",\"topic\":\"说话方式\"}")).StartsWith("没记：这是你自己的说话方式"), "主题是说话方式：拒收");
        Check((await R("{\"tier\":\"common\",\"content\":\"下次别再拿示弱讨关注地开口\",\"topic\":\"他的画像\"}")).StartsWith("没记：这是你自己的说话方式"), "内容是说话规矩：拒收");
        Check((await R("{\"content\":\"刚整理了记忆库，删了三条\"}")).StartsWith("没记：这是你自己的内务"), "内务：拒收");
        Check((await R("{\"tier\":\"common\",\"content\":\"他正在看 B 站\"}")).StartsWith("没记：一时的状态"), "一时状态：拒收");
        string ok = await R("{\"tier\":\"common\",\"content\":\"他考完期中，说下次考试在一月中旬\",\"summary\":\"期中考完，下次一月中旬；这条摘要故意写得很长很长超过三十个字\",\"topic\":\"他的学业\"}");
        var e = mem.Live.Single();
        Check(ok.StartsWith("记下了 #1") && e.Content.StartsWith(DateTime.Now.ToString("MM-dd") + " 他考完") && e.Summary.Length == 30, "常用层补日期、摘要截到 30");
        string dup = await R("{\"tier\":\"common\",\"content\":\"他考完期中了，说下次考试在一月中旬\"}");
        Check(dup.Contains("和 #1") && dup.Contains("replaces=1") && mem.Live.Count() == 1, "几乎一样：拒收并指向旧编号");
        Check((await R("{\"tier\":\"common\",\"content\":\"他考完期中了，说下次考试在一月中旬\",\"replaces\":1}")).Contains("替换了 #1"), "带 replaces 就收");
        Check((await R("{\"tier\":\"core\",\"content\":\"" + new string('甲', 50) + "\",\"topic\":\"他的学业\"}")).StartsWith("记下了"), "核心没满：收");
        Check((await R("{\"tier\":\"core\",\"content\":\"" + new string('乙', 50) + "\"}")).Contains("核心记忆已经"), "核心超额：拒收");
        string nt = await R("{\"tier\":\"archive\",\"content\":\"PortTool 端口 4322\",\"topic\":\"网络\"}");
        Check(nt.Contains("新主题「网络」") && nt.Contains("他的学业"), "新主题：照收，列出现有主题");
        Check(MemoryGate.Similarity("他喜欢短句", "他喜欢短句") == 1 && MemoryGate.Similarity("PortTool", "线性代数") == 0, "相似度");
    }

    private static async Task Tiers()
    {
        Console.WriteLine("[记忆分层] 迁移、三层组装、按编号取、更正、升降层、日记保留");
        DateTime T0 = new DateTime(2026, 12, 1, 10, 0, 0);
        var mem = new MemoryStore(null);
        mem.Entries.AddRange(new[]
        {
            new MemoryEntry { Type = "preference", Content = "他喜欢短句，别铺垫", Timestamp = T0.AddDays(-40) },
            new MemoryEntry { Type = "project", Content = "代理配置在 D:\\Tools\\ProxyApp，入口别动", Timestamp = T0.AddDays(-20) },
            new MemoryEntry { Type = "schedule", Content = "14:00 执行了下午工作", Timestamp = T0 },
        });
        Check(mem.Migrate() && mem.Entries.Select(e => e.Id).SequenceEqual(new[] { 1, 2, 3 }) && mem.Entries[0].Tier == "common" && mem.Entries[1].Tier == "archive"
            && mem.Entries[1].Summary.StartsWith("代理配置"), "旧条目补编号、按类型分层、自动摘要");
        Check(mem.Live.Count() == 2, "作息打卡不算记忆");

        var rt = new RememberTool(mem);
        string r1 = await rt.ExecuteAsync(Args("{\"tier\":\"core\",\"content\":\"他叫阿林，学建筑，嘴上嫌弃其实很在意\",\"summary\":\"他是谁\",\"topic\":\"他本人\"}"), CancellationToken.None);
        Check(r1.Contains("#4") && r1.Contains("核心·他本人"), "remember 写全文+摘要+主题+层");
        await rt.ExecuteAsync(Args("{\"tier\":\"archive\",\"content\":\"PortTool 在 C:\\\\Program Files\\\\PortTool\",\"summary\":\"PortTool 位置\",\"topic\":\"网络配置\"}"), CancellationToken.None);
        mem.Entries.First(e => e.Id == 2).Topic = "网络配置";

        var budget = new MemoryBudget();
        var warns = new List<string>();
        string block = mem.BuildBlock(budget, "（手写）他是我的主人", warns.Add);
        Check(block.StartsWith("【核心记忆】\n（手写）他是我的主人\n- 他叫阿林") || block.StartsWith("【核心记忆】\r\n（手写）他是我的主人"), "核心层：手写在前，全文");
        Check(block.Contains("#1 他喜欢短句，别铺垫") && block.Contains("recall 带编号"), "常用层：编号 + 摘要");
        Check(block.Contains("【档案目录】") && block.Contains("网络配置 2 条") && !block.Contains("ProxyApp"), "档案层只露主题和条数");

        var rc = new RecallTool(mem);
        string g = await rc.ExecuteAsync(Args("{\"id\":2}"), CancellationToken.None);
        Check(g.Contains("ProxyApp") && g.StartsWith("#2 [") && mem.Get(2).Hits == 1, "按编号取全文，记一次使用");
        string t = await rc.ExecuteAsync(Args("{\"topic\":\"网络配置\"}"), CancellationToken.None);
        Check(t.Contains("#2") && t.Contains("#5"), "按主题查档案");

        string up = await rt.ExecuteAsync(Args("{\"content\":\"他喜欢短句，但讲知识时可以长一点\",\"replaces\":1}"), CancellationToken.None);
        Check(up.Contains("替换了 #1") && mem.Get(1) == null && mem.Live.Any(e => e.Content.Contains("讲知识") && e.Tier == "common"), "更正：旧的删掉，新的沿用层");

        // 升层：两周内被查 3 次
        for (int i = 0; i < 2; i++) await rc.ExecuteAsync(Args("{\"id\":2}"), CancellationToken.None);
        var changes = mem.Rebalance(DateTime.Now, budget);
        Check(mem.Get(2).Tier == "common" && mem.Get(2).Hits == 0 && changes.Any(c => c.Contains("#2")), "常被查到的档案升到常用");
        // 降层：常用里老而不用的
        var old = mem.Add("common", "fact", "很久以前的近况", "旧近况", "近况");
        old.Timestamp = T0.AddDays(-45);
        mem.Rebalance(T0, budget);
        Check(old.Tier == "archive", "一个多月没用到的常用 → 档案");
        Check(mem.Get(4).Tier == "core", "核心层不自动动");
        // 日记只留最新 3 篇在常用
        for (int i = 0; i < 5; i++) { var d = mem.Add("common", "diary", "第" + i + "天", "第" + i + "天"); d.Timestamp = T0.AddDays(-5 + i); }
        mem.Rebalance(T0, budget);
        var ds = mem.Live.Where(e => e.Type == "diary").OrderBy(e => e.Timestamp).ToList();
        Check(ds.Take(2).All(d => d.Tier == "archive") && ds.Skip(2).All(d => d.Tier == "common"), "日记最新 3 篇常用，其余档案");
        Check(mem.BuildBlock(budget, null).Contains("日记 第4天"), "日记在常用层带「日记」标记");

        Check(mem.Update(2, tier: "archive", topic: "网络", summary: "新摘要", pinned: true) && mem.Get(2).Tier == "archive" && mem.Get(2).Pinned && mem.Get(2).Summary == "新摘要", "设置页改一条");

        // 日记
        var d1 = new DateTime(2026, 11, 30);
        var hist = new List<Msg>
        {
            new Msg { Role = "user", Content = "［实况 11-30 周一 21:00］\n今天考试怎么样都不想说", At = d1.AddHours(21) },
            new Msg { Role = "assistant", Content = "那就不说。", At = d1.AddHours(21).AddMinutes(1) },
            new Msg { Role = "user", Content = "［实况 11-30］\n［系统·搭话机会｜你刚干完活，系统记了一笔］\n- 21:30 跳绳，做了 10分钟", At = d1.AddHours(21.5) },
            new Msg { Role = "assistant", Content = "（玩耍）跳完了。", At = d1.AddHours(21.5) },
            new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "x", Name = "recall", Arguments = "{}" } }, At = d1.AddHours(22) },
            new Msg { Role = "user", Content = "［实况 12-01］\n早", At = d1.AddDays(1).AddHours(9) },
        };
        var tr = Diary.Transcript(hist, d1);
        Check(tr.Count == 4 && tr[0] == "21:00 他：今天考试怎么样都不想说" && tr[2].Contains("系统：你刚干完活") && tr[2].Contains("跳绳"), "日记材料：去实况、标系统轮、不要工具过程");
        var store2 = new MemoryStore(null);
        Check(Diary.PendingDays(hist, store2.HasDiary, d1.AddDays(1).AddHours(10)).SequenceEqual(new[] { d1 }), "前一天有对话没日记 → 要写；今天不写");
        var (dtext, dsum) = Diary.Parse("{\"diary\":\"他考完试不想提，我没追问。晚上让我跳了会儿绳。\",\"summary\":\"考完试不想提\"}", d1);
        Check(dtext == "11-30 日记：他考完试不想提，我没追问。晚上让我跳了会儿绳。" && dsum == "考完试不想提", "解析日记 JSON");
        var de = store2.AddDiary(d1, dtext, dsum);
        Check(de.Type == "diary" && de.Tier == "common" && de.Timestamp.Date == d1 && store2.HasDiary(d1)
            && Diary.PendingDays(hist, store2.HasDiary, d1.AddDays(1).AddHours(10)).Count == 0, "写完就不再写；时间戳落在那天");
        Check(Diary.Parse("不是 JSON 的一段话", d1).diary == "11-30 日记：不是 JSON 的一段话", "解析不了就整段当日记");

        var tight = new MemoryBudget { CoreChars = 5, CommonItems = 2 };
        var w2 = new List<string>();
        string b2 = mem.BuildBlock(tight, null, w2.Add);
        Check(w2.Count == 2 && b2.Split('\n').Count(l => l.StartsWith("#")) == 2, "超预算：核心照带但报警，常用截到上限");
    }

    /// <summary>搬家对照：日记改走灵感服务的办事请求，拼出来的和原来一样（system 是日记规矩，user 是那天的材料）。</summary>
    private static void MemoryMuseParity()
    {
        Console.WriteLine("[记忆·搬家对照] 日记走灵感服务，请求和原来一样");
        var clock = new LolisChat.Kernel.Time.ManualClock(new DateTime(2026, 12, 15, 10, 0, 0));
        var ctx = new LolisChat.Kernel.Muse.MuseContext { Persona = "人设全文", StateLine = "［实况］", RecentChat = new[] { "他：早" } };
        var muse = new LolisChat.Kernel.Muse.MuseService(new KModel(), new LolisChat.Kernel.Budget.BudgetBook(null, clock, () => new LolisChat.Kernel.Budget.BudgetSettings()), _ => ctx);
        var day = new DateTime(2026, 12, 14);
        var lines = new List<string> { "他：今天好冷", "我：要多穿点喵" };
        var req = new LolisChat.Kernel.Muse.MuseRequest("diary", LolisChat.Features.Memory.Diary.Material(day, lines))
        {
            System = LolisChat.Features.Memory.Diary.Instruction(false), WithPersona = false, WithState = false, AllowMood = false, Thinking = true, MaxTokens = 0,
        };
        var m = muse.Build(req, ctx);
        Check(m.Count == 2 && m[0].Content == LolisChat.Features.Memory.Diary.Instruction(false) && m[1].Content == LolisChat.Features.Memory.Diary.Material(day, lines),
            "日记：system 就是日记规矩，user 就是那天的材料，不带人设、实况、聊天");
    }
}
