#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    [SettingsSection("plan", "她的生活", "小计划", Summary = "早上她会给自己定一到三件事，晚上核对是否完成。", Order = 1.5)]
    public sealed class PlanConfig
    {
        [Setting("小计划", Switch = true, Hint = "她早上想好今天做什么，聊天时会提到")]
        public bool Enabled { get; set; } = true;
        [Setting("早上几点后制定", Unit = "点", Min = 4, Max = 12, Level = SettingLevel.Tune, Keywords = "早上几点后定")]
        public int MakeFromHour { get; set; } = 6;
        [Setting("晚上几点对一下", Unit = "点", Min = 17, Max = 23, Level = SettingLevel.Tune)]
        public int ReviewHour { get; set; } = 21;
        [Setting("最多几件", Min = 1, Max = 3, Level = SettingLevel.Tune)]
        public int MaxItems { get; set; } = 3;

        /// <summary>这会儿还来得及定今天的：过了早上那个点、没到晚上对账的点（夜里才开 VPet，一定完就要对账，一件都不会做成）。</summary>
        public bool TimeToMake(DateTime now) => now.Hour >= MakeFromHour && now.Hour < ReviewHour;
    }

    /// <summary>计划里的一件事是怎么算做完的。</summary>
    public enum PlanKind
    {
        /// <summary>干完一件指定的活（VPet 的工作、学习、玩耍）。</summary>
        Activity,
        /// <summary>书架上读几页。</summary>
        Read,
        /// <summary>画完一张画。</summary>
        Paint,
        /// <summary>写完一篇研究笔记。</summary>
        Research,
    }

    public sealed class PlanItem
    {
        /// <summary>她的说法：「学一会儿书法」「读两页书」「画一张画」「弄明白一个问题」。</summary>
        public string Text { get; set; } = "";
        public PlanKind Kind { get; set; }
        /// <summary>自理挑活时优先挑的那件活（画画、研究也对应一件活）；读书没有。</summary>
        public string? Activity { get; set; }
        public int Target { get; set; } = 1;
        public int Progress { get; set; }
        public bool Done => Progress >= Target;
        public DateTime? DoneAt { get; set; }
        /// <summary>画画、研究那件活干完过几回。东西一直没出来（仓库空了、接口不通）就别整天光挑它。</summary>
        public int Tries { get; set; }
    }

    /// <summary>某一天的计划（存盘）。</summary>
    public sealed class DayPlanState
    {
        /// <summary>哪一天的（yyyy-MM-dd，按早上 4 点分天）。</summary>
        public string Day { get; set; } = "";
        public List<PlanItem> Items { get; set; } = new List<PlanItem>();
        public DateTime MadeAt { get; set; }
        /// <summary>晚上对过了：一句小结。</summary>
        public string? Review { get; set; }
    }

    /// <summary>定计划时手上有什么：能干的活、书架、画画、研究。</summary>
    public sealed class PlanInputs
    {
        public IReadOnlyList<ActOption> Options { get; init; } = Array.Empty<ActOption>();
        public int Level { get; init; }
        /// <summary>书架开着、里面有书。</summary>
        public bool CanRead { get; init; }
        /// <summary>学画画时真的画，算画画的活名（「学画画」）。</summary>
        public bool CanPaint { get; init; }
        public IReadOnlyList<string> PaintWorks { get; init; } = Array.Empty<string>();
        public bool CanResearch { get; init; }
        public IReadOnlyList<string> ResearchWorks { get; init; } = Array.Empty<string>();
        /// <summary>最近两天干过的活（定计划时尽量换换口味）。</summary>
        public IReadOnlyCollection<string> Recent { get; init; } = Array.Empty<string>();
        /// <summary>他今天在日程里给她排的活：那件活先从这里挑，免得两边各排各的。</summary>
        public IReadOnlyCollection<string> Scheduled { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// 小计划：每天一早她给自己定一到三件小事（本地挑，不花钱），挑活时先照计划来，事件簿里记下做了什么就往前推，晚上对一下。
    /// 纯逻辑：定计划、认进度、挑活时的偏好、晚上的小结、实况里那一句。
    /// </summary>
    public static class DayPlanner
    {
        /// <summary>
        /// 定一到 max 件：一件活（她现在等级能干的，尽量是最近没干过的）+ 画画 / 研究 / 读书里随机一两样（开着的才算），不重样。
        /// 能干的活一件都没有、别的也都关着：返回空的。
        /// </summary>
        public static List<PlanItem> Make(PlanInputs input, int max, Random rng)
        {
            var items = new List<PlanItem>();
            max = Math.Clamp(max, 1, 3);
            var usable = input.Options.Where(o => o != null && o.LevelLimit <= input.Level && !string.IsNullOrWhiteSpace(o.Name)).ToList();
            bool IsCraft(ActOption o) => Hobbies.Is(o.Name) || input.PaintWorks.Concat(input.ResearchWorks).Any(w => w.Length > 0 && o.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
            var plain = usable.Where(o => !IsCraft(o)).ToList();
            var fresh = plain.Where(o => !input.Recent.Contains(o.Name)).ToList();
            var given = plain.Where(o => input.Scheduled.Contains(o.Name)).ToList();
            var pick = given.Count > 0 ? given : fresh.Count > 0 ? fresh : plain;
            if (pick.Count > 0)
            {
                var o = pick[rng.Next(pick.Count)];
                items.Add(new PlanItem { Kind = PlanKind.Activity, Activity = o.Name, Text = ActivityText(o) });
            }

            var extras = new List<PlanItem>();
            ActOption? Craft(string hobby, IReadOnlyList<string> works) => usable.FirstOrDefault(o => o.Name == hobby) ?? usable.FirstOrDefault(o => works.Any(w => w.Length > 0 && o.Name.Contains(w, StringComparison.OrdinalIgnoreCase)));
            if (input.CanPaint && Craft(Hobbies.Paint, input.PaintWorks) is ActOption paint) extras.Add(new PlanItem { Kind = PlanKind.Paint, Activity = paint.Name, Text = "画一张画" });
            if (input.CanResearch && Craft(Hobbies.Study, input.ResearchWorks) is ActOption research) extras.Add(new PlanItem { Kind = PlanKind.Research, Activity = research.Name, Text = "弄明白一个问题" });
            if (input.CanRead) extras.Add(new PlanItem { Kind = PlanKind.Read, Text = "读两页书", Target = 2 });
            while (items.Count < max && extras.Count > 0)
            {
                // 第二件一定要；第三件一半的日子才有（别把一天排太满）
                if (items.Count >= 2 && rng.NextDouble() < 0.5) break;
                var e = extras[rng.Next(extras.Count)];
                extras.Remove(e);
                items.Add(e);
            }
            return items;
        }

        private static string ActivityText(ActOption o) => o.Kind switch
        {
            ActKind.Study => "学一会儿" + o.Name,
            ActKind.Play => "玩一会儿" + o.Name,
            _ => "去" + o.Name,
        };

        /// <summary>一件活干完了（到时间收工的才算）：对上计划里那件就做完。返回做完的那件，没对上返回 null。</summary>
        public static PlanItem? NoteActivity(DayPlanState s, string name, DateTime at)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            foreach (var craft in s.Items.Where(i => !i.Done && Hobby(i.Kind) is { } h && (name.Contains(h, StringComparison.Ordinal) || i.Activity != null && name.Contains(i.Activity, StringComparison.OrdinalIgnoreCase)))) craft.Tries++;
            var it = s.Items.FirstOrDefault(i => i.Kind == PlanKind.Activity && !i.Done && i.Activity != null
                && (string.Equals(i.Activity, name, StringComparison.OrdinalIgnoreCase) || name.Contains(i.Activity, StringComparison.OrdinalIgnoreCase)));
            return Advance(it, at);
        }

        /// <summary>画画、研究各对应哪样不用套餐的玩耍；别的没有。</summary>
        private static string? Hobby(PlanKind kind) => kind switch { PlanKind.Paint => Hobbies.Paint, PlanKind.Research => Hobbies.Study, _ => null };

        /// <summary>画完一张、写完一篇研究笔记、读了一页书：对上的那件往前推一格。返回刚做完的那件（还没做完、没对上返回 null）。</summary>
        public static PlanItem? Note(DayPlanState s, PlanKind kind, DateTime at) =>
            Advance(s.Items.FirstOrDefault(i => i.Kind == kind && !i.Done), at);

        private static PlanItem? Advance(PlanItem? it, DateTime at)
        {
            if (it == null) return null;
            it.Progress = Math.Min(it.Target, it.Progress + 1);
            if (!it.Done) return null;
            it.DoneAt = at;
            return it;
        }

        /// <summary>自理挑活时：计划里还没做完、又对应着一件她现在能干的活，就先挑它（按计划的顺序）。</summary>
        public static ActOption? Prefer(DayPlanState? s, IReadOnlyList<ActOption> options, int level)
        {
            if (s == null) return null;
            foreach (var it in s.Items.Where(i => !i.Done && i.Activity != null && i.Tries < 2))
            {
                ActOption? Can(string? name) => options.FirstOrDefault(x => x != null && x.LevelLimit <= level && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                // 画画、研究先挑不用套餐的那样：早上定的时候写的是哪件都一样算
                var o = Can(Hobby(it.Kind)) ?? Can(it.Activity);
                if (o != null) return o;
            }
            return null;
        }

        /// <summary>晚上对一下：「小计划做完了 2 件（学一会儿书法、读两页书），画一张画没来得及。」</summary>
        public static string Review(DayPlanState s)
        {
            if (s.Items.Count == 0) return "今天没定小计划。";
            var done = s.Items.Where(i => i.Done).Select(i => i.Text).ToList();
            var left = s.Items.Where(i => !i.Done).Select(i => i.Text).ToList();
            if (left.Count == 0) return $"小计划全做完了（{string.Join("、", done)}）。";
            if (done.Count == 0) return $"小计划一件都没做成（{string.Join("、", left)}），明天再说。";
            return $"小计划做完了 {done.Count} 件（{string.Join("、", done)}），{string.Join("、", left)}没来得及。";
        }

        /// <summary>
        /// 实况里那一句：「你今天给自己定的小计划：学一会儿书法（做完了）；读两页书（读了 1 页）；画一张画」。
        /// 晚上对过了就换成那句小结。没计划返回 null。写成她自己的事，不写得像任务清单。
        /// </summary>
        public static string? Fragment(DayPlanState? s)
        {
            if (s == null || s.Items.Count == 0) return null;
            if (s.Review != null) return "你今晚对了一下今天的小计划：" + s.Review;
            var parts = s.Items.Select(i => i.Text + (i.Done ? "（做完了）" : i.Progress > 0 ? $"（读了 {i.Progress} 页）" : ""));
            return "你今天给自己定的小计划：" + string.Join("；", parts);
        }

        /// <summary>一行写完（事件簿、日志用）：「学一会儿书法、画一张画、读两页书」。</summary>
        public static string Line(DayPlanState s) => string.Join("、", s.Items.Select(i => i.Text));
    }
}
