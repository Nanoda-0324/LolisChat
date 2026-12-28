using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 举牌子时画在牌面上的那一层：盖在 VPet 两个动画层的上面，跟着一起缩放，不接鼠标（点开还是点气泡）。
    /// 牌面在哪由动作包的 showcard.json 定（<see cref="ShowBoard"/>）。只在 UI 线程上调。
    /// </summary>
    internal sealed class PoseBoard : IDisposable
    {
        private readonly LolisChatPlugin _host;
        private ShowBoard _place;
        private bool _looked;
        private Grid _layer;

        public PoseBoard(LolisChatPlugin host) { _host = host; }

        /// <summary>牌面上放什么；举起来的时候才做。</summary>
        public Func<UIElement> Content { get; set; }

        public bool Ready
        {
            get
            {
                if (_looked) return _place != null;
                _looked = true;
                try { _place = _host.MW.MODPath?.Select(m => ShowBoard.Read(Path.Combine(m.FullName, "pet", ShowBoard.FileName))).FirstOrDefault(p => p != null); }
                catch (Exception ex) { Log.Write("举牌子：读不到牌面的位置 " + ex.Message); }
                return _place != null;
            }
        }

        public void Show()
        {
            if (Content == null || !Ready || _host.MW.Main.PetGrid?.Parent is not Panel parent) return;
            Clear();
            var inside = Content();
            if (inside == null) return;
            static GridLength Part(double share) => new GridLength(Math.Max(0, share), GridUnitType.Star);
            var at = _place.For(LowArt.Low(_host.MW));
            _layer = new Grid { IsHitTestVisible = false, Opacity = 0 };
            foreach (double w in new[] { at.Left, at.Width, 1 - at.Left - at.Width }) _layer.ColumnDefinitions.Add(new ColumnDefinition { Width = Part(w) });
            foreach (double h in new[] { at.Top, at.Height, 1 - at.Top - at.Height }) _layer.RowDefinitions.Add(new RowDefinition { Height = Part(h) });
            Grid.SetColumn(inside, 1);
            Grid.SetRow(inside, 1);
            _layer.Children.Add(inside);
            int above = Math.Max(parent.Children.IndexOf(_host.MW.Main.PetGrid), parent.Children.IndexOf(_host.MW.Main.PetGrid2)) + 1;
            parent.Children.Insert(above, _layer);
            Fade(_layer, 1, null);
        }

        public void Hide()
        {
            Content = null;
            var layer = _layer;
            if (layer == null) return;
            _layer = null;
            Fade(layer, 0, () => (layer.Parent as Panel)?.Children.Remove(layer));
        }

        private void Clear()
        {
            (_layer?.Parent as Panel)?.Children.Remove(_layer);
            _layer = null;
        }

        private static void Fade(UIElement what, double to, Action done)
        {
            var fade = new DoubleAnimation(to, TimeSpan.FromMilliseconds(120));
            if (done != null) fade.Completed += (_, __) => done();
            what.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        /// <summary>牌面上的一张画（放得下就完整显示）。</summary>
        public static UIElement Picture(ImageSource picture) => new Image { Source = picture, Stretch = Stretch.Uniform };

        /// <summary>牌面上的几个字（书名、标题）。</summary>
        public static UIElement Words(string title) => new Viewbox
        {
            Child = new TextBlock { Text = ShowBoard.Words(title), FontSize = 20, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x52, 0x4C)) },
            Stretch = Stretch.Uniform,
        };

        public void Dispose() => Clear();
    }
}
