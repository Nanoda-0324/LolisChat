using System;
using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    /// <summary>委托的种类。</summary>
    public enum QuestKind { Pat, Hold, Feed, Chat, Music, Sleep, Ask, Water, Walk }   // 只往后加（存盘里是数字）

    public sealed class Quest
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public QuestKind Kind { get; set; }
        /// <summary>今日委托（true）还是随口一句（false）。</summary>
        public bool Daily { get; set; }
        public int Target { get; set; } = 1;
        public double Progress { get; set; }
        /// <summary>投喂：Meal / Snack / Drink / Gift；早点睡：截止时刻 HH:mm。</summary>
        public string Param { get; set; }
        public DateTime IssuedAt { get; set; }
        public DateTime Deadline { get; set; }
        /// <summary>她已经把委托说出口了（没说出口的过期不罚）。</summary>
        public bool Announced { get; set; }
        public DateTime? DoneAt { get; set; }
        public bool Expired { get; set; }
        /// <summary>完成后的报喜已经说过了。</summary>
        public bool Reported { get; set; }
        /// <summary>撤回的（出错了题）：不算完成也不算过期，不奖不罚。</summary>
        public bool Withdrawn { get; set; }

        internal Quest Copy() => (Quest)MemberwiseClone();

        public bool Done => DoneAt != null;
        public bool Open => !Done && !Expired;
        /// <summary>要她自己判定（系统看不见）：聊点特别的、喝水。</summary>
        public bool Judged => Kind == QuestKind.Ask || Kind == QuestKind.Water;
        /// <summary>她管你的（为他好）：过期不掉心气。</summary>
        public bool Care => Kind == QuestKind.Water || Kind == QuestKind.Walk || Kind == QuestKind.Sleep;
    }

    /// <summary>心愿簿里的一枚贴纸：完成过的一个委托 + 她的一句评语。</summary>
    public sealed class Sticker
    {
        public string QuestId { get; set; }
        public QuestKind Kind { get; set; }
        public bool Daily { get; set; }
        public string Title { get; set; }
        public DateTime At { get; set; }
        public string Comment { get; set; }
    }

    /// <summary>贴纸攒够解锁的小约定：专属称呼 / 专属口头禅 / 小话题。他可以在心愿簿里停用。</summary>
    public sealed class Unlock
    {
        /// <summary>第几枚贴纸解锁的。</summary>
        public int At { get; set; }
        /// <summary>nickname / catchphrase / topic。</summary>
        public string Kind { get; set; }
        public string Text { get; set; }
        public DateTime When { get; set; }
        public bool Off { get; set; }

        public static string Label(string kind) => kind switch
        {
            "nickname" => "专属称呼",
            "catchphrase" => "专属口头禅",
            "topic" => "小话题",
            _ => kind,
        };
    }

    /// <summary>心愿簿里的一个里程碑。</summary>
    public sealed class Milestone
    {
        public string Name { get; set; }
        public bool Reached { get; set; }
        /// <summary>悬停提示：怎么达成 / 解锁了什么。</summary>
        public string Tip { get; set; }
    }

    /// <summary>她写给他的小纸条。</summary>
    public sealed class QuestNote
    {
        public DateTime At { get; set; }
        public string Reason { get; set; }
        public string Text { get; set; }
        /// <summary>他在纸条下面回的一句（交换日记）；没回是 null。</summary>
        public string Reply { get; set; }
        public DateTime? ReplyAt { get; set; }
        /// <summary>她读到他的回信了（第二天读到）。</summary>
        public bool ReplyRead { get; set; }
    }

    /// <summary>存盘的状态（quest_state.json）。</summary>
    public sealed class QuestState
    {
        // 完成委托只改还在手上的题、连续天数和这几张表，纸条和历史正文不用跟着抄。
        internal QuestState BeforeDone()
        {
            var copy = (QuestState)MemberwiseClone();
            copy.Active = Active.ConvertAll(q => q.Copy());
            copy.History = new List<Quest>(History);
            copy.Stickers = new List<Sticker>(Stickers);
            copy.PendingNotes = new List<string>(PendingNotes);
            copy.PendingUnlocks = new List<int>(PendingUnlocks);
            copy.PendingGifts = new List<string>(PendingGifts);
            return copy;
        }

        public List<Quest> Active { get; set; } = new List<Quest>();
        public List<Quest> History { get; set; } = new List<Quest>();
        public string LastDailyDay { get; set; }
        public DateTime LastQuickAt { get; set; }
        public string LastSleepDay { get; set; }
        public int Streak { get; set; }
        public string StreakDay { get; set; }
        public List<QuestKind> Recent { get; set; } = new List<QuestKind>();
        /// <summary>心愿簿：完成过的委托，一个一枚贴纸（不随历史裁掉）。</summary>
        public List<Sticker> Stickers { get; set; }
        public List<QuestNote> Notes { get; set; } = new List<QuestNote>();
        /// <summary>该写还没写的小纸条（写的原因）；他在电脑前时她再写。</summary>
        public List<string> PendingNotes { get; set; } = new List<string>();
        public List<Unlock> Unlocks { get; set; } = new List<Unlock>();
        /// <summary>攒够了、还没想好内容的解锁（第几枚贴纸）。</summary>
        public List<int> PendingUnlocks { get; set; } = new List<int>();
        /// <summary>该画的谢礼（原因）。</summary>
        public List<string> PendingGifts { get; set; } = new List<string>();
        /// <summary>今日委托最长连续几天。</summary>
        public int BestStreak { get; set; }
    }
}
