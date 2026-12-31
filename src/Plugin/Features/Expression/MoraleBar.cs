using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Companion;
using Panuon.WPF.UI;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet 自己的状态面板（菜单「面板」：等级、金钱、经验、体力、心情、饱腹、口渴）最下面加一行「心气」。
    /// 照着「心情」那一行搭（同样的进度条样式和位置），粉底白字：填充是粉色、条上的数字是白的、底槽淡粉；
    /// 右边那栏写档位（「平常」「有点开心」），字也是粉色。
    /// 不改 VPet 原来的那几行，只在网格末尾加一行；拿不到「心情」那根条（VPet 改版）就不加。只在 UI 线程调。
    /// 点子来自创意工坊「情绪对话」的满足度条。
    /// </summary>
    internal sealed class MoraleBar
    {
        private readonly LolisChatPlugin _host;
        private Grid _grid;
        private RowDefinition _row;
        private TextBlock _label, _word;
        private ProgressBar _bar;
        private VPet_Simulator.Core.ToolBar _toolbar;

        /// <summary>粉底白字：填充粉、底槽淡粉、条上的字白（Panuon 的进度条：Foreground 是填充，InvertedForeground 是压在填充上的字）。</summary>
        private static readonly Brush Fill = Frozen(0xE9, 0x8C, 0xAC), Track = Frozen(0xF8, 0xE3, 0xEA);
        private static Brush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

        private const string About = "LolisChat 的心气：你理她、夸她、摸她、喂她会上升，冷落她、凶她会下降";

        public MoraleBar(LolisChatPlugin host) { _host = host; }

        public bool Attached => _bar != null;

        /// <summary>加上那一行；已经加过、或者搭不起来返回 false（原因写日志）。</summary>
        public bool Attach()
        {
            if (Attached) return false;
            try
            {
                _toolbar = _host.MW.Main.ToolBar;
                _grid = _toolbar?.gdPanel;
                var t = typeof(VPet_Simulator.Core.ToolBar);
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var feeling = t.GetField("pFeeling", any)?.GetValue(_toolbar) as ProgressBar;
                var rate = t.GetField("tFeeling", any)?.GetValue(_toolbar) as TextBlock;
                if (_grid == null || feeling == null) { Log.Write("心气条：VPet 的状态面板里找不到「心情」那根条，不加"); return false; }
                int row = Grid.GetRow(feeling);
                var label = _grid.Children.OfType<TextBlock>().FirstOrDefault(x => Grid.GetRow(x) == row && Grid.GetColumn(x) == 0);

                _row = new RowDefinition { Height = row < _grid.RowDefinitions.Count ? _grid.RowDefinitions[row].Height : new GridLength(30) };
                _grid.RowDefinitions.Add(_row);
                int r = _grid.RowDefinitions.Count - 1;

                _label = new TextBlock { Text = "心气" };
                if (label != null) Copy(label, _label);
                Place(_label, r, label);

                _bar = new ProgressBar();
                Copy(feeling, _bar);
                _bar.Minimum = 0;
                _bar.Maximum = 100;
                Place(_bar, r, feeling);
                ProgressBarHelper.AddGeneratingPercentTextHandler(_bar, OnPercent);
                _bar.Foreground = Fill;
                _bar.Background = Track;
                ProgressBarHelper.SetInvertedForeground(_bar, Brushes.White);

                _word = new TextBlock();
                if (rate != null) Copy(rate, _word);
                Place(_word, r, rate);

                _grid.Children.Add(_label);
                _grid.Children.Add(_bar);
                _grid.Children.Add(_word);
                _toolbar.EventMenuPanelShow += Refresh;
                Refresh();
                Log.Write("心气条：加进了 VPet 的状态面板（菜单「面板」最下面一行）");
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("心气条：没加上 " + ex.Message);
                Detach();
                return false;
            }
        }

        /// <summary>拿掉那一行（设置关了、mod 退出）。</summary>
        public void Detach()
        {
            try
            {
                if (_toolbar != null) _toolbar.EventMenuPanelShow -= Refresh;
                if (_grid != null)
                {
                    foreach (var e in new UIElement[] { _label, _bar, _word }) if (e != null) _grid.Children.Remove(e);
                    if (_row != null) _grid.RowDefinitions.Remove(_row);
                }
            }
            catch (Exception ex) { Log.Write("心气条：拿掉时出错 " + ex.Message); }
            _label = _word = null; _bar = null; _row = null; _grid = null; _toolbar = null;
        }

        /// <summary>按现在的心气刷新（面板开着时每几秒一次；打开面板时马上一次）。心气关着就藏起来。</summary>
        public void Refresh()
        {
            if (_bar == null) return;
            try
            {
                var m = _host.Morale;
                bool on = m != null && _host.ProactiveConfig.Morale.Enabled;
                var vis = on ? Visibility.Visible : Visibility.Collapsed;
                _label.Visibility = _bar.Visibility = _word.Visibility = vis;
                if (!on) return;
                double v = Math.Round(m.Value, 1);
                if (_bar.Value != v) _bar.Value = v;
                string word = m.Level;
                if (_word.Text != word) _word.Text = word;
                _word.Foreground = Fill;
                _word.ToolTip = _label.ToolTip = About + (m.ContentNote() is string calm ? "\n" + calm : "");
            }
            catch (Exception ex) { Log.Write("心气条：刷新出错 " + ex.Message); }
        }

        /// <summary>条上的字：「62 / 100」（每次重画字时把粉底白字重设一下，免得被 VPet 的样式盖回去）。</summary>
        private void OnPercent(object sender, GeneratingPercentTextRoutedEventArgs e)
        {
            e.Text = $"{e.Value:0} / 100";
            if (!ReferenceEquals(_bar.Foreground, Fill)) _bar.Foreground = Fill;
            if (!ReferenceEquals(ProgressBarHelper.GetInvertedForeground(_bar), Brushes.White)) ProgressBarHelper.SetInvertedForeground(_bar, Brushes.White);
        }

        /// <summary>照抄一个控件的本地属性（样式、对齐、Panuon 的附加属性……），名字、行、数值、绑定这些不抄。</summary>
        private static void Copy(DependencyObject from, DependencyObject to)
        {
            var e = from.GetLocalValueEnumerator();
            while (e.MoveNext())
            {
                var dp = e.Current.Property;
                if (dp.ReadOnly || dp == FrameworkElement.NameProperty || dp == Grid.RowProperty || dp == RangeBase.ValueProperty
                    || dp == RangeBase.MaximumProperty || dp == RangeBase.MinimumProperty || dp == TextBlock.TextProperty || dp == FrameworkElement.TagProperty) continue;
                object v = from.ReadLocalValue(dp);
                if (v is Expression || v == DependencyProperty.UnsetValue) continue;   // 绑定、动态资源这类不搬
                try { to.SetValue(dp, v); } catch { }
            }
        }

        /// <summary>放进第 row 行，列、跨列照着参照的那个控件。</summary>
        private static void Place(UIElement e, int row, UIElement like)
        {
            Grid.SetRow(e, row);
            if (like == null) return;
            Grid.SetColumn(e, Grid.GetColumn(like));
            Grid.SetColumnSpan(e, Grid.GetColumnSpan(like));
        }
    }
}
