#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 「玩法」那一行：省钱 / 陪伴 / 热闹（表在 <see cref="PlayStyles"/>）。点一套先列出要改哪几项，点「确认」才写，能撤销。
    /// 设置页和新手引导共用；怎么写、撤销摆在哪由用的地方给。别处改了设置，亮的那一套跟着变；不用了要 <see cref="Detach"/>。
    /// </summary>
    internal sealed class PlayStylePicker
    {
        private static readonly PlayStyleTable Table = PlayStyles.All;

        private readonly SettingsStore _store;
        private readonly Func<string, (ISettingsSource source, Dictionary<string, System.Text.Json.Nodes.JsonNode?> values)[], string?> _apply;
        private readonly StackPanel _root = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        private readonly List<ISettingsSource> _sources;
        private int _asking = -1;   // 正列着给他看的是哪一套；-1 = 没在问
        private string? _trouble;
        private bool _queued, _detached;

        /// <param name="apply">怎么写：说明、要改的几节 → 没成的原因（成了是 null）。</param>
        public PlayStylePicker(SettingsStore store, Func<string, (ISettingsSource source, Dictionary<string, System.Text.Json.Nodes.JsonNode?> values)[], string?> apply)
        {
            _store = store;
            _apply = apply;
            _sources = Table.Sections.Select(store.Section).ToList();
            foreach (var s in _sources) s.Changed += SettingsChanged;
            Draw();
        }

        public FrameworkElement Root => _root;

        /// <summary>写好了一套。</summary>
        public event Action? Applied;

        public void Detach()
        {
            _detached = true;
            foreach (var s in _sources) s.Changed -= SettingsChanged;
        }

        /// <summary>可能不在 UI 线程上来、一次改动会来好几下：合成一次重画。</summary>
        private void SettingsChanged()
        {
            _root.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_queued || _detached) return;
                _queued = true;
                _root.Dispatcher.BeginInvoke(new Action(() => { _queued = false; if (!_detached) Draw(); }), DispatcherPriority.Background);
            }));
        }

        private void Draw()
        {
            int now = Table.Current(_store.Section);
            if (_asking == now) _asking = -1;
            _root.Children.Clear();
            var pick = SettingsTheme.Segments(Table.Styles.Select(s => s.Name).ToList(), now + 1, level => { _asking = level - 1; _trouble = null; Draw(); });
            pick.VerticalAlignment = VerticalAlignment.Center;
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            label.Children.Add(SettingsTheme.Body("玩法"));
            label.Children.Add(SettingsTheme.Small(now >= 0 ? Table.Styles[now].Hint : "已手动调整", SettingsTheme.Faint));
            var row = new DockPanel();
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);
            row.Children.Add(label);
            _root.Children.Add(row);
            if (_asking >= 0) _root.Children.Add(Ask(_asking));
        }

        /// <summary>要改哪几项，点「确认」才写。</summary>
        private FrameworkElement Ask(int style)
        {
            string name = Table.Styles[style].Name;
            var changes = Table.Changes(style, _store.Section);
            var box = new StackPanel();
            box.Children.Add(SettingsTheme.Body($"换成「{name}」：{Table.Styles[style].Hint}。会修改这 {changes.Count} 项，其他不变："));
            foreach (var c in changes)
            {
                var line = SettingsTheme.Small($"· {c.Label}：{c.From} → {c.To}", SettingsTheme.SubText);
                line.Margin = new Thickness(0, 3, 0, 0);
                box.Children.Add(line);
            }
            var off = Table.StillOff(style, _store.Section);
            if (off.Count > 0)
            {
                var note = SettingsTheme.Small($"以下会产生费用的功能现在是关闭的，不会自动开启。需要时可以在「她的生活」里开启：{string.Join("、", off)}。", SettingsTheme.Faint);
                note.Margin = new Thickness(0, 6, 0, 0);
                box.Children.Add(note);
            }
            if (_trouble != null) box.Children.Add(SettingsTheme.Small("没有切换成功，设置没有变：" + _trouble, SettingsTheme.Bad));
            var yes = SettingsTheme.Button("确认", primary: true);
            yes.Click += (_, __) =>
            {
                _trouble = _apply($"玩法 → {name}", changes.Select(c => (c.Source, c.Values)).ToArray());
                if (_trouble == null) _asking = -1;
                Draw();
                if (_trouble == null) Applied?.Invoke();
            };
            var no = SettingsTheme.Button("取消");
            no.Click += (_, __) => { _asking = -1; Draw(); };
            box.Children.Add(new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children = { yes, no } });
            return new Border
            {
                Background = SettingsTheme.Tint(SettingsTheme.BlueGray, 0.08), BorderBrush = SettingsTheme.CardBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 8, 0, 4), Child = box,
            };
        }
    }
}
