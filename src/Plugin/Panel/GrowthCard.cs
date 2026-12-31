#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 回忆册「成长」那张卡：第一张画和最近的画并排、画画和研究到哪一档、做熟了的事、一路上哪天到了哪一档。
    /// 什么都还没有时 <see cref="Build"/> 返回 null，整张不放。这里是给他看的，可以有数字；给她的话在 <see cref="Growth"/>。
    /// </summary>
    internal sealed class GrowthCard
    {
        private const int StepsShown = 6;
        private const double PictureSide = 150;
        private readonly GrowthView _view;
        private readonly Skill[] _skills;
        private readonly IReadOnlyList<AlbumItem> _items;
        private readonly int _days;
        private readonly Action<string, bool>? _hide;
        private readonly Action<string>? _forget;
        private readonly StackPanel _rows = new StackPanel();

        /// <param name="days">今天是认识的第几天；不知道是 0。</param>
        /// <param name="hide">某样活以后聊天里提不提；截图用的样例没有。</param>
        /// <param name="forget">忘掉一句你们之间的话。</param>
        public GrowthCard(GrowthView view, (Skill? paint, Skill? research) skills, IReadOnlyList<AlbumItem> items, int days, Action<string, bool>? hide, Action<string>? forget = null)
        {
            _view = view;
            _skills = new[] { skills.paint, skills.research }.OfType<Skill>().Where(s => s.Works > 0).ToArray();
            _items = items;
            _days = days;
            _hide = hide;
            _forget = forget;
        }

        public Border? Build()
        {
            AddPictures();
            foreach (var s in _skills) _rows.Children.Add(Line(s));
            if (_view.Seen.Count > 0) _rows.Children.Add(Row("见识 · ", string.Join("，", _view.Seen)));
            AddPractices();
            AddWords();
            AddSteps();
            if (_rows.Children.Count == 0) return null;
            if (_view.Partial) _rows.Children.Add(Gap(SettingsTheme.Small("有几个月的记录无法读取，数量可能偏少。", SettingsTheme.Faint), 8));
            return PanelParts.Card("成长", (_days > 0 ? $"认识第 {_days} 天。" : "") + (_skills.Length > 0 ? "画画、研究每完成一件计 1 分，你点的每个 ♥ 计 2 分。" : ""), _rows);
        }

        /// <summary>画画、研究的一行：现在哪一档、做了几件、离下一档还差多少。</summary>
        public static TextBlock Line(Skill s)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = SettingsTheme.BodySize, Margin = new Thickness(0, 2, 0, 2) };
            line.Inlines.Add(new Run(s.Craft + " · ") { Foreground = SettingsTheme.SubText });
            line.Inlines.Add(new Run(s.Word) { FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Darken(SettingsTheme.GrayPink, 0.7) });
            line.Inlines.Add(new Run($"　{(s.Craft == "画画" ? $"画了 {s.Works} 张" : $"写了 {s.Works} 篇")}" + (s.Hearts > 0 ? $"，♥ {s.Hearts}" : "")
                + (s.NextWord == null ? "，已经是最高一档" : $"；再 {s.ToNext} 分到「{s.NextWord}」")) { Foreground = SettingsTheme.SubText });
            return line;
        }

        private static TextBlock Row(string head, string text) => new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = SettingsTheme.BodySize, Margin = new Thickness(0, 2, 0, 2),
            Inlines = { new Run(head) { Foreground = SettingsTheme.SubText }, new Run(text) { Foreground = SettingsTheme.Text } },
        };

        // ---------------- 两张画 ----------------

        private void AddPictures()
        {
            var all = _items.Where(i => i.Kind == AlbumKind.Painting && i.File != null && !i.Light).OrderBy(i => i.At).ToList();
            if (all.Count < 2 || all[0].At.Date == all[^1].At.Date) return;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            row.Children.Add(Picture("第一张", all[0], Proficiency.PaintLevels[0].word));
            row.Children.Add(new TextBlock { Text = "→", FontSize = 20, Foreground = SettingsTheme.Faint, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, PictureSide / 2 - 14, 14, 0) });
            row.Children.Add(Picture("最近一张", all[^1], _skills.FirstOrDefault(s => s.Craft == "画画")?.Word));
            _rows.Children.Add(row);
        }

        private static StackPanel Picture(string which, AlbumItem item, string? word)
        {
            var name = SettingsTheme.Small(which + "　" + Date(item.At), SettingsTheme.SubText);
            name.Margin = new Thickness(2, 6, 2, 0);
            var tile = new StackPanel { Width = PictureSide, Children = { PanelParts.Thumb(item.File, PictureSide, PictureSide, item.Title), name } };
            if (word != null) tile.Children.Add(new TextBlock { Text = word, FontSize = SettingsTheme.SmallSize + 0.5, Foreground = SettingsTheme.Text, Margin = new Thickness(2, 1, 2, 0) });
            return tile;
        }

        // ---------------- 做熟了的事 ----------------

        private void AddPractices()
        {
            var known = _view.Practices.Where(p => p.Level > 0).ToList();
            if (known.Count == 0) return;
            _rows.Children.Add(Head("做熟练的事", _hide == null ? "聊到这些时，她知道自己是否熟练。" : "不想让她提起哪件事，点一下即可。"));
            foreach (var level in known.Where(p => !Hidden(p)).GroupBy(p => p.Level))
            {
                var chips = new WrapPanel();
                foreach (var p in level) chips.Children.Add(Tag(p));
                var word = SettingsTheme.Small(Practices.Levels[level.Key - 1].Word, SettingsTheme.SubText);
                word.Width = 62;
                word.Margin = new Thickness(0, 3, 0, 0);
                DockPanel.SetDock(word, Dock.Left);
                _rows.Children.Add(new DockPanel { Margin = new Thickness(0, 3, 0, 0), Children = { word, chips } });
            }
            if (!known.Any(Hidden)) return;
            var off = new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { SettingsTheme.Small("她不提的：", SettingsTheme.Faint) } };
            foreach (var p in known.Where(Hidden)) off.Children.Add(Click(SettingsTheme.Small(p.Name + "　", SettingsTheme.SubText), "点击恢复", () => _hide?.Invoke(p.Key, false)));
            _rows.Children.Add(off);
        }

        private bool Hidden(Practice p) => _view.Hidden.Contains(p.Key);

        private Border Tag(Practice p)
        {
            string next = p.Next is { } n ? "\n" + string.Join("、", new[] { p.Times < n.Times ? $"再做 {n.Times - p.Times} 次" : null, p.Days < n.Days ? $"再有 {n.Days - p.Days} 天做过" : null }.OfType<string>()) + $"，就到「{n.Word}」" : "";
            var chip = SettingsTheme.Chip(p.Name, p.Level > Practices.Known ? SettingsTheme.PaleGold : SettingsTheme.BlueGray, $"做过 {p.Times} 次，前后 {p.Days} 天。第一次 {Date(p.First)}，最近一次 {Date(p.Last)}{next}");
            chip.Margin = new Thickness(0, 0, 6, 6);
            if (_hide == null || p.Level < Practices.Known) return chip;   // 会一点的本来就不提
            return Menu(chip, $"以后不再提「{p.Name}」", () => _hide(p.Key, true));
        }

        /// <summary>点一下弹出一项菜单。</summary>
        private static Border Menu(Border chip, string header, Action act)
        {
            chip.Cursor = Cursors.Hand;
            chip.MouseLeftButtonUp += (_, _) =>
            {
                var item = new MenuItem { Header = header };
                item.Click += (_, _) => act();
                new ContextMenu { Items = { item }, PlacementTarget = chip, IsOpen = true };
            };
            return chip;
        }

        // ---------------- 你们之间的话 ----------------

        private void AddWords()
        {
            if (_view.Words.Count == 0) return;
            _rows.Children.Add(Head("你们之间的话", _forget == null ? "只有你们俩懂。" : "只有你们俩懂。不想保留哪一句，点一下即可忘掉。"));
            var chips = new WrapPanel();
            foreach (var w in _view.Words)
            {
                var chip = SettingsTheme.Chip(w.Say, SettingsTheme.GrayPink, $"{w.Mean}\n{Date(w.Days[0])} 记下");
                chip.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(_forget == null ? chip : Menu(chip, $"忘掉「{w.Say}」", () => _forget(w.Say)));
            }
            _rows.Children.Add(chips);
        }

        // ---------------- 一路上 ----------------

        private void AddSteps()
        {
            if (_view.Steps.Count == 0) return;
            _rows.Children.Add(Head("一路上", null));
            var list = new StackPanel();
            void Fill(int count)
            {
                list.Children.Clear();
                foreach (var (day, text) in _view.Steps.Take(count))
                {
                    var date = SettingsTheme.Small(Date(day), SettingsTheme.Faint);
                    date.Width = 82;
                    DockPanel.SetDock(date, Dock.Left);
                    list.Children.Add(new DockPanel { Margin = new Thickness(0, 2, 0, 2), Children = { date, SettingsTheme.Small(text, SettingsTheme.Text) } });
                }
                if (_view.Steps.Count > count) list.Children.Add(Click(SettingsTheme.Small($"全部 {_view.Steps.Count} 条 ▾").Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink)), null, () => Fill(int.MaxValue)));
            }
            Fill(_view.Steps.Count <= StepsShown + 2 ? int.MaxValue : StepsShown);   // 只多一两条就不折了
            _rows.Children.Add(list);
        }

        // ---------------- 小零件 ----------------

        private StackPanel Head(string title, string? note)
        {
            var head = new StackPanel { Margin = new Thickness(0, _rows.Children.Count == 0 ? 0 : 12, 0, 4) };
            head.Children.Add(new TextBlock { Text = title, FontSize = SettingsTheme.BodySize, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Text });
            if (note != null) head.Children.Add(SettingsTheme.Small(note));
            return head;
        }

        private static T Gap<T>(T e, double top) where T : FrameworkElement { e.Margin = new Thickness(0, top, 0, 0); return e; }

        private static TextBlock Click(TextBlock t, string? tip, Action act)
        {
            t.Cursor = Cursors.Hand;
            t.ToolTip = tip;
            t.MouseLeftButtonUp += (_, _) => act();
            return t;
        }

        private static string Date(DateTime t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
