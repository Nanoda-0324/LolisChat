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

/// <summary>测试入口：dotnet run 跑全部断言，按功能分在各个 *Tests.cs 里。</summary>
internal static partial class Program
{
    private static int _fail;

    private static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + name);
        if (!ok) System.Threading.Interlocked.Increment(ref _fail);   // 有几组是并行跑的
    }

    /// <summary>假的 DeepSeek：按脚本依次回复，并记下每次收到的请求体。</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public readonly List<JsonObject> Requests = new List<JsonObject>();
        public readonly Queue<Func<HttpResponseMessage>> Script = new Queue<Func<HttpResponseMessage>>();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(JsonNode.Parse(await request.Content.ReadAsStringAsync(ct)).AsObject());
            return Script.Dequeue()();
        }

        public static Func<HttpResponseMessage> Text(string content, string reasoning = null) => () => Ok(new JsonObject
        {
            ["role"] = "assistant", ["content"] = content, ["reasoning_content"] = reasoning,
        });

        public static Func<HttpResponseMessage> Call(string id, string name, string args, string reasoning = null) => () => Ok(new JsonObject
        {
            ["role"] = "assistant", ["content"] = null, ["reasoning_content"] = reasoning,
            ["tool_calls"] = new JsonArray(new JsonObject
            {
                ["id"] = id, ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args },
            }),
        });

        public static Func<HttpResponseMessage> Error500() => () => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("boom") };

        private static HttpResponseMessage Ok(JsonObject message)
        {
            var body = new JsonObject
            {
                ["model"] = "deepseek-flash",
                ["choices"] = new JsonArray(new JsonObject { ["message"] = message, ["finish_reason"] = "stop" }),
                ["usage"] = new JsonObject
                {
                    ["prompt_tokens"] = 1000, ["completion_tokens"] = 50,
                    ["prompt_cache_hit_tokens"] = 900, ["prompt_cache_miss_tokens"] = 100,
                    ["completion_tokens_details"] = new JsonObject { ["reasoning_tokens"] = 20 },
                },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Env
    {
        public FakeApi Api = new FakeApi();
        public LolisEvents Events = new LolisEvents();
        public LolisConfig Cfg = new LolisConfig { ApiKey = "test-key", ToolResultLimit = 50 };
        public HistoryStore History;
        public MemoryStore Memory;
        public AgentLoop Agent;
        public string Dir;

        public Env()
        {
            Dir = Path.Combine(Path.GetTempPath(), "lolischat_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            History = new HistoryStore(Path.Combine(Dir, "history.json"));
            Memory = new MemoryStore(Path.Combine(Dir, "memory.json"));
            Memory.Add("preference", "他喜欢短句");
            Memory.Add("project", "代理配置在 D:\\Tools\\ProxyApp，入口不许乱动。" + new string('长', 200));
            var tools = new ToolRegistry().Add(new RememberTool(Memory)).Add(new RecallTool(Memory));
            var prompt = new PromptAssembler(() => PromptAssembler.BuildSystem("你是萝莉斯。", string.Join("\n", Memory.Live.Where(m => m.Type == "preference").Select(m => "- " + m.Content))));
            Agent = new AgentLoop(new DeepSeekClient(() => Cfg, Api), tools, History, prompt, new UsageLedger(Path.Combine(Dir, "usage")), () => Cfg, Events);
        }
    }

    private static bool IsPrefix(JsonArray a, JsonArray b)
    {
        if (a.Count > b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].ToJsonString() != b[i].ToJsonString()) return false;
        return true;
    }

    private static async Task Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        // 换一种系统语言跑（比如 en-US，云上的测试机就是）：设环境变量 LOLIS_TEST_CULTURE=en-US
        if (Environment.GetEnvironmentVariable("LOLIS_TEST_CULTURE") is string culture && culture.Length > 0)
        {
            var ci = new System.Globalization.CultureInfo(culture);
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = ci;
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = ci;
            Console.WriteLine("系统语言按 " + culture + " 跑");
        }
        // 改一处时只跑那一组：LOLIS_TEST_ONLY=NudgeDeskTests（方法名，逗号隔开）；提交前要整套跑
        if (Environment.GetEnvironmentVariable("LOLIS_TEST_ONLY") is string only && only.Length > 0)
        {
            foreach (string name in only.Split(','))
                if (typeof(Program).GetMethod(name.Trim(), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null) is Task t) await t;
            Environment.Exit(_fail == 0 ? 0 : 1);
        }

        RecoveryTests();
        await LifecycleTests();
        await OfflinePaintTests();
        await HobbyTests();
        LimitTests();
        await InterruptedActivityTests();
        ProfileAndResetTests();
        ConsistencyTests();
        await KernelTests();
        await CachePrefix();
        await ToolLoop();
        await Rollback();
        await TalkQueueTests();
        Trim();
        await MemoryTool();
        MemoryMuseParity();
        Archive();
        PrivacyTest();
        Lean();
        MoraleDecay();
        ShowLayer();
        Quests();
        BondMuseParity();
        PaintStep2();
        await CraftTests();
        PanelTests();
        DayPlanTests();
        MorningTests();
        DaySimTests();
        DaySimFixTests();
        RangeTests();
        SecondWaveTests();
        MilestoneTests();
        LookPackTests();   // 先把自带的内容包读进来，后面的装扮、动作都用它
        StickerLookTests();
        SkinTests();
        LiveTests();
        StarTests();
        await ChatPicTests();
        DeskPicTests();
        MigrationTests();
        TextVersionTests();
        RepoTests();
        LayerTests();
        await ReleaseTests();
        LogTests();
        ResearchSteps();
        Review1();
        Review2();
        Batch4();
        Batch3();
        Batch2();
        Batch1();
        AwayAndFeeling();
        MonologueTest();
        PaintTest();
        Patch();
        ProjectsTest();
        await Gate();
        await Tiers();
        await EventsTest();
        ProactiveTests();
        NightTests();
        BubbleTests();
        SelfCareTests();
        SaveGuardTests();
        StateExtrasTests();
        SlashTests();
        SlashStepTests();
        JsonFileTests();
        FeedbackTests();
        await HistoryStubTest();
        await ProgressAndStopTests();
        await StreamTests();
        await McpTests();
        YieldTests();
        RewindTests();
        await HandEditTests();
        FakeActionTests();
        await UsageTests();
        await WorkLogTests();
        await TravelTests();
        await PartnerTests();
        MomentsTests();
        NeedsTests();
        WorkPassTests();
        WeatherTests();
        ActionTests();
        NarrationTests();
        ToneTests();
        FocusTests();
        NudgeTests();
        NudgeDeskTests();
        ErrandTests();
        ErrandScopeTests();
        SiteTests();
        LookTests();
        ShortcutTests();
        SiteTrustTests();
        WhoGetsWhatTests();
        SpokenTimeTests();
        BodyTests();
        SaidTests();
        BodyCueTests();
        ActRulesTests();
        ActCatalogTests();
        HeardTests();
        MoodLookTests();
        HurtTests();
        await TalkStyleTests();
        WishTests();
        PhotoShelfTests();
        CalendarTests();
        FloatTests();
        PlayTests();
        RecapTests();
        KnowledgeTests();
        ReviewFixTests();
        ReviewFixTests2();
        await ReviewFixTests3();
        await ReviewFixTests4Voice();
        NumFormatTest();
        await ReviewFixTests4Rest();
        await ReviewFixTests5();
        StateFileTests();
        SafeFileTests();
        SafeSettingsTests();
        await LineSentTests();
        await LineRestTests();
        await MuseRestTests();
        await HoursTests();
        LineRestSchedulerTests();
        await VoiceYieldTests();
        await ErrandOffTests();
        UnsavedWorkTests();
        await SmallFixTests();
        CommandCheckTests();
        await WorkConsentTests();
        CodemateTests();
        await ReviewFix6Tests();
        await ReviewFix7Tests();
        ReviewFix8Tests();
        await ReviewFix9Tests();
        await ReviewFix10Tests();
        await ReviewFix13Tests();
        await ConnectTests();
        PlayStyleTests();
        PoseTests();
        StayTests();
        PracticeTests();
        TimetableTests();
        DraftTests();
        LoreTests();
        RapportTests();
        GrowthTests();
        HandTests();
        NameTests();
        ExperienceTests();
        await LineTests();
        TransferTests();
        await ModApiTests();
        await ToolsTests();
        await ReviewTests.Run(Check);
        FixTestsGroupA();
        OnboardingTests();
        await FixTestsPrivacySecurity();
        await MaintenanceRegressionTests();

        Console.WriteLine(_fail == 0 ? "\n全部通过" : "\n失败 " + _fail + " 项");
        Environment.Exit(_fail == 0 ? 0 : 1);
    }
}
