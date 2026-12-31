#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 一份档案的「细调」：时段内每一项用什么值，旁边标着常态（各功能自己那张卡里）的值。
    /// 常态关着的、安静模式管着的，开关变灰；没填的数就和常态一样。
    /// 加一项：<see cref="HourProfile"/> 加字段，这里的 <see cref="Fill"/> 加一行，<see cref="Items"/> 加一。
    /// </summary>
    internal sealed class HoursTable
    {
        /// <summary>一共几项。</summary>
        public const int Items = 16;
        private const double ValueWidth = 180, UsualWidth = 92;

        private readonly SettingsView _v;
        private readonly Func<HourProfile> _read;
        private readonly Action<string, Action<HourProfile>> _save;
        private readonly StackPanel _root = new StackPanel();
        private readonly List<Action> _draw = new List<Action>();

        public FrameworkElement Root => _root;

        /// <param name="read">这份档案现在的样子。</param>
        /// <param name="save">改一下、存上：（改了什么，怎么改）。</param>
        public HoursTable(SettingsView v, Func<HourProfile> read, Action<string, Action<HourProfile>> save)
        {
            (_v, _read, _save) = (v, read, save);
            Fill();
            Draw();
        }

        private HourProfile Now => _read();
        private LolisSettings Usual => _v.Host.Settings;

        private void Fill()
        {
            _root.Children.Add(Line(Small("项目"), Small("时段内"), Small("常态")));
            bool Leads() => Usual.Proactive.Value is { Enabled: true, OnlyAsked: false };

            Group("主动互动");
            Toggle("安静模式", "停止主动搭话、请求、邀请与新委托", p => p.Quiet, (p, on) => p.Quiet = on, null);
            var talk = Toggle("主动搭话", "主动发起对话，含天气提醒与编程陪伴", p => p.Talk, (p, on) => p.Talk = on, Leads, quiet: true);
            Minutes("最短间隔", p => p.TalkGapMinutes, (p, n) => p.TalkGapMinutes = n, () => Usual.Proactive.Value.ProactiveMinGapMinutes, talk);
            var mutter = Toggle("自言自语", "空闲时的简短独白，无需回应", p => p.Mutter, (p, on) => p.Mutter = on, () => Leads() && Usual.Proactive.Value is { Monologue.Enabled: true, Drive.On: true }, quiet: true);
            Minutes("最短间隔", p => p.MutterGapMinutes, (p, n) => p.MutterGapMinutes = n, () => Usual.Proactive.Value.Monologue.MinGapMinutes, mutter);

            Group("自理");
            var activity = Toggle("自动安排活动", "空闲时自行选择活动，本身不产生费用", p => p.Activity, (p, on) => p.Activity = on, () => Usual.SelfCare.Value.Enabled);
            Rest(activity);
            Percent("由模型选择的比例", "其余按本地规则选择，不产生费用", p => p.ModelPickChance, (p, n) => p.ModelPickChance = n, () => Usual.SelfCare.Value.ModelPickChance, activity);
            Toggle("工作与学习申请", "未签约套餐时，开始前征求同意", p => p.AskToWork, (p, on) => p.AskToWork = on, () => Usual.SelfCare.Value is { Enabled: true, AskToWork: true }, quiet: true);
            var needs = Toggle("饮食与陪伴请求", "饥饿、口渴或心情低落时主动提出", p => p.Needs, (p, on) => p.Needs = on, () => Usual.Needs.Value.Ask, quiet: true);
            Minutes("最短间隔", p => p.NeedsGapMinutes, (p, n) => p.NeedsGapMinutes = n, () => Usual.Needs.Value.AskGapMinutes, needs, HourProfile.LeastNeeds);

            Group("创作");
            Toggle("绘画", "调用绘画模型作画，预设画作不受影响", p => p.Paint, (p, on) => p.Paint = on, () => Usual.Paint.Value.Source == PaintSource.Model);
            Toggle("研究", "查阅资料并撰写笔记", p => p.Research, (p, on) => p.Research = on, () => Usual.Outputs.Value.Enabled);

            Group("委托与记录");
            var quest = Toggle("小委托", "发布委托、反馈结果，以及纸条与约定", p => p.Quest, (p, on) => p.Quest = on, () => Usual.Quests.Value.Enabled && !Usual.Proactive.Value.OnlyAsked);
            Minutes("限时委托最短间隔", p => p.QuestGapMinutes, (p, n) => p.QuestGapMinutes = n, () => Usual.Quests.Value.QuickMinGapMinutes, quest, HourProfile.LeastQuest);
            Toggle("记录与回顾", "停用时，日记、游记与回顾延后生成，梦境与小报附言省略", p => p.Write, (p, on) => p.Write = on, () => true);

            var note = SettingsTheme.Small("数值留空时与常态相同。常态已关闭的项目，时段内同样关闭。\n不受时段影响：由你发起的对话与操作、提醒、日程、节日与定时发言。", SettingsTheme.Faint);
            note.Margin = new Thickness(0, 10, 0, 0);
            _root.Children.Add(note);
        }

        public void Draw() { foreach (var a in _draw) a(); }

        // ---------------- 搭一行 ----------------

        public static TextBlock Heading(string text)
        {
            var t = SettingsTheme.Body(text);
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(0, 4, 0, 4);
            return t;
        }

        private static TextBlock Small(string text) => SettingsTheme.Small(text, SettingsTheme.Faint);

        private void Group(string name)
        {
            var t = SettingsTheme.Small(name, SettingsTheme.Darken(SettingsTheme.BlueGray, 0.8));
            t.Margin = new Thickness(0, 10, 0, 2);
            _root.Children.Add(t);
        }

        /// <summary>三列：名称、时段内的值、常态的值。</summary>
        private static Grid Line(FrameworkElement name, FrameworkElement value, FrameworkElement usual)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(ValueWidth), new GridLength(UsualWidth) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            int at = 0;
            foreach (var x in new[] { name, value, usual })
            {
                if (at > 0) x.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(x, at++);
                g.Children.Add(x);
            }
            return g;
        }

        /// <param name="under">跟着哪个开关：它没开，这一行就变淡、不能填。</param>
        private void Row(string name, string? what, FrameworkElement value, Func<string> usual, Action draw, ToggleButton? under)
        {
            var title = new StackPanel { Margin = new Thickness(under == null ? 0 : 14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Children = { SettingsTheme.Body(name) } };
            if (what != null) title.Children.Add(Small(what));
            value.HorizontalAlignment = HorizontalAlignment.Left;
            var at = SettingsTheme.Small("", SettingsTheme.SubText);
            var line = Line(title, value, at);
            _root.Children.Add(line);
            _draw.Add(() =>
            {
                draw();
                at.Text = usual();
                if (under == null) return;
                line.IsEnabled = under.IsChecked == true;
                line.Opacity = line.IsEnabled ? 1 : 0.45;
            });
        }

        /// <param name="usual">常态开没开；null = 常态没有这一项（一直是关闭）。</param>
        /// <param name="quiet">安静模式已经包括了它：安静模式开着时不用再选。</param>
        private ToggleButton Toggle(string name, string what, Func<HourProfile, bool> read, Action<HourProfile, bool> write, Func<bool>? usual, bool quiet = false)
        {
            var sw = SettingsTheme.Switch(false);
            sw.Click += (_, _) => { bool on = sw.IsChecked == true; _save($"{name} {(on ? "开启" : "关闭")}", p => write(p, on)); };
            ToolTipService.SetShowOnDisabled(sw, true);
            Row(name, what, sw, () => usual?.Invoke() == true ? "开启" : "关闭", () =>
            {
                string? why = usual?.Invoke() == false ? "常态已关闭" : quiet && Now.Quiet ? "安静模式下停用" : null;
                sw.IsEnabled = why == null;
                sw.IsChecked = why == null && read(Now);
                sw.ToolTip = why;
            }, null);
            return sw;
        }

        private void Minutes(string name, Func<HourProfile, double?> read, Action<HourProfile, double?> write, Func<double> usual, ToggleButton under, double least = 0)
        {
            var box = Box(name, () => read(Now), least, HourProfile.MostMinutes, v => _save(v is { } n ? Num.Format($"{name} {n:0.#} 分钟") : name + " 与常态相同", p => write(p, v)));
            Row(name, null, Beside(box, "分钟"), () => Num.Format($"{usual():0.#} 分钟"), box.Draw, under);
        }

        /// <summary>活动间隔：最短和最长一起填；填反了的，另一头跟着走。</summary>
        private void Rest(ToggleButton under)
        {
            double Low() => Now.RestMinMinutes ?? Usual.SelfCare.Value.RestMinMinutes;
            double High() => Now.RestMaxMinutes ?? Usual.SelfCare.Value.RestMaxMinutes;
            void Keep(double? low, double? high) => _save("活动间隔" + (low == null && high == null ? " 与常态相同" : ""), p => (p.RestMinMinutes, p.RestMaxMinutes) = (low, high));
            var from = Box("活动间隔", () => Now.RestMinMinutes, 0, HourProfile.MostMinutes, v => Keep(v, v > High() ? v : Now.RestMaxMinutes));
            var to = Box("活动间隔", () => Now.RestMaxMinutes, 0, HourProfile.MostMinutes, v => Keep(v < Low() ? v : Now.RestMinMinutes, v));
            Row("活动间隔", "两次活动之间的休息时长", Beside(from, "至", to, "分钟"), () => Num.Format($"{Usual.SelfCare.Value.RestMinMinutes:0.#} 至 {Usual.SelfCare.Value.RestMaxMinutes:0.#} 分钟"), () => { from.Draw(); to.Draw(); }, under);
        }

        private void Percent(string name, string what, Func<HourProfile, double?> read, Action<HourProfile, double?> write, Func<double> usual, ToggleButton under)
        {
            var box = Box(name, () => read(Now) * 100, 0, 100, v => _save(v is { } n ? Num.Format($"{name} {n:0.#}%") : name + " 与常态相同", p => write(p, v / 100)));
            Row(name, what, Beside(box, "%"), () => Num.Format($"{usual() * 100:0.#}%"), box.Draw, under);
        }

        private static FrameworkElement Beside(params object[] parts)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (object p in parts)
            {
                FrameworkElement x = p is NumberBox n ? n.Root : SettingsTheme.Small((string)p, SettingsTheme.SubText);
                x.VerticalAlignment = VerticalAlignment.Center;
                x.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(x);
            }
            return row;
        }

        private NumberBox Box(string name, Func<double?> read, double least, double most, Action<double?> save) => new NumberBox(read, least, most, save, () =>
            _v.Toast(Num.Format($"「{name}」应为 {least:0} 至 {most:0} 之间的数字，未保存"), undo: false, error: true));

        /// <summary>填一个数：离开、按回车就存；空着是「与常态相同」，格子里浅字写着「同常态」；认不出、超出范围的标红、不存；Esc 变回原来的。</summary>
        private sealed class NumberBox
        {
            private readonly TextBox _box = SettingsTheme.Input("", 54);
            private readonly TextBlock _empty = SettingsTheme.Small("同常态", SettingsTheme.Faint);
            private readonly Func<double?> _read;

            public Grid Root { get; } = new Grid();

            public NumberBox(Func<double?> read, double least, double most, Action<double?> save, Action wrong)
            {
                _read = read;
                _box.TextAlignment = TextAlignment.Center;
                _empty.IsHitTestVisible = false;
                _empty.HorizontalAlignment = HorizontalAlignment.Center;
                _empty.VerticalAlignment = VerticalAlignment.Center;
                Root.Children.Add(_box);
                Root.Children.Add(_empty);
                void Hint() => _empty.Visibility = _box.Text.Length == 0 && !_box.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
                void Keep()
                {
                    string text = _box.Text.Trim();
                    if (text == Shown()) { _box.BorderBrush = SettingsTheme.InputBorder; return; }
                    double? v = null;
                    if (text.Length > 0)
                    {
                        if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) || n < least || n > most) { _box.BorderBrush = SettingsTheme.Bad; wrong(); return; }
                        v = Math.Round(n, 1);
                    }
                    _box.BorderBrush = SettingsTheme.InputBorder;
                    save(v);
                }
                _box.TextChanged += (_, _) => Hint();
                _box.GotKeyboardFocus += (_, _) => Hint();
                _box.LostKeyboardFocus += (_, _) => { Keep(); Hint(); };
                _box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) Keep();
                    else if (e.Key == Key.Escape) { _box.Text = Shown(); _box.BorderBrush = SettingsTheme.InputBorder; }
                };
            }

            private string Shown() => _read() is { } v ? v.ToString("0.#", CultureInfo.InvariantCulture) : "";

            public void Draw()
            {
                if (_box.IsKeyboardFocusWithin) return;   // 正在填：不打断
                _box.Text = Shown();
                _box.BorderBrush = SettingsTheme.InputBorder;
            }
        }
    }
}
