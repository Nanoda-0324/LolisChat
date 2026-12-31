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
using LolisChat.Features.Abilities;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Features.Memory;
using Api = LolisChat.LolisChatApi;
using LolisChat.Kernel.Muse;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static async Task ReviewFix10Tests()
    {
        await FixImageBudget();
        await FixStreamStart();
        await FixTurnRoute();
        await FixOutboundText();
        FixWorkLog();
        FixThinkingHistory();
        FixLateHistory();
        FixBadStructure();
        FixShopReopen();
        await FixPictureAndKey();
        FixRelativeDelay();
        FixOldRows();
        FixPlanStill();
        FixPickBudget();
        FixTravelFile();
        FixDeliveryPhase();
        FixOldNudge();
        FixRewardCommit();
        FixUnlockSwitch();
        FixQuestDelivery();
        FixForgottenHint();
        FixJudgeArgs();
        FixWishIdentity();
        FixKeyPort();
        FixQuestComment();
        FixQuestTiming();
        FixQuestCalendar();
        FixShowcaseRetry();
        FixArchivePartial();
        FixEndedOnly();
        FixPinnedPair();
        FixOldWishReload();
        FixRevokedKnowledge();
        await FixPrivateReminder();
        await FixSlowStateLine();
        FixSeparateSign();
        FixKnowledgeBudget();
        await FixModFailure();
        FixWindowRelease();
        await FixChatEcho();
        await FixDreamCharge();
        FixReadOnlyBoard();
        FixModelPingLog();
        FixProfileConflict();
        FixBlankProfileKey();
        FixGuideSwitch();
        FixGuideLeave();
        FixPresetDraft();
        FixPanelConfig();
        FixSettingsBackup();
        FixDuplicateImport();
        FixSameStampSettings();
        FixLookNotice();
        FixSettingsTestLog();
        await FixPaintEcho();
        FixKeyDraft();
        FixPrivateSettingsLog();
        FixMemoryEditFailure();
        FixWorksMove();
        FixEmptySlashStep();
        FixStaleCommands();
        FixBadSettingsGroup();
        FixSlashTextLog();
        FixPendingSlashDraft();
        FixTitleHint();
        FixSettingsExportNotice();
        await FixMcpLog();
        await FixMcpStartup();
        FixMcpEmptyServer();
        await FixMcpStop();
        FixGiftOrder();
        CheckKnowledgeReplacement();
        CheckDiagnosticDetails();
        await FixConsentLog();
        await FixEditEncoding();
        FixErrandExport();
        FixKeptUndo();
        await FixProjectAndLookExport();
        FixClosedChatTimer();
        FixClosedCornerCard();
        FixQueuedProjectName();
        FixSenseCache();
        FixNullMemory();
        await FixResearchEcho();
        FixPrivateNotes();
        await FixResearchBudget();
        FixHeartWrite();
        FixLockedProfile();
    }

    private static void FixPinnedPair()
    {
        using var temp = new PaintSandbox();
        var root = temp.Next();
        var clock = new ManualClock(new DateTime(2026, 12, 26, 9, 0, 0));
        var keeper = new BackupKeeper(Path.Combine(root, "backups"), clock, keep: 1);
        string first = keeper.Snapshot(root, "测试", pin: true);
        string next = keeper.Snapshot(root, "测试", pin: true);
        clock.Advance(TimeSpan.FromSeconds(1));
        string old = keeper.Snapshot(root, "普通");
        clock.Advance(TimeSpan.FromSeconds(1));
        string latest = keeper.Snapshot(root, "普通");
        Check(first != next && Directory.Exists(first) && Directory.Exists(next) && !Directory.Exists(old) &&
            Directory.Exists(latest), "同秒两份固定备份都躲过普通轮换");
        Check(keeper.Expire(TimeSpan.FromSeconds(2), n => n.Contains("测试")) == 2 &&
            keeper.List().Single() == latest, "到期时两份固定备份都能按原因清理");
    }

    private static void FixOldWishReload()
    {
        using var temp = new PaintSandbox();
        var path = Path.Combine(temp.Next(), "wish.json");
        var at = new DateTime(2026, 12, 26, 10, 0, 0);
        File.WriteAllText(path, """{"Name":"旧心愿","Type":"Snack","Since":"2026-12-26T10:00:00"}""");
        var shop = new[] { new Wishlist.Item { Name = "新品", Price = 60, Type = "Gift" } };
        Wishlist wish;
        using (Hold(path, FileShare.None)) wish = new Wishlist(path);
        Check(wish.TryReload(), "模拟心愿模块先补读");
        wish.FillType(shop);
        var rng = new Random(1);
        Check(!wish.Refresh(shop, at.AddDays(1), rng) && new Wishlist(path).Now.Name == "旧心愿", "缺价格的旧心愿补读后先保留到原换选日");
        Check(wish.Refresh(shop, at.AddDays(Wishlist.RefreshDays), rng) && new Wishlist(path).Now.Name == "新品", "旧心愿到期仍可换选");
    }

    private static void FixMemoryEditFailure()
    {
        using var sandbox = new PaintSandbox();
        var path = Path.Combine(sandbox.Next(), "memory.json");
        var mem = new MemoryStore(path);
        var edited = mem.Add("core", "fact", "原文", "摘要", "主题");
        edited.Hits = 2;
        edited.RecentUses = new() { new DateTime(2026, 4, 1) };
        var deleted = mem.Add("common", "fact", "保留");
        string before = File.ReadAllText(path);
        void NewEntry() => mem.AddFromPanel("common", "新建", "", "", true);
        static bool Failed(Action act)
        {
            try { act(); return false; }
            catch (Exception ex) when (ex.GetBaseException() is IOException or UnauthorizedAccessException) { return true; }
        }
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var pending = new MemoryStore(path);
            Check(Failed(() => pending.AddDiary(DateTime.Today, "日记", "摘要")) && pending.HasDiary(DateTime.Today), "记忆工具：失败的日记仍防重复生成");
            Check(Failed(() => pending.Add("common", "event", "奖励")) && pending.Live.Count == 2, "记忆工具：一次性奖励留待下次保存");
            Check(Failed(() => mem.Update(edited.Id, "archive", "新主题", "新摘要", "改动", true)) &&
                edited.Tier == "core" && edited.Content == "原文" && edited.Summary == "摘要" && edited.Topic == "主题" &&
                !edited.Pinned && edited.Hits == 2 && edited.RecentUses?.Count == 1 && edited.TierSince == null, "记忆编辑：保存不成保留正文、原层和使用记录");
            Check(Failed(() => mem.ForgetId(deleted.Id)) && !deleted.Deleted, "记忆编辑：删除不成仍在原处");
            Check(Failed(NewEntry) && mem.Entries.Count == 2, "记忆编辑：新建不成不留半条");
            Check(Failed(() => mem.Add("core", "fact", "误替换", replacesId: edited.Id)) && mem.Get(edited.Id) == edited && mem.Entries.Count == 2, "记忆工具：替换写失败不隐藏原文");
            Check(Failed(() => mem.Forget("保留", 3, out _)) && !deleted.Deleted, "记忆工具：关键词删失败不隐藏原文");
            Check(Failed(() => mem.Purge(deleted.Id)) && mem.Entries[1] == deleted, "记忆工具：彻底删失败不丢原件和顺序");
        }
        mem.Save();
        Check(File.ReadAllText(path) == before, "记忆编辑：后来另一次保存不能带入已经放弃的编辑和删除");
        NewEntry();
        var again = new MemoryStore(path);
        again.Load();
        Check(again.Live.Count == 3 && again.Live.Count(x => x.Content == "新建" && x.Pinned) == 1 &&
            File.ReadAllText(path + ".bak") == before, "记忆编辑：重试钉住的新记忆只写一条，备份是编辑前的版本");
    }

    private static void FixWorksMove()
    {
        using var sandbox = new PaintSandbox();
        string source = sandbox.Next(), other = sandbox.Next();
        var at = OutputFolders.Of("", sandbox.Next(), OutputFolders.Paintings, source);
        string file = Path.Combine(other, "别处.txt");
        File.WriteAllText(file, "原件");
        File.WriteAllText(Path.Combine(source, "自己的.txt"), "作品");
        string link = Path.Combine(source, "链接");
        bool linked = false;
        try { Directory.CreateSymbolicLink(link, other); linked = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
        Check(at.Left == 1 && at.BringOver() == (1, 0) && File.Exists(file) && File.Exists(Path.Combine(at.Home, "自己的.txt")),
            "作品搬家：只搬目录内普通作品" + (linked ? "，不进链接" : "（本机不支持建链接）"));
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Features/Life/OutputFolders.cs"));
        Check(code.Contains("FileAttributes.ReparsePoint") && !code.Contains("SearchOption.AllDirectories"),
            "作品搬家：统计、搬动和收空目录都跳过目录链接");
        string view = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/SettingsBlocks.Her.cs"));
        int i = view.IndexOf("await System.Threading.Tasks.Task.Run(at.BringOver)", StringComparison.Ordinal);
        Check(i > 0 && view[i..view.IndexOf("row.Children.Add(bring)", i, StringComparison.Ordinal)].Contains("catch"),
            "作品搬家：读旧目录失败不抛出按钮事件");
    }

    private static void FixEmptySlashStep()
    {
        var cfg = JsonSerializer.Deserialize<SlashConfig>("""
            {"commands":[null,{"names":null},{"names":["/试",null],"steps":[null,{"action":"say","arg":"举例"}]}]}
            """, KernelJson.Settings)!;
        SlashConfig.Normalize(cfg);
        var entry = cfg.Match("/试");
        bool opened = false, listed = false;
        try { opened = entry.Modern().Plan().Single().Arg == "举例"; } catch (NullReferenceException) { }
        try { listed = cfg.Menu().Any(x => x.command == "/试"); } catch (NullReferenceException) { }
        Check(opened && entry.Steps.Count == 2, "指令容错：含空步骤的指令能编辑，原始数据未改");
        Check(listed, "指令容错：缺少第二个别名不影响菜单");
        string module = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Abilities/SlashModule.cs"));
        Check(!module.Contains("ConvertAll(c => c.Names.Count"), "指令容错：启动时不解引用缺失的名字或指令");
    }

    private static void FixStaleCommands()
    {
        using var sandbox = new PaintSandbox();
        var store = new SettingsStore(Path.Combine(sandbox.Next(), "settings.json"), SystemClock.Instance);
        var table = store.Section<SlashConfig>();
        store.ReplaceAll(JsonNode.Parse("""{"slash":{"commands":{"wrong":"keep"}}}""")!.AsObject());
        string view = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/SlashPanel.cs"));
        Check(table.Unread("commands") && view.Contains("Unread(\"commands\")") && view.Contains("Unread(\"removed\")"),
            "指令保存：指令表或移除表读错不写回默认值");
        Check(view.Contains("BeforeWrite(_original") && view.Contains("BeforeWrite(c,") && view.Contains("JsonNode.DeepEquals("),
            "指令保存：修改和删除都在写前比对原内容");
    }

    private static void FixBadSettingsGroup()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "settings.json");
        var store = new SettingsStore(path, SystemClock.Instance);
        const string broken = """{"slash":[{"names":["/旧"]}],"companion":{"Drive":["保留"]}}""";
        File.WriteAllText(path, broken);
        Check(!store.ImportSection("slash", new JsonObject()) && File.ReadAllText(path) == broken, "坏设置节：启动不能拿内置表替换数组");
        foreach (var (section, key) in new[] { ("slash", "enabled"), ("companion", "drive.threshold") })
        {
            File.WriteAllText(path, broken);
            bool stop = false;
            try { store.PatchSection(section, new System.Collections.Generic.Dictionary<string, JsonNode?> { [key] = 3 }); }
            catch (JsonException) { stop = true; }
            Check(stop && File.ReadAllText(path) == broken, "坏设置节：写入子项保留原始上层 " + key);
        }
        File.WriteAllText(path, broken);
        store.PatchSection("companion", new System.Collections.Generic.Dictionary<string, JsonNode?> { ["enabled"] = false });
        var kept = store.Snapshot();
        Check(kept["slash"] is JsonArray && kept["companion"]!["Drive"] is JsonArray && (bool)kept["companion"]!["enabled"]! == false,
            "坏设置节：旁边正常项仍能改");
    }

    private static void FixSlashTextLog()
    {
        foreach (var body in new[] { "斜杠指令：她帮写了一条草稿 /试 → 对她说「错误短文」", "斜杠指令：/看 错误短文 → 框选给她看", "斜杠指令失败：错误短文" })
        {
            string line = Log.Redact("[2026-06-22 09:12:00] " + body);
            Check(Diagnosis.IsProblemEntry(line) && !Diagnosis.Scrub(line).Contains("错误短文"),
                "指令隐私：旧日志不带出草稿、提问或异常内容 " + body[..7]);
        }
        foreach (var file in new[] { "Settings/SlashPanel.cs", "Features/Abilities/SlashModule.cs" })
        {
            string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin", file));
            Check(!code.Split('\n').Where(x => x.Contains("Log.Write(")).Any(x => x.Contains(".Describe()") || x.Contains("text.Trim()") || x.Contains("Txt.Brief(arg")),
                "指令隐私：日志不写输入、参数或草稿 " + file);
        }
    }

    private static void FixPendingSlashDraft()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/SlashPanel.cs"));
        Check(code.Contains("_host.SlashWriting ??= muse.AskAsync") && code.Contains("取回草稿"),
            "指令草稿：换页后取回上一次的请求");
        Check(code.Contains("_v.Unsaved.Has(_unsaved)") && code.Contains("_host.SlashWriting = null;"),
            "指令草稿：旧编辑器不能领走回复，领到后解除占用");
    }

    private static void FixTitleHint()
    {
        var guard = new PrivacyGuard(() => new PrivacyConfig());
        var field = SettingsCatalog.Describe<PrivacyConfig>().Find("hideWindowTitle")!;
        string guide = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Panel/WelcomeWindow.Steps.cs"));
        Check(guard.HideTitleFor("https://relay.invalid") && guard.HideTitleFor("https://api.deepseek.com") &&
            field.Hint!.Contains("所有") && field.Hint.Contains("默认"), "前台标题：开关提示和默认值都覆盖所有接口");
        Check(guide.Contains("所有") && guide.Contains("窗口标题") && guide.Contains("可能收费"), "前台标题：引导说明默认范围和费用");
    }

    private static void FixSettingsExportNotice()
    {
        var source = JsonNode.Parse("""{"privacy":{"words":["样本名字"]},"network":{"address":"http://demo:fakepw@local.invalid"}}""")!.AsObject();
        var envelope = SettingsTransfer.Export(source, "sample", new DateTime(2026, 12, 26));
        Check(JsonNode.DeepEquals(envelope["settings"], source), "设置分享：完整迁移仍保留手填资料");
        string view = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/SettingsBlocks.Transfer.cs"));
        Check(view.Contains("隐私词") && view.Contains("口令") && view.Contains("分享前") && !view.Contains("只含设置，不含密钥"),
            "设置分享：操作前说明手填内容可能包含隐私和口令");
    }

    private static void FixGiftOrder()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "quests.json");
        var b = new QuestBook(path);
        b.State.PendingGifts.AddRange(new[] { "甲", "乙" });
        b.QueueNote("第一张");
        b.QueueNote("第二张");
        using (Hold(path, FileShare.Read))
            Check(!b.GiftDone("乙") && b.PeekGift() == "甲", "委托待办：谢礼写失败原序放回");
        Check(!b.BeginNote("第二张") && b.GiftDone("乙") && new QuestBook(path).State.PendingGifts.SequenceEqual(new[] { "甲" }),
            "委托待办：纸条按序取，谢礼按指定项取，存好才算");
    }

    private static void CheckKnowledgeReplacement()
    {
        var shelf = new KnowledgeShelf();
        shelf.SetText("甲", "蓝鲸", new string('字', 240));
        shelf.Resize(80);
        var item = new KnowledgeChunk { Source = "甲", Title = "水獭", Text = "水獭" };
        shelf.Set("甲", new[] { item });
        shelf.SetText("乙", "白鲸", new string('字', 240));
        Check(shelf.Sources().Single(p => p.source == "乙").chunks == 3 && shelf.Current(item), "重切只处理有原文的来源，显式段不被旧文替代");
        shelf.Keep("乙", new System.Collections.Generic.HashSet<string>());
        shelf.Resize(300);
        Check(shelf.Sources().Single().source == "甲" && shelf.Current(item), "撤回后调长不复活来源");
    }

    private static void CheckDiagnosticDetails()
    {
        const string header = "[2026-06-22 09:12:00] 设置页：";
        Check(!Diagnosis.Scrub(header + "天气城市 → 示例小镇 没成：错误").Contains("示例小镇"), "诊断：中文设置名也省略填写内容");
        const string status = header + "试搜，失败：接口请求 HTTP 401";
        Check(Diagnosis.Scrub(status) == status && !Diagnosis.Scrub(status + " 示例短文").Contains("示例短文"), "诊断：只保留完整匹配的测试结果");
    }

    private static async Task FixConsentLog()
    {
        using var sandbox = new PaintSandbox();
        string dir = sandbox.Next(), log = Path.Combine(dir, "ask.txt");
        string? old = Log.Path;
        try
        {
            Log.Path = log;
            var gate = new WorkGate((act, _, _) => Task.FromResult(WorkAnswer.No));
            var act = new WorkAct { Kind = WorkActKind.Command, Detail = "echo PrivateSample", MustAsk = "PrivateReason" };
            Check(!await gate.Ask(act, default), "工作台确认：拒绝仍生效");
            string line = File.ReadAllText(log);
            Check(line.Contains("执行命令要先问他") && !line.Contains("Private"), "工作台确认：日志不记录命令和自填原因");
            var cmd = new RunCommandTool(() => dir, () => new ConfirmConfig(), (_, _) => Task.FromResult(true));
            string result = await cmd.ExecuteAsync(JsonSerializer.SerializeToElement(new { command = "echo PrivateOutput" }), default);
            Check(result.Contains("PrivateOutput") && File.ReadAllText(log).Contains("退出码 0") && !File.ReadAllText(log).Contains("PrivateOutput"), "工作台确认：返回正文，日志只写退出码");
        }
        finally { Log.Path = old; }
        foreach (string title in new[] { "执行命令", "新建文件", "改文件", "修改文件", "改长期记忆", "修改长期记忆", "用外来工具", "使用外部工具" })
            Check(!Diagnosis.Scrub($"[2026-06-22 09:12:00] 工作台：{title}要先问他（PrivateReason）：PrivateSample").Contains("Private"),
                "工作台确认：旧日志导出略去原因和正文 " + title);
    }

    private static void FixClosedChatTimer()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Panel/ChatView.cs"));
        int start = code.IndexOf("void Detach()", StringComparison.Ordinal);
        int end = code.IndexOf("void Typing(", start, StringComparison.Ordinal);
        Check(code[start..end].Contains("_typingTimer?.Stop();") && code[start..end].Contains("_typingTimer = null;"),
            "聊天面板：关闭后断开已排队的输入提示计时器");
    }

    private static void FixNullMemory()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "memory.json");
        var old = new MemoryStore(path);
        old.Add("fact", "备份里的记忆");
        old.Save();
        File.WriteAllText(path, "[null]");
        var mem = new MemoryStore(path);
        Exception? failure = null;
        try { mem.Load(); } catch (Exception ex) { failure = ex; }
        Check(failure == null && mem.Live.Single().Content == "备份里的记忆" &&
            Directory.GetFiles(Path.GetDirectoryName(path)!, "memory.json.bad-*").Any(p => File.ReadAllText(p) == "[null]"),
            "记忆空项：可用备份接管，坏件保留");
        File.WriteAllText(path, "[null]");
        File.WriteAllText(path + ".bak", "[null]");
        bool bad = false, refused = false;
        try { mem.Load(); } catch (Exception ex) { bad = ex is JsonException; }
        try { mem.Save(); } catch (IOException) { refused = true; }
        Check(bad && refused && File.ReadAllText(path) == "[null]", "记忆空项：主备份都坏，不让覆盖");
    }

    private static async Task FixResearchEcho()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "log.txt");
        const string key = "ExampleShortValue";
        var target = SearchProviders.Target(new SearchConfig { Provider = SearchProviders.Bocha }, key);
        string? before = Log.Path;
        try
        {
            Log.Path = path;
            var h = new LambdaHandler(r => r.RequestUri!.Host == "www.bing.com"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<li class=\"b_algo\"><h2><a href=\"https://x.example\">备选</a></h2></li>") }
                : new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"message\":\"错误 " + key + "\"}") });
            using var http = new HttpClient(h);
            string result = await new SearchWebTool(http, () => target).ExecuteAsync(Args("{\"query\":\"读书\"}"), default);
            Check(result.Contains("401") && h.Seen.Count == 2 && !result.Contains(key), "研究搜索：回退说明不带服务原样返回的密钥");
            Check(!File.ReadAllText(path).Contains(key), "研究搜索：日志不含接口返回的密钥");
            Check(!Diagnosis.Scrub("[2026-06-22 09:12:00] search_web：博查 没成（错误 " + key + "）").Contains(key), "研究搜索：旧日志也省略接口回显");
            using var ok = new HttpClient(new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("{\"answer\":\"回答 " + key + "\",\"results\":[]}") }));
            string text = await new SearchWebTool(ok, () => new SearchTarget { Provider = SearchProviders.Tavily, Key = key, Url = "https://s.example" })
                .ExecuteAsync(Args("{\"query\":\"读书\"}"), default);
            Check(text.Contains("回答") && !text.Contains(key), "研究搜索：成功摘要中的密钥也遮去");
        }
        finally { Log.Path = before; }
    }

    private static async Task FixResearchBudget()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Life/ResearchModule.cs"));
        Check(code.Contains("if (!run.Sent) _k.Budget.Refund(CostKind.Search, searchDay)") && code.Contains("ToolRun.End();"),
            "研究预算：按发送记录决定退还");
        var h = new LambdaHandler(r => r.RequestUri!.Host == "www.bing.com" ? throw new IOException("备用响应中断") :
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("非预期结果") });
        using var http = new HttpClient(h);
        var tool = new SearchWebTool(http, () => new SearchTarget { Provider = SearchProviders.Tavily, Key = "fake", Url = "https://s.example" });
        var run = ToolRun.Begin();
        try
        {
            bool failed = false;
            try { await tool.ExecuteAsync(Args("{\"query\":\"风\"}"), default); } catch (IOException) { failed = true; }
            Check(failed && h.Seen.Count == 2 && run.Sent, "研究预算：主请求已发，备用响应中断仍保留发送记录");
        }
        finally { ToolRun.End(); }
    }

    private static void FixHeartWrite()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Life/ProficiencyModule.cs"));
        Check(code.Contains("if (!_saved.Save())") && code.Contains("_saved.Value.Hearts = before;"), "熟练度：写入失败还原红心");
    }

    private static void FixLockedProfile()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "models.json");
        File.WriteAllText(path, """{"items":[{"name":"甲","apiKey":"dpapi:!locked!"},{"name":"乙"}]}""");
        var profiles = ModelProfiles.Load(path, null);
        Check(profiles.Find("甲").ApiKey == "", "解不开的密钥不能当作可用密钥");
        profiles.SaveChange(path, p => p.Find("乙").Model = "new");
        profiles.SaveChange(path, p => p.Current = "乙");
        Check(new[] { path, path + ".bak" }.All(f =>
            JsonNode.Parse(File.ReadAllText(f))!["items"]![0]!["apiKey"]!.GetValue<string>() == "dpapi:!locked!"),
            "另一个档案连存两次，主文件和备份都保留原密文");
        var form = new ModelProfile { Name = "甲" };
        form.KeepLockedKey(profiles.Find("甲"));
        Check((string)ModelProfiles.ConfigPatch(form)["ApiKey"] == "dpapi:!locked!" && form.ApiKey == "",
            "原地址只改其他字段，应用档案时也保留密文");
        bool refused = false;
        try { new ModelProfile { BaseUrl = "https://other.invalid" }.KeepLockedKey(profiles.Find("甲")); }
        catch (InvalidOperationException) { refused = true; }
        Check(refused, "不能把解不开的密钥转给新地址");
        profiles.SaveChange(path, p => p.Find("甲").ApiKey = "replacement");
        Check(ModelProfiles.Load(path, null).Find("甲").ApiKey == "replacement" && !File.ReadAllText(path).Contains("!locked!"),
            "重填档案密钥后不再写回旧密文");
    }
}
