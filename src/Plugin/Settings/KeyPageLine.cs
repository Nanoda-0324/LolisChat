#nullable enable
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 模型档案里「这一家要不要钱、去哪拿密钥」那一行：地址对得上哪家预设就显示哪家的，对不上就收起来。
    /// 网页只在他点了才开，网址是代码里写死的（<see cref="ModelPresets"/>），不拼接、不带参数；开不了就把网址摆出来让他自己复制。
    /// </summary>
    internal sealed class KeyPageLine
    {
        private readonly TextBlock _note = SettingsTheme.Small("", SettingsTheme.SubText);
        private readonly Button _go = SettingsTheme.Button("去拿密钥");
        private readonly TextBox _url = new TextBox { IsReadOnly = true, BorderThickness = new Thickness(0), Background = null, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        private ModelPresets.Preset? _preset;

        public FrameworkElement Root { get; }

        public KeyPageLine()
        {
            var row = new DockPanel();
            _go.Margin = new Thickness(12, 0, 0, 0);
            _go.VerticalAlignment = VerticalAlignment.Center;
            _go.Click += (_, __) => Open();
            _note.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_go, Dock.Right);
            row.Children.Add(_go);
            row.Children.Add(_note);
            Root = new StackPanel { Children = { row, _url }, Visibility = Visibility.Collapsed };
        }

        /// <summary>地址、模型变了：看看是哪一家，现在填的这个模型要不要钱。</summary>
        public void Show(string address, string model)
        {
            var now = ModelPresets.ByAddress(address);
            if (now != null) _note.Text = $"{now.Name}：{now.NoteFor(model)}（{ModelPresets.Checked} 查的）";
            if (ReferenceEquals(now, _preset)) return;
            _preset = now;
            _url.Visibility = Visibility.Collapsed;
            Root.Visibility = now == null ? Visibility.Collapsed : Visibility.Visible;
            if (now == null) return;
            _go.Content = now.Cost == ModelPresets.Cost.Local ? "去下载" : "去拿密钥";
            _go.ToolTip = "用浏览器打开 " + now.KeyUrl;
        }

        private void Open()
        {
            if (_preset == null) return;
            try { Process.Start(new ProcessStartInfo(_preset.KeyUrl) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex)
            {
                Log.Write("模型档案：浏览器没打开 " + ex.Message);
                _url.Text = "浏览器没打开，复制这个网址过去：" + _preset.KeyUrl;
                _url.Visibility = Visibility.Visible;
            }
        }
    }
}
