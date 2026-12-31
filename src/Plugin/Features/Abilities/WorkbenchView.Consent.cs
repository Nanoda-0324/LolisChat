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
                ? "这一轮已经允许写文件、执行普通命令和使用外部工具，危险的命令仍会先问你　"
                : "这个任务是从聊天带来的，写文件、执行命令、使用外部工具前会先问你　"));
            var link = new Hyperlink(new Run(allowed ? "改回逐项确认" : "按普通任务处理")) { TextDecorations = null, ToolTip = allowed ? null : "这个任务也按你自己交代的来处理：只有危险的、无法判断的命令才会问你" };
            link.Follow(TextElement.ForegroundProperty, nameof(PanelDress.Ink));
            link.Click += (_, __) => { if (allowed) Consent.AskAgain(); else Consent.Normal(); };
            _consent.Inlines.Add(link);
        }
    }
}
