#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置「LolisActions」页的动作库：现在的形象里有的动作都摆出来，点名字她马上做给他看，右键看用在哪。
    /// 我们画的分平常的、低落时的两排，每个都有开关（「body.off」）；低落那一排另归总开关「低落时的动作」管，它关着就都关着、拨不动。
    /// 从 VPet 自带的画里挑出来、由 LolisChat 另外安排的单列一排「原版改编」，写着用的哪一段、什么时候放。全用官方画的就不在「平常」「VPet 自带」里再列一遍。
    /// VPet 自带的、别的 mod 带来的没有开关，只当图鉴看：自带的分好类，写着 VPet 什么时候会放（<see cref="ActAtlas"/>）。
    /// </summary>
    internal sealed class ActLibrary
    {
        private const string Section = "body";
        private static readonly string[] Shelves = { "平常", "低落时", "原版改编", "VPet 自带", "其他" };
        private const int Usual = 0, Low = 1, Recut = 2, Stock = 3, Other = 4;
        private static int _shelf = 1;   // 看的是哪一排：换页回来还在

        private readonly SettingsView _v;
        private readonly StackPanel _root = new StackPanel();

        public FrameworkElement Root => _root;

        public ActLibrary(SettingsView v)
        {
            _v = v;
            v.Watch(Section, Draw);
            v.Watch("expression", Draw);   // 坐着也能聊、她会做动作
            v.Watch("companion", Draw);   // 「低落时的动作」在那一节
            Draw();
        }

        private IReadOnlyList<string> Off => _v.Host.Settings.Body.Value.Off;
        /// <summary>开着没有；不是我们的没有开关，都算开着。</summary>
        private bool Open(ActEntry a) => !a.Ours || (a.Shelf != ActShelf.Low || LowOn) && !Off.Contains(a.Name);
        /// <summary>总开关「低落时的动作」。</summary>
        private bool LowOn => _v.Host.ProactiveConfig.Morale.LowActions;

        private void Draw()
        {
            _root.Children.Clear();
            var have = _v.Host.Speech.Catalog;
            var shown = Enumerable.Range(0, Shelves.Length).Select(i => have.Where(a => On(a, i)).ToList()).ToList();
            if (shown[^1].Count == 0) shown.RemoveAt(shown.Count - 1);
            if (_shelf > shown.Count) _shelf = 1;
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var pick = SettingsTheme.Segments(shown.Select((s, i) => $"{Shelves[i]} {s.Count}").ToList(), _shelf, n => { _shelf = n; Draw(); });
            DockPanel.SetDock(pick, Dock.Left);
            top.Children.Add(pick);
            if (Off.Count > 0 && _shelf <= Recut + 1)
            {
                var all = SettingsTheme.LinkButton($"已关闭 {Off.Count} 个，全部开启");
                all.HorizontalAlignment = HorizontalAlignment.Right;
                all.VerticalAlignment = VerticalAlignment.Center;
                all.Click += (_, _) => Save("开启全部动作", new List<string>());
                top.Children.Add(all);
            }
            _root.Children.Add(top);
            for (int i = 0; i < shown.Count; i++)
            {
                if (_v.ExpandsAll) _root.Children.Add(SettingsTheme.Small(Shelves[i]));   // 渲染预览：每排都摆出来
                else if (i != _shelf - 1) continue;
                if (shown[i].Count == 0) { _root.Children.Add(SettingsTheme.Small(i == Recut ? "当前形象没有可用的 VPet 自带动作。" : "需要安装动作模组「LolisActions」。", SettingsTheme.Faint)); continue; }
                if (i == Recut) { _root.Children.Add(Table(shown[i])); continue; }
                if (i == Stock) { Atlas(shown[i]); continue; }
                if (i == Other) { _root.Children.Add(Chips(shown[i])); continue; }
                bool low = i == Low;
                if (low && !LowOn) _root.Children.Add(Note("上面的「低落时的动作」已关闭，这一排动作都不会做。", 0));
                _root.Children.Add(Tiles(shown[i], low));
            }
        }

        /// <summary>这一样摆在哪一排。低落那一排跟着总开关走，用官方画的也照样留着；只有一种心情用官方画的，两边都有。</summary>
        private static bool On(ActEntry a, int shelf) => shelf switch
        {
            Usual => a.Shelf == ActShelf.Ours && (a.From == null || a.Mixed),
            Low => a.Shelf == ActShelf.Low,
            Recut => a.From != null,
            Stock => a.Shelf == ActShelf.Stock && a.From == null,
            _ => a.Shelf == ActShelf.Other,
        };

        private static FrameworkElement Note(string text, double above)
        {
            var note = SettingsTheme.Small(text, SettingsTheme.Faint);
            note.Margin = new Thickness(0, above, 0, 6);
            return note;
        }

        /// <summary>图鉴：VPet 自带的一类一类摆，每类说明它什么时候放。</summary>
        private void Atlas(IReadOnlyList<ActEntry> stock)
        {
            foreach (var (name, when, acts) in ActAtlas.Of(stock))
            {
                var head = SettingsTheme.Body(name);
                head.Margin = new Thickness(0, _root.Children.Count == 1 ? 0 : 8, 0, 0);
                _root.Children.Add(head);
                _root.Children.Add(Note(when, 1));
                _root.Children.Add(Chips(acts));
            }
        }

        private WrapPanel Chips(IReadOnlyList<ActEntry> acts)
        {
            var chips = new WrapPanel();
            foreach (var a in acts)
            {
                var chip = ActChip.Make(a.Name, $"{a.About}。点击后，她会做一遍", true, () => Try(a.Name, low: false));
                chip.MouseRightButtonUp += (_, _) => Links(a, chip);
                chips.Children.Add(chip);
            }
            return chips;
        }

        /// <summary>原版改编：一行一个，用的哪一段、什么时候放。</summary>
        private FrameworkElement Table(IReadOnlyList<ActEntry> acts)
        {
            var grid = new Grid();
            foreach (var width in new[] { GridLength.Auto, new GridLength(172), new GridLength(1, GridUnitType.Star) }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            void Put(FrameworkElement what, int column)
            {
                what.VerticalAlignment = VerticalAlignment.Center;
                if (column > 0) what.Margin = new Thickness(6, 0, 6, 8);
                Grid.SetRow(what, grid.RowDefinitions.Count - 1);
                Grid.SetColumn(what, column);
                grid.Children.Add(what);
            }
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Put(SettingsTheme.Small("用的是 VPet 的哪一段", SettingsTheme.Faint), 1);
            Put(SettingsTheme.Small("什么时候做", SettingsTheme.Faint), 2);
            foreach (var a in acts.OrderBy(a => !a.Ours))   // 有开关的在前
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Put(Tile(a, 127, happy: a.Mixed), 0);
                Put(SettingsTheme.Small(a.From!), 1);
                Put(SettingsTheme.Small(When(a)), 2);
            }
            return grid;
        }

        /// <summary>这个动作现在用在哪些时候：照他改过的规矩算，关着的那几条不写。</summary>
        private string When(ActEntry a)
        {
            if (!Open(a)) return "已关闭，不会做";
            var body = _v.Host.Settings.Body.Value;
            var expression = _v.Host.Settings.Bubble.Value;
            var morale = _v.Host.ProactiveConfig.Morale;
            // 单条规矩可以开着，整组却关着。睡前那次独立于平常的心气调度。
            bool Enabled(ActOccasion o) => o.Group switch
            {
                ActBook.Touch => body.Reactions && (o.Part != ActBook.Low || morale.Enabled),
                ActBook.Heard => body.Answer,
                ActBook.Cue => body.Cues,
                ActBook.Idle => body.IdleActions && (o.Name == ActBook.Bed || morale.Enabled
                    && (o.Name is not ("干活歇一下" or "晚上干活歇一下") || body.WorkBreakMinutes > 0)),
                _ => false,
            };
            var at = ActLinks.Of(a, new ActRules(body.Rules), morale.LowStyle).Where(l => expression.Actions && l.On && !l.Stock && Enabled(l.Where))
                .GroupBy(l => ActRulesPanel.CardOf(l.Where.Group)).Select(g => $"{g.Key}（{string.Join("、", g.Select(l => ActRulesPanel.Title(l.Where)))}）").ToList();
            // 这一排的标签来自当前形象，Open 已查单项开关。设置改完时 MoodTag.Actions 要等界面下一拍才刷新。
            if (a.Tag && body.Talk && expression.Actions) at.Insert(0, ActPlacesPanel.Talk);
            if (ActPlaces.Of(a.Graph) is { } place && (a.Mixed ? expression.SitTalk : expression.Actions)) at.Add(place.When);
            return at.Count > 0 ? string.Join("、", at) : "目前没有用到";
        }

        private FrameworkElement Tiles(IReadOnlyList<ActEntry> acts, bool low)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, -8, 0) };
            foreach (var a in acts) wrap.Children.Add(Tile(a, low ? 139 : 127));
            return wrap;
        }

        /// <summary>一块：名字点了试做，右键看用在哪；我们的带开关。</summary>
        /// <param name="happy">试做时放高兴的那一份。</param>
        private Border Tile(ActEntry a, double width, bool happy = false)
        {
            bool low = a.Shelf == ActShelf.Low, free = !low || LowOn, on = Open(a);
            var line = new DockPanel();
            if (a.Ours)
            {
                var toggle = SettingsTheme.Switch(on);
                toggle.LayoutTransform = new ScaleTransform(0.76, 0.76);
                toggle.IsEnabled = free;
                if (!free) toggle.Opacity = 0.45;
                toggle.ToolTip = on ? "关掉：什么时候都不做" : "打开";
                toggle.Click += (_, _) => Save(on ? $"不做「{a.Name}」" : $"恢复「{a.Name}」", on ? Off.Append(a.Name).ToList() : Off.Where(t => t != a.Name).ToList());
                DockPanel.SetDock(toggle, Dock.Right);
                line.Children.Add(toggle);
            }
            var name = new TextBlock { Text = a.Name, FontSize = SettingsTheme.BodySize, Foreground = SettingsTheme.Text, Opacity = on ? 1 : 0.45, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var play = new Border { Child = name, Background = Brushes.Transparent, Cursor = Cursors.Hand, Padding = new Thickness(10, 5, 4, 6), ToolTip = $"{a.About}。点击后，她会做一遍，右键查看用途" };
            play.MouseLeftButtonUp += (_, _) => { if (happy) TryHappy(a.Name); else Try(a.Name, low); };
            line.Children.Add(play);
            var tile = new Border { Child = line, Width = width, Padding = new Thickness(0, 0, 6, 0), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(9), Background = SettingsTheme.Background };
            tile.MouseEnter += (_, _) => tile.Background = SettingsTheme.Hover;
            tile.MouseLeave += (_, _) => tile.Background = SettingsTheme.Background;
            tile.MouseRightButtonUp += (_, _) => Links(a, tile);
            return tile;
        }

        /// <summary>右键：这个动作用在哪几条规矩里，点一条就翻过去。</summary>
        private void Links(ActEntry a, FrameworkElement at)
        {
            var body = _v.Host.Settings.Body.Value;
            var links = ActLinks.Of(a, new ActRules(body.Rules), _v.Host.ProactiveConfig.Morale.LowStyle);
            var menu = new ContextMenu { PlacementTarget = at };
            void Line(string text, Action? go)
            {
                var item = new MenuItem { Header = text, IsEnabled = go != null };
                if (go != null) item.Click += (_, _) => go();
                menu.Items.Add(item);
            }
            bool said = a.Ours && a.Tag && body.Talk;
            var place = a.Ours ? ActPlaces.Of(a.Graph) : null;
            Line(links.Count > 0 || said || place != null ? $"「{a.Name}」用于" : $"「{a.Name}」没有关联的项目", null);
            menu.Items.Add(new Separator());
            foreach (var l in links)
                Line($"{ActRulesPanel.CardOf(l.Where.Group)} · {ActRulesPanel.Title(l.Where)}" + (l.Stock ? "（VPet 原版）" : "") + (l.On ? "" : "（已关闭）"), () => ActRulesPanel.Show(_v, l.Where));
            if (said) Line("说话时 · 她自己挑", () => _v.Open(SettingsPages.Acts, "说话时"));
            if (place != null) Line($"{ActPlacesPanel.Pose} · {place.Name}", () => _v.Open(SettingsPages.Acts, ActPlacesPanel.Pose));
            if (!a.Ours) Line(a.About, null);
            menu.IsOpen = true;
        }

        private void Try(string tag, bool low) => _v.Toast(_v.Host.Speech.Rehearse(tag, low && _v.Host.Speech.HasLow(tag)) ?? $"她在做「{tag}」", undo: false);

        private void TryHappy(string tag) => _v.Toast(_v.Host.Speech.RehearseHappy(tag) ?? $"她在做「{tag}」（高兴时的）", undo: false);

        private void Save(string what, List<string> off) =>
            _v.Write(Section, what, new Dictionary<string, JsonNode> { ["off"] = off.Count == 0 ? null! : JsonSerializer.SerializeToNode(off, KernelJson.Settings)! });
    }
}
