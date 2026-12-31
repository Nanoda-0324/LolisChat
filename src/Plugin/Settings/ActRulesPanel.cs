#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置「LolisActions」页一张卡里的那串规矩（<see cref="ActBook"/> 的一组）：一条一行——什么时候、做哪几样、试做、开关。
    /// 点开一条才看得见怎么改（<see cref="ActRuleEditor"/>）：换一套现成的、一样样加减、重置。改动写进「body.rules」，和别的设置一样能撤销。
    /// </summary>
    internal sealed class ActRulesPanel
    {
        internal const string Section = "body", Mood = "companion";

        private readonly SettingsView _v;
        private readonly string _group;
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        /// <summary>点开着改的那一条。</summary>
        private string? _editing;
        /// <summary>每条试做轮到第几样。</summary>
        private readonly Dictionary<string, int> _turn = new Dictionary<string, int>();
        /// <summary>「心气低时的样子」那一行：选着哪种，下面就列哪种的规矩。</summary>
        private FrameworkElement? _style;

        public FrameworkElement Root => _list;

        /// <param name="card">放在哪张卡里：那张卡的「恢复默认」也管这里。</param>
        public ActRulesPanel(SettingsView v, string group, string card)
        {
            _v = v;
            _group = group;
            if (_wanted is { } w && ActBook.Of(group).Any(o => o.Key == w)) (_editing, _wanted) = (w, null);
            v.AlsoReset(SettingsPages.Acts, card, v.Source(Section), () => (ActBook.Of(group).Count(Rules.Touched), ActRules.Patch(ActBook.Of(group).Where(Rules.Touched))));
            v.Watch(Section, Draw);
            v.Watch(Mood, Draw);
            Draw();
        }

        internal LolisChatPlugin Host => _v.Host;
        private ActRules Rules => new ActRules(Host.Settings.Body.Value.Rules);

        /// <summary>总表里写的是「他」，给他看时叫「你」。</summary>
        internal static string Shown(string name) => name.Replace('他', '你').Replace("干活歇一下", "工作时休息").Replace("干完活", "工作做完");

        /// <summary>动作给他看的名字。</summary>
        internal static string ActName(string tag) => tag == ActBook.Native ? ActPresets.Stock : tag;

        /// <summary>现在的形象做得出来的；做不出来的页面上不提，免得选了没反应。</summary>
        internal bool Can(string tag) => tag == ActBook.Native || Host.Speech.Has(tag);

        /// <summary>一组规矩在哪张卡里。</summary>
        internal static string CardOf(string group) => group switch
        {
            ActBook.Touch => "碰她时", ActBook.Idle => "闲着时", ActBook.Heard => "听你说话时", _ => "有事时",
        };

        /// <summary>从动作库过来看的那一条：页面重画时点开它。</summary>
        private static string? _wanted;

        /// <summary>翻到这一条，点开。</summary>
        internal static void Show(SettingsView v, ActOccasion o)
        {
            _wanted = o.Key;
            v.Open(SettingsPages.Acts, CardOf(o.Group));
        }

        private void Draw()
        {
            _list.Children.Clear();
            var rules = Rules;
            string part = "", style = Host.ProactiveConfig.Morale.LowStyle;
            foreach (var o in ActBook.Of(_group).Where(o => _v.ExpandsAll || BodyLanguage.InStyle(o, style)))
            {
                if (o.Part != part) _list.Children.Add(o.Part == ActBook.Low ? _style ??= Style() : Head(o.Part, _list.Children.Count == 0));
                part = o.Part;
                _list.Children.Add(Row(o, rules));
            }
        }

        private static FrameworkElement Head(string text, bool first)
        {
            var head = SettingsTheme.Small(text, SettingsTheme.Faint);
            head.Margin = new Thickness(0, first ? 2 : 10, 0, 2);
            return head;
        }

        private FrameworkElement Style()
        {
            var row = _v.RowFor(Mood, "morale.lowStyle");
            row.Margin = new Thickness(-6, 8, -6, 0);
            return row;
        }

        private FrameworkElement Row(ActOccasion o, ActRules rules)
        {
            bool on = rules.On(o), editing = !o.Fixed && _editing == o.Key;
            var chosen = rules.Chosen(o).Where(Can).ToList();
            var dot = new Ellipse { Width = 6, Height = 6, Fill = SettingsTheme.PaleGold, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Visibility = rules.Touched(o) ? Visibility.Visible : Visibility.Hidden, ToolTip = "已修改" };
            var name = SettingsTheme.Body(Shown(o.Short));
            name.VerticalAlignment = VerticalAlignment.Center;
            var acts = new TextBlock
            {
                Text = rules.Chosen(o).Count == 0 ? "不做" : chosen.Count == 0 ? "现在的形象里没有" : string.Join("、", chosen.Select(t => ActName(t))), FontSize = SettingsTheme.SmallSize + 0.5, Foreground = SettingsTheme.SubText,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 12, 0),
            };
            var trial = SettingsTheme.LinkButton("试做");
            trial.Margin = new Thickness(0, 0, 14, 0);
            trial.VerticalAlignment = VerticalAlignment.Center;
            trial.Click += (_, _) => Try(o, chosen);
            var toggle = SettingsTheme.Switch(on);
            toggle.LayoutTransform = new ScaleTransform(0.86, 0.86);
            toggle.Click += (_, _) => Save(o, $"「{Title(o)}」→ {(toggle.IsChecked == true ? "开" : "关")}", on: toggle.IsChecked == true);

            var line = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Shown(o.When) };
            foreach (var w in new[] { new GridLength(13), new GridLength(118), new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var cells = new FrameworkElement[] { dot, name, acts, trial, toggle };
            for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); line.Children.Add(cells[i]); }
            name.Opacity = acts.Opacity = on ? 1 : 0.45;
            if (o.Fixed) line.Cursor = null;
            else line.MouseLeftButtonUp += (_, _) => { _editing = editing ? null : o.Key; Draw(); };

            var body = new StackPanel { Children = { line } };
            if (editing) body.Children.Add(new ActRuleEditor(this, o, rules).Root);
            var row = new Border { Child = body, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 5, 6, 6), Margin = new Thickness(-8, 0, -6, 0), Background = editing ? SettingsTheme.Background : Brushes.Transparent, Tag = o.Key };
            if (!editing)
            {
                row.MouseEnter += (_, _) => row.Background = SettingsTheme.Background;
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            }
            return row;
        }

        /// <summary>提示里怎么叫这一条。</summary>
        internal static string Title(ActOccasion o) => Shown(o.Name);

        // ---------------- 做、存 ----------------

        /// <summary>挨个试：点一下做一样，再点做下一样。</summary>
        private void Try(ActOccasion o, IReadOnlyList<string> chosen)
        {
            var can = chosen.Select(t => t != ActBook.Native ? t : o.Own ?? t).Where(Host.Speech.Has).ToList();
            if (can.Count == 0) { _v.Toast(chosen.Count == 0 ? "这时候什么都不做" : chosen.Contains(ActBook.Native) ? "这一条照 VPet 原版的来" : "这几个动作，当前形象里都没有", undo: false); return; }
            int at = _turn.TryGetValue(o.Key, out int n) ? n % can.Count : 0;
            if (!Rehearse(can[at], o, can.Count > 1 ? $"（{at + 1}/{can.Count}，再点一次做下一个）" : "")) return;
            _turn[o.Key] = at + 1;
        }

        /// <summary>做一样给他看。返回做了没有。</summary>
        internal bool Rehearse(string tag, ActOccasion o, string more = "")
        {
            string? why = Host.Speech.Rehearse(tag, o.Part == ActBook.Low && Host.Speech.HasLow(tag));
            _v.Toast(why ?? $"她在做「{tag}」" + more, undo: false);
            return why == null;
        }

        internal void Save(ActOccasion o, string what, bool? on = null, IReadOnlyList<string>? acts = null, double? gap = null) => _v.Write(Section, what, ActRules.Patch(new[] { o }, Rules.With(o, on, acts, gap)));
    }
}
