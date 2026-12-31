using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.IO;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using VPet_Simulator.Windows.Interface;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Memory;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 入口。只做组装：读配置 → 建核心（历史/记忆/实况/事件中心）
    /// → 模块登记工具 → 建 AgentLoop → 注册 TalkBox → 启动模块。
    /// 加新功能：写一个 ILolisModule，加进 CreateModules() 的清单，别的地方不用动。
    /// VPet 设置里的聊天接口选「LolisChat」就由这里接管；选回别的接口，陪伴、睡觉这些都不管。
    /// </summary>
    public partial class LolisChatPlugin : MainPlugin
    {
        public override string PluginName => "LolisChat";

        /// <summary>版本号，比如「2.0.0」（LolisChat.csproj 的 Version）。</summary>
        internal static string Version => Informational.Split('+')[0];

        /// <summary>作者（LolisChat.csproj 的 Authors）；公开仓库的地址（RepositoryUrl），还没填是 null。</summary>
        internal static string Author => typeof(LolisChatPlugin).Assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "";
        internal static string Home => typeof(LolisChatPlugin).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "RepositoryUrl")?.Value is { } url && url.StartsWith("https://", StringComparison.Ordinal) ? url : null;

        /// <summary>带上构建时的提交号，比如「2.0.0+0107662」（诊断报告、启动日志用；不在 git 仓库里构建就没有后半截）。</summary>
        internal static string BuildVersion
        {
            get
            {
                var parts = Informational.Split('+');
                return parts.Length < 2 ? parts[0] : parts[0] + "+" + parts[1].Substring(0, Math.Min(7, parts[1].Length));
            }
        }

        private static string Informational =>
            System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(LolisChatPlugin).Assembly)?.InformationalVersion ?? "0.0.0";

        /// <summary>mod 文件夹里 data-dir.txt 写的数据目录（测试新装用）；没有是 null。</summary>
        private static readonly string _redirectedDataDir = RedirectedDataDir();

        /// <summary>数据目录：平时是 %APPDATA%\LolisChat；mod 文件夹里有 data-dir.txt 就用它写的那个（拿一份干净的数据试新装，见 CONTRIBUTING）。</summary>
        public static readonly string DataDir = _redirectedDataDir
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LolisChat");

        /// <summary>数据目录被 data-dir.txt 换到了别处。</summary>
        internal static bool DataDirRedirected => _redirectedDataDir != null;

        /// <summary>
        /// 对话模型接上了没有：当前档案填了密钥（和模型客户端的判断一样，没密钥它不发请求）。
        /// 没接上时，她自己发起、要调模型的事（出委托……）先不做：做了也说不出口，只会每隔一会儿失败一次。
        /// </summary>
        internal bool ModelReady => !string.IsNullOrWhiteSpace(Config?.ApiKey);

        /// <summary>数据目录的布局（1.x 还是 2.0）；内核和各功能共用这一个。</summary>
        internal static readonly LolisChat.Kernel.Storage.DataLayout Layout = new LolisChat.Kernel.Storage.DataLayout(DataDir);

        /// <summary>1.x 时代的文件名（persona.txt、history.json……）现在在哪：读写老文件都走这里，搬到 2.0 布局时只改布局那一处。</summary>
        internal static string DataFile(string legacyName) => Layout.FileOf(legacyName);

        internal LolisConfig Config { get; private set; }
        internal MemoryStore Memory { get; private set; }
        internal HistoryStore History { get; private set; }
        internal AgentLoop Agent { get; private set; }
        internal StateProvider State { get; private set; }
        /// <summary>各功能的配置文件（热更新）。</summary>
        internal LolisSettings Settings { get; private set; }
        /// <summary>他在不在、看不看得见。</summary>
        internal Presence Presence { get; private set; }

        /// <summary>这一口是不是他喂的（按 VPet 报的来源，见 <see cref="LolisChat.Features.Companion.Moments.ByHim"/>）。心气、委托、心愿都用这一个判断。</summary>
        internal bool FedByHim(FoodInfo f) =>
            f != null && LolisChat.Features.Companion.Moments.ByHim(f.Source, Presence?.IdleSeconds ?? -1, Settings.Moments.Value.FedWithinSeconds);
        /// <summary>桌宠本体的事件：开活、收工、被摸、吃东西。</summary>
        internal PetEvents Pet { get; private set; }
        internal LolisEvents Events { get; } = new LolisEvents();
        /// <summary>工作台那一套（单独的历史、提示、工具、事件；叫停时保留已做的步骤）。</summary>
        internal HistoryStore WorkHistory { get; private set; }
        internal AgentLoop WorkAgent { get; private set; }
        internal LolisEvents WorkEvents { get; } = new LolisEvents();
        internal int WorkToolCount { get; private set; }
        /// <summary>MCP 模块（设置页看状态、重新连接用）。</summary>
        internal McpModule Mcp { get; set; }
        /// <summary>斜杠指令（设置页的指令编辑区用它读表、试跑）。</summary>
        internal SlashModule Slash { get; set; }
        private DeepSeekClient _workClient;
        private PromptAssembler _workPromptAsm;
        /// <summary>我们的输入框；别的入口（如补看气泡里回话）也从这里进对话。</summary>
        internal LolisTalkBox TalkBox { get; private set; }
        /// <summary>输入框的话先过这些（返回 true = 已处理，不交给模型）。只在 Start 阶段添加。</summary>
        internal List<Func<string, bool>> InputInterceptors { get; } = new List<Func<string, bool>>();
        /// <summary>主动搭话那轮提示后面追加的提醒（发言本挂：味道、错例、话头去重）。只在 Start 阶段添加。</summary>
        internal List<Func<string>> ProactiveHints { get; } = new List<Func<string>>();
        /// <summary>开口欲（主动搭话模块启动时填，设置页显示用）。</summary>
        internal LolisChat.Features.Companion.SpeakDrive SpeakDrive { get; set; }
        /// <summary>心气（主动搭话模块填；发言本打分、设置页用）。</summary>
        internal LolisChat.Features.Companion.Morale Morale { get; set; }

        /// <summary>2.0 内核（心跳、世界快照、事件簿、设置、账房、开口仲裁、灵感服务、展台、调试台）。建立失败时为 null。</summary>
        internal KernelHost Kernel { get; private set; }

        /// <summary>
        /// 她这边的「现在」：内核时钟（以后快进、模拟时跟着走）；内核还没建起来时用系统时间。
        /// 界面上的倒计时、防连点、文件名里的时间戳这类真实时间不走这里，照常用 DateTime.Now。
        /// </summary>
        internal DateTime Now => Kernel?.Clock.Now ?? DateTime.Now;
        /// <summary>委托簿（委托模块挂；心愿簿窗口读贴纸和纸条）。</summary>
        internal LolisChat.Features.Bond.QuestBook Quests { get; set; }
        /// <summary>完成今日委托以后，她正等着他摸头贴贴（委托模块挂）：别的喜事先等一等。任意线程。</summary>
        internal Func<bool> CuddleWait { get; set; }
        /// <summary>选着哪一身、怎么穿上（装扮模块；没起来是 null）。</summary>
        internal LooksModule Looks { get; set; }
        /// <summary>读进来的内容包（内容包模块；没起来是 null）。</summary>
        internal PackModule Packs { get; set; }
        /// <summary>聊天里的表情图（没起来是 null）。</summary>
        internal ChatPicModule Pics { get; set; }
        /// <summary>桌面上的表情（没起来是 null）。</summary>
        internal DeskPicModule DeskPics { get; set; }
        /// <summary>星糖的账、换一件、节日专属（星糖模块；没起来是 null）。</summary>
        internal StarModule Stars { get; set; }
        /// <summary>摸头时冒哪种小图案（<see cref="LolisChat.Features.Bond.Looks"/> 的 Id）；null = 原来的爱心。</summary>
        internal string PatLook { get; set; }
        /// <summary>知识库的书架：文件夹里的资料（知识库模块读）和别的 mod 登记的（LolisChatApi）都放这里。</summary>
        internal LolisChat.Features.Memory.KnowledgeShelf Knowledge { get; } = new LolisChat.Features.Memory.KnowledgeShelf();
        /// <summary>聊天用的那套工具（别的 mod 通过 LolisChatApi 登记的也挂在这里）。</summary>
        internal ToolRegistry ChatTools { get; private set; }

        /// <summary>
        /// 她自己开口的回合（tag 以 proactive 开头）里要看图、搜索：先过花费账房，没额度就告诉她这次先不用（不调）；参数不对、功能关着、没连上，请求压根没发出去的，次数退回。他找她聊的回合、工作台不拦。
        /// </summary>
        private ToolPass OwnTurnToolBudget(TurnContext turn, string tool)
        {
            string tag = turn.Tag;
            if (tag == null || !tag.StartsWith("proactive", StringComparison.Ordinal) || Kernel == null) return default;
            LolisChat.Kernel.Budget.CostKind? kind = tool switch { "see_image" => LolisChat.Kernel.Budget.CostKind.Vision, "search_web" => LolisChat.Kernel.Budget.CostKind.Search, _ => null };
            if (kind == null) return default;
            return Kernel.Budget.TryUse(kind.Value, "主动搭话·" + tool, out string why, out string day)
                ? new ToolPass(null, () => Kernel.Budget.Refund(kind.Value, day))
                : new ToolPass($"（{why}，这次先不用 {tool}）");
        }
        /// <summary>设置页里那行小委托状态（委托模块挂）。</summary>
        internal Func<string> QuestStatus { get; set; }
        /// <summary>给他一张写好了的小纸条（委托模块挂）：由来、内容；小纸条关着、没给出去返回 false。任意线程。</summary>
        internal Func<string, string, bool> GiveNote { get; set; }
        /// <summary>在她头顶冒一团爱心（表现模块挂）：参数是颗数。任意线程。</summary>
        internal Action<int> Celebrate { get; set; }
        /// <summary>在她身边放一场烟花，十五秒上下（表现模块挂；和 <see cref="Celebrate"/> 一个开关，全屏时不放）。任意线程。</summary>
        internal Action Fireworks { get; set; }
        /// <summary>在她身边飘一行字（表现模块挂，飘字关了就不飘）：文字、是不是往上（好事）。任意线程。</summary>
        internal Action<string, bool> Float { get; set; }
        /// <summary>
        /// 在她身边飘数值（表现模块挂）：哪件事引起的（<see cref="LolisChat.Features.Expression.FloatFrom"/>，同一件事的飘在一块）、变了哪些。
        /// 只在 UI 线程上调；画得出来返回 true。
        /// </summary>
        internal Func<string, IReadOnlyList<LolisChat.Features.Expression.ValueDelta>, bool> FloatValues { get; set; }
        /// <summary>他在她头上/身上点了一下（表现模块自己听的点击，比 VPet 的摸头事件快、连点也每下都算）：参数「摸摸头」/「摸摸」。UI 线程上调。</summary>
        internal Action<string> ClickPatted { get; set; }

        /// <summary>
        /// 记一笔小事进事件簿（开始干活、委托、画画、心气……）。一直记：「她的一天」、小计划、晨间小报都靠它；
        /// 聊天记录里显不显示这些小标签，由设置里「插入小事」决定（聊天栏自己看）。任意线程。
        /// </summary>
        internal void Note(string kind, string text, string image = null, DateTime? at = null)
        {
            try { Kernel?.Journal.Add(LolisChat.Features.Expression.ChatNotes.KindOf(kind), text, LolisChat.Features.Expression.ChatNotes.Data(image), at); }
            catch (Exception ex) { Log.Write("记小事失败：" + ex.Message); }
        }
        /// <summary>她低落时压着 VPet 的心情（陪伴模块建的）。</summary>
        internal FeelingPress FeelingPress { get; set; }
        internal LolisChat.Features.Companion.ProactiveConfig ProactiveConfig => Settings.Proactive.Value;
        /// <summary>开口欲的涨速倍率（音乐之类，只在 Start 阶段挂；1 = 不影响）。</summary>
        internal List<Func<LolisChat.Features.Companion.DriveConfig, double>> DriveRates { get; } = new List<Func<LolisChat.Features.Companion.DriveConfig, double>>();

        private DeepSeekClient _client;
        private UsageLedger _ledger;   // 启动时建：要等数据目录的布局定下来（可能刚搬家）
        /// <summary>不进对话历史的旁路请求（日记等）用。</summary>
        internal DeepSeekClient Client => _client;
        internal UsageLedger Ledger => _ledger;
        /// <summary>搜索用（短超时）；看图走单独一个（图片请求慢）。</summary>
        private readonly System.Net.Http.HttpClient _web = new System.Net.Http.HttpClient(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(25) };
        /// <summary>read_webpage 用：不自动跟跳转——工具自己跟，每一跳都查一遍是不是本机或局域网的地址。</summary>
        private readonly System.Net.Http.HttpClient _page = ReadWebpageTool.NewClient();
        private readonly System.Net.Http.HttpClient _vision = new System.Net.Http.HttpClient(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(120) };
        private readonly List<ILolisModule> _started = new List<ILolisModule>();
        /// <summary>模块清单里所有模块的名字（诊断报告拿它对哪些没起来）。</summary>
        internal List<string> ModuleNames { get; private set; } = new List<string>();
        /// <summary>启动起来了的模块名字。</summary>
        internal List<string> StartedModules => _started.ConvertAll(m => m.Name);
        private string ConfigPath => DataFile("config.json");

        public LolisChatPlugin(IMainWindow mainwin) : base(mainwin) => OwnHarmony.Ready();

        /// <summary>模块清单。顺序 = 启动顺序 = 实况片段的排列顺序；退出时逆序释放。</summary>
        private static List<ILolisModule> CreateModules() => new List<ILolisModule>
        {
            new RestartChannel(),
            new LineModule(),
            new CompanionModule(),
            new MoodLookModule(),   // 样子跟着心气（要在陪伴后面：用它的心气）
            new NightSleepModule(),
            new MomentsModule(),   // 心气小事：掉档嘀咕（要在陪伴后面：用它的心气）
            new NudgeModule(),     // 到点提醒怎么送到（要在番茄钟、小助手前面：它们到点交给它）
            new FocusModule(),     // 番茄钟：专心时她安静，到点叫他歇、叫他回来
            new BubbleReplayModule(),
            new BubbleHoldModule(),
            new SelfCareModule(),
            new NeedsModule(),     // 饿了、渴了、闷了先来找他
            new DayPlanModule(),
            new TimetableModule(),   // 日程：到点让她去做排好的事（要在自理后面：开工、问他都用自理那套）
            new WorkSettleModule(),
            new SaveSwapModule(),
            new YieldModule(),     // 全屏让路：他打游戏时桌宠少用处理器
            new StateExtrasModule(),
            new FeedbackModule(),   // 要在斜杠指令前面：/分 /意见 先被它认走
            new SlashModule(),
            new WorkLogModule(),
            new RapportModule(),   // 默契：你们之间的话、常喂的；日记、委托、讨吃的都来问它
            new DiaryModule(),
            new WorkbenchModule(),
            new ErrandModule(),    // 小助手：打开程序和项目、到点叫他（默认关）
            new McpModule(),
            new FakeActionModule(),
            new CraftsModule(),   // 手艺台：要在画画、研究前面（它们启动时登记上来）
            new PaintModule(),
            new BodyModule(),
            new FlashbackModule(),
            new WishlistModule(),
            new BookshelfModule(),
            new MorningModule(),
            new DreamModule(),
            new KnowledgeModule(),   // 知识库：按他的话翻文件夹里的资料、别的 mod 登记的资料
            new RecapModule(),   // 回顾：每月初回头看上个月，12-31 晚上回头看一整年
            new TravelNoteModule(),   // 游记：订事件簿里的「旅行回来」（工作日志那边记的）
            new SongsModule(),
            new QuestModule(),
            new ResearchModule(),
            new ProficiencyModule(),
            new GrowthModule(),      // 做熟了的事：从事件簿里数，他说到时给她一句
            new LoreModule(),        // 见识：研究过的，说到时想得起来
            new MilestoneModule(),   // 里程碑：在听歌、委托、熟练度后面（数它们的数）
            new PackModule(),        // 内容包：样子、日子、资料（自带的那份和别的 mod 带的；装扮、特殊日子都要用，在它们前面）
            new LooksModule(),       // 装扮：选着哪一身、攒贴纸解锁（在委托、内容包后面）
            new FestivalModule(),
            new SpecialDaysModule(),   // 特殊日子：过节来祝贺一句，主面板顶上摆节日照片
            new StarModule(),          // 星糖：做委托、心愿攒的，在小铺里换；过节送专属（要在委托、装扮、特殊日子后面）
            new NewYearModule(),       // 跨年夜：先不睡，陪他等到零点（要在特殊日子后面：记在它那份账上）
            new SceneModule(),
            new CodemateModule(),   // 陪写代码（默认关；要在场景感知后面：用它采的前台）
            new PlayModule(),       // 小游戏：她来叫他玩时要看「上次说话」和「在不在写代码」（在陪写代码后面）
            new WeatherModule(),
            new BedtimeModule(),    // 睡觉前：躺下之前打个哈欠
            new AsleepModule(),     // 睡着时：叫她玩、派活、用玩具都回绝
            new BodyLanguageModule(),   // 身体语言：闲着时按心气做动作、摸她送礼时的反应
            new BodyCueModule(),   // 有事时做个动作：他回来了、干完活、查东西……
            new ValueFloatModule(),   // 数值飘字：画在表现模块那一层上
            new ChatPicModule(),       // 表情图：聊天时偶尔带一张
            new DeskPicModule(),       // 桌面表情：在她头边冒一张（默认关；要在表情图后面：图从它那里拿）
            new ShowModule(),   // 最后：等心气、开活这些都挂好了再订
        };

        public override void LoadPlugin()
        {
            base.LoadPlugin();
            try
            {
                Directory.CreateDirectory(DataDir);
                // 最先一步：数据目录要搬到 2.0 布局（或者退回 1.x）就在这里做，之后各处按布局找文件
                var migration = LayoutMigration.RunAtStartup();
                Log.Path = DataFile("log.txt");
                Log.Write($"========== LolisChat {BuildVersion} 启动 ==========");
                if (DataDirRedirected) Log.Write($"数据目录换成了 {DataDir}（mod 文件夹里的 data-dir.txt，测试用；删掉它就回到 %APPDATA%\\LolisChat）");
                foreach (var line in migration) Log.Write(line);
                _ledger = new UsageLedger(DataFile("usage"));
                EnsurePersona();
                // 她叫什么：跟着 VPet 设置里的宠物名字走（见 Who.Name）
                Who.NameSource = () => MW?.Core?.Save?.Name;
                Log.Write($"名字：{Who.Name}（跟着 VPet 设置里的宠物名字）");
                // 密钥加密存放：还是原文的换掉（1.x 在根目录，2.0 在 connections\ 和 connections\keys\）
                var locked = new List<string>();
                foreach (var dir in new[] { DataDir, Layout.ConnectionsDir, Layout.KeysDir })
                    if (Directory.Exists(dir)) locked.AddRange(Secret.ProtectFolder(dir));
                if (locked.Count > 0) Log.Write("密钥换成加密存放：" + string.Join("、", locked));

                Settings = new LolisSettings(DataDir, KernelHost.CreateSettingsStore());
                Who.HostSource = () => Settings.Address.Value.TellHost ? MW?.Core?.Save?.HostName : null;
                Presence = new Presence(Path.Combine(DataDir, "away.txt"));
                Pet = new PetEvents(MW);
                Pet.Picked += OnPicked;
                Config = LolisConfig.LoadOrCreate(ConfigPath);
                SettleKeys();   // 要在下面自动换档案之前：早先存的密钥是给上次在用的那家的
                // 模型档案：第一次按 config.json 现在的接口建「DeepSeek 官方」；config 还没记档案名就补上（账本靠它算钱）
                try
                {
                    var models = Models();
                    models.EnsureWritable(); // 临时档案仅供读取，不用它补写主、备用线路。
                    if (string.IsNullOrEmpty(Config.Profile))
                    {
                        JsonFile.Patch(ConfigPath, new Dictionary<string, object> { ["Profile"] = models.CurrentProfile.Name });
                        Config = LolisConfig.LoadOrCreate(ConfigPath);
                    }
                    // 正在用的那份没填密钥、别的档案却填好了（存了没设为当前）：换成填好的那份，不然她一句也说不出来
                    if (string.IsNullOrWhiteSpace(Config.ApiKey) && models.Items.Find(Usable) is ModelProfile ready && ApplyProfile(ready.Name))
                    {
                        Config = LolisConfig.LoadOrCreate(ConfigPath);
                        Log.Write($"模型档案：正在用的没填密钥，换成填好了的「{ready.Name}」");
                    }
                    // 备用线路还没定过：有填好密钥的 DeepSeek 官方档案就默认用它
                    if (Config.BackupProfile == null)
                    {
                        var ds = models.Items.Find(i => i.Name != Config.Profile && PrivacyGuard.HostOf(i.BaseUrl) == "api.deepseek.com" && Usable(i));
                        if (ds != null) SetBackup(ds.Name);
                    }
                }
                catch (Exception ex) { Log.Write("模型档案初始化失败：" + ex.Message); }
                _ledger.Profile = () => Config?.Profile;
                _ledger.Prices = name => Models().Find(name);
                Memory = new MemoryStore(DataFile("memory.json"));
                Memory.Load();
                ApplyMemoryPatch();
                var untitle = OldTitles();
                History = new HistoryStore(DataFile("history.json")) { Reading = untitle };
                History.LoadOrEmpty();
                ChatArchive = new ChatArchive(ArchiveDir, "chat");
                History.Trimmed = ms => ArchiveSafe(ChatArchive, ms, "裁剪");
                ApplyHistoryReset();
                ImportResetBackups();
                State = new StateProvider(MW, () => Now);
                Privacy = new PrivacyGuard(() => Settings.Privacy.Value);
                DeepSeekClient.Privacy = Privacy;
                Line = new LineGuard { Backup = BackupFor, Main = () => Config };
                DeepSeekClient.Line = Line;
                Answers = new AnswerWatch { Main = () => Config };
                DeepSeekClient.Answers = Answers;
                { var pc = Settings.Privacy.Value; Log.Write($"隐私防护：{(pc.Enabled ? (pc.RelayOnly ? "只对中转站" : "对所有接口") : "关")}，当前接口 {PrivacyGuard.HostOf(Config.ChatEndpoint)} {(Privacy.ActiveFor(Config.ChatEndpoint) ? "会脱敏" : "不脱敏")}"); }

                // 三层：只聊天（ITool.AlwaysInChat 的那些）→ 开着「小助手」多出替他看、查、办的（不改文件、不跑命令，只读工作目录和她自己的画/笔记等明确目录）→ 改东西、跑命令去工作台。
                // 聊天这份先只给聊天的，小助手模块启动时按开关打开。除了拨那个开关，每套定下后整场不变，保缓存。
                Func<IEnumerable<string>> chatAllowed = ChatReadRoots;
                SearchWebTool Search() => new SearchWebTool(_web, SearchTarget);
                _see = new SeeImageTool(_vision, () => Config, () => Settings.Vision.Value, WorkDir, _ledger, () => Models().Items, VisionKey, chatAllowed);
                var tools = new ToolRegistry { Errands = false }
                    .Add(new ReadFileTool(WorkDir, chatAllowed))
                    .Add(new ListDirectoryTool(WorkDir, chatAllowed))
                    .Add(new RememberTool(Memory, () => Settings.Memory.Value.CoreChars))
                    .Add(new RecallTool(Memory))
                    .Add(new PetControlTool(MW))
                    .Add(Search())
                    .Add(new ReadWebpageTool(_page))
                    .Add(_see)
                    .Add(new LolisChat.Features.Abilities.TokenUsageTool(UsageBook));
                var keep = new RememberTool(Memory, () => Settings.Memory.Value.CoreChars);
                var workTools = new ToolRegistry()
                    .Add(new ReadFileTool(WorkbenchRoot))
                    .Add(new ListDirectoryTool(WorkbenchRoot))
                    .Add(new WriteFileTool(WorkbenchRoot, WorkGate.Ask))
                    .Add(new EditFileTool(WorkbenchRoot, WorkGate.Ask))
                    .Add(new RunCommandTool(WorkbenchRoot, () => Settings.Confirm.Value, WorkGate.Ask))
                    .Add(Search())
                    .Add(new ReadWebpageTool(_page))
                    .Add(new SeeImageTool(_vision, () => Config, () => Settings.Vision.Value, WorkbenchRoot, _ledger, () => Models().Items, VisionKey))
                    .Add(new AskFirstTool(keep, WorkGate.Ask, args => new WorkAct { Kind = WorkActKind.Memory, Target = "长期记忆", Detail = keep.Describe(args) }))
                    .Add(new RecallTool(Memory));

                var modules = CreateModules();
                ModuleNames = modules.ConvertAll(m => m.Name);
                modules.RemoveAll(m => !TryStep(m, "登记工具", () => { m.RegisterTools(tools); m.RegisterWorkTools(workTools); }));

                _client = new DeepSeekClient(() => Config) { Ledger = _ledger };
                _promptAsm = new PromptAssembler(BuildSystemPrompt);
                Agent = new AgentLoop(_client, tools, History, _promptAsm, _ledger, () => Config, Events) { ToolGate = new ToolGate(), ToolGuard = OwnTurnToolBudget };
                ChatTools = tools;

                _projects = WorkProjects.Open(Path.Combine(DataDir, "work_projects.json"));
                WorkHistory = new HistoryStore(DataFile(Projects.CurrentProject.History)) { Reading = untitle };
                WorkHistory.LoadOrEmpty();
                var workArchive = new ChatArchive(ArchiveDir, "work");
                WorkHistory.Trimmed = ms => ArchiveSafe(workArchive, ms, "工作台裁剪");
                _workClient = new DeepSeekClient(() => Config.ForWork()) { Ledger = _ledger };
                _workPromptAsm = new PromptAssembler(BuildWorkSystemPrompt);
                WorkAgent = new AgentLoop(_workClient, workTools, WorkHistory, _workPromptAsm, _ledger, () => Config.ForWork(), WorkEvents) { KeepPartialOnCancel = true, Stream = true };
                WorkToolCount = workTools.Tools.Count;

                TalkBox = new LolisTalkBox(this);
                MW.TalkAPI.Add(TalkBox);
                // 所有气泡都转成事件（结算识别、以后的气泡补看都订这个）。OnSay 标了 Obsolete，但它给的就是最终文本
#pragma warning disable CS0618
                MW.Main.OnSay += Events.RaisePetSaid;
#pragma warning restore CS0618

                // 2.0 内核：先建好，模块启动时就能用（登记调试命令、记事件簿……）
                try { Kernel = new KernelHost(this, Settings.Store); }
                catch (Exception ex) { Log.Write("内核建立失败（新功能不可用，旧功能照常）：" + ex); }

                foreach (var m in modules)
                    if (TryStep(m, "启动", () => m.Start(this))) _started.Add(m);
                try { Kernel?.Start(); }
                catch (Exception ex) { Log.Write("内核启动失败：" + ex); }
                // 别的 mod 的登记（插件协议）：工具表、知识库、实况都建好了才接上，之前登记的这时补上
                try { LolisChatApi.Attach(this); }
                catch (Exception ex) { Log.Write("mod 接口没接上：" + ex.Message); }
                // 先查有哪些说话动作（没装比心心就不跟她提 [比心]）；动画没载好就等第一次说话时再查
                try { MW.Dispatcher.BeginInvoke(new Action(ProbeMoodGraphs), System.Windows.Threading.DispatcherPriority.ApplicationIdle); } catch { }

                Log.Write($"就绪：历史 {History.Messages.Count} 条，记忆 {System.Linq.Enumerable.Count(Memory.Live)} 条，工具 聊天 {tools.Tools.Count} / 工作台 {workTools.Tools.Count} 个，"
                    + $"模块 {_started.Count}/{modules.Count}（{string.Join("、", _started.ConvertAll(m => m.Name))}）");
                // 第一次用、还没接模型：VPet 闲下来以后打开新手引导
                try { MW.Dispatcher.BeginInvoke(new Action(() => WelcomeWindow.OpenIfNeeded(this)), System.Windows.Threading.DispatcherPriority.ApplicationIdle); } catch { }
            }
            catch (Exception ex)
            {
                Log.Write("启动失败：" + ex);
                StartError = ex.Message;
                try { MW.Dispatcher.BeginInvoke(new Action(() => MW.Main?.Say($"（LolisChat 这次启动失败：{StartError}。请重启 VPet 后再试。如果仍然不行，可以在设置最后一页导出诊断报告。）")), System.Windows.Threading.DispatcherPriority.ApplicationIdle); } catch { }
            }
        }

        /// <summary>这次没启动成的原因；启动好了是 null。</summary>
        internal string StartError { get; private set; }

        private static bool TryStep(ILolisModule m, string step, Action action)
        {
            try { action(); return true; }
            catch (Exception ex) { Log.Write($"模块「{m.Name}」{step}失败，本次不启用：{ex}"); return false; }
        }

        /// <summary>VPet 下方菜单栏的「自定」里挂一个 LolisChat 子菜单（菜单重建时 VPet 会再调这里）。</summary>
        public override void LoadDIY()
        {
            base.LoadDIY();
            RegisterHostCommands();
            try { QuickMenu.Attach(this); }
            catch (Exception ex) { Log.Write("菜单栏快捷项挂不上：" + ex.Message); }
        }

        /// <summary>VPet 都准备好了、别的插件也都装上了。</summary>
        public override void GameLoaded()
        {
            base.GameLoaded();
            _petLoaded = true;
            try { MW.Dispatcher.Invoke(() => Asleep?.Loaded()); }
            catch (Exception ex) { Log.Write("睡着时：没挂上开活前的检查 " + ex.Message); }
            try { Pet?.Loaded(); }
            catch (Exception ex) { Log.Write("原版对话：挑了哪句听不到 " + ex.Message); }
        }

        /// <summary>输入框之外的入口（菜单栏）跑本地指令，如 /2。</summary>
        internal bool RunLocal(string text)
        {
            foreach (var i in InputInterceptors)
            {
                try { if (i(text)) return true; } catch (Exception ex) { Log.Write("本地指令出错：" + ex.Message); }
            }
            return false;
        }

        /// <summary>设置按钮：打开设置页（打不开就退回打开数据目录）。</summary>
        public override void Setting()
        {
            try { MW.Dispatcher.Invoke(() => MainPanel.OpenSettings(this)); }
            catch (Exception ex)
            {
                Log.Write("设置页打不开，改为打开数据目录：" + ex);
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + DataDir + "\"") { UseShellExecute = true }); }
                catch (Exception ex2) { Log.Write("打开数据目录失败：" + ex2.Message); }
            }
        }

        /// <summary>改了 config.json 不用重启：每轮开始前调一次。</summary>
        internal void ReloadConfig()
        {
            try { Config = LolisConfig.LoadOrCreate(ConfigPath); }
            catch (Exception ex) { Log.Write("config.json 解析失败，沿用旧配置：" + ex.Message); }
        }

        public override void EndGame()
        {
            MainPanel.Quitting = true;
            LolisChatApi.Detach();
            try { Kernel?.Dispose(); } catch { }   // 先停心跳，免得收尾时还有任务在跑
            try { History?.Save(); } catch { }
            try { WorkHistory?.Save(); } catch { }
#pragma warning disable CS0618
            try { MW.Main.OnSay -= Events.RaisePetSaid; } catch { }
#pragma warning restore CS0618
            for (int i = _started.Count - 1; i >= 0; i--)
            {
                try { _started[i].Dispose(); }
                catch (Exception ex) { Log.Write($"模块「{_started[i].Name}」释放失败：{ex.Message}"); }
            }
            Pet?.Dispose();
            _client?.Dispose();
            _workClient?.Dispose();
            _web.Dispose();
            _page.Dispose();
            _vision.Dispose();
            base.EndGame();
        }
    }
}
