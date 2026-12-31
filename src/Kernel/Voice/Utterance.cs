#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Kernel.World;

namespace LolisChat.Kernel.Voice
{
    /// <summary>候选的优先级（数越大越先说）。</summary>
    public static class VoicePriority
    {
        /// <summary>自己嘀咕。</summary>
        public const int Mutter = 10;
        /// <summary>主动搭话、出委托这类平常的话。</summary>
        public const int Normal = 50;
        /// <summary>报喜、举作品这类有时效、他会想看的。</summary>
        public const int High = 80;
        /// <summary>线路提示、睡前那句：不等全局间隔。</summary>
        public const int Urgent = 100;
    }

    /// <summary>
    /// 她要说出口的一句（仲裁选中后由 compose 生成）：文字、表情、可选的附件（图片或卡片）、
    /// 以及要不要在对话历史里留一条记录（HistoryStub 是给模型看的那句「［系统·…｜…］」）。
    /// </summary>
    public sealed class SpokenLine
    {
        public SpokenLine(string text) { Text = text; }

        public string Text { get; }
        /// <summary>表情标签（「闪亮」「害羞」……），没有为 null。</summary>
        public string? Mood { get; init; }
        /// <summary>那个动作刚做过也照做（睡前打哈欠）；平时五分钟内不重样，改成张嘴说话。</summary>
        public bool Again { get; init; }
        /// <summary>话后面带的那张表情图的名字：他没开着聊天页时，在她头边冒出来（桌面表情开着才有）。</summary>
        public string? Pic { get; init; }
        /// <summary>气泡里带的图。</summary>
        public string? ImagePath { get; init; }
        /// <summary>气泡里带的卡片（研究笔记这类）：标题、预览、点开打开的文件。</summary>
        public (string title, string preview, string file)? Card { get; init; }
        /// <summary>要补进对话历史的那条（给模型看的系统说明）；null = 不进历史。有 <see cref="Receipt"/> 的，气泡画出来了才补。</summary>
        public string? HistoryStub { get; init; }
        /// <summary>补进历史时用的实况行（生成这句话时用的那一行）；null = 说的时候现拍。</summary>
        public string? HistoryState { get; init; }
        /// <summary>补不进历史（他正好在说话）就不冒气泡，免得顶掉他那边的气泡（嘀咕用）。</summary>
        public bool RequireHistory { get; init; }
        /// <summary>半梦半醒嘟囔的（她睡着时自己冒出来的），不是在跟他说话：摆的样子不一样。</summary>
        public bool Murmur { get; init; }
        /// <summary>记账、日志用的来源标签。</summary>
        public string? Tag { get; init; }
        /// <summary>
        /// 这句生成完之后的结局（仲裁调，只调一次）：true = 说出口了；false = 没说（他开口了、想太久迟到、气泡没冒……）。
        /// 生成时已经写进对话历史的（主动搭话跑了一整轮）靠它撤回没说出口的那轮。
        /// </summary>
        public Action<bool>? Settle { get; init; }
        /// <summary>要知道气泡有没有真的显示出来时给一个（到点提醒用）；null = 不关心。只有文字的气泡才有回执，带图、带卡片的没有。</summary>
        public IShowReceipt? Receipt { get; init; }
    }

    /// <summary>
    /// 气泡的回执。<see cref="ISpeaker.Speak"/> 返回只代表交给 VPet 了：她要先收起思考动作、播说话的起手，气泡过一两秒才画，也可能没画成。
    /// 宿主在 UI 线程上调；After 最多一次。
    /// </summary>
    public interface IShowReceipt
    {
        /// <summary>
        /// 还说不说：返回 false 就不说了（等的时候取消了、已经改用卡片了、他又动手了）。问两次：
        /// 要开始播说话的起手时（last = false），和马上要出第一个字时（last = true）——中间隔着一段动画。
        /// </summary>
        bool Before(bool last);
        /// <summary>第一个字画出来了（true），或者确定没画成（false）。画出来了又返回 true：这句照 <see cref="SpokenLine.HistoryStub"/> 补进历史。</summary>
        bool After(bool shown);
    }

