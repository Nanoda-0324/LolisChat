#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet 自己的窗口跟着主面板的皮肤变色：把全局的主题色换成皮肤配出来的（<see cref="PetPalette"/>），和 VPet 换主题走同一条路，
    /// 开着的窗口当场就变。
    /// 她头顶的输入框、气泡、脚下的菜单各自带着一份颜色，不看全局的：它们归对话框、气泡样式和 <see cref="MenuSkin"/> 管。原来是什么都记着，脱掉、关掉、退出时放回去；不改 VPet 存的主题。
    /// 他在 VPet 设置里另选了主题，VPet 会把这些颜色重新写一遍：看得出来（<see cref="Chosen"/>），以他选的为准。只在 UI 线程用。
    /// </summary>
    internal static class PetTheme
    {
        /// <summary>换上去的，和它底下原来的那个。</summary>
        private static readonly Dictionary<string, (object mine, object? was)> Over = new Dictionary<string, (object, object?)>();
        private static object? _marker, _seen;   // 上次看到的：我们那份主题的记号、VPet 自己的主色
        private static bool _putting;

        /// <summary>VPet 换了主题：选的是我们那份（跟着皮肤）是 true，选了别的是 false。</summary>
        public static event Action<bool>? Chosen;

        /// <summary>挂在界面上看着主题色变没变：VPet 换主题没有事件，全局资源一换，引用它的地方会收到。</summary>
        private static readonly DependencyProperty ProbeProperty = DependencyProperty.RegisterAttached("Probe", typeof(object), typeof(PetTheme), new PropertyMetadata(null, (d, _) => Touched(d)));

        /// <summary>on：要是她的主窗口。菜单栏、输入框自己身上盖着皮肤的颜色，看不到全局的。</summary>
        public static void Watch(FrameworkElement on)
        {
            if (Application.Current?.Resources is not { } all) return;
            _marker = all[PetPalette.Marker];
            _seen = Was(all, "DARKPrimary");
            on.SetResourceReference(ProbeProperty, "DARKPrimary");
        }

        public static void Unwatch(FrameworkElement on) => on.ClearValue(ProbeProperty);

        private static void Touched(DependencyObject on)
        {
            if (_putting) return;
            // VPet 一个颜色一个颜色地换，等它换完再看
            on.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (Application.Current?.Resources is not { } all) return;
                object? marker = all[PetPalette.Marker], own = Was(all, "DARKPrimary");
                if (ReferenceEquals(own, _seen)) return;   // 是我们自己换的
                bool ours = !ReferenceEquals(marker, _marker);
                (_marker, _seen) = (marker, own);
                Chosen?.Invoke(ours);
            }));
        }

        /// <summary>现在换着没有。</summary>
        public static bool On => Over.Count > 0;

        /// <summary>VPet 自己的颜色：我们没换过的就是现在的。</summary>
        private static object? Was(ResourceDictionary all, string name) => Over.TryGetValue(name, out var o) && ReferenceEquals(all[name], o.mine) ? o.was : all[name];

        /// <summary>换上；null = 都放回去。</summary>
        public static void Wear(PanelDress? dress)
        {
            if (Application.Current?.Resources is not { } all) return;
            _putting = true;
            try
            {
                if (dress == null)
                {
                    foreach (var (name, o) in Over)
                    {
                        if (!ReferenceEquals(all[name], o.mine)) continue;   // 中间 VPet 换过主题：已经是新的了
                        if (o.was == null) all.Remove(name); else all[name] = o.was;
                    }
                    Over.Clear();
                    return;
                }
                var c = dress.Accent.Color;
                var colors = PetPalette.From(new LookColor(c.R, c.G, c.B));
                foreach (var (name, color) in colors) Put(name, name == PetPalette.Shadow ? Of(color) : Solid(color, 255));
                foreach (string name in PetPalette.SheerOf) foreach (var (suffix, alpha) in PetPalette.Sheer) Put(name + suffix, Solid(colors[name], alpha));
            }
            finally { _putting = false; }

            void Put(string name, object mine)
            {
                object? was = Was(all, name);
                Over[name] = (mine, was);
                all[name] = mine;
            }
        }

        private static Color Of(LookColor c) => Color.FromRgb(c.R, c.G, c.B);

        private static SolidColorBrush Solid(LookColor c, byte alpha)
        {
            var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }
    }
}
