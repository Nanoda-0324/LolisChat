using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 自己找事做的设置（settings.json 的「selfcare」节）。行为参考创意工坊的 SelfCare 插件（GPL-3.0，这里只照着行为重写，没拷代码），
    /// 顺手修了它的几个毛病：心情阈值写成整数除法（几乎从不去玩）、挑不到活时死循环、开工失败后永远不再挑。
    /// </summary>
    [SettingsSection("selfcare", "她的生活", "自己找事做", Summary = "玩由她自己决定，工作和学习要先在 VPet 里签套餐。", Order = 1)]
    [SettingPreset("工作频率", "很少|少|适中|多|很多", "restMinMinutes=120,90,60,30,2; restMaxMinutes=240,180,120,60,10",
        Hint = "「很少」约三成时间在工作，「适中」约一半")]
    public sealed class SelfCareConfig
    {
        [Setting("自己找事做", Hint = "闲着会去玩，签了套餐也会工作、学习", Switch = true)]
        public bool Enabled { get; set; } = true;
        /// <summary>模型挑活每天最多几次，用完当天改本地挑。</summary>
        [Setting("每天最多问她几次", Unit = "次", Hint = "达到上限后按心情选择，不产生费用", Min = 0, Max = 500, Level = SettingLevel.Tune, Costs = true)]
        public int ModelPickDailyCap { get; set; } = 40;
        /// <summary>
        /// 每次该挑活时问她的概率（0~1）；0 = 从不问、全部本地按心情挑，不花钱。
        /// 挑活不出声，问她只是挑得更像她，所以默认只问三成。
        /// </summary>
        [Setting("选活动时问她的比例", Hint = "其余按心情挑，0 = 从不问", Min = 0, Max = 1, Costs = true, Level = SettingLevel.Tune, Keywords = "问她想干什么的比例")]
        public double ModelPickChance { get; set; } = 0.3;
        /// <summary>一件活干完（或刚启动）后，先歇这么久（分钟，随机取区间内一个值）。「工作频率」那根滑条改的就是这两项。</summary>
        [Setting("做完一件事后休息（最短）", Unit = "分钟", Min = 0, Max = 240, Level = SettingLevel.Tune, Keywords = "干完先歇（最短）")]
        public double RestMinMinutes { get; set; } = 60;
        [Setting("做完一件事后休息（最长）", Unit = "分钟", Min = 0, Max = 240, Level = SettingLevel.Tune, Keywords = "干完先歇（最长）")]
        public double RestMaxMinutes { get; set; } = 120;
        /// <summary>他说完话这么多分钟内不自己跑去干活（免得聊着聊着人走了）。</summary>
        [Setting("你说完话后，多久内她不去做别的事", Unit = "分钟", Min = 0, Max = 120, Level = SettingLevel.Tune, Keywords = "你说完话多久内不跑开")]
        public double UserQuietMinutes { get; set; } = 3;
        /// <summary>饱腹或口渴低于上限的这个比例就不挑活（VPet 也不会让她开工）。</summary>
        [Setting("饱腹、口渴低于多少时，不找事做", Min = 0, Max = 1, Level = SettingLevel.Tune, Keywords = "饿了渴了不挑活")]
        public double HungerFloor { get; set; } = 0.2;
        /// <summary>交给模型后她决定接着歇：至少这么多分钟后再问她（省 API，也免得一直催她）。</summary>
        [Setting("她想继续休息时，多久后再问她", Unit = "分钟", Min = 0, Max = 240, Level = SettingLevel.Tune, Keywords = "她说歇着后多久再挑")]
        public double ModelRestMinutes { get; set; } = 20;
        /// <summary>她连续说歇着几次后，下一次改为本地按心情挑（不问她）。</summary>
        [Setting("连续想休息几次后，下次不问她", Unit = "次", Min = 0, Max = 10, Level = SettingLevel.Lab, Keywords = "连着说歇几次就不问她了")]
        public int MaxModelRests { get; set; } = 1;
        /// <summary>没签套餐（到期、等级不够也算）时想去工作、学习：来问他，点了头才去。关掉就只去玩。</summary>
        [Setting("没签套餐时来问你", Hint = "VPet 不允许她没有套餐就自己去工作，所以来问你", Level = SettingLevel.Tune, Costs = true)]
        public bool AskToWork { get; set; } = true;
        [Setting("每天最多来问几次", Unit = "次", Hint = "你没答应的话，下次会隔更久", Min = 0, Max = 20, Level = SettingLevel.Tune, Keywords = "一天最多来问几次")]
        public int AskToWorkDailyCap { get; set; } = 4;
        /// <summary>挑活时算不算上 LolisChat 添的两样玩耍（<see cref="Life.Hobbies"/>）。</summary>
        [Setting("闲了随手画画、翻资料", Hint = "用时短、内容简单，留下涂鸦和小记", Level = SettingLevel.Tune, Costs = true)]
        public bool OwnHobbies { get; set; } = true;
        /// <summary>按等级自动加倍（和 SelfCare 一样：倍率 = min(4000,等级) / (档位+10)）。</summary>
        [Setting("按等级加倍", Hint = "收获和用时一起翻倍", Level = SettingLevel.Tune)]
        public bool AutoDouble { get; set; } = true;
        /// <summary>别的自理 mod 在加载时让路：它挑活，这里只播报。按程序集名认，逗号隔开。</summary>
        [Setting("装了这些自理模组时让路", Hint = "填模组的文件名，用逗号隔开", Level = SettingLevel.Lab, Keywords = "别的自理 mod 在就让路")]
        public string YieldTo { get; set; } = "VPet.Plugin.SelfCare";
        /// <summary>他在放歌、她闲着时先挑「\应援/」（搭配 mod「歌舞应援」的活；没装就没有这件活，这项不起作用）。</summary>
        [Setting("你播放音乐时，优先去应援", Hint = "要装创意工坊的「歌舞应援」", Level = SettingLevel.Tune, Keywords = "你放歌时更爱去应援")]
        public bool CheerWithMusic { get; set; } = true;

        /// <summary>让路名单拆开（逗号、分号都行）。</summary>
        public IReadOnlyList<string> YieldList() =>
            (YieldTo ?? "").Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        /// <summary>已经加载的程序集里，第一个在让路名单上的；没有是 null。</summary>
        public string YieldingTo(IEnumerable<string> loaded)
        {
            var names = YieldList();
            return loaded.FirstOrDefault(n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
        }

        public static SelfCareConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<SelfCareConfig>(path, Normalize);

        internal bool HoursOff { get; private set; }

        /// <summary>时段内（分时段设置）用的那份：歇多久、问模型的比例换成时段内的。不在时段里就是自己。</summary>
        public SelfCareConfig During(HourProfile h)
        {
            if (h == null) return this;
            var c = (SelfCareConfig)MemberwiseClone();
            c.HoursOff = !h.Activity;
            c.RestMinMinutes = h.RestMinMinutes ?? RestMinMinutes;
            c.RestMaxMinutes = h.RestMaxMinutes ?? RestMaxMinutes;
            c.ModelPickChance = h.ModelPickChance ?? ModelPickChance;
            Normalize(c);
            return c;
        }

        /// <summary>读进来以后的修正（越界的拉回来、空的补上）。从 settings.json 读也走这一步，所以要能反复调。</summary>
        public static void Normalize(SelfCareConfig c)
        {
            if (c.RestMinMinutes < 0) c.RestMinMinutes = 0;
            if (c.RestMaxMinutes < c.RestMinMinutes) c.RestMaxMinutes = c.RestMinMinutes;
            if (c.UserQuietMinutes < 0) c.UserQuietMinutes = 0;
            if (c.HungerFloor < 0 || c.HungerFloor > 1) c.HungerFloor = 0.2;
            if (c.ModelPickDailyCap < 0) c.ModelPickDailyCap = 0;
        }
    }

    public enum ActKind { Work, Study, Play }

    /// <summary>
    /// 谁让她开始这件活的：她自己（本地挑、模型挑）、她想去而他点了头（聊天里让她去的也算）、照排好的日程（没人当场点头，也要套餐）、
    /// 别处（他从 VPet 菜单点的）。
    /// </summary>
    public enum ActSource { Self, Model, Agreed, Planned, Other }

    /// <summary>一件能做的活（VPet 的 Work 由插件层放进 Tag）。</summary>
    public sealed class ActOption
    {
        public ActKind Kind;
        public string Name;
        public int LevelLimit;
        public int Minutes;
        public object Tag;
    }

    /// <summary>采样时的桌宠情况（插件层在 UI 线程上取）。</summary>
    public struct SelfCareEnv
    {
        /// <summary>WorkingState：Nomal / Work / Sleep / Travel / Empty。</summary>
        public string PetState;
        /// <summary>IGameSave.ModeType：Happy / Nomal / PoorCondition / Ill。</summary>
        public string Mode;
        public bool Night;
        /// <summary>别的自理 mod 在加载（它的程序集名）：它挑，我们只播报。null = 没有。</summary>
        public string YieldingTo;
        /// <summary>VPet 自己的日程表开着：照日程来，两件之间的休息也不插队。</summary>
        public bool ScheduleOn;
        /// <summary>分时段设置里，时段内不自动安排活动。</summary>
        public bool HoursOff;
        public double FoodRatio, DrinkRatio;
    }

    public sealed class SelfCareDecision
    {
        public bool Pick;
        /// <summary>不挑的原因变了才给一句日志；null 表示不用记。</summary>
        public string Log;
    }

    /// <summary>
    /// 自理：她闲着时自己找事做（纯逻辑，时间和桌宠情况由外面喂）。
    ///   闲着（Nomal）先歇一段随机时间 → 到点挑一件。夜里、生病、饿/渴、他刚说过话、SelfCare 插件还在 → 不挑。
    ///   挑：心情低 → 玩耍；否则工作/学习各半；只挑等级够的；一件都没有就不挑（不死循环）。
    ///   开工失败 → 退避 10 分钟再试。
    /// 同时记着"正在干什么、谁让干的"，给实况用。
    /// </summary>
    public sealed class SelfCareLogic
    {
        public const double FailBackoffMinutes = 10;

        private readonly object _sync = new object();
        private readonly Random _rand;
        private DateTime _lastUser = DateTime.MinValue;
        private DateTime? _idleSince;
        /// <summary>这一轮在「最短」和「最长」之间歇到哪（0~1）。记的是比例：歇到一半他改了工作频率，马上按新的算。</summary>
        private double _restRoll;
        /// <summary>这一轮已经歇过了，只等退避到点（开工没成、她说先歇着）：到点就挑，不再从头歇一整轮。</summary>
        private bool _rested;
        private DateTime _backoffUntil = DateTime.MinValue;
        private string _lastReason;
        private string _modelDay;
        private int _modelCount;

        private ActSource? _pendingSource;
        private string _curName;
        private ActKind? _curKind;
        private int _curMinutes;
        private DateTime _curStart;
        private ActSource _curSource;

        public SelfCareLogic(Random rand = null) { _rand = rand ?? new Random(); }

        public int ModelPicksToday { get { lock (_sync) return _modelCount; } }

        public void NoteUserSpoke(DateTime at) { lock (_sync) if (at > _lastUser || _lastUser - at >= TimeSpan.FromMinutes(1)) _lastUser = at; }

        public SelfCareDecision Tick(SelfCareConfig cfg, DateTime now, SelfCareEnv env)
        {
            lock (_sync)
            {
                string why = WhyNot(cfg, now, env);
                if (why == null) { _lastReason = null; return new SelfCareDecision { Pick = true }; }
                if (why.Length == 0) return new SelfCareDecision();   // 正常等待，不记日志
                if (why == _lastReason) return new SelfCareDecision();
                _lastReason = why;
                return new SelfCareDecision { Log = "暂不挑活（" + why + "）" };
            }
        }

        /// <summary>null = 该挑了；"" = 安静等着；其他 = 值得记一笔的原因。</summary>
        private string WhyNot(SelfCareConfig cfg, DateTime now, SelfCareEnv env)
        {
            if (!cfg.Enabled) return "设置里关着";
            if (env.HoursOff) return "分时段设置：时段内不自动安排活动";
            if (!string.IsNullOrEmpty(env.YieldingTo)) return $"别的自理 mod（{env.YieldingTo}）在加载，交给它挑";
            if (env.ScheduleOn) return "VPet 的日程表开着，照日程来";
            if (env.PetState != "Nomal") { _idleSince = null; _rested = false; return ""; }
            if (env.Mode == "Ill") return "生病了";
            if (env.Night) return "夜里";
            if (env.FoodRatio < cfg.HungerFloor) return "饿了";
            if (env.DrinkRatio < cfg.HungerFloor) return "渴了";

            if (_idleSince == null)
            {
                _idleSince = now;
                _restRoll = _rand.NextDouble();
            }
            if (Later.Within(_lastUser, now, TimeSpan.FromMinutes(cfg.UserQuietMinutes))) return "";
            if (!Later.Due(_backoffUntil, now, Math.Max(FailBackoffMinutes, cfg.ModelRestMinutes) + 1)) return "";
            double rest = cfg.RestMinMinutes + _restRoll * (cfg.RestMaxMinutes - cfg.RestMinMinutes);
            if (!_rested && Later.Within(_idleSince.Value, now, TimeSpan.FromMinutes(rest))) return "";
            return null;
        }

        /// <summary>挑过了（自己挑的，或者交给模型去挑了）：重新开始歇。没挑成（开工失败、请求没回来、作废了）只退避 10 分钟就再试。</summary>
        public void NotePicked(DateTime now, bool ok)
        {
            lock (_sync)
            {
                _idleSince = null;
                _rested = !ok;
                if (!ok) _backoffUntil = now.AddMinutes(FailBackoffMinutes);
            }
        }

        private int _modelRests;

        /// <summary>交给模型后她连续说歇着的次数；到了 cfg.MaxModelRests，下次就本地挑（她再懒也得动一动，也省 API）。</summary>
        public bool PreferLocal(SelfCareConfig cfg) { lock (_sync) return _modelRests >= Math.Max(1, cfg.MaxModelRests); }

        /// <summary>这次是本地挑的 / 她自己开了活：连续歇着的计数清零。</summary>
        public void ResetRests() { lock (_sync) _modelRests = 0; }

        /// <summary>她自己决定先歇着：这么多分钟内不再挑（本地和模型都不挑），到点就挑，不另外再歇一轮。</summary>
        public void RestFor(DateTime now, double minutes)
        {
            lock (_sync)
            {
                _modelRests++;
                var until = now.AddMinutes(Math.Max(0, minutes));
                if (until > _backoffUntil) _backoffUntil = until;
                _idleSince = null;
                _rested = true;
            }
        }

        /// <summary>这次要不要交给模型挑（按天的上限 + 概率）。只是掷骰子，不占次数：真发请求前再 <see cref="UseModel"/>。</summary>
        public bool WantModel(SelfCareConfig cfg, DateTime now)
        {
            lock (_sync)
            {
                RollDay(now);
                if (cfg.ModelPickChance <= 0 || _modelCount >= cfg.ModelPickDailyCap) return false;
                return cfg.ModelPickChance >= 1 || _rand.NextDouble() < cfg.ModelPickChance;
            }
        }

        /// <summary>真要发挑活请求了：占掉今天的一次（还有余量才占，返回占没占上）。</summary>
        public bool UseModel(SelfCareConfig cfg, DateTime now, bool byUser = false)
        {
            lock (_sync)
            {
                RollDay(now);
                if ((!byUser && (cfg.HoursOff || cfg.ModelPickChance <= 0)) || _modelCount >= cfg.ModelPickDailyCap) return false;
                _modelCount++;
                return true;
            }
        }

        /// <summary>今天问过她几次（存盘用：重启后接着算，不会又多出一天的次数）。</summary>
        public (string day, int count) ModelUse { get { lock (_sync) return (_modelDay ?? "", _modelCount); } }

        public void RestoreModelUse(string day, int count)
        {
            lock (_sync) { _modelDay = day; _modelCount = Math.Max(0, count); }
        }

        private void RollDay(DateTime now)
        {
            string day = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (day != _modelDay) { _modelDay = day; _modelCount = 0; }
        }

        /// <summary>他好一会儿没说话了（刚说完话那几分钟不跑开）。</summary>
        public bool Quiet(SelfCareConfig cfg, DateTime now) { lock (_sync) return !Later.Within(_lastUser, now, TimeSpan.FromMinutes(cfg.UserQuietMinutes)); }

        /// <summary>
        /// 挑活请求回来、真开工前再看一眼：设置还开着、这期间他没开口（他说完话 n 分钟内不跑开的规矩照样算）。
        /// 请求在路上时他来说话、或者把自理关了，这次挑的就作废。
        /// </summary>
        public bool StillWanted(SelfCareConfig cfg, DateTime askedAt, DateTime now, bool byUser = false)
        {
            lock (_sync)
            {
                if (!cfg.Enabled || (!byUser && cfg.HoursOff)) return false;
                if (_lastUser > askedAt && _lastUser <= now) return false;
                return !Later.Within(_lastUser, now, TimeSpan.FromMinutes(cfg.UserQuietMinutes));
            }
        }

        /// <summary>
        /// 按心情挑一件：心情低于 playBelow 去玩，否则工作、学习各一半；想学、又没有能去学的，就随手画画、翻资料（<see cref="Hobbies"/>）。
        /// 等级够的一件都没有就返回 null。
        /// </summary>
        public static ActOption Choose(IReadOnlyList<ActOption> options, int level, double feelingRatio, double playBelow, Random rand)
        {
            var eligible = (options ?? Array.Empty<ActOption>()).Where(o => o != null && o.LevelLimit <= level).ToList();
            if (eligible.Count == 0) return null;
            ActKind want = feelingRatio < playBelow ? ActKind.Play : (rand.Next(2) == 0 ? ActKind.Work : ActKind.Study);
            var pool = eligible.Where(o => o.Kind == want).ToList();
            if (pool.Count == 0 && want == ActKind.Study) pool = eligible.Where(o => Hobbies.Is(o.Name)).ToList();
            if (pool.Count == 0) pool = eligible;
            return pool[rand.Next(pool.Count)];
        }

        /// <summary>离日程上的下一件还有 minutes 分钟：来得及干完的才留下。没有下一件（null）就都留下。</summary>
        public static List<ActOption> Before(IEnumerable<ActOption> options, double? minutes) =>
            options.Where(o => o != null && (minutes is not double m || o.Minutes <= m)).ToList();

        /// <summary>自动倍率：min(4000, 等级) / (档位 + 10)，至少 1；等级不到档位就是 1。</summary>
        public static int Multiplier(int level, int levelLimit)
        {
            if (level < levelLimit) return 1;
            return Math.Max(1, Math.Min(4000, level) / (levelLimit + 10));
        }

        /// <summary>按名字找活：先全等，再包含；一句话里有好几个名字就取最长的（「写代码LV10」不当成「写代码」）。</summary>
        /// <summary>搭配 mod「歌舞应援」带的那件活。</summary>
        public const string CheerWork = "\\应援/";

        /// <summary>
        /// 他在放歌、她闲着：有「\应援/」这件活（歌舞应援开着才有）、等级够、设置开着，就挑它；否则 null（照常挑）。
        /// </summary>
        public static ActOption MusicPick(IReadOnlyList<ActOption> options, int level, bool musicOn, SelfCareConfig cfg)
        {
            if (!musicOn || cfg == null || !cfg.CheerWithMusic) return null;
            var o = Find(options, CheerWork);
            return o != null && o.LevelLimit <= level ? o : null;
        }

        public static ActOption Find(IReadOnlyList<ActOption> options, string name, ActKind? kind = null)
        {
            if (string.IsNullOrWhiteSpace(name) || options == null) return null;
            string n = name.Trim();
            var pool = options.Where(o => o != null && (kind == null || o.Kind == kind)).ToList();
            return pool.FirstOrDefault(o => string.Equals(o.Name, n, StringComparison.OrdinalIgnoreCase))
                ?? pool.FirstOrDefault(o => o.Name != null && o.Name.Contains(n, StringComparison.OrdinalIgnoreCase))
                ?? pool.Where(o => !string.IsNullOrEmpty(o.Name) && n.Contains(o.Name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(o => o.Name.Length).FirstOrDefault();
        }

        // ---------------- 正在干什么 ----------------

        /// <summary>马上要调 StartWork 了，告诉记账的这件是谁挑的（开工事件里取走）。</summary>
        public void SetPendingSource(ActSource src) { lock (_sync) _pendingSource = src; }
        public void ClearPendingSource() { lock (_sync) _pendingSource = null; }

        public void OnWorkStart(string name, ActKind? kind, int minutes, DateTime now)
        {
            lock (_sync)
            {
                _curName = name;
                _curKind = kind;
                _curMinutes = minutes;
                _curStart = now;
                _curSource = _pendingSource ?? ActSource.Other;
                _pendingSource = null;
            }
        }

        public void OnWorkEnd() { lock (_sync) { _curName = null; _idleSince = null; _rested = false; } }

        /// <summary>手上这件活是她自己挑的（自理本地挑或她自己开的），不是他让干的。夜里到点就该停下去睡。</summary>
        public bool OwnActivity { get { lock (_sync) return _curName != null && _curSource != ActSource.Other; } }

        /// <summary>正要开、刚开的这件是不是她自己挑的。开工事件里用：那会儿还不一定轮到 <see cref="OnWorkStart"/> 记上。</summary>
        public bool OwnStart { get { lock (_sync) return _pendingSource is { } p ? p != ActSource.Other : _curName != null && _curSource != ActSource.Other; } }

        /// <summary>正要开、刚开的这件是不是没人点头、也不在日程上，她自己就去了的。</summary>
        public bool AloneStart { get { lock (_sync) return (_pendingSource ?? (_curName != null ? _curSource : ActSource.Other)) is ActSource.Self or ActSource.Model; } }

        /// <summary>手上这件是她自己跑去干的工作、学习，不是他点头的：按套餐抽成。</summary>
        public bool OnOwnAccord { get { lock (_sync) return _curName != null && Automatic(_curSource) && _curKind is ActKind.Work or ActKind.Study; } }

        /// <summary>没人点头、她自己就开了的。</summary>
        public static bool Automatic(ActSource s) => s is ActSource.Self or ActSource.Model or ActSource.Planned;

        /// <summary>实况片段，例：「你正在学：学书法（自己想做的，大概还要 12 分钟）」。没在干活返回 null。写成她在做的事，别写得像后台任务（开的、还剩）。</summary>
        public string Fragment(DateTime now, bool working)
        {
            lock (_sync)
            {
                if (!working || _curName == null) return null;
                string verb = _curKind switch { ActKind.Work => "忙", ActKind.Study => "学", ActKind.Play => "玩", _ => "做" };
                var sb = new StringBuilder("你正在").Append(verb).Append('：').Append(_curName).Append('（');
                sb.Append(_curSource switch
                {
                    ActSource.Self => "自己想做的",
                    ActSource.Model => "自己想做的",
                    ActSource.Agreed => "他点了头的",
                    ActSource.Planned => "照排好的日程",
                    _ => "不是你挑的",
                });
                if (_curMinutes > 0)
                {
                    double left = _curMinutes - (now - _curStart).TotalMinutes;
                    sb.Append(left >= 1 ? $"，大概还要 {Math.Ceiling(left):0} 分钟" : "，快做完了");
                }
                return sb.Append('）').ToString();
            }
        }

        public static string KindName(ActKind k) => k switch { ActKind.Work => "工作", ActKind.Study => "学习", _ => "玩耍" };

        public static bool TryParseKind(string s, out ActKind kind)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "work": case "工作": kind = ActKind.Work; return true;
                case "study": case "学习": kind = ActKind.Study; return true;
                case "play": case "玩耍": case "玩": kind = ActKind.Play; return true;
                default: kind = ActKind.Work; return false;
            }
        }

        /// <summary>按类别列出能做的活：「工作：送外卖(30分)、…」，每类最多 maxPerKind 个。</summary>
        public static string ListText(IReadOnlyList<ActOption> options, int level, ActKind? only = null, int maxPerKind = 12)
        {
            var sb = new StringBuilder();
            foreach (ActKind k in new[] { ActKind.Work, ActKind.Study, ActKind.Play })
            {
                if (only != null && only != k) continue;
                var names = (options ?? Array.Empty<ActOption>())
                    .Where(o => o != null && o.Kind == k && o.LevelLimit <= level)
                    .Take(maxPerKind).Select(o => o.Minutes > 0 ? $"{o.Name}({o.Minutes}分)" : o.Name).ToList();
                if (names.Count == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(KindName(k)).Append('：').Append(string.Join("、", names));
            }
            return sb.Length == 0 ? "（等级够的活一件都没有）" : sb.ToString();
        }

        /// <summary>
        /// 挑活请求的 system：越短越好（这件事不显眼，不值得带人设和聊天）。
        /// 不给工具，只让她回一个活动名或「歇」——省掉工具定义和工具调用的那几百 token。
        /// 能做的活只随等级变，放这里。
        /// </summary>
        public static string SilentSystem(IReadOnlyList<ActOption> options, int level)
            => $"你是桌宠{Who.Name}，闲着，挑一件现在想干的活：心情差多去玩，心情好多学习工作。只回活动名；想歇就回「歇」。\n" + ListText(options, level);

        /// <summary>每次变的只有时间和心情。</summary>
        public static string ModelPrompt(DateTime now, double feelingRatio) => $"{now:HH:mm}，心情 {feelingRatio * 100:0}%";

        /// <summary>从回复里认出她挑的活；回「歇」、认不出都返回 null。</summary>
        public static ActOption ParsePick(IReadOnlyList<ActOption> options, int level, string reply)
        {
            string r = (reply ?? "").Trim().Trim('「', '」', '。', '"', ' ');
            if (r.Length == 0 || r.StartsWith("歇")) return null;
            var usable = (options ?? Array.Empty<ActOption>()).Where(o => o != null && o.LevelLimit <= level).ToList();
            // 先整句找（「去学书法吧」→ 学书法）；再去掉符号比（「\应援/」她常回成「/应援/」）
            static string Bare(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", @"[\p{P}\p{S}\s]+", "");
            string rb = Bare(r);
            return Find(usable, r)
                ?? usable.Where(o => Bare(o.Name).Length > 0 && rb.Contains(Bare(o.Name))).OrderByDescending(o => Bare(o.Name).Length).FirstOrDefault();
        }
    }
}
