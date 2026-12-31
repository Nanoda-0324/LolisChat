using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>中间的过程：历史、气泡、工具卡片。</summary>
    internal sealed partial class WorkbenchView
    {
        // ---------------- 渲染 ----------------

        private void RenderHistory()
        {
            var msgs = _host.WorkHistory.Messages;
            var results = msgs.Where(m => m.Role == "tool" && m.ToolCallId != null).GroupBy(m => m.ToolCallId).ToDictionary(g => g.Key, g => g.Last().Content);
            int start = Math.Max(0, msgs.Count - 300);
            if (start > 0) AddNote($"（更早的 {start} 条没有显示）", Brushes.Gray);
            for (int i = start; i < msgs.Count; i++)
            {
                var m = msgs[i];
                if (m.Role == "user") AddUser(ChatLog.StripState(m.Content));
                else if (m.Role == "assistant")
                {
                    if (!string.IsNullOrWhiteSpace(m.Content)) AddAssistant(m.Content);
                    if (m.HasToolCalls) foreach (var c in m.ToolCalls) AddToolCard(c, results.TryGetValue(c.Id, out var o) ? o : "（没有结果）", TimeSpan.Zero);
                }
            }
            if (msgs.Count == 0) AddNote($"「{_host.Projects.CurrentProject.Name}」：请写下要做的任务，她会在「{Txt.Folder(_host.WorkbenchDir())}」文件夹里完成。每一步都看得到，随时可以停止。", Brushes.Gray, _host.WorkbenchDir());
            _scroll.ScrollToEnd();
        }

        private void AddUser(string text)
        {
            var b = ChatLook.Bubble(text, mine: true, sideGap: 100);
            b.Margin = new Thickness(100, 14, 0, 6);
            _list.Children.Add(b);
            _scroll.ScrollToEnd();
        }

        private TextBox AddAssistant(string text)
        {
            var b = ChatLook.Bubble(text.Trim(), mine: false, sideGap: 60);
            _list.Children.Add(b);
            _scroll.ScrollToEnd();
            return (TextBox)b.Child;
        }

        private void AddNote(string text, Brush color, string tip = null)
        {
            _list.Children.Add(new TextBlock { Text = text, ToolTip = tip, Foreground = color, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 2, 4), FontSize = 12 });
            _scroll.ScrollToEnd();
        }

        private void AddToolCard(ToolCall c, string output, TimeSpan? took)
        {
            if (_cards.ContainsKey(c.Id)) return;
            var state = new TextBlock { Margin = new Thickness(10, 0, 0, 0), Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
            if (output == null) state.Text = "等待";
            else
            {
                bool bad = LooksFailed(output);
                state.Text = (bad ? "✗" : "✓") + (took > TimeSpan.Zero ? " " + took.Value.TotalSeconds.ToString("0.0", Num.Culture) + " 秒" : "");
                state.Foreground = bad ? ChatLook.Bad : ChatLook.Ok;
            }
            var header = new DockPanel();
            DockPanel.SetDock(state, Dock.Right);
            header.Children.Add(state);
            header.Children.Add(new TextBlock
            {
                Text = "⚙ " + c.Name + "　" + ArgsSummary(c.Arguments), FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            });
            var outBox = Mono(output ?? "");
            var body = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            body.Children.Add(new TextBlock { Text = "参数", Foreground = Brushes.Gray, FontSize = 11 });
            body.Children.Add(Mono(PrettyArgs(c.Arguments)));
            body.Children.Add(new TextBlock { Text = "结果", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) });
            body.Children.Add(outBox);
            var exp = new Expander { Header = header, Content = body, Margin = new Thickness(0, 1, 0, 1), Padding = new Thickness(6, 4, 6, 4), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            header.Width = 640;
            exp.SizeChanged += (_, __) => header.Width = Math.Max(200, exp.ActualWidth - 40);
            _list.Children.Add(new Border
            {
                Background = ChatLook.CardBg, BorderBrush = ChatLook.Divider,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 3, 60, 3), Child = exp,
            });
            _cards[c.Id] = (state, outBox);
            _scroll.ScrollToEnd();
        }

        private static TextBox Mono(string text) => new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = 12,
            MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7)), BorderThickness = new Thickness(0), Padding = new Thickness(6),
        };

        private static string ArgsSummary(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
                var parts = doc.RootElement.EnumerateObject().Select(p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString());
                return Txt.Brief(string.Join("  ", parts), 90);
            }
            catch { return json ?? ""; }
        }

        private static string PrettyArgs(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
                return string.Join("\n", doc.RootElement.EnumerateObject().Select(p => p.Name + "：" + (p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString())));
            }
            catch { return json ?? ""; }
        }
    }
}