    /// <summary>
    /// 一个「想说话」的候选。功能模块不直接让她开口，而是把候选交给 <see cref="VoiceArbiter"/>，由仲裁挑时机。
    ///
    /// · Key 相同的候选只留最新的一个（比如同一个委托的出题，后来的替换先来的）。
    /// · compose 在被选中时才调用（这时才去调模型），返回 null 表示「算了，不说了」。
    /// · NeedsPresence：他得看得见她才说（默认要）。AllowInQuiet：安静时段也能说。AllowWhileBusy：他正在跟她说话时也能插。
    /// </summary>
    public sealed class Utterance
    {
        public Utterance(string source, Func<CancellationToken, Task<SpokenLine?>> compose)
        {
            Source = source;
            Key = source;
            Compose = compose;
        }

        /// <summary>来源（「主动搭话」「小委托」「展台」……），日志和开口统计用。</summary>
        public string Source { get; }
        /// <summary>去重用的键；默认等于来源。</summary>
        public string Key { get; init; }
        public int Priority { get; init; } = VoicePriority.Normal;
        /// <summary>最早什么时候说（null = 马上可以）。</summary>
        public DateTime? NotBefore { get; init; }
        /// <summary>过了这个时间还没说出口就作废（null = 不过期）。</summary>
        public DateTime? Expires { get; init; }
        public bool NeedsPresence { get; init; } = true;
        /// <summary>睡着时先留在队列里，醒来且未过期才开始生成。</summary>
        public bool NeedsAwake { get; init; }
        public bool AllowInQuiet { get; init; }
        public bool AllowWhileBusy { get; init; }
        /// <summary>
        /// 他要的、他定的，或者非告诉他不可的（到点提醒、他点的画、线路不通）。对话模式选了「被动应答」时只有这种说得出来，
        /// 别的排到过期作罢（<see cref="WorldSnapshot.OnlyAsked"/>）。
        /// </summary>
        public bool Asked { get; init; }
        /// <summary>他开口时作废（他自己来说话了，这句就不必了）。</summary>
        public bool DropWhenUserSpeaks { get; init; }
        /// <summary>
        /// 可以让：她还在想这句的时候来了要紧的话（<see cref="VoicePriority.Urgent"/>：到点提醒、睡前那句），等一小会儿还没想好就不说了，把位置让出来。
        /// 只给没有下文的闲话标（平常的搭话、自言自语）；报喜、出题、到点那句别标，它们作废了没人补。
        /// </summary>
        public bool Yields { get; init; }
        public Func<CancellationToken, Task<SpokenLine?>> Compose { get; }
        /// <summary>
        /// 这句还该不该说（委托撤回、过期了，开关关了……），返回 false 就作废。问两次：
        /// 轮到它、开始想之前（不该说就连请求都不发）；想完、冒气泡之前（等模型的几秒到几十秒里世界可能变了）。
        /// compose 里要花钱问模型的都得给一个，至少看一眼自己的开关（RepoTests 守着）。
        /// </summary>
        public Func<bool>? StillValid { get; init; }

        /// <summary>写 <see cref="StillValid"/> 用：开关排上以后有没有关掉。排的时候就关着的（调试命令叫她说一句）不算。</summary>
        public static Func<bool> StillOn(Func<bool> on)
        {
            bool was = on();
            return () => !was || on();
        }
        /// <summary>说出口之后回调（记状态用）。</summary>
        public Action<SpokenLine>? Spoken { get; init; }
        /// <summary>作废时回调，参数是原因。</summary>
        public Action<string>? Dropped { get; init; }

        internal DateTime Offered { get; set; }
        /// <summary>从什么时候起能说、只是被一句闲话占着位置（仲裁用）。</summary>
        internal DateTime? HeldSince { get; set; }
    }

    /// <summary>说没说出来：Shown = 气泡冒了；否则 Why 是没冒的原因（不算说过话，不进冷却）。</summary>
    public readonly struct SpeakResult
    {
        private SpeakResult(bool shown, string? why) { Shown = shown; Why = why; }
        public bool Shown { get; }
        public string? Why { get; }
        public static SpeakResult Ok => new SpeakResult(true, null);
        public static SpeakResult Skip(string why) => new SpeakResult(false, why);
    }

    /// <summary>真正让她说出来的那一层（宿主实现：VPet 气泡、动作、补进历史）。出错就抛异常。</summary>
    public interface ISpeaker
    {
        SpeakResult Speak(SpokenLine line);
    }
}
