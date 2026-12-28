#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>输入框上面那一行：这件活是从聊天带来的，动手前会先问；右边可以改。只在从聊天带来的时候出现。</summary>
    internal sealed partial class WorkbenchView
    {
        private readonly TextBlock _consent = new TextBlock { FontSize = 12, Foreground = ChatLook.SubText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 10, 18, 0), Visibility = Visibility.Collapsed };

        private WorkConsent Consent => _host.WorkGate.Consent;

        private void OnConsent() => Dispatcher.InvokeAsync(RefreshConsent);

        private void RefreshConsent()
        {
            _consent.Inlines.Clear();
            _consent.Visibility = Consent.FromChat ? Visibility.Visible : Visibility.Collapsed;
            if (!Consent.FromChat) return;
            bool allowed = Consent.Allowed;
            _consent.Inlines.Add(new Run(allowed
                ? "这一轮已经允许写文件、平常的命令和外来工具，危险的照样问　"
                : "这件活是从聊天带来的，写文件、跑命令、用外来工具前会先问你　"));
            var link = new Hyperlink(new Run(allowed ? "改回逐项问" : "以后照平常")) { TextDecorations = null, ToolTip = allowed ? null : "这件活也像你自己交代的一样：只有危险的、看不懂的才问" };
            link.Follow(TextElement.ForegroundProperty, nameof(PanelDress.Ink));
            link.Click += (_, __) => { if (allowed) Consent.AskAgain(); else Consent.Normal(); };
            _consent.Inlines.Add(link);
        }
    }
}
