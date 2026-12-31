using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    // 「发表情」「桌面表情」两张卡里手搭的：自己加图的文件夹、预览一张。
    internal static partial class SettingsBlocks
    {
        private static FrameworkElement MyPicsNow(SettingsView v)
        {
            var count = SettingsTheme.Small("");
            bool reading = false, again = false;
            async void Count()
            {
                // 大目录或网盘枚举可能很慢，鼠标反复进出只追加一次刷新。
                if (reading) { again = true; return; }
                reading = true;
                try
                {
                    do
                    {
                        again = false;
                        int n = await Task.Run(() => ChatPicModule.MineCount);
                        count.Text = n == 0 ? "将图片放入文件夹即可使用，支持 GIF" : $"已添加 {n} 张图片";
                    } while (again && count.IsLoaded);
                }
                catch (Exception ex) { Log.Write("设置：统计表情图 " + ex.Message); }
                finally { reading = false; }
            }
            Count();
            // 他去文件夹里放好图再回来：鼠标一过来就重新数
            var panel = new StackPanel { Background = System.Windows.Media.Brushes.Transparent, Children = { count, Buttons(("打开表情文件夹", ChatPicModule.OpenMine)) } };
            panel.MouseEnter += (_, _) => Count();
            return panel;
        }

        private static FrameworkElement DeskPicTry(SettingsView v)
        {
            var why = SettingsTheme.Small("");
            why.Visibility = Visibility.Collapsed;
            async void Try()
            {
                try { why.Text = v.Host.DeskPics is { } desk ? await desk.Try() ?? "" : ""; }
                catch (Exception ex) { Log.Write("设置：预览表情 " + ex.Message); }
                why.Visibility = why.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            return new StackPanel { Children = { Buttons(("预览一张", Try)), why } };
        }
    }
}
