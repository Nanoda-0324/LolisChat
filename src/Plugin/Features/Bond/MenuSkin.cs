#nullable enable
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Panuon.WPF.UI;
using ToolBar = VPet_Simulator.Core.ToolBar;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她脚下那排菜单（投喂、面板、互动……）跟着主面板的皮肤变色。那是 VPet 自己的界面：和气泡一样（<see cref="BubbleSkin"/>），
    /// 只在它身上盖一份同名的主题色，拿掉就变回 VPet 现在的主题；不挪位置、不改大小、不动里面的东西。只在 UI 线程用。
    /// 盖在状态面板和那排菜单各自身上，不盖在整个 ToolBar 上：她头顶的输入框也装在里面，那是对话框样式管的（<see cref="LolisTalkBox.Wear"/>）。
    /// </summary>
    internal static class MenuSkin
    {
        /// <summary>VPet 的菜单、状态面板用到的主题色名，各换成皮肤里的哪一个。底（DARKPrimaryText）另外说。</summary>
        private static readonly (string name, System.Func<PanelDress, object> color)[] Names =
        {
            ("DARKPrimary", d => d.Ink), ("DARKPrimaryDark", d => d.Ink), ("DARKPrimaryDarker", d => d.Edge),
            ("DARKPrimaryLight", d => d.Accent), ("DARKPrimaryLighter", d => d.Accent),
            ("Primary", d => d.Edge), ("PrimaryLight", d => d.Soft), ("PrimaryLighter", d => d.Soft),
            ("SecondaryLight", d => d.Soft), ("SecondaryLighter", d => d.Soft),
            ("DARKPrimaryTransA", d => Thin(d.Ink, 0xAA)), ("DARKPrimaryTransE", d => Thin(d.Ink, 0xEE)), ("DARKPrimaryTrans4", d => Thin(d.Ink, 0x44)),
            ("ShadowColor", d => d.Edge.Color),
        };

        private static Brush Thin(Brush color, byte alpha)
        {
            var c = ((SolidColorBrush)color).Color;
            c.A = alpha;
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        /// <summary>主题里的白：面板的底，也是条上的字。</summary>
        private const string Back = "DARKPrimaryText";

        /// <summary>part 里用 VPet 样式搭的控件（下拉框、密钥框、那排菜单）换成这一身的颜色。底不动。</summary>
        public static void Recolor(FrameworkElement part, PanelDress dress)
        {
            foreach (var (name, color) in Names) part.Resources[name] = color(dress);
        }

        /// <summary>换上；null = 变回原样。</summary>
        public static void Wear(ToolBar? bar, PanelDress? dress)
        {
            if (bar == null) return;
            var menu = bar.FindName("ToolBarMenu") as Menu;
            foreach (var part in new FrameworkElement?[] { bar.BdrPanel, menu })
            {
                if (part == null) continue;
                if (dress == null) foreach (string name in Names.Select(n => n.name).Append(Back)) part.Resources.Remove(name);
                else { Recolor(part, dress); part.Resources[Back] = dress.Paper; }
            }
            // 那排按钮和点开的单子，底是 VPet 样式里写死的白，不认主题色：单独盖上，拿掉就还是样式里的
            if (menu == null) return;
            if (dress == null)
            {
                menu.ClearValue(MenuHelper.TopLevelItemsBackgroundProperty);
                menu.ClearValue(MenuHelper.SubmenuItemsBackgroundProperty);
                return;
            }
            MenuHelper.SetTopLevelItemsBackground(menu, dress.Side);
            MenuHelper.SetSubmenuItemsBackground(menu, dress.Paper);
        }
    }
}
