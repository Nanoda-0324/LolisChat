using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    // 委托簿的「小约定和里程碑」：贴纸攒到几枚解锁什么、解锁的小约定写进实况、心愿簿里的里程碑。类的说明在 QuestBook.cs。
    public sealed partial class QuestBook
    {
        /// <summary>贴纸攒到第几枚解锁什么（之后每 100 枚轮着来）。</summary>
        public static readonly (int at, string kind)[] UnlockPlan =
        {
            (10, "nickname"), (30, "catchphrase"), (60, "topic"), (100, "nickname"), (150, "catchphrase"), (200, "topic"),
        };
        public static string UnlockKindAt(int count)
        {
            foreach (var (at, kind) in UnlockPlan) if (at == count) return kind;
            if (count > 200 && count % 100 == 0) return new[] { "nickname", "catchphrase", "topic" }[(count / 100) % 3];
            return null;
        }
        /// <summary>下一个解锁点（大于 count 的）。</summary>
        public static int NextUnlockAt(int count)
        {
            foreach (var (at, _) in UnlockPlan) if (at > count) return at;
            return (count / 100 + 1) * 100;
        }
        public static readonly int[] StreakMilestones = { 3, 7, 14, 30, 100 };

        /// <summary>排一个解锁（调试用）。</summary>
        public void QueueUnlock(int at) { lock (_sync) { if (!State.PendingUnlocks.Contains(at)) State.PendingUnlocks.Add(at); SaveLocked(); } }

        /// <summary>心愿簿窗口用：小约定的副本（先解锁的在前）。</summary>
        public List<Unlock> UnlockList() { lock (_sync) return State.Unlocks.OrderBy(u => u.At).Select(u => new Unlock { At = u.At, Kind = u.Kind, Text = u.Text, When = u.When, Off = u.Off }).ToList(); }

        // ---- 解锁的小约定 ----

        /// <summary>该想的解锁：（第几枚，种类）；没有返回 null。</summary>
        public (int at, string kind)? PeekUnlock()
        {
            lock (_sync)
            {
                if (State.PendingUnlocks.Count == 0) return null;
                int at = State.PendingUnlocks[0];
                return (at, UnlockKindAt(at) ?? "topic");
            }
        }

        /// <summary>她想好了（text 为空 = 没想出来，也划掉，别反复调接口）。</summary>
        public Unlock UnlockDone(int at, string text, DateTime now)
        {
            lock (_sync)
            {
                State.PendingUnlocks.Remove(at);
                Unlock u = null;
                if (!string.IsNullOrWhiteSpace(text) && !State.Unlocks.Any(x => x.At == at))
                {
                    u = new Unlock { At = at, Kind = UnlockKindAt(at) ?? "topic", Text = text.Trim(), When = now };
                    State.Unlocks.Add(u);
                }
                return SaveDeliveryLocked() ? u : null;
            }
        }

        /// <summary>他在心愿簿里停用 / 重新启用某个小约定。</summary>
        public void SetUnlockOff(int at, bool off)
        {
            lock (_sync)
            {
                var u = State.Unlocks.FirstOrDefault(x => x.At == at);
                if (u == null || u.Off == off) return;
                u.Off = off;
                SaveLocked();
            }
        }

        /// <summary>已经有的同类小约定（让她别想重了）。</summary>
        public List<string> UnlockTexts(string kind) { lock (_sync) return State.Unlocks.Where(u => u.Kind == kind).Select(u => u.Text).ToList(); }

        /// <summary>实况里那一句：启用着的小约定，她自己会用出来。</summary>
        public string PactFragment()
        {
            List<Unlock> on;
            lock (_sync) on = State.Unlocks.Where(u => !u.Off && !string.IsNullOrWhiteSpace(u.Text)).ToList();
            if (on.Count == 0) return null;
            var parts = new List<string>();
            var nick = on.Where(u => u.Kind == "nickname").Select(u => "「" + u.Text + "」").ToList();
            if (nick.Count > 0) parts.Add("你给他起的称呼" + string.Join("、", nick));
            var cp = on.Where(u => u.Kind == "catchphrase").Select(u => "「" + u.Text + "」").ToList();
            if (cp.Count > 0) parts.Add("只对他说的口头禅" + string.Join("、", cp));
            var tp = on.Where(u => u.Kind == "topic").Select(u => "「" + u.Text + "」").ToList();
            if (tp.Count > 0) parts.Add("小话题" + string.Join("、", tp));
            return "你们之间的小约定（偶尔用上就好）：" + string.Join("；", parts);
        }

        // ---- 里程碑 ----

        /// <summary>心愿簿里的里程碑：贴纸数（各解锁点）、最长连续天数、九类都做过。</summary>
        public List<Milestone> Milestones()
        {
            lock (_sync)
            {
                int n = State.Stickers.Count;
                var list = new List<Milestone>();
                foreach (var (at, kind) in UnlockPlan.Where(u => u.at <= 100))
                {
                    var u = State.Unlocks.FirstOrDefault(x => x.At == at);
                    list.Add(new Milestone
                    {
                        Name = $"{at} 枚贴纸", Reached = n >= at,
                        Tip = u != null ? $"解锁了{Unlock.Label(u.Kind)}「{u.Text}」" : n >= at ? $"解锁{Unlock.Label(kind)}（她还在想）" : $"攒到 {at} 枚解锁{Unlock.Label(kind)}（还差 {at - n} 枚）",
                    });
                }
                foreach (int d in StreakMilestones)
                    list.Add(new Milestone { Name = $"连续 {d} 天", Reached = State.BestStreak >= d, Tip = $"今日委托连续完成 {d} 天（最长 {State.BestStreak} 天）" });
                int kinds = State.Stickers.Select(s => s.Kind).Distinct().Count();
                int all = Enum.GetValues(typeof(QuestKind)).Length;
                list.Add(new Milestone { Name = "样样都做过", Reached = kinds >= all, Tip = $"每类委托都完成过一次（{kinds}/{all}：" + string.Join("、", State.Stickers.Select(s => s.Kind).Distinct().Select(QuestText.KindName)) + "）" });
                return list;
            }
        }
    }
}
