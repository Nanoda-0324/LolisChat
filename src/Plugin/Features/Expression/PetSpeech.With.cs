using System;
using System.Diagnostics;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>说话时气泡里带东西：画、研究笔记的卡片。表情图不进气泡，只在聊天页里（<see cref="ChatPicModule"/>）。</summary>
    internal sealed partial class PetSpeech
    {
        /// <summary>
        /// 气泡里带一张图（学画画画完举给他看）：缩略图 220 宽，点一下用系统看图软件打开原图。
        /// 图读不出来就退回只说文字。
        /// </summary>
        public void SayWithImage(string text, string imagePath, string mood = null)
        {
            mood = Narration.Show(text, mood).mood;
            BubbleHoldModule.Mark(text);
            try
            {
                MW.Dispatcher.Invoke(() =>
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(imagePath);
                    bmp.DecodePixelWidth = 440;
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;   // 读完就放开文件
                    bmp.EndInit();
                    bmp.Freeze();
                    var img = new System.Windows.Controls.Image { Source = bmp, MaxWidth = 220, MaxHeight = 260, Stretch = System.Windows.Media.Stretch.Uniform, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "点一下看大图" };
                    img.MouseLeftButtonUp += (_, __) =>
                    {
                        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(imagePath) { UseShellExecute = true }); }
                        catch (Exception ex) { Log.Write("打开画失败：" + ex.Message); }
                    };
                    // 文字 VPet 自己会显示，这里只放图（再放一份文字会重复）
                    img.Margin = new System.Windows.Thickness(0, 6, 0, 0);
                    string act = ActionFor(mood);
                    string g = act != null ? null : SayGraph(mood);
                    AfterThinking(force => Bubble(text, mood, act, g, force, img, () => PoseBoard.Picture(bmp)));
                });
            }
            catch (Exception ex) { Log.Write("气泡带图失败，只说文字：" + ex.Message); Say(text, mood); }
        }

        /// <summary>
        /// 气泡里带一张小卡片（研究笔记）：标题 + 开头一段，点一下用系统默认程序打开文件。读不出来就只说文字。任意线程。
        /// </summary>
        public void SayWithCard(string text, string title, string preview, string filePath, string mood = null)
        {
            mood = Narration.Show(text, mood).mood;
            BubbleHoldModule.Mark(text);
            try
            {
                MW.Dispatcher.Invoke(() =>
                {
                    var stack = new System.Windows.Controls.StackPanel();
                    stack.Children.Add(new System.Windows.Controls.TextBlock { Text = title, FontWeight = System.Windows.FontWeights.SemiBold, FontSize = 13, TextWrapping = System.Windows.TextWrapping.Wrap, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x55, 0x55, 0x55)) });
                    if (!string.IsNullOrWhiteSpace(preview))
                        stack.Children.Add(new System.Windows.Controls.TextBlock { Text = preview, FontSize = 12, TextWrapping = System.Windows.TextWrapping.Wrap, Margin = new System.Windows.Thickness(0, 4, 0, 0), Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x80, 0x80, 0x80)) });
                    stack.Children.Add(new System.Windows.Controls.TextBlock { Text = "点开看全文", FontSize = 11, Margin = new System.Windows.Thickness(0, 5, 0, 0), Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA8, 0xA0, 0x90)) });
                    var card = new System.Windows.Controls.Border
                    {
                        Child = stack, MaxWidth = 240, Padding = new System.Windows.Thickness(10, 8, 10, 8), Margin = new System.Windows.Thickness(0, 6, 0, 0),
                        CornerRadius = new System.Windows.CornerRadius(6), BorderThickness = new System.Windows.Thickness(1),
                        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xFC, 0xF5)),
                        BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEC, 0xE3, 0xD4)),
                        Cursor = System.Windows.Input.Cursors.Hand, ToolTip = filePath,
                    };
                    card.MouseLeftButtonUp += (_, __) =>
                    {
                        try { Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true })?.Dispose(); }
                        catch (Exception ex) { Log.Write("打开笔记失败：" + ex.Message); }
                    };
                    string act = ActionFor(mood);
                    string g = act != null ? null : SayGraph(mood);
                    AfterThinking(force => Bubble(text, mood, act, g, force, card, () => PoseBoard.Words(title)));
                });
            }
            catch (Exception ex) { Log.Write("气泡带卡片失败，只说文字：" + ex.Message); Say(text, mood); }
        }
    }
}
