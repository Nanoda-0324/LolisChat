#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
// 旧插件里有个同名的 Presence 类（他在不在），搬家时会并进世界快照；在那之前用别名区分
using UserPresence = LolisChat.Kernel.World.Presence;
using LolisChat.Features.Dialogue;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 把内核十件套接到 VPet 上：在这里建好心跳、世界快照、事件簿、设置、账房、开口仲裁、灵感服务、展台、调试台，
    /// 交给各功能模块用（<c>host.Kernel</c>）。内核本身不碰 VPet；碰 VPet 的那几个口子（怎么拍快照、怎么说出来、怎么调模型）都在这个文件里。
    ///
    /// 搬家期间：旧模块照旧各干各的，新的和搬过来的模块用这里的服务。
    /// </summary>
    internal sealed partial class KernelHost : IDisposable
    {
        private readonly LolisChatPlugin _host;
        private readonly PetStateCache _pet;
        private readonly long _since = Environment.TickCount64;

        /// <summary>settings.json 的仓：宿主启动时先建（各功能的设置也在里面），再交给内核——整个进程只能有一个，两个会互相覆盖。</summary>
        public static SettingsStore CreateSettingsStore() =>
            new SettingsStore(new DataLayout(LolisChatPlugin.DataDir).SettingsFile, SystemClock.Instance, new KernelLog());

        public KernelHost(LolisChatPlugin host, SettingsStore settings)
        {
            _host = host;
            Log = new KernelLog();
            Clock = SystemClock.Instance;
            Layout = LolisChatPlugin.Layout;
            Directory.CreateDirectory(Layout.StateDir);
            Directory.CreateDirectory(Layout.JournalDir);
            Heartbeat = new Heartbeat(Clock, Log);
            _pet = new PetStateCache(host);
            World = new WorldState(Capture, Clock, Log);
            World.Attach(Heartbeat);
            Journal = new JournalBook(Layout.JournalDir, Clock, Log);
            Settings = settings;
            Budget = new BudgetBook(Layout.State("budget.json"), Clock, () => Settings.Section<BudgetSettings>().Value, Log);
            Hours = new SpendHours(Clock, () => host.Settings.Hours.Value, DayOff);
            Voice = new VoiceArbiter(new VPetSpeaker(host), Clock, () => Settings.Section<VoiceRules>().Value, Log) { MayLead = () => MayLead };
            Muse = new MuseService(new LolisChatModel(host), Budget, BuildContext, new MuseVoiceRules
            {
                MoodRule = shape => shape == MuseShape.Line ? MoodTag.TalkRule : MoodTag.Rule,   // 自言自语不写小动作
                ParseMood = s => MoodTag.Parse(s),
                IsSilent = LolisChat.Core.Speech.IsSilent,
                OwnText = LolisChat.Core.Who.T,   // 称呼按设置换（默认原样）
                OneDraft = Drafts.Last,
            }, Log, Hours);
            Showcase = new ShowcaseQueue(Layout.State("showcase.json"), Clock, Log);
            Hush = new Hush(Layout.State("hush.json"), Clock, Log);
            Console = new DebugConsole(Log);
            Backups = new BackupKeeper(Layout.BackupsDir, Clock, Log);
            Partners = VPetMods.Detect(host.MW);
            Log.Write("搭配 mod", Partners.Summary());
        }

        public ILog Log { get; }
        public IClock Clock { get; }
        public DataLayout Layout { get; }
        public Heartbeat Heartbeat { get; }
        public WorldState World { get; }
        public JournalBook Journal { get; }
        public SettingsStore Settings { get; }
        public BudgetBook Budget { get; }
        /// <summary>分时段设置：她自己起头的事，动手前来问一声时段内停没停用。</summary>
        public SpendHours Hours { get; }
        public VoiceArbiter Voice { get; }
        internal bool MayLead => _pet.InCharge && !_host.ProactiveConfig.OnlyAsked;
        public MuseService Muse { get; }
        public ShowcaseQueue Showcase { get; }
        /// <summary>「安静一会儿」：他让她先别出声到几点。</summary>
        public Hush Hush { get; }
        public DebugConsole Console { get; }
        public BackupKeeper Backups { get; }
        /// <summary>这次启动认出的搭配 mod（LolisChat 适配过的别家 mod）：功能里 <c>Partners.Has(PartnerKeys.X)</c>，在就做、不在就当这块不存在。</summary>
        public PartnerSet Partners { get; }

        /// <summary>开始跳：仲裁每拍挑一次、展台每 5 秒交一次作品、VPet 状态每 3 秒读一次、调试命令文件每 2 秒看一次。</summary>
        public void Start()
        {
            ImportOldChips();
            Heartbeat.Every("读 VPet 状态", TimeSpan.FromSeconds(3), _ => _pet.Poll(), TimeSpan.Zero);
            Heartbeat.Every("开口仲裁", TimeSpan.FromSeconds(1), b => Voice.Tick(World.Current), TimeSpan.FromSeconds(1));
            Heartbeat.Every("展台", TimeSpan.FromSeconds(5), _ => Showcase.OfferTo(Voice, ToLine), TimeSpan.FromSeconds(5));
            Console.AttachFile(Heartbeat, Path.Combine(Layout.Root, "debug.cmd"), Path.Combine(Layout.Root, "debug.out"),
                enabled: () => Settings.Section<DebugSettings>().Value.FileChannel);
            _host.Events.UserSpoke += _ => Voice.UserSpoke();
            _host.InputInterceptors.Add(TryDebugCommand);
            RegisterCommands();
            Heartbeat.Start();
            Log.Write("内核", $"就绪：心跳 1 秒、事件簿 {Layout.JournalDir}、设置 {Path.GetFileName(Layout.SettingsFile)}、预算档位 {BudgetBook.Word(Settings.Section<BudgetSettings>().Value.Level)}，"
                + $"调试命令 {Console.Commands.Count} 条（debug.cmd {(Settings.Section<DebugSettings>().Value.FileChannel ? "认" : "不认：设置 → 实验室 → 调试命令里打开")}）");
        }

        /// <summary>收尾：先不让她再开口、停灵感服务（等模型的请求马上回来），再停心跳（等在途任务一小会儿）。</summary>
        public void Dispose()
        {
            Voice.Stop();
            Muse.Stop();
            Heartbeat.Dispose();
            Showcase.Flush();
        }

        /// <summary>「安静一会儿 · 今晚」到几点：明早安静时段结束的那个点（默认 8 点）。</summary>
        public DateTime NextMorning() => Hush.NextMorning(Clock.Now, Hours.Morning);

        /// <summary>
        /// 聊天记录小标签以前单独存在 timeline.json；现在记在事件簿里。第一次启动新版本时把旧的导进来，
        /// 旧文件改名成 timeline.json.imported（迁移时收进备份区），以后不再读写它。
        /// </summary>
        private void ImportOldChips()
        {
            string old = Path.Combine(Layout.Root, "timeline.json");
            if (!File.Exists(old)) return;
            try
            {
                int n = LegacyLayout.ImportTimeline(old, Journal);
                string done = old + ".imported";
                if (File.Exists(done)) File.Delete(done);
                File.Move(old, done);
                Log.Write("内核", $"旧的聊天记录小标签导进事件簿 {n} 条（原文件改名 timeline.json.imported）");
            }
            catch (Exception ex) { Log.Write("内核", "旧的聊天记录小标签没导进来（下次启动再试）：" + ex.Message); }
        }

        // ---------------- 世界快照：从 VPet 和 Windows 读 ----------------

        private WorldSnapshot Capture(DateTime now)
        {
            var p = _host.Presence;
            double idle = p.IdleSeconds;
            bool off = p.ScreenOff;
            var drive = _host.ProactiveConfig.Drive;
            var presence = off ? UserPresence.ScreenOff : idle >= drive.AwayMinutes * 60 ? UserPresence.Away : UserPresence.Here;
            var agent = _host.Agent;
            bool busy = agent?.Busy == true;
            var hush = Hush.Until;
            return new WorldSnapshot
            {
                Now = now,
                Presence = presence,
                IdleSeconds = idle,
                Fullscreen = Desktop.IsFullscreen(),
                UserEngaged = busy && agent?.CurrentTag == null,
                LastUserMessage = _host.Morale?.LastUserTalk is DateTime t && t > DateTime.MinValue ? t : null,
                Activity = _pet.Activity,
                ActivityName = _pet.ActivityName,
                Trip = _pet.Trip,
                Speaking = busy,
                Morale = _host.Morale?.Value ?? 60,
                Drive = _host.SpeakDrive?.Value ?? 0,
                Feeling = _pet.Feeling,
                Food = _pet.Food,
                Drink = _pet.Drink,
                Mode = _pet.Mode,
                Money = _pet.Money,
                InCharge = _pet.InCharge,
                QuietHours = Hours.QuietAt(now) && !_host.ChatsLate(now) || hush != null,
                HushUntil = hush,
                OnlyAsked = _host.ProactiveConfig.OnlyAsked,
                NightWindow = _host.NightAt(now),
                Festival = FestivalOf(now.Date),
                Scene = SceneModule.LastScene,
                Song = SceneModule.LastSong,
            };
        }

        private Dictionary<DateTime, string> _holidays = new Dictionary<DateTime, string>();
        private (DateTime day, DateTime stamp, string? name)? _festival;

        /// <summary>今天是什么节：一天算一次（holidays.txt 改了重算）。</summary>
        private string? FestivalOf(DateTime day)
        {
            var extra = Holidays();
            if (_festival is not { } f || f.day != day || f.stamp != _holidaysStamp) _festival = f = (day, _holidaysStamp, Festivals.Of(day, extra));
            return f.name;
        }

        private DateTime _holidaysStamp = DateTime.MinValue;
        private volatile HashSet<DateTime> _daysOff = new HashSet<DateTime>();

        /// <summary>那天放不放假：法定的正日子，加上 holidays.txt 里写的（没写名字的也算，和算用量时一样）。</summary>
        internal bool DayOff(DateTime day)
        {
            Holidays();
            return _daysOff.Contains(day.Date) || Festivals.DayOff(day);
        }

        /// <summary>数据目录 holidays.txt 里写了名字的日子（文件改了才重读）。</summary>
        internal IReadOnlyDictionary<DateTime, string> Holidays()
        {
            try
            {
                string path = LolisChatPlugin.DataFile("holidays.txt");
                var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (stamp != _holidaysStamp)
                {
                    string text = stamp == DateTime.MinValue ? "" : File.ReadAllText(path);
                    _holidays = Festivals.Parse(text);
                    _daysOff = new HashSet<DateTime>(LolisChat.Features.Abilities.Pricing.ParseHolidays(text));
                    _holidaysStamp = stamp;
                }
            }
            catch { }
            return _holidays;
        }

        /// <summary>VPet 本体的状态要在 UI 线程上读：每 3 秒往 UI 线程丢一次（不等它），读到的存起来给快照用。</summary>
        private sealed class PetStateCache
        {
            private readonly LolisChatPlugin _host;
            private volatile string? _name;
            private volatile TripNow? _trip;
            private volatile int _activity;
            private volatile bool _inCharge = true;
            private double _feeling = -1, _food = -1, _drink = -1, _money = -1;
            private volatile string? _mode;

            public PetStateCache(LolisChatPlugin host) { _host = host; }

            public PetActivity Activity => (PetActivity)_activity;
            public string? ActivityName => _name;
            public TripNow? Trip => _trip;
            /// <summary>VPet 心情比例 0~1；还没读到（或心情上限是 0）为 -1。</summary>
            public double Feeling => Volatile.Read(ref _feeling);
            public bool InCharge => _inCharge;
            public double Food => Volatile.Read(ref _food);
            public double Drink => Volatile.Read(ref _drink);
            public string? Mode => _mode;
            public double Money => Volatile.Read(ref _money);

            public void Poll()
            {
                try
                {
                    _host.MW.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            var main = _host.MW.Main;
                            var save = _host.MW.Core.Save;
                            if (save == null) return;   // 存档还没读进来（刚启动）：这一拍先不读
                            Volatile.Write(ref _feeling, save.FeelingMax > 0 ? Math.Min(1, save.Feeling / save.FeelingMax) : -1);
                            Volatile.Write(ref _food, save.StrengthMax > 0 ? save.StrengthFood / save.StrengthMax : -1);
                            Volatile.Write(ref _drink, save.StrengthMax > 0 ? save.StrengthDrink / save.StrengthMax : -1);
                            _mode = save.Mode.ToString();
                            Volatile.Write(ref _money, save.Money);
                            _inCharge = _host.Talking() is TalkMode.Ours or TalkMode.Original;
                            _trip = VPetTravel.Now(_host.MW);
                            switch (main.State)
                            {
                                case VPet_Simulator.Core.Main.WorkingState.Sleep: _activity = (int)PetActivity.Sleeping; _name = null; break;
                                case VPet_Simulator.Core.Main.WorkingState.Work:
                                    var w = main.NowWork;
                                    _name = w == null ? null : SelfCareModule.DisplayName(w);
                                    _activity = (int)(w?.Type switch
                                    {
                                        VPet_Simulator.Core.GraphHelper.Work.WorkType.Study => PetActivity.Studying,
                                        VPet_Simulator.Core.GraphHelper.Work.WorkType.Play => PetActivity.Playing,
                                        _ => PetActivity.Working,
                                    });
                                    break;
                                case VPet_Simulator.Core.Main.WorkingState.Nomal: _activity = (int)PetActivity.Idle; _name = null; break;
                                case VPet_Simulator.Core.Main.WorkingState.Travel:   // 旅行：去哪记在活的名字里
                                    _activity = (int)PetActivity.Traveling;
                                    _name = VPetTravel.Destination(_host.MW, _trip);
                                    break;
                                default: _activity = (int)PetActivity.Other; _name = null; break;
                            }
                        }
                        catch { /* 读不到就沿用上一次 */ }
                    }));
                }
                catch { }
            }
        }

        // ---------------- 说出来：VPet 气泡 + 补进对话历史 ----------------

        /// <summary>作品举起来时怎么说：图片带缩略图，文字作品带卡片。</summary>
        private static SpokenLine ToLine(Exhibit e) => e.IsPicture
            ? new SpokenLine(e.Caption) { ImagePath = e.File, Mood = e.Mood ?? "闪亮", Tag = "showcase" }
            : new SpokenLine(e.Caption) { Card = (e.Title, e.Preview ?? "", e.File ?? ""), Mood = e.Mood ?? "闪亮", Tag = "showcase" };

        // ---------------- 调模型：接到现有的客户端（线路切换、隐私防护、记账都在里面） ----------------

        private sealed class LolisChatModel : IChatModel
        {
            private readonly LolisChatPlugin _host;
            public LolisChatModel(LolisChatPlugin host) { _host = host; }

            public string? Resting => _host.Line?.Resting(_host.Config);

            public async Task<ModelReply> CompleteAsync(IReadOnlyList<ChatMessage> messages, ModelOptions options, CancellationToken ct)
            {
                try
                {
                    _host.ReloadConfig();
                    using var client = new DeepSeekClient(() =>
                    {
                        var c = options.Thinking ? _host.Config.Copy() : _host.Config.NoThinking();   // 要想一想：跟聊天的思考档位
                        if (options.MaxTokens > 0) c.MaxTokens = options.MaxTokens;                   // 0 = 跟聊天的输出上限
                        else c.RequestTimeoutSeconds = Math.Max(c.RequestTimeoutSeconds, ThinkRoom.Patience);   // 写得长，没人等着：别写到一半掐了，还当成线路不通
                        return c;
                    }) { Ledger = _host.Ledger, RetryTag = options.Tag, ReserveRetry = options.ReserveRetry };
                    var msgs = messages.Select(m => m.Role == "system" ? Msg.System(m.Content) : m.Role == "assistant" ? Msg.Assistant(m.Content) : Msg.User(m.Content)).ToList();
                    var res = await client.SendAsync(msgs, null, ct, options.OnSent).ConfigureAwait(false);
                    _host.Ledger.Record(res, options.Tag);
                    string? cut = res.Shortfall;   // 没写完的不算她说了，也不算她没话说
                    return new ModelReply { Ok = cut == null, Unfinished = cut != null, Error = cut, Text = res.Message?.Content ?? "", PromptTokens = res.Usage?.Prompt ?? 0, CompletionTokens = res.Usage?.Completion ?? 0 };
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { return ModelReply.Fail(LineGuard.Reason(ex)); }
            }
        }

        private MuseContext BuildContext(MuseRequest req)
        {
            string? persona = null;
            if (req.WithPersona) { try { persona = File.ReadAllText(LolisChatPlugin.DataFile("persona.txt")); } catch { } persona = LolisChat.Core.Who.Persona(persona); }
            string? state = req.WithState ? _host.State.Line(foreground: false, side: true, acts: req.AllowMood && req.System == null) : null;
            var recent = req.RecentChat > 0 ? _host.RecentChat(req.RecentChat, 60) : new List<string>();
            return new MuseContext { Persona = persona, Identity = LolisChat.Core.Who.Identity, StateLine = state, RecentChat = recent };
        }

        /// <summary>内核的日志写进 log.txt（格式「类别：内容」，和以前的日志一样）；开口仲裁的另外写进开口日志 speak_log.txt。</summary>
        private sealed class KernelLog : ILog
        {
            public void Write(string category, string message)
            {
                LolisChat.Core.Log.Write(category + "：" + message);
                if (category == "开口") LolisChat.Features.Companion.SpeakLog.Write("仲裁：" + message);
            }
        }
    }
}
