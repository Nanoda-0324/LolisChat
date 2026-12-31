using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Features.Play;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 一天模拟器（设置「实验室」里那张卡、调试命令「模拟一天」）：按你现在的设置和她现在的心气，用假时钟跑完一整天——
    /// 陪伴（开口、嘀咕、心气）、小委托和她来叫你玩走真规则，他什么时候在电脑前按剧本来；最后按账本里每个来源最近 30 天的平均价估一估花多少钱。
    /// 不调模型、不花钱、不碰真的状态。调「话太多 / 太少」不用再等一整天。
    /// </summary>
    internal static class DaySimulator
    {
        public static readonly (string name, IReadOnlyList<(double, double)> spans, string desc)[] Presets =
        {
            ("上班族", DayScript.Office, "9–12、14–18、20–23:30 在电脑前"),
            ("整天在电脑前", DayScript.AllDay, "9:30 到半夜 0:30 一直在"),
            ("晚上才在", DayScript.Evenings, "19 点到半夜 0:30 在"),
        };

        public static readonly (string name, double perHour)[] Chattiness = { ("很少找她", 0.2), ("偶尔找她", 0.5), ("常找她", 1.0) };

        public sealed class Outcome
        {
            public SimResult Result;
            public double Cost;
            public string Summary;
            public List<string> Notes = new List<string>();
        }

        public static Outcome Run(LolisChatPlugin host, string preset, double chatsPerHour, int seed)
        {
            var spans = (Presets.FirstOrDefault(p => p.name == preset).spans) ?? DayScript.Office;
            var pc = host.Settings.Proactive.Value;
            var night = host.Settings.Night.Value;
            var sc = host.Settings.SelfCare.Value;
            bool hasFrom = Hours(night.From, out double from), hasTo = Hours(night.To, out double to);
            bool sleeps = night.Enabled && hasFrom && hasTo;
            var day = DayTimeline.DayOf(host.Now);
            var clock = new ManualClock(day.AddHours(4));
            var hours = new SpendHours(clock, () => host.Settings.Hours.Value, host.Kernel == null ? null : host.Kernel.DayOff);
            var script = new DayScript
            {
                Name = preset, AtComputer = spans, ChatsPerHour = chatsPerHour, ReplyChance = 0.7,
                PetSleepFrom = sleeps ? from : 0, PetSleepTo = sleeps ? to : 0,
                PetActivities = sc.Enabled, RestMinutes = (sc.RestMinMinutes + sc.RestMaxMinutes) / 2, ActivityMinutes = 40,
                QuietAt = t => pc.OnlyAsked || hours.QuietAt(t),
            };
            var her = new CompanionSim(pc, host.Morale?.Value ?? pc.Morale.Start, host.SpeakDrive?.Value ?? pc.Drive.WarmStart, day.AddHours(4), seed, hurt: host.Morale?.HurtState, hours: hours);
            var parts = new ISimPart[]
            {
                new SimClock(clock),
                her,
                new QuestSim(host.Settings.Quests.Value, seed + 1, hours),
                new PlaySim(host.Settings.Play.Value, pc.Enabled, host.Play?.Played == true, () => her.Morale >= MoraleBand.NormalFrom, seed + 2),
            };
            var r = DaySim.Run(day, script, parts, seed);

            // 按账本估钱：每个来源最近 30 天平均一次多少钱；没记过的按全部的平均
            var avg = new Dictionary<string, double>();
            double fallback = 0.005;
            try
            {
                var b = host.UsageBook().Summarize("month", host.Now);
                if (b.Total.Requests > 0) fallback = b.Total.CostUsd * b.CnyRate / b.Total.Requests;
                foreach (var t in b.ByTag.Where(t => t.Requests > 0)) avg[t.Label] = t.CostUsd * b.CnyRate / t.Requests;
            }
            catch (Exception ex) { Log.Write("一天模拟器：账本读不出来，按默认价估 " + ex.Message); }
            double cost = r.Events.Where(e => e.CostTag != null).Sum(e => avg.TryGetValue(e.CostTag, out var c) ? c : fallback);

            int talk = r.Count("开口"), mutter = r.Count("嘀咕"), quest = r.Count("委托"), done = r.Count("报喜"), chat = r.Count("他说话"), reply = r.Count("他回了"), invite = r.Count("邀请");
            var o = new Outcome { Result = r, Cost = cost };
            o.Summary = Num.Format($"她主动搭话 {talk} 次、自言自语 {mutter} 次、发布委托 {quest} 个（做到 {done} 个）{(invite > 0 ? "、叫你一起玩 " + invite + " 次" : "")}；你找她 {chat} 次、回她 {reply} 次。大约花 ¥{cost:0.00}（按最近 30 天每次的平均价）。");
            try
            {
                var budget = host.Kernel?.Budget;
                if (budget != null)
                {
                    int capTalk = budget.Cap(CostKind.Proactive), capSide = budget.Cap(CostKind.Side);
                    int side = mutter + quest + done;
                    if (capTalk > 0 && talk > capTalk) o.Notes.Add($"主动搭话 {talk} 次，超过了预算里每天的 {capTalk} 次，超出的不会说出来");
                    if (capSide > 0 && side > capSide) o.Notes.Add($"后台小请求（自言自语、委托、报喜）{side} 次，超过了预算里每天的 {capSide} 次");
                }
            }
            catch { }
            if (pc.Drive.Mode != "on") o.Notes.Add($"开口欲现在是「{pc.Drive.Mode}」：模拟按设置走，开口欲只记不说时，她平常主动搭话的次数会减少");
            if (pc.OnlyAsked) o.Notes.Add("对话模式是「被动应答」：她不会主动搭话");
            if (host.Settings.Hours.Value.Enabled) o.Notes.Add("「分时段设置」已开启：主动搭话、自言自语与小委托在时段内按单独的设置模拟");
            if (!pc.Enabled) o.Notes.Add("「主动搭话」已关闭");
            return o;
        }

        /// <summary>「23:00」→ 23.0、「7:30」→ 7.5。</summary>
        private static bool Hours(string text, out double hours)
        {
            hours = 0;
            if (!TimeSpan.TryParseExact((text ?? "").Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var t)) return false;
            hours = t.TotalHours;
            return true;
        }

        /// <summary>调试命令和日志用的一段字。</summary>
        public static string Text(Outcome o)
        {
            var lines = new List<string> { o.Summary };
            lines.AddRange(o.Notes);
            foreach (var e in o.Result.Events.Where(Hers))
                lines.Add($"{e.At.ToString("HH:mm", CultureInfo.InvariantCulture)}  {e.Text}");
            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>列给他看的是哪几种事：她的事（干活、他说话略过）。</summary>
        private static bool Hers(SimEvent e) => e.Kind is "开口" or "嘀咕" or "委托" or "报喜" or "过期" or "邀请" or "玩" or "心气" or "睡" or "醒";

        // ---------------- 实验室里的卡 ----------------

        public static FrameworkElement Block(SettingsView v)
        {
            var preset = SettingsTheme.Choice();
            foreach (var p in Presets) preset.Items.Add(new ComboBoxItem { Content = p.name, Tag = p.name, ToolTip = p.desc });
            preset.SelectedIndex = 0;
            var chat = SettingsTheme.Choice();
            chat.MinWidth = 110;
            foreach (var c in Chattiness) chat.Items.Add(new ComboBoxItem { Content = c.name, Tag = c.perHour });
            chat.SelectedIndex = 1;
            var run = SettingsTheme.Button("模拟一天", primary: true);
            var result = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            int runs = 0;
            run.Click += async (_, __) =>
            {
                run.IsEnabled = false;
                string name = (string)((ComboBoxItem)preset.SelectedItem).Tag;
                double per = (double)((ComboBoxItem)chat.SelectedItem).Tag;
                int seed = Environment.TickCount;
                try
                {
                    var o = await Task.Run(() => Run(v.Host, name, per, seed));
                    runs++;
                    Show(result, o, runs);
                    Log.Write($"一天模拟器：{name}、{per}/时 → " + o.Summary);
                }
                catch (Exception ex) { result.Children.Clear(); result.Children.Add(SettingsTheme.Small("模拟失败：" + ex.Message, SettingsTheme.Bad)); Log.Write("一天模拟器出错：" + ex); }
                finally { run.IsEnabled = true; }
            };
            var row = new WrapPanel();
            preset.Margin = new Thickness(0, 0, 8, 6);
            chat.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(preset);
            row.Children.Add(chat);
            row.Children.Add(run);
            var panel = new StackPanel();
            panel.Children.Add(row);
            panel.Children.Add(result);
            return panel;
        }

        private static void Show(StackPanel into, Outcome o, int runs)
        {
            into.Children.Clear();
            var head = SettingsTheme.Body(o.Summary);
            head.FontWeight = FontWeights.SemiBold;
            into.Children.Add(head);
            foreach (var n in o.Notes) into.Children.Add(SettingsTheme.Small("· " + n, SettingsTheme.Darken(SettingsTheme.PaleGold, 0.75)));
            var note = SettingsTheme.Small($"第 {runs} 次模拟。每次的结果会有随机变化，可以多模拟几次，看大概的情况。下面只列出她主动做的事，不列工作，也不列你说的话。", SettingsTheme.Faint);
            note.Margin = new Thickness(0, 4, 0, 6);
            into.Children.Add(note);
            var list = new StackPanel();
            foreach (var e in o.Result.Events.Where(Hers))
            {
                var g = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var time = SettingsTheme.Small(e.At.ToString("HH:mm", CultureInfo.InvariantCulture), SettingsTheme.Faint);
                time.Width = 46;
                DockPanel.SetDock(time, Dock.Left);
                g.Children.Add(time);
                var dot = PanelParts.Dot(e.Kind switch
                {
                    "开口" or "邀请" => SettingsTheme.BlueGray,
                    "玩" => SettingsTheme.GrayPink,
                    "嘀咕" or "心气" => SettingsTheme.GrayPurple,
                    "委托" or "报喜" => SettingsTheme.PaleGold,
                    _ => SettingsTheme.Faint,
                });
                dot.Margin = new Thickness(0, 6, 10, 0);
                DockPanel.SetDock(dot, Dock.Left);
                g.Children.Add(dot);
                g.Children.Add(e.Kind is "睡" or "醒" or "过期" ? SettingsTheme.Small(e.Text, SettingsTheme.Faint) : SettingsTheme.Body(e.Text));
                list.Children.Add(g);
            }
            into.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
    }
}
