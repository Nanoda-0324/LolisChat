#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LolisChat.Core;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 样子怎么给他看：「装扮」那张卡（一种一行，点一下换上），和到手那下右下角的卡片。
    /// 小铺开着时在小铺的「已拥有」里（<see cref="ShopView"/>），关着在回忆册里：贴纸还没攒够的也列，淡着，写还差几枚。
    /// </summary>
    internal static class LooksCard
    {
        /// <summary>按什么先后排。</summary>
        public static readonly LookKind[] Kinds = { LookKind.Panel, LookKind.Bubble, LookKind.Pat, LookKind.Paper, LookKind.Chat };

        /// <summary>先试再决定的：贴纸样式、对话框的小样就是成品，不另外试。</summary>
        public static bool CanTry(LookKind kind) => kind is LookKind.Bubble or LookKind.Pat or LookKind.Panel;

        /// <summary>一种一段：一行小标题，下面一排格子。</summary>
        public static StackPanel Sections<T>(IReadOnlyList<T> rows, Func<T, LookKind> kindOf, Func<T, Border> tile, Func<LookKind, Border>? first = null, Func<LookKind, UIElement?>? under = null)
        {
            var body = new StackPanel();
            foreach (var kind in Kinds)
            {
                var list = rows.Where(r => kindOf(r) == kind).ToList();
                if (list.Count == 0) continue;
                body.Children.Add(Head(Looks.Label(kind), body.Children.Count == 0));
                var shelf = new Shelf();
                if (first != null) shelf.Children.Add(first(kind));
                foreach (var r in list) shelf.Children.Add(tile(r));
                body.Children.Add(shelf);
                if (under?.Invoke(kind) is { } more) body.Children.Add(more);
            }
            return body;
        }

        /// <summary>他有的，一种一段，头一格总是「原来的」。</summary>
        /// <param name="wear">点了一格：哪一种、换成哪件（null = 原来的）。</param>
        /// <param name="under">这一种底下再接点什么（皮肤的两个开关）。</param>
        public static StackPanel Wearing(IReadOnlyList<LookRow> rows, Action<LookKind, string?> wear, Func<LookKind, UIElement?>? under = null) =>
            Sections(rows.OrderByDescending(r => r.Unlocked).ToList(), r => r.Look.Kind,
                r => Row(r.Look.Kind, r.Look, r.Worn, r.Unlocked ? null : $"还差 {r.Left} 枚贴纸", wear),
                kind => Row(kind, null, !rows.Any(r => r.Look.Kind == kind && r.Worn), null, wear), under);

        /// <summary>回忆册里的「装扮」那张卡。</summary>
        public static Border Build(IReadOnlyList<LookRow> rows, Action<LookKind, string?> wear) => PanelParts.Card("装扮", "攒贴纸解锁，只改变外观，不消耗贴纸，随时可以换回。", Wearing(rows, wear));

        private static Border Row(LookKind kind, LookItem? look, bool worn, string? locked, Action<LookKind, string?> wear)
        {
            var key = locked != null ? null : LookTile.Key(worn ? "使用中" : "换上", worn ? null : () => wear(kind, look?.Id), worn);
            var tile = LookTile.Build(kind, look, locked == null ? null : LookTile.Note(locked), key, worn, dim: locked != null);
            if (worn || locked != null) return tile;
            tile.Cursor = Cursors.Hand;   // 点小样也算
            tile.MouseLeftButtonUp += (_, _) => wear(kind, look?.Id);
            return tile;
        }

        public static FrameworkElement Head(string text, bool first)
        {
            var name = SettingsTheme.Small(text);
            name.Margin = new Thickness(0, 0, 8, 1);
            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center }.Follow(Border.BackgroundProperty, nameof(PanelDress.Edge));
            DockPanel.SetDock(name, Dock.Left);
            return new DockPanel { Margin = new Thickness(0, first ? 0 : 4, 0, 8), Children = { name, line } };
        }

        /// <summary>到手那张角落卡片的内容：一件一行，后面有「换上」。</summary>
        public static FrameworkElement News(IReadOnlyList<LookItem> news, LooksModule looks)
        {
            var rows = new StackPanel();
            foreach (var look in news)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                bool worn = looks.Rows().Any(r => r.Look == look && r.Worn);   // 卡片重画（后面又排了一张）时，换上了的还写着换上了
                var go = SettingsTheme.GoLink(worn ? "已换上" : "换上", SettingsTheme.BodySize);
                go.IsEnabled = !worn;
                go.VerticalAlignment = VerticalAlignment.Center;
                go.Margin = new Thickness(14, 0, 0, 0);
                go.Click += (_, __) => { if (looks.Wear(look.Kind, look.Id, keep: true)) { go.Content = "已换上"; go.IsEnabled = false; } };
                DockPanel.SetDock(go, Dock.Right);
                row.Children.Add(go);
                var sample = LookPreview.Tiny(look, 76);
                sample.VerticalAlignment = VerticalAlignment.Center;
                sample.Margin = new Thickness(0, 0, 10, 0);
                DockPanel.SetDock(sample, Dock.Left);
                row.Children.Add(sample);
                var name = SettingsTheme.Body(Looks.Title(look));
                name.FontWeight = FontWeights.SemiBold;
                row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, SettingsTheme.Small(look.About) } });
                rows.Children.Add(row);
            }
            return rows;
        }
    }
}
