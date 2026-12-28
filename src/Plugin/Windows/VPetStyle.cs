using System.Windows;
using System.Windows.Controls;
using Panuon.WPF.UI;

namespace LolisChat.Plugin
{
    /// <summary>借 VPet 自己的全局样式（找不到就保持默认样子），让 LolisChat 的窗口和 VPet 设置窗口长得一样。</summary>
    internal static class VPetStyle
    {
        public static T Apply<T>(T element, string key) where T : FrameworkElement
        {
            try { if (Application.Current?.TryFindResource(key) is Style s) element.Style = s; } catch { }
            return element;
        }

        /// <summary>密钥框。VPet 主题没配这种框的样子，照着它的文本框来：圆角、蓝边、灰提示字。</summary>
        public static PasswordBox KeyBox()
        {
            var pb = Apply(new PasswordBox { Padding = new Thickness(6, 3, 6, 3) }, "PasswordBoxStyle");
            var like = Apply(new TextBox(), "StandardTextBoxStyle");
            pb.BorderBrush = like.BorderBrush;
            pb.BorderThickness = like.BorderThickness;
            pb.Background = like.Background;
            pb.MinHeight = 30;
            try
            {
                PasswordBoxHelper.SetCornerRadius(pb, TextBoxHelper.GetCornerRadius(like));
                PasswordBoxHelper.SetWatermarkForeground(pb, System.Windows.Media.Brushes.Silver);
                PasswordBoxHelper.SetHoverBorderBrush(pb, TextBoxHelper.GetHoverBorderBrush(like));
                PasswordBoxHelper.SetFocusedBorderBrush(pb, TextBoxHelper.GetFocusedBorderBrush(like));
            }
            catch { }
            return pb;
        }

        /// <summary>密钥框空着时的提示：填过就说填过，没填过说 empty。</summary>
        public static void KeyHint(PasswordBox pb, bool has, string empty = null)
        {
            try { PasswordBoxHelper.SetWatermark(pb, has ? "已填写，留空不改" : empty ?? "未填写"); } catch { }
        }

        public static System.Windows.Media.Brush Brush(string key, System.Windows.Media.Brush fallback)
        {
            try { return Application.Current?.TryFindResource(key) as System.Windows.Media.Brush ?? fallback; } catch { return fallback; }
        }
    }
}
