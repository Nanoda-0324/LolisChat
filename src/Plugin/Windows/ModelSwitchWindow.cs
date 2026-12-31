using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 菜单栏「切换模型」：一行一份档案（名称、模型、价格），点一下就切过去（下一轮对话生效）；每行能单独测通不通。
    /// 编辑档案去主面板「设置 → 连接与花费 · 对话线路」。只开一个。
    /// </summary>
    internal sealed class ModelSwitchWindow : Window
    {
        private static ModelSwitchWindow _open;
        private readonly LolisChatPlugin _host;
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(12, 10, 12, 6) };
        private readonly TextBlock _status = new TextBlock { Margin = new Thickness(14, 0, 14, 10), TextWrapping = TextWrapping.Wrap, Foreground = ChatLook.SubText, FontSize = 12 };

        public static void Open(LolisChatPlugin host)
        {
            if (_open == null) { _open = new ModelSwitchWindow(host); _open.Closed += (_, __) => _open = null; _open.Show(); }
            else _open.Fill();
            _open.Activate();
        }

        private ModelSwitchWindow(LolisChatPlugin host)
        {
            _host = host;
            Title = "切换模型";
            Width = 440; SizeToContent = SizeToContent.Height; MaxHeight = 640; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = ChatLook.WindowBg; FontSize = 14;

            var manage = ChatLook.Button("管理档案…", secondary: true);
            manage.Click += (_, __) => { MainPanel.OpenSettings(_host, LolisChat.Kernel.Settings.SettingsPages.Connection, "对话线路"); Close(); };
            var bottom = new DockPanel { Margin = new Thickness(14, 0, 14, 12), LastChildFill = false };
            DockPanel.SetDock(manage, Dock.Right);
            bottom.Children.Add(manage);

            var root = new StackPanel();
            root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 520 });
            root.Children.Add(_status);
            root.Children.Add(bottom);
            Content = root;
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            Fill();
        }

        private void Fill()
        {
            _list.Children.Clear();
            ModelProfiles models;
            try { models = _host.Models(); }
            catch (Exception ex) { _status.Text = "无法读取 models.json：" + ex.Message; return; }
            if (models.IsReadOnly) { _status.Text = ModelProfiles.ReadOnlyHint; _status.Foreground = ChatLook.Bad; return; }
            foreach (var p in models.Items)
            {
                bool cur = p.Name == models.Current;
                var name = new TextBlock { Text = p.Name + (cur ? "　· 使用中" : p.Name == _host.Config.BackupProfile ? "　· 备用线路" : ""), FontWeight = FontWeights.SemiBold, Foreground = ChatLook.Text };
                if (cur) name.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
                var info = new TextBlock { Text = (string.IsNullOrWhiteSpace(p.Model) ? "（没有选择模型）" : p.Model) + "\n" + p.PriceText(), FontSize = 12, Foreground = ChatLook.SubText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
                var text = new StackPanel();
                text.Children.Add(name); text.Children.Add(info);

                var test = ChatLook.Button("测试", secondary: true);
                test.MinWidth = 56; test.Padding = new Thickness(10, 3, 10, 3); test.VerticalAlignment = VerticalAlignment.Center;
                var prof = p;
                test.Click += async (_, e) =>
                {
                    e.Handled = true;
                    _status.Text = $"正在测试「{prof.Name}」…";
                    var (ok, t) = await ModelApi.PingAsync(prof, CancellationToken.None);
                    _status.Text = prof.Name + "：" + t;
                    _status.Foreground = ok ? ChatLook.Ok : ChatLook.Bad;
                };
                var row = new DockPanel();
                DockPanel.SetDock(test, Dock.Right);
                row.Children.Add(test);
                row.Children.Add(text);
                var card = new Border
                {
                    Child = row, Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(8),
                    Background = ChatLook.CardBg, BorderThickness = new Thickness(cur ? 2 : 1), BorderBrush = ChatLook.Divider,
                    Cursor = cur ? Cursors.Arrow : Cursors.Hand, ToolTip = cur ? "正在使用这份档案" : "点击切换到这份档案（下一轮对话生效）",
                };
                if (!cur)
                    card.MouseLeftButtonUp += (_, __) =>
                    {
                        if (string.IsNullOrWhiteSpace(prof.Model) || string.IsNullOrEmpty(prof.ApiKey)) { _status.Text = $"「{prof.Name}」还没有填写模型或密钥，请先在「管理档案…」里填写"; _status.Foreground = ChatLook.Bad; return; }
                        try
                        {
                            if (_host.ApplyProfile(prof.Name)) { Fill(); _status.Text = $"已切换到「{prof.Name}」，下一轮对话生效"; _status.Foreground = ChatLook.Ok; }
                        }
                        catch (Exception ex) { Fill(); _status.Text = "没有切换成功：" + ex.Message; _status.Foreground = ChatLook.Bad; }
                    };
                _list.Children.Add(card);
            }
            if (_status.Text.Length == 0) _status.Text = "点击档案就能切换。";
        }
    }
}
