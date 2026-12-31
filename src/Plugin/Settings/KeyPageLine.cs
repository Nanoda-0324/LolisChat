#nullable enable
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 模型档案里「这一家要不要钱、去哪拿密钥」：一句话跟在服务商下面，按钮摆在密钥框旁边。地址对得上哪家预设就显示哪家的，对不上就收起来。
    /// 再下面是最近有免费额度的那一家（<see cref="ModelPresets.FreeNow"/>），一直摆着。
    /// 网页只在他点了才开，网址是代码里写死的（<see cref="ModelPresets"/>），不拼接、不带参数；开不了就把网址摆出来让他自己复制。
    /// </summary>
    internal sealed class KeyPageLine
    {
        private readonly TextBlock _note = SettingsTheme.Small("", SettingsTheme.SubText);
        private readonly TextBox _url = new TextBox { IsReadOnly = true, BorderThickness = new Thickness(0), Background = null, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        private ModelPresets.Preset? _preset;

        /// <summary>要不要钱那一句。</summary>
        public FrameworkElement Note => _note;

        /// <summary>最近的免费 API：名称连着链接，后面注明只当日验证过、是哪个模型；浏览器没打开时网址也摆在这里。</summary>
        public FrameworkElement Free { get; }

        /// <summary>「获取密钥」。</summary>
        public Button Go { get; } = SettingsTheme.Button("获取密钥");

        public KeyPageLine()
        {
            Go.Margin = new Thickness(8, 0, 0, 0);
            Go.VerticalAlignment = VerticalAlignment.Center;
            Go.Visibility = Visibility.Collapsed;
            Go.Click += (_, __) => { if (_preset != null) Open(_preset.KeyUrl); };
            _note.Visibility = Visibility.Collapsed;
            var free = SettingsTheme.GoLink($"最近的免费 API（{ModelPresets.FreeNow.Date}）：{ModelPresets.FreeNow.Name}");
            free.ToolTip = "用浏览器打开 " + ModelPresets.FreeNow.Url;
            free.Click += (_, __) => Open(ModelPresets.FreeNow.Url);
            var only = SettingsTheme.Small($"仅当日验证有效，模型 {ModelPresets.FreeNow.Model}", SettingsTheme.Faint);
            only.Margin = new Thickness(8, 0, 0, 0);
            only.VerticalAlignment = free.VerticalAlignment = VerticalAlignment.Center;
            Free = new StackPanel { Margin = new Thickness(0, 4, 0, 0), Children = { new WrapPanel { Children = { free, only } }, _url } };
        }

        /// <summary>地址变了：看看是哪一家。</summary>
        public void Show(string address)
        {
            var now = ModelPresets.ByAddress(address);
            if (ReferenceEquals(now, _preset)) return;
            _preset = now;
            _url.Visibility = Visibility.Collapsed;
            _note.Visibility = Go.Visibility = now == null ? Visibility.Collapsed : Visibility.Visible;
            if (now == null) return;
            _note.Text = now.CostNote;
            _note.ToolTip = $"计费说明核实于 {ModelPresets.Checked}";
            Go.Content = now.Cost == ModelPresets.Cost.Local ? "下载" : "获取密钥";
            Go.ToolTip = "用浏览器打开 " + now.KeyUrl;
        }

        private void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex)
            {
                Log.Write("模型档案：浏览器没打开 " + ex.Message);
                _url.Text = "浏览器未能打开，请复制网址访问：" + url;
                _url.Visibility = Visibility.Visible;
            }
        }
    }
}
