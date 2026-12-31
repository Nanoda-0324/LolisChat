#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Features.Calendar;
using LolisChat.Features.Expression;
using Box = LolisChat.Features.Expression.BubblePlace.Box;

/// <summary>零点那一场烟花：几朵、开在哪、怎么走、什么时候才放。全屏、睡着、关了特效不放在 PluginRig festive 烟花 里看。</summary>
internal static partial class Program
{
    private static void FireworkTests()
    {
        Console.WriteLine("[零点烟花] 十几秒一场，两边和头顶上，不碰她");
        var roll = new Random(7);
        // 她 250 大时头在这儿；屏幕够宽
        Box head = new Box(79.5, 8, 94.5, 89), screen = new Box(-900, -700, 1920, 1040);
        var sky = Firework.Sky(head, screen);
        var shows = Enumerable.Range(0, 60).Select(_ => Firework.Show(head, sky, above: true, roll)).ToList();
        Check(shows.All(s => s.Count is >= 23 and <= 26), "一场二十几朵", string.Join(" ", shows.Select(s => s.Count).Distinct()));
        Check(shows.All(s => s[0].Wait == 0 && s[1].Wait == 0 && Math.Abs(s[0].X + s[1].X - head.CenterX * 2) < 0.01 && s.Zip(s.Skip(1)).All(p => p.Second.Opens - p.First.Opens is > -0.25 and < 1.3)), "零点当场升起一对大的，后面一朵接一朵，中间不冷场");
        var ends = shows.Select(s => s.Max(b => b.Opens + b.Seconds)).ToList();
        Check(ends.All(e => e is > 13.5 and < 17), "十五秒上下散完", $"{ends.Min():0.0}~{ends.Max():0.0} 秒");
        Check(shows.All(s => s.Count(b => b.Opens > 9.5) >= s.Count(b => b.Opens < 4.5)), "最后一波最热闹");
        Check(shows.All(s => s.Where(b => b.Opens > 9.5).Average(b => b.X - head.CenterX) is > -130 and < 130), "压轴左右差不多，不挤在一边");

        var dots = shows.Take(6).SelectMany(s => s).SelectMany(b => b.Grains.SelectMany(g => Enumerable.Range(0, 26).Select(i => (b, d: Firework.At(b, g, i / 25.0))))).ToList();
        bool Clear(Box h, (Firework.Bloom b, Firework.Dot d) p) => p.d.Opacity < 0.02 || Math.Abs(p.b.X + p.d.X - h.CenterX) - p.d.Size > h.W || p.b.Y + p.d.Y + p.d.Size < h.Y;
        bool Within(Box s, (Firework.Bloom b, Firework.Dot d) p) => p.d.Opacity < 0.02 || p.b.X + p.d.X >= s.X && p.b.X + p.d.X <= s.Right && p.b.Y + p.d.Y >= s.Y && p.b.Y + p.d.Y <= s.Bottom;
        Check(dots.All(p => Clear(head, p)), "每一粒从头到尾都不碰她的脸和身子");
        Check(dots.All(p => Within(sky, p)), "每一粒都在画得到的地方，不会被切掉");
        Check(dots.All(p => p.d.Opacity is >= 0 and <= 1 && p.d.Size is > 1 and < 14) && shows[0].All(b => b.Grains.Count <= 180 && b.Grains.All(g => Firework.At(b, g, 0).Opacity == 0 && Firework.At(b, g, 1).Opacity < 1e-9)), "从没到有，再淡到没有；一粒粒都小");
        Check(shows[0].All(b => Enumerable.Range(0, 51).Select(i => b.Grains.Average(g => Firework.At(b, g, i / 50.0).Y)).Last() is var end && end > 0 && end < b.Radius * 0.6), "炸开以后慢慢往下垂一点");

        // 升空：一点光拖着尾巴从底下往上，到顶正好是花心
        static IEnumerable<(Firework.Bloom b, Firework.Dot d)> Rise(Firework.Bloom b) => Enumerable.Range(0, 61).SelectMany(t => Enumerable.Range(0, Firework.Tail + 1).Select(i => (b, Firework.Streak(b, (b.Lift + Firework.TailSeconds) * t / 60, i))));
        var rises = shows.SelectMany(s => s).ToList();
        Check(rises.All(b => b.Lift is >= 0.7 and <= 1.5 && b.FromY - b.Y > head.W * 0.8) && rises.Select(b => Math.Round(b.Lift, 2)).Distinct().Count() > 20, "每一朵都先升上去，一秒上下，快慢各不一样", $"{rises.Min(b => b.Lift):0.00}~{rises.Max(b => b.Lift):0.00} 秒，最短升 {rises.Min(b => b.FromY - b.Y):0}");
        Check(rises.All(b => { var way = Enumerable.Range(0, 21).Select(i => Firework.Streak(b, b.Lift * i / 20, 0)).ToList(); return way.Zip(way.Skip(1)).All(w => w.Second.Y < w.First.Y) && Math.Abs(way[^1].X) < 0.01 && Math.Abs(way[^1].Y) < 0.01; }), "一路往上，到顶就是花心");
        Check(rises.All(b => { var tail = Enumerable.Range(0, Firework.Tail + 1).Select(i => Firework.Streak(b, b.Lift * 0.9, i)).Where(d => d.Opacity > 0).ToList(); return tail.Count > 10 && tail.Zip(tail.Skip(1)).All(d => d.Second.Y > d.First.Y && d.Second.Size < d.First.Size && d.Second.Opacity < d.First.Opacity); }), "尾巴拖在下面，越远越细越淡");
        Check(shows.Take(20).SelectMany(s => s).SelectMany(Rise).All(p => Clear(head, p) && Within(sky, p)), "升空那道光也不从她脸和身上划过");
        Check(rises.All(b => Firework.Streak(b, b.Lift * 0.03, 0).Opacity < 0.15 && Firework.Streak(b, b.Lift * 0.5, 0).Opacity == 1 && Firework.Streak(b, b.Lift, 0).Opacity < 0.3), "低处淡淡亮起，到顶暗一下");
        Check(rises.Take(60).All(b => { double Far(double p) => b.Grains.Where(g => g.Born == 0).Select(g => Firework.At(b, g, p)).Max(d => Math.Sqrt(d.X * d.X + d.Y * d.Y)) / b.Radius; return Far(0) < 0.06 && Far(0.1) > 0.6 && Far(0.35) > 0.9; }), "从一个点猛地炸开，到了大小就停住");
        Check(rises.All(b => Firework.Streak(b, b.Lift + Firework.TailSeconds + 0.01, Firework.Tail).Opacity == 0), "炸开后尾巴就没了");

        // 大小跟着她，太大收住；贴着屏幕边、顶着屏幕上沿、头顶有气泡
        var large = new Box(160, 16, 189, 178);
        var big = Firework.Show(large, Firework.Sky(large, screen), true, roll);
        Check(big.Count >= 20 && big.All(b => b.Radius <= Firework.BiggestHead * 1.6), "她放大一倍：照样一场，不跟着变得太大", $"{big.Count} 朵，最大 {big.Max(b => b.Radius):0}");
        Box right = new Box(-1700, -700, 1920, 1040), corner = Firework.Sky(head, right);
        var edge = Firework.Show(head, corner, true, roll);
        Check(edge.Count >= 15 && edge.SelectMany(b => b.Grains.Select(g => (b, d: Firework.At(b, g, 0.5))).Concat(Rise(b))).All(p => Clear(head, p) && Within(corner, p)), "她贴着屏幕右边：开在左边和头顶，不出屏幕、不挤到她身上", edge.Count.ToString());
        var under = Firework.Sky(head, new Box(-900, 0, 1920, 1040));
        var low = Firework.Show(head, under, true, roll);
        Check(low.Count > 0 && low.All(b => b.Y - b.Radius >= 0 && Math.Abs(b.X - head.CenterX) - b.Radius > head.W) && low.SelectMany(Rise).All(p => Clear(head, p)), "她顶着屏幕上沿：只开在两边，不切掉", $"{low.Count} 朵");
        var talk = Enumerable.Range(0, 20).SelectMany(_ => Firework.Show(head, sky, above: false, roll)).ToList();
        Check(talk.Count > 0 && talk.All(b => Math.Abs(b.X - head.CenterX) - b.Radius > head.W), "气泡摆在头顶时：头顶正上方不开");
        Check(Firework.Show(head, Firework.Sky(head, new Box(60, 0, 140, 400)), true, roll).Count == 0, "哪边都没地方：不开");

        static DateTime T(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);
        Check(!NewYear.OnTime(2027, T("2026-12-31 23:59:59")) && NewYear.OnTime(2027, T("2027-01-01 00:00:00")) && NewYear.OnTime(2027, T("2027-01-01 00:04:59")) && !NewYear.OnTime(2027, T("2027-01-01 00:05")) && !NewYear.OnTime(2027, T("2027-01-01 08:00")),
            "只在零点刚到的几分钟里放：电脑睡了一夜，早上醒来不补");
    }
}
