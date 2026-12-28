#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Features.Companion
{
    /// <summary>到点要告诉他的一句（番茄钟、他让她定的提醒）。还没送达的存在 state\nudges.json。</summary>
    public sealed class Nudge
    {
        /// <summary>同一个来源的只留最新一条（番茄钟一直是「focus」，提醒是「timer:编号」）。</summary>
        public string Key { get; set; } = "";
        /// <summary>原定几点。Key 和它一起认出是哪一条。</summary>
        public DateTime At { get; set; }
        /// <summary>卡片上写的那句，也是模型没回来时说的现成话。</summary>
        public string Text { get; set; } = "";
        /// <summary>气泡已经冒过但他没看见，或者没冒成：等他看得见时用卡片补。</summary>
        public bool ForCard { get; set; }
        /// <summary>过了这时候就不补了；null = 一直留着。</summary>
        public DateTime? Until { get; set; }
    }

    /// <summary>到点要说的一句，交给 <see cref="NudgeDesk.Due"/>。</summary>
    public sealed record NudgeCall
    {
        public string Key { get; init; } = "";
        /// <summary>开口日志里的来源（「专心计时」「提醒」「日程」）。</summary>
        public string Source { get; init; } = "";
        /// <summary>对话里的标签：<see cref="NudgeBox.FocusTag"/>、<see cref="NudgeBox.TimerTag"/>、<see cref="NudgeBox.PlanTag"/>。</summary>
        public string Tag { get; init; } = "";
        /// <summary>原定几点。</summary>
        public DateTime At { get; init; }
        /// <summary>过了这时候就不用补给他看了（日程的提醒只管十二小时）；null = 一直留着。交它来的那边自己来收回。</summary>
        public DateTime? Until { get; init; }
        /// <summary>现成的那句：模型没回来就说它，卡片上写的也是它。</summary>
        public string Text { get; init; } = "";
        /// <summary>她自己没挑动作时配的。</summary>
        public string? Mood { get; init; }
        public string? HistoryStub { get; init; }
        /// <summary>请她按自己的性格写一句；不想调模型就是 null，没写成返回 null。</summary>
        public Func<CancellationToken, Task<(string text, string? mood)?>>? Line { get; init; }
        /// <summary>她写的那句、<see cref="HistoryStub"/> 还能不能用（小助手的：定下来以后开关没拨过）；不能用就只说现成的。null = 一直能用。在送达那边的锁里问，要马上回。</summary>
        public Func<bool>? Still { get; init; }

        /// <summary>只说现成的：不请她写，也不进聊天历史。</summary>
        public NudgeCall Plain() => this with { Line = null, HistoryStub = null, Still = null };
    }

    /// <summary>送到过的一条：交它来的那边（提醒本、番茄钟）没来得及划掉、重启后又交一次时，靠它认出来。</summary>
    public sealed class NudgeDone
    {
        public string Key { get; set; } = "";
        public DateTime At { get; set; }
        /// <summary>什么时候销的账（太久的清掉）。</summary>
        public DateTime When { get; set; }
    }

    public sealed class NudgeState
    {
        public List<Nudge> Items { get; set; } = new List<Nudge>();
        public List<NudgeDone> Done { get; set; } = new List<NudgeDone>();

        /// <summary>旧文件没有「送到过的」；手改坏的空项去掉。</summary>
        public static void Fix(NudgeState s)
        {
            s.Items = (s.Items ?? new List<Nudge>()).Where(n => n != null).ToList();
            s.Done = (s.Done ?? new List<NudgeDone>()).Where(d => d != null).ToList();
        }
    }

    /// <summary>
    /// 「到点一定送到」的账（纯逻辑）：没送到的留着，送到的记一笔，同一条（Key + 原定时间）交来几次都只算一条。
    /// 不靠气泡补看：那个功能能关掉，而且他在全屏里动着键鼠时它不会记。
    /// 重启时还没送达的都改用卡片补（气泡说没说过已经不知道了，补一张比再说一遍稳妥）。
    /// 不加锁、不管存盘：由 <see cref="NudgeDesk"/> 管。
    /// </summary>
    public sealed class NudgeBox
    {
        /// <summary>这几种来源的话由这里管送达，气泡补看不重复记：专心计时、他让她定的提醒、日程里写好的提醒。</summary>
        public const string FocusTag = "focus", TimerTag = "timer", PlanTag = "timetable";
        public static bool IsNudge(string? tag) => tag is FocusTag or TimerTag or PlanTag;

        /// <summary>送到过的记多久、最多几条。</summary>
        private const int DoneDays = 30, DoneMax = 200;

        private NudgeState _state;
        public NudgeBox(NudgeState? state = null) { _state = state ?? new NudgeState(); }

        public IReadOnlyList<Nudge> Items => _state.Items;

        public Nudge? Find(string key, DateTime at) => _state.Items.Find(n => n.Key == key && n.At == at);
        public bool IsDone(string key, DateTime at) => _state.Done.Exists(d => d.Key == key && d.At == at);

        /// <summary>到点了：先记下再说，说到一半 VPet 关了也丢不了。同一条已经在、或者送到过，返回 false、什么都不改。</summary>
        public bool Add(string key, DateTime at, string text, bool forCard = false, DateTime? until = null)
        {
            if (IsDone(key, at)) return false;
            // 上次记的还没送到，这次开起来情况变了（番茄钟错过太久、整个结束了）：卡片上写新的那句
            if (Find(key, at) is Nudge same && !(forCard && same.ForCard && same.Text != text)) return false;
            _state.Items.RemoveAll(n => n.Key == key);
            _state.Items.Add(new Nudge { Key = key, At = at, Text = text, ForCard = forCard, Until = until });
            return true;
        }

        /// <summary>没说成、说了他没看见：改用卡片。</summary>
        public void ToCard(string key, DateTime at) { if (Find(key, at) is Nudge n) n.ForCard = true; }

        /// <summary>送到了（或者不用送了）：拿掉，记一笔。</summary>
        public void Finish(string key, DateTime at, DateTime now)
        {
            _state.Items.RemoveAll(n => n.Key == key && n.At == at);
            if (!IsDone(key, at)) _state.Done.Add(new NudgeDone { Key = key, At = at, When = now });
            _state.Done.RemoveAll(d => (now - d.When).TotalDays > DoneDays);
            if (_state.Done.Count > DoneMax) _state.Done.RemoveRange(0, _state.Done.Count - DoneMax);
        }

        /// <summary>取消了：拿掉，不记成送到过。</summary>
        public void Remove(string key, DateTime at) => _state.Items.RemoveAll(n => n.Key == key && n.At == at);

        /// <summary>启动时：没送达的都改用卡片补。返回有几条。</summary>
        public int Restart()
        {
            foreach (var n in _state.Items) n.ForCard = true;
            return _state.Items.Count;
        }

        /// <summary>
        /// 启动时没读到文件、现在读到了：文件里的是上次留下的，改用卡片补；这次开着以后的（在等气泡的、送到过的、取消了的）以现在为准。
        /// 返回从文件里接回来几条要补的。
        /// </summary>
        public int Merge(NudgeState file, ICollection<string> cancelled)
        {
            var mine = _state;
            file.Items.RemoveAll(n => cancelled.Contains(n.Key) || mine.Items.Exists(x => x.Key == n.Key) || mine.Done.Exists(d => d.Key == n.Key && d.At == n.At));
            foreach (var n in file.Items) n.ForCard = true;
            int old = file.Items.Count;
            file.Items.AddRange(mine.Items);
            file.Done.AddRange(mine.Done.Where(d => !file.Done.Exists(x => x.Key == d.Key && x.At == d.At)));
            // 文件里记着送到过、这次又交来的：不再补
            file.Items.RemoveAll(n => file.Done.Exists(d => d.Key == n.Key && d.At == n.At));
            _state = file;
            return old;
        }

        /// <summary>该用卡片补给他看的，按时间排；过了时候的不算（留着等交它来的那边收回）。</summary>
        public List<Nudge> ForCard(DateTime now) => _state.Items.Where(n => n.ForCard && InTime(n, now)).OrderBy(n => n.At).ToList();

        // 旧日程没有存期限。日程模块收回之前，先照当时的十二小时过滤。
        private static bool InTime(Nudge n, DateTime now) => n.Until is DateTime until
            ? now <= until
            : n.Key?.StartsWith(PlanTag + ":", StringComparison.Ordinal) != true || now - n.At <= TimeSpan.FromHours(12);
    }
}
