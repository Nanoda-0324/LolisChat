#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Companion;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 不归规矩挑的那些动作用在哪：「姿势」卡下面列到了时候就用的（<see cref="ActPlaces"/>），「说话时」卡下面列她说话时自己挑的。
    /// 只摆出来看、点了做给他看；单独开关在动作库，关着的在这里变淡。
    /// </summary>
    internal sealed class ActPlacesPanel
    {
        /// <summary>放在哪张卡里。</summary>
        internal const string Pose = "姿势", Talk = "说话时";

        private readonly SettingsView _v;
        private readonly string _card;
        private readonly StackPanel _root = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

        public FrameworkElement Root => _root;

        public ActPlacesPanel(SettingsView v, string card)
        {
            _v = v;
            _card = card;
            v.Watch("body", Draw);
            Draw();
        }

        private void Draw()
        {
            _root.Children.Clear();
            var ours = _v.Host.Speech.Catalog.Where(e => e.Ours && e.Of == null).ToList();
            if (_card == Talk)
            {
                Row("平常", "按这句话的心情选择", ours.Where(e => e.Tag && e.Shelf == ActShelf.Ours));
                Row("低落时", "低落时才选择这些", ours.Where(e => e.Tag && e.Shelf == ActShelf.Low));
                return;
            }
            foreach (var p in ActPlaces.All) Row(p.Name, p.When, ours.Where(e => ActPlaces.Of(e.Graph) == p));
        }

        private void Row(string name, string when, IEnumerable<ActEntry> acts)
        {
            var off = _v.Host.Settings.Body.Value.Off;
            var chips = new WrapPanel();
            foreach (var a in acts)
            {
                bool on = !off.Contains(a.Name);
                var chip = ActChip.Make(a.Name, on ? $"{a.About}。点击后，她会做一遍" : "在动作库中已关闭", true, () => _v.Toast(_v.Host.Speech.Rehearse(a.Name, low: false) ?? $"她在做「{a.Name}」", undo: false));
                chip.Opacity = on ? 1 : 0.45;
                chips.Children.Add(chip);
            }
            if (chips.Children.Count == 0) return;   // 现在的形象里没有
            var title = SettingsTheme.Body(name);
            title.Margin = new Thickness(0, 2, 0, 0);
            title.ToolTip = when;
            var line = new Grid { Margin = new Thickness(0, 2, 0, 0), Tag = name };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(chips, 1);
            line.Children.Add(title);
            line.Children.Add(chips);
            _root.Children.Add(line);
        }
    }
}
