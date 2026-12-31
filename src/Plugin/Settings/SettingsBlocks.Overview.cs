using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「概览」页。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        // ---------------- 概览 ----------------

        private static DateTime DayStart(DateTime now)
        {
            var start = now.Date.AddHours(4);
            return now < start ? start.AddDays(-1) : start;
        }

        private static FrameworkElement HerNow(SettingsView v)
        {
            var h = v.Host;
            var s = h.MW.Core.Save;
            var m = h.Morale;
            string morale = m == null ? "（没启动）" : $"{m.Value:0} · " + m.Plain(h.ProactiveConfig.Morale);
            double feel = s.FeelingMax > 0 ? Math.Min(1, s.Feeling / s.FeelingMax) : 0;
            var world = h.Kernel?.World.Current;
            string doing = world == null ? "—"
                : world.Activity == LolisChat.Kernel.World.PetActivity.Traveling ? LolisChat.Features.Life.TripWords.Short(world.Trip, world.ActivityName)
                : world.ActivityName ?? world.Activity switch
            {
                LolisChat.Kernel.World.PetActivity.Working => "工作",
                LolisChat.Kernel.World.PetActivity.Studying => "学习",
                LolisChat.Kernel.World.PetActivity.Playing => "玩",
                LolisChat.Kernel.World.PetActivity.Sleeping => "睡觉",
                LolisChat.Kernel.World.PetActivity.Other => "其他事",
                _ => "闲着",
            };
            string talks = "—";
            try
            {
                var now = h.Now;
                var said = h.Kernel?.Journal.Read(DayStart(now), now, e => e.Kind == JournalKinds.HerInitiative || e.Kind == JournalKinds.Monologue);
                if (said != null) talks = $"主动搭话 {said.Count(e => e.Kind == JournalKinds.HerInitiative)} 次，自言自语 {said.Count(e => e.Kind == JournalKinds.Monologue)} 次";
            }
            catch { }
            if (world?.OnlyAsked == true) talks += "（被动应答）";
            if (world?.HushUntil is DateTime hush) doing += $"（安静到 {hush:HH:mm}）";
            return Pairs(("心气", morale), ("心情", Num.Format($"{feel:P0}")), ("好感", $"{s.Likability:0} / {Math.Max(1, s.LikabilityMax):0}（等级 {s.Level}）"), ("在做什么", doing), ("今天开口", talks));
        }

        private static FrameworkElement Today(SettingsView v)
        {
            var h = v.Host;
            string spent = "—";
            try
            {
                var b = h.UsageBook().Summarize("today", h.Now);
                spent = b.Total.Requests == 0 ? "还没花" : Num.Format($"¥{b.Total.CostUsd * b.CnyRate:0.00}（{b.Total.Requests} 次请求）");
            }
            catch { }
            string budget = "—";
            try
            {
                var book = h.Kernel?.Budget;
                if (book != null)
                {
                    string Part(CostKind k, string name) { int cap = book.Cap(k); return cap <= 0 ? null : $"{name} {book.Used(k)}/{cap}"; }
                    var parts = new[] { Part(CostKind.Proactive, "主动搭话"), Part(CostKind.Image, "出图"), Part(CostKind.Search, "联网"), Part(CostKind.Vision, "看图") }.Where(x => x != null).ToList();
                    budget = BudgetBook.Word(h.Settings.Store.Section<BudgetSettings>().Value.Level) + (parts.Count == 0 ? "，今天都不限制" : "：" + string.Join("，", parts));
                }
            }
            catch { }
            // 还没填密钥的（第一次装上）别写「正常」：一封请求都还没发出去过
            string line = h.StartError != null ? "这次启动失败：" + h.StartError + "。请重启 VPet 后再试"
                : string.IsNullOrWhiteSpace(h.Config?.ApiKey)
                ? (Secret.AnyLocked ? "密钥在这台电脑上无法解密（可能换过电脑或 Windows 账户），请重新填写：在" : "还没有连接：请在「连接与花费 · 对话线路」填写接口地址和密钥（新手引导里也可以填）")
                : h.Line?.Text() ?? h.Answers?.Text() ?? $"正常（{(string.IsNullOrWhiteSpace(h.Config?.Profile) ? h.Config?.Model : h.Config.Profile)}）";
            string art = "还没有";
            try
            {
                // 和回忆册一样从画、笔记的文件夹里认，取最新的一件
                var last = Album.Paintings(LolisChatPlugin.Paintings(h.Settings.Paint.Value)).Concat(Album.ResearchNotes(LolisChatPlugin.Notes(h.Settings.Outputs.Value)))
                    .OrderByDescending(i => i.At).FirstOrDefault();
                if (last != null) art = $"{last.At:MM-dd HH:mm} · {(last.Kind == AlbumKind.Painting ? (last.Light ? "涂鸦" : "画") : last.Light ? "小记" : "研究笔记")}「{Txt.Brief(last.Title, 24)}」";
            }
            catch { }
            var rows = new List<(string, string)> { ("花费", spent), ("预算", budget), ("线路", line), ("最近的作品", art) };
            if (h.Kernel?.Hours.Status() is { } hours) rows.Insert(2, ("分时段设置", hours));
            return Pairs(rows.ToArray());
        }

        /// <summary>关于：版本、许可证、读到的内容包、导出诊断报告。</summary>
        private static FrameworkElement About(SettingsView v)
        {
            var panel = new StackPanel();
            var name = SettingsTheme.Body($"LolisChat {LolisChatPlugin.Version}　作者 {LolisChatPlugin.Author}");
            name.FontWeight = FontWeights.SemiBold;
            panel.Children.Add(name);
            panel.Children.Add(SettingsTheme.Small("MIT 许可证，代码可以拿去改。桌宠本体是 VPet（虚拟桌宠模拟器），动画和图片归它的制作组。", SettingsTheme.Faint));
            if (LolisChatPlugin.Home is { } home) panel.Children.Add(Buttons(("在 GitHub 上看", () => Process.Start(new ProcessStartInfo(home) { UseShellExecute = true })?.Dispose())));
            var packs = v.Host.Packs?.Seen.Where((p, i) => i > 0 || p.Why.Count > 0).ToList();   // 第一个是自带的，好好的不用说
            if (packs?.Count > 0)
            {
                panel.Children.Add(SettingsTheme.Body("内容包"));
                foreach (var p in packs)
                {
                    panel.Children.Add(SettingsTheme.Small(p.Pack is { } k ? $"「{k.Name}」{(k.Author.Length > 0 ? " · " + k.Author : "")}　{PackModule.Count(p)}" : $"{p.From}　无法读取", p.Pack == null ? SettingsTheme.Bad : SettingsTheme.SubText));
                    foreach (string why in p.Why.Take(8)) panel.Children.Add(SettingsTheme.Small("　" + why, SettingsTheme.Faint));
                }
            }
            panel.Children.Add(Buttons(("导出诊断报告", () =>
            {
                try
                {
                    string path = DiagnosticReport.Write(v.Host);
                    OpenFile(path);
                    v.Toast("已导出：logs\\" + System.IO.Path.GetFileName(path) + "。放进反馈前，请先自己查看一遍", undo: false);
                }
                catch (Exception ex) { v.Toast("导出失败：" + ex.Message, undo: false); }
            })));
            panel.Children.Add(SettingsTheme.Small("反馈问题时附上，里面没有密钥和聊天内容。", SettingsTheme.Faint));
            return panel;
        }

        private static FrameworkElement Quick(SettingsView v)
        {
            var panel = new StackPanel();
            var style = new PlayStylePicker(v.Host.Settings.Store, v.Apply);
            v.OnLeave(style.Detach);
            panel.Children.Add(style.Root);
            panel.Children.Add(v.RowFor("companion", "talk"));
            panel.Children.Add(HushRow(v));
            panel.Children.Add(v.RowFor("companion", "enabled"));
            panel.Children.Add(QuietRow(v));
            panel.Children.Add(v.RowFor("budget", "level"));
            panel.Children.Add(Buttons(("打开她的作品文件夹", () => OpenFolder(v.Host.WorksFolder())), ("打开数据目录", () => OpenFolder(LolisChatPlugin.DataDir)), ("新手引导", () => WelcomeWindow.Open(v.Host))));
            return panel;
        }

        /// <summary>安静时段那份档案的开关（时间在「分时段设置」里改）。</summary>
        private static FrameworkElement QuietRow(SettingsView v)
        {
            var sw = SettingsTheme.Switch(false);
            sw.Click += (_, _) =>
            {
                bool on = sw.IsChecked == true;
                if (HoursEditor.Blocked(v.Host) is not string why) { v.Write(QuietSwitch.Section, $"{QuietSwitch.Name}：{(on ? "开启" : "关闭")}", QuietSwitch.To(v.Host, on)); return; }
                sw.IsChecked = !on;
                v.Toast(why, undo: false, error: true);
            };
            return v.RowOf(QuietSwitch.Name, sw, () => QuietSwitch.When(v.Host) + "，不主动发起互动", () => QuietSwitch.Moot(v.Host), () => sw.IsChecked = QuietSwitch.On(v.Host), QuietSwitch.Section, "companion");
        }

        /// <summary>「作息」卡里指一下路：安静时段搬到「分时段设置」去了。</summary>
        private static FrameworkElement QuietLink(SettingsView v)
        {
            var go = SettingsTheme.GoLink("分时段设置 ›");
            go.Click += (_, _) => v.Open(SettingsPages.Connection, HoursEditor.Card);
            return v.RowOf(QuietSwitch.Name, go, () => QuietSwitch.On(v.Host) ? QuietSwitch.When(v.Host) : "已关闭", () => null, null, QuietSwitch.Section);
        }

        /// <summary>
        /// 安静一会儿：「1 小时」「今晚」两个按钮；正在安静时换成「安静到 15:30」和「恢复」。
        /// 菜单栏、调试命令那边改了，这里也跟着变（离开这一页时退订）。
        /// </summary>
        private static FrameworkElement HushRow(SettingsView v)
        {
            var k = v.Host.Kernel;
            var holder = new ContentControl { Focusable = false };
            if (k == null) return holder;
            void Draw()
            {
                var until = k.Hush.Until;
                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (until == null)
                {
                    var hour = SettingsTheme.Button("1 小时");
                    hour.Click += (_, __) => { k.Hush.For(TimeSpan.FromHours(1)); v.Toast($"安静到 {k.Hush.Until:HH:mm}，之后照常", undo: false); };
                    var morning = k.NextMorning();
                    var night = SettingsTheme.Button("今晚");
                    night.ToolTip = $"到明早 {morning:H:mm}";
                    night.Click += (_, __) => { k.Hush.To(k.NextMorning()); v.Toast($"今晚不再主动说话，到明早 {k.Hush.Until:H:mm}", undo: false); };
                    right.Children.Add(hour);
                    right.Children.Add(night);
                }
                else
                {
                    var stop = SettingsTheme.Button("恢复", primary: true);
                    stop.Click += (_, __) => { k.Hush.Stop(); v.Toast("已结束安静，恢复正常", undo: false); };
                    right.Children.Add(stop);
                }
                var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
                label.Children.Add(SettingsTheme.Body("安静一会儿"));
                label.Children.Add(SettingsTheme.Small(until == null
                    ? "她暂时不主动说话，重要的事除外"
                    : $"安静到 {until:MM-dd HH:mm}", until == null ? SettingsTheme.Faint : SettingsTheme.Darken(SettingsTheme.BlueGray, 0.8)));
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);
                row.Children.Add(label);
                holder.Content = row;
            }
            Draw();
            Action changed = () => v.Dispatcher.BeginInvoke(new Action(Draw));
            k.Hush.Changed += changed;
            v.OnLeave(() => k.Hush.Changed -= changed);
            return holder;
        }
    }
}
