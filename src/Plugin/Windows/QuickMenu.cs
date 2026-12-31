using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Play;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet 菜单栏「自定」里我们的四项（VPet 每次重建菜单都会再叫一次，先把旧的摘掉）：
    ///   · LolisChat：主面板、小铺、日历、工作台、设置、用量这些入口
    ///   · 小功能：和她玩、专心计时、安静一会儿、天气
    ///   · 快捷指令：设置里开着的斜杠指令（/1、/2……），点一下就跑，和在聊天框里打一样；展开时现列，他改了指令马上跟着变
    ///   · 快捷设置：最常拨的几个，勾着就是开着（每次展开时现读），点完不收起。勾着却停着的，名字后面写「暂停」「部分暂停」（<see cref="Limits"/>）
    /// 开关改的是 settings.json 里对应那一节的那一项，跟设置页改的是同一份；没写过的项按设置说明里的默认值显示。
    /// </summary>
    internal static class QuickMenu
    {
        public const string Commands = "快捷指令", Tools = "小功能", Main = "LolisChat", Switches = "快捷设置";

        /// <summary>菜单栏上的一个开关：设置里某一节（Section，比如 companion）的某个键。名字最多四个字，长了菜单栏放不下。
        /// 二选一的写上 (On, Off)：勾上是哪一个、不勾是哪一个。Key 是 null：安静时段那份档案的开关（<see cref="QuietSwitch"/>）。</summary>
        private sealed record Toggle(string Label, string Section, string Key, (object On, object Off)? Choice = null);

        /// <summary>一组一组的，中间隔一条线：她来找你、她自己的日子、替你办事。</summary>
        private static readonly Toggle[][] Toggles =
        {
            new[] { new Toggle("被动应答", "companion", "talk", (TalkStyle.Asked, TalkStyle.Both)), new Toggle("主动搭话", "companion", "enabled"), new Toggle("气泡补看", "expression", "enabled"), new Toggle("小委托", "quests", "enabled") },
            new[] { new Toggle("自己找事", "selfcare", "enabled"), new Toggle(QuietSwitch.Name, QuietSwitch.Section, null), new Toggle("夜间睡眠", "night", "enabled"), new Toggle("低落动作", "companion", "morale.lowActions") },
            new[] { new Toggle("小助手", "errand", "enabled"), new Toggle("陪写代码", "codemate", "enabled") },
        };

        public static void Attach(LolisChatPlugin host)
        {
            var diy = host.MW.Main.ToolBar.MenuDIY;
            for (int i = diy.Items.Count - 1; i >= 0; i--)
                if (diy.Items[i] is MenuItem { Header: Commands or Tools or Main or Switches }) diy.Items.RemoveAt(i);
            diy.Items.Add(MainMenu(host));
            diy.Items.Add(ToolMenu(host));
            diy.Items.Add(CommandMenu(host));
            diy.Items.Add(SwitchMenu(host));
            foreach (var root in diy.Items.OfType<MenuItem>().Where(m => m.Header is Commands or Tools or Main or Switches))
                root.SubmenuOpened += (_, e) => { if (e.OriginalSource is MenuItem opened) Fit(opened); };   // 挂在最后：先由各栏自己写好字，再量
            TalkSwitch.Attach(host);
            Log.Write($"菜单栏：已挂「自定 → {Main}、{Tools}、{Commands}、{Switches}」");
        }

        /// <summary>
        /// 展开的这一栏按最长的那项放宽：VPet 的主题把每项定成一样宽，四个字刚好，「小委托 · 暂停」就截掉了。都放得下就用主题原来的宽。
        /// </summary>
        private static void Fit(MenuItem opened)
        {
            const double edge = 34, tick = 24, arrow = 30;   // 主题里两边的留白、前面的勾、后面的小箭头各占多少
            var items = opened.Items.OfType<MenuItem>().ToList();
            double need = 0;
            foreach (var m in items)
            {
                if (m.Header is not string text) continue;
                var words = new TextBlock { Text = text, FontSize = m.FontSize, FontFamily = m.FontFamily };
                words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                need = Math.Max(need, words.DesiredSize.Width + edge + (m.IsCheckable ? tick : 0) + (m.HasItems ? arrow : 0));
            }
            foreach (var m in items) m.MinWidth = Math.Ceiling(need);   // 只定下限：主题定的宽够用时还是它说了算
        }

        /// <summary>加一项，点了就收起菜单栏去做。</summary>
        private static MenuItem Act(LolisChatPlugin host, MenuItem parent, string text, Action a)
        {
            var mi = new MenuItem { Header = text };
            mi.Click += (_, e) =>
            {
                e.Handled = true;
                try { host.MW.Main.ToolBar.Visibility = Visibility.Collapsed; } catch { }
                try { a(); } catch (Exception ex) { Log.Write("菜单栏「" + text + "」失败：" + ex.Message); }
            };
            parent.Items.Add(mi);
            return mi;
        }

        // ---------------- 快捷指令 ----------------

        private static MenuItem CommandMenu(LolisChatPlugin host)
        {
            var root = new MenuItem { Header = Commands };
            void Fill()
            {
                root.Items.Clear();
                foreach (var (title, command) in host.Settings.Slash.Value.Menu(SlashModule.Off(host))) Act(host, root, title, () => host.RunLocal(command));
                if (root.Items.Count > 0) root.Items.Add(new Separator());
                Act(host, root, "自定义", () => MainPanel.OpenSettings(host, SettingsPages.Abilities, "斜杠指令"));
            }
            Fill();   // 一项都没有的菜单展不开
            root.SubmenuOpened += (_, __) => { try { Fill(); } catch (Exception ex) { Log.Write("菜单栏：列指令没成 " + ex.Message); } };
            return root;
        }

        // ---------------- 小功能 ----------------

        private static MenuItem ToolMenu(LolisChatPlugin host)
        {
            var root = new MenuItem { Header = Tools };
            // 和她玩：有哪几种小游戏（设置里关了就没有这一项）
            var play = new MenuItem { Header = "和她玩" };
            foreach (var g in Games.All) Act(host, play, g.Title, () => host.Play?.Open(g)).ToolTip = g.Rule;
            // 专心计时：番茄钟 / 专心 45 分钟 / 停止；标题写着还剩多久
            var focus = new MenuItem { Header = "专心计时" };
            var pomodoro = Act(host, focus, "番茄钟", () => host.Focus?.Run("番茄"));
            Act(host, focus, "专心 45 分钟", () => host.Focus?.Run("45"));
            var stop = Act(host, focus, "停止", () => host.Focus?.Run("停"));
            // 安静一会儿：一小时 / 今晚（到明早）/ 恢复；正在安静时标题写到几点
            var hush = new MenuItem { Header = "安静一会儿" };
            Act(host, hush, "1 小时", () => host.Kernel?.Hush.For(TimeSpan.FromHours(1)));
            var tonight = Act(host, hush, "今晚", () => host.Kernel?.Hush.To(host.Kernel.NextMorning()));
            var resume = Act(host, hush, "恢复", () => host.Kernel?.Hush.Stop());
            foreach (var m in new[] { play, focus, hush }) root.Items.Add(m);
            var weather = Act(host, root, "天气", () => host.Weather?.ShowCard());
            Act(host, root, "发个表情", () => host.DeskPics?.FromMenu()).ToolTip = "在她头边显示一张表情图";

            root.SubmenuOpened += (_, __) =>
            {
                try
                {
                    var until = host.Kernel?.Hush.Until;
                    hush.Header = until == null ? "安静一会儿" : $"安静中 · 到 {until:HH:mm}";
                    tonight.Header = host.Kernel == null ? "今晚" : $"今晚（到明早 {host.Kernel.NextMorning():H:mm}）";
                    resume.IsEnabled = until != null;
                }
                catch { }
                play.Visibility = host.Play?.On == true ? Visibility.Visible : Visibility.Collapsed;
                try { weather.Header = host.Weather?.MenuTitle() ?? "天气"; } catch { weather.Header = "天气"; }
                try
                {
                    string f = host.Focus?.Describe();
                    focus.Header = f ?? "专心计时";
                    stop.IsEnabled = f != null;
                    var fc = host.Settings.Focus.Value;
                    pomodoro.Header = $"番茄钟（{fc.WorkMinutes:0} + {fc.RestMinutes:0} 分钟）";
                }
                catch { focus.Header = "专心计时"; }
            };
            return root;
        }

        // ---------------- LolisChat ----------------

        private static MenuItem MainMenu(LolisChatPlugin host)
        {
            var root = new MenuItem { Header = Main };
            Act(host, root, "主面板", () => MainPanel.Open(host));
            var shop = Act(host, root, "小铺", () => MainPanel.Open(host, MainPanel.Shop));
            Act(host, root, "日历", () => MainPanel.Open(host, MainPanel.Calendar));
            Act(host, root, "工作台", () => WorkbenchView.Open(host));
            Act(host, root, "切换模型", () => ModelSwitchWindow.Open(host));
            Act(host, root, "聊天归档", () =>
            {
                Directory.CreateDirectory(LolisChatPlugin.ArchiveDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + LolisChatPlugin.ArchiveDir + "\"") { UseShellExecute = true });
            });
            Act(host, root, "设置", () => MainPanel.OpenSettings(host));
            var usage = Act(host, root, "用量", () => MainPanel.OpenSettings(host, SettingsPages.Connection, "用量"));

            root.SubmenuOpened += (_, __) =>
            {
                shop.Visibility = MainPanel.Has(host, MainPanel.Shop) ? Visibility.Visible : Visibility.Collapsed;
                try
                {
                    var today = host.UsageBook().Summarize("today", host.Now);
                    // 菜单栏太窄，只显示金额；次数和说明放提示里
                    usage.Header = "¥" + (today.Total.CostUsd * today.CnyRate).ToString("F4", Num.Culture);
                    usage.ToolTip = $"今天 {today.Total.Requests} 次请求，点击查看明细";
                }
                catch { usage.Header = "用量"; }
            };
            return root;
        }

        // ---------------- 快捷设置 ----------------

        private static MenuItem SwitchMenu(LolisChatPlugin host)
        {
            var root = new MenuItem { Header = Switches };
            var all = new List<(Toggle t, MenuItem item)>();
            Action markWindow = () => { };
            var (windows, mark) = TalkWindows(host, () => Mark());
            markWindow = mark;
            root.Items.Add(windows);
            foreach (var group in Toggles)
            {
                if (root.Items.Count > 0) root.Items.Add(new Separator());
                foreach (var t in group)
                {
                    var item = Switch(host, t, Mark);
                    root.Items.Add(item);
                    all.Add((t, item));
                }
            }
            root.SubmenuOpened += (_, __) => Mark();
            return root;

            // 展开时、每拨一下以后都重看一遍：勾上「被动应答」，跟着停的那几项当场就变
            void Mark()
            {
                markWindow();
                var now = host.Setbacks();
                foreach (var (t, item) in all)
                {
                    try
                    {
                        ToolTipService.SetShowOnDisabled(item, true);
                        if (t.Key == null)
                        {
                            string idle = QuietSwitch.Moot(host);
                            item.IsChecked = QuietSwitch.On(host);
                            item.Header = idle == null ? t.Label : t.Label + " · " + Limits.Idle;
                            item.IsEnabled = idle == null;
                            item.ToolTip = idle ?? QuietSwitch.When(host);
                            continue;
                        }
                        var src = host.Settings.Store.Find(t.Section);
                        var setting = src?.Descriptor.Find(t.Key);
                        item.IsChecked = setting != null && (t.Choice is { } c ? setting.Same(setting.GetValue(src.Current), c.On) : Convert.ToBoolean(setting.GetValue(src.Current)));
                        // 停着的写在名字后面，指上去说一句为什么；拨了也没用的变灰。二选一的写现在选着的是哪种
                        string moot = setting == null || setting.Order < 0 ? null : src.Descriptor.WhyMoot(setting.Card, src.Current);
                        var limit = moot == null ? Limits.Of(t.Section, t.Key, now) : null;
                        string mark = moot != null ? Limits.Stopped : limit?.Mark;
                        item.Header = mark == null ? t.Label : t.Label + " · " + mark;
                        item.IsEnabled = moot == null && limit?.Locks != true;
                        if ((moot ?? limit?.Why ?? setting?.HintFor(setting.GetValue(src.Current))) is string hint) item.ToolTip = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, MaxWidth = 260 };
                    }
                    catch { }
                }
                Fit(root);
            }
        }

        /// <summary>聊天窗口：三选一，现在是哪种看展开的勾。换不成就写在名字后面，指上去说改去哪儿换。</summary>
        private static (MenuItem Item, Action Mark) TalkWindows(LolisChatPlugin host, Action changed)
        {
            const string title = "聊天窗口";
            var root = new MenuItem { Header = title };
            var kinds = new List<(TalkWindow kind, MenuItem item)>();
            foreach (var (kind, label, hint) in TalkSwitch.All)
            {
                var item = new MenuItem { Header = label, IsCheckable = true, StaysOpenOnClick = true, ToolTip = hint };
                item.Click += (_, e) =>
                {
                    e.Handled = true;
                    string failed = null;
                    try { TalkSwitch.To(host, kind); }
                    catch (Exception ex) { failed = ex.Message; Log.Write($"菜单栏：聊天窗口没换成「{label}」：{ex.Message}"); }
                    changed();
                    if (failed == null) return;
                    root.Header = title + " · 切换失败";
                    root.ToolTip = "请到 VPet 设置的「聊天设置」里切换";
                    if (root.Parent is MenuItem column) Fit(column);
                };
                root.Items.Add(item);
                kinds.Add((kind, item));
            }
            return (root, () =>
            {
                TalkWindow? now = null;
                try { now = TalkSwitch.Now(host); } catch (Exception ex) { Log.Write("菜单栏：看不出是哪种聊天窗口 " + ex.Message); }
                foreach (var (kind, item) in kinds) item.IsChecked = kind == now;
                root.Header = title;
                root.ToolTip = null;
            });
        }

        private static MenuItem Switch(LolisChatPlugin host, Toggle t, Action changed)
        {
            var item = new MenuItem { Header = t.Label, IsCheckable = true, StaysOpenOnClick = true };
            item.Click += (_, e) =>
            {
                e.Handled = true;
                try
                {
                    bool on = item.IsChecked;
                    var src = host.Settings.Store.Find(t.Section) ?? throw new InvalidOperationException("这一节没打开");
                    if (t.Key == null)
                    {
                        src.Write(QuietSwitch.To(host, on));
                        Log.Write($"菜单栏：{t.Label} → {(on ? "开" : "关")}");
                        changed();
                        return;
                    }
                    var setting = src.Descriptor.Find(t.Key) ?? throw new InvalidOperationException("没有「" + t.Key + "」这一项");
                    src.Write(new Dictionary<string, System.Text.Json.Nodes.JsonNode> { [setting.Path] = SettingsHistory.ToJson(setting, t.Choice is { } c ? on ? c.On : c.Off : on) });
                    Log.Write($"菜单栏：{t.Label} → {(on ? "开" : "关")}");
                }
                catch (Exception ex) { Log.Write($"菜单栏：改「{t.Section}」失败：{ex.Message}"); }
                changed();
            };
            return item;
        }
    }
}
