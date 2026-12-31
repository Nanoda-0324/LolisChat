using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LolisChat.Features.Abilities;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 模块之间互相递的东西：一个模块启动时挂上（注释里写着哪个），别的模块、面板用到时来取；没启动、关着的是 null，用之前要判断。
    /// 模块之间不直接引用，都从这里走。
    /// </summary>
    public sealed partial class LolisChatPlugin
    {
        /// <summary>某一天的心气区间（最低、最高、大多时候；那天没记返回 null）。陪伴模块挂；「她的一天」和回忆册「那天」用。</summary>
        internal Func<DateTime, MoraleRange> MoraleRangeOf { get; set; }
        /// <summary>自理模块填：手上的活是不是她自己挑的；停下手上的活（UI 线程上调）。夜间睡眠用。</summary>
        internal Func<bool> OwnActivityRunning { get; set; }
        /// <summary>正要开、刚开的这件活是不是她自己挑的（自理模块挂；开工事件里用）。</summary>
        internal Func<bool> OwnActivityStarting { get; set; }
        /// <summary>这件是不是没人点头、也不在日程上，她自己就去了（自理模块挂；开工事件里用）。</summary>
        internal Func<bool> AloneActivityStarting { get; set; }
        /// <summary>自理能干的活和她现在的等级（自理模块挂；UI 线程上调）。小计划定计划用。</summary>
        internal Func<(List<ActOption> options, int level)> ActivityOptions { get; set; }
        /// <summary>所有的活（没签套餐的、等级不够的也在内）和她现在的等级（自理模块挂；UI 线程上调）。排日程时选。</summary>
        internal Func<(List<ActOption> options, int level)> AllActivities { get; set; }
        /// <summary>日程到点了：让她去做这件，没套餐就先来问他，等到有结果才回来（自理模块挂）。第二个：日程上的哪一条；第三个：还有没有这条，问到一半没了就不问了。</summary>
        internal Func<string, string, Func<bool>, Task<(Going going, string why)>> GoPlanned { get; set; }
        /// <summary>日程上的哪一条（<see cref="Features.Life.Slot.Key"/>）他点过头、还在等她腾出空。</summary>
        internal Func<string, bool> PlannedAgreed { get; set; }
        /// <summary>离日程上的下一件还有几分钟，没有是 null（日程模块挂）。自理挑活时让路用。</summary>
        internal Func<double?> NextPlanned { get; set; }
        /// <summary>她的日程：看、排、撤销（日程模块）。</summary>
        internal TimetableModule Timetable { get; set; }
        /// <summary>VPet 日程表里签了哪些套餐、她自己能去哪些（自理模块挂；UI 线程上调）。设置页用。</summary>
        internal Func<string> WorkPassStatus { get; set; }
        /// <summary>小计划：挑活时先挑计划里还没做的那件（小计划模块挂；没计划、做完了返回 null）。</summary>
        internal Func<IReadOnlyList<ActOption>, int, ActOption> PlanPrefer { get; set; }
        /// <summary>小计划还剩什么（问她挑活时带一句；没有返回 null）。</summary>
        internal Func<string> PlanHint { get; set; }
        /// <summary>今天的小计划（一件一句；还没定返回 null）。晨间小报用。</summary>
        internal Func<IReadOnlyList<string>> PlanToday { get; set; }
        /// <summary>今天的小计划和进度，一行（设置页那张卡用；没定返回 null）。</summary>
        internal Func<string> PlanStatus { get; set; }
        /// <summary>「我们听过的歌」里听得最多的几首（一起听歌模块挂；回忆册用）。</summary>
        internal Func<int, List<SongEntry>> TopSongs { get; set; }
        /// <summary>一共一起听了多少分钟的歌（一起听歌模块挂；里程碑用）。</summary>
        internal Func<double> SongMinutes { get; set; }
        /// <summary>你们之间的里程碑：到了哪几枚、下一枚还差多少（里程碑模块挂；回忆册用）。</summary>
        internal Func<IReadOnlyList<Milestone>> Milestones { get; set; }
        /// <summary>认识她的第一天（里程碑模块挂）；还不知道是 null。</summary>
        internal Func<DateTime?> FirstDay { get; set; }
        /// <summary>她梦见的（梦的是哪一天的事 → 梦的内容；没做返回 null）。晨间小报用。</summary>
        internal Func<DateTime, string> DreamOf { get; set; }
        /// <summary>今天的天气那行（早上的小报用）；没设城市、关着是 null。天气模块接上。</summary>
        internal Func<string> WeatherToday { get; set; }
        /// <summary>天气（设置页搜城市、显示状态用）。</summary>
        internal WeatherModule Weather { get; set; }
        /// <summary>等回复时的「思考」动作（表现模块建好；说话前先收尾）。</summary>
        internal ThinkPose Think { get; set; }
        /// <summary>坐着聊天、听他打字、准备睡觉时说话这些姿势（表现模块建好）。</summary>
        internal PoseTalk Pose { get; set; }
        /// <summary>番茄钟（/专心、菜单栏、设置页用）。</summary>
        internal FocusModule Focus { get; set; }
        /// <summary>到点提醒的送达（番茄钟、提醒共用）；没启动为 null。</summary>
        internal NudgeModule Nudges { get; set; }
        /// <summary>陪伴（陪写代码的调试命令让她马上说一句）。</summary>
        internal CompanionModule Companion { get; set; }
        /// <summary>陪写代码：他在不在写、这会儿能不能出声。</summary>
        internal CodemateModule Codemate { get; set; }
        /// <summary>小游戏（菜单、斜杠指令开一局）。</summary>
        internal PlayModule Play { get; set; }
        /// <summary>她的日历：今天该祝贺什么、主面板顶上摆什么（特殊日子模块）。</summary>
        internal SpecialDaysModule Days { get; set; }
        /// <summary>跨年夜（跨年模块）。</summary>
        internal NewYearModule NewYear { get; set; }
        /// <summary>那一刻她是不是为了跨年先不睡。</summary>
        internal bool StaysUp(DateTime at) => NewYear?.StaysUp(at) == true;
        /// <summary>跨年夜她陪着他熬夜，照平常那样来说话：安静时段、深夜话少都先不算。</summary>
        internal bool ChatsLate(DateTime at) => LolisChat.Features.Calendar.NewYear.Chatty(at) && StaysUp(at);
        /// <summary>挑闲时动作时当成几点：跨年夜她还精神着，照晚上的来，不犯困。</summary>
        internal int IdleHour(DateTime at) => at.Hour is >= 23 or < 6 && LolisChat.Features.Calendar.NewYear.Perky(at) && StaysUp(at) ? 22 : at.Hour;
        /// <summary>她正盯着跨年的倒数：闲时的小动作先停一停。</summary>
        internal bool CountingDown(DateTime at) => LolisChat.Features.Calendar.NewYear.AllEyes(at) && StaysUp(at);
        /// <summary>跨年零点那几分钟，小委托先不结算、不派发、不开口（跟「跨年」的开关）。</summary>
        internal bool QuestsWait(DateTime at) => LolisChat.Features.Calendar.NewYear.QuestsWait(at) && StaysUp(at);
        /// <summary>那一刻算不算她睡觉的夜里：跨年夜陪着他的时候不算。要问「她该不该在睡」都问这里。</summary>
        internal bool NightAt(DateTime at) => Settings.Night.Value.InWindow(at) && !StaysUp(at);
        /// <summary>她睡着时回绝要她起身的事。</summary>
        internal AsleepModule Asleep { get; set; }
        /// <summary>躺下之前先打个哈欠；没启动是 null。</summary>
        internal BedtimeModule Bedtime { get; set; }
        /// <summary>他摸她时她做什么（<see cref="BodyLanguageModule"/> 挂的）；没启动是 null。</summary>
        internal TouchSwap Touch { get; set; }
        /// <summary>场景感知：每分钟采到的前台场景。</summary>
        internal SceneModule Scenes { get; set; }
        /// <summary>气泡补看。</summary>
        internal BubbleReplayModule Replay { get; set; }
        /// <summary>小助手（打开东西、到点叫他；设置页用）；没启动为 null。</summary>
        internal ErrandModule Errand { get; set; }
        /// <summary>熟练度（熟练度模块挂）：这张画 / 这篇笔记他点过 ♥ 没有、点或取消 ♥、两门手艺现在在哪一档。</summary>
        internal Func<string, bool> HasHeart { get; set; }
        internal Action<string, bool> SetHeart { get; set; }
        internal Func<(Skill paint, Skill research)> Skills { get; set; }
        /// <summary>做熟了的事（成长模块挂；回忆册用）：现在会什么、一路上哪天到了哪一档；设置里关着是 null。</summary>
        internal Func<GrowthView> Growth { get; set; }
        /// <summary>某样活（<see cref="Practice.Key"/>）以后聊天里提不提。</summary>
        internal Action<string, bool> HidePractice { get; set; }
        /// <summary>她研究过的问题（见识模块挂），新旧都有；笔记文件夹里还在的才算。</summary>
        internal Func<IReadOnlyList<Lore>> Lore { get; set; }
        /// <summary>和他的默契（默契模块自己挂上）。</summary>
        internal RapportModule Rapport { get; set; }
        internal Func<bool> StopActivity { get; set; }
        /// <summary>设置页「试画一张」（画画模块挂上）：按给的配置和密钥出一张图，返回路径。</summary>
        internal Func<PaintConfig, string, Task<string>> TestPaint { get; set; }
        /// <summary>聊天记录窗口顶上那行：开口欲、心气、心情、他在不在（主动搭话模块挂上）。</summary>
        internal Func<string> CompanionStatus { get; set; }
        /// <summary>脚边状态条上的小标签（画画、书架、心愿单各挂一个；没事可显示就返回 null）。只在 Start 阶段添加。</summary>
        internal List<Func<StatusPill>> StatusPills { get; } = new List<Func<StatusPill>>();
        /// <summary>她开口了但 VPet 不会播说话动作（在忙、或没动作可播）：表现模块挂上，头顶冒个小表情。参数是表情标签（可能为 null）。UI 线程上调。</summary>
        internal Action<string> BusyEmote { get; set; }
        /// <summary>聊天页「委托与心愿」里她的心愿（心愿单模块挂；没有心愿返回 null）。</summary>
        internal Func<LolisChat.Features.Bond.TodayRow> WishToday { get; set; }
        /// <summary>聊天页「委托与心愿」里今天的委托（委托模块挂；委托关着返回 null）。</summary>
        internal Func<IReadOnlyList<LolisChat.Features.Bond.TodayRow>> QuestsToday { get; set; }
        /// <summary>书架上在读的：（书的文件，第几页，0 起）；书架关着或空的返回 (null, -1)（书架模块挂）。</summary>
        internal Func<(string file, int page)> CurrentBook { get; set; }
        /// <summary>手艺台（手艺模块建，画画、研究在上面登记）。</summary>
        internal CraftBench Crafts { get; set; }
        /// <summary>设置页「看参考图，写风格提示词」（画画模块挂）：返回（成没成，模板或原因）。</summary>
        internal Func<Task<(bool ok, string text)>> WritePaintStyle { get; set; }
        /// <summary>正在写、或写好了还没放进编辑器的斜杠指令，换页取回时不再问一次。</summary>
        internal Task<LolisChat.Kernel.Muse.MuseReply> SlashWriting { get; set; }
        /// <summary>看图工具（画画看参考图用）。</summary>
        internal SeeImageTool Vision => _see;
        /// <summary>画一张谢礼（画画模块挂）：参数是画什么，返回一句结果。后台去画，画好举给他看。</summary>
        internal Func<string, string> PaintGift { get; set; }
        /// <summary>设置页「学画画」卡片的状态提示（当前不能出图的原因或上次失败原因；正常返回 null）。</summary>
        internal Func<string> PaintStatus { get; set; }
        /// <summary>画的仓库还剩几张；从头再用一遍（画画模块挂）。</summary>
        internal Func<string> StockStatus { get; set; }
        internal Action StockAgain { get; set; }
    }
}
