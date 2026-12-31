#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 动手前问他：写文件给他看逐行增删，命令给原文、目录和目的，外来工具给参数。非模态、置顶；没人点 60 秒后按「不允许」关掉
    /// （鼠标停在窗口上时他在看，先不数，最多等 5 分钟），所以没人在电脑前时不会把整轮卡死。叫停时窗口跟着关。
    /// 斜杠指令跑命令碰到危险的也用它。
    /// </summary>
    internal static class WorkConsentWindow
    {
        public const int TimeoutSeconds = 60, LongestSeconds = 300, MaxLines = 400;

        /// <param name="dir">项目的文件夹：文件在它外面时标出来；不看就给 null。</param>
        public static async Task<WorkAnswer> AskAsync(Dispatcher ui, WorkAct act, WorkQuestion q, string? dir, CancellationToken ct)
        {
            var (lines, failed) = await Task.Run(() => Compare(act), ct).ConfigureAwait(false);
            var tcs = new TaskCompletionSource<WorkAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
            Window? win = null;
            await ui.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                win = Build(act, q, dir, lines, failed, a => tcs.TrySetResult(a));
                win.Show();
                win.Activate();
            });
            using var stop = ct.Register(() => ui.InvokeAsync(() => { tcs.TrySetCanceled(ct); win?.Close(); }));
            return await tcs.Task.ConfigureAwait(false);
        }

        private static (IReadOnlyList<DiffLine> lines, string? failed) Compare(WorkAct act)
        {
            try { return (act.Lines == null ? Array.Empty<DiffLine>() : TextDiff.Fold(act.Lines()), null); }
            catch (Exception ex) { return (Array.Empty<DiffLine>(), ex.Message); }
        }

        /// <summary>调试：几种样例渲染成图片。</summary>
        internal static void RenderPreview(string to)
        {
            const string dir = @"D:\样例项目";
            string old = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"第 {i} 行"));
            void Save(string name, WorkAct act, WorkQuestion q) => UiPreview.RenderWindow(Build(act, q, dir, Compare(act).lines, null, _ => { }), System.IO.Path.Combine(to, $"consent_{name}.png"));
            var chat = new WorkQuestion("这个任务是从聊天带来的", true);
            Save("write", new WorkAct { Kind = WorkActKind.Write, Target = dir + @"\笔记\今天.md", Lines = () => TextDiff.Lines(old, old.Replace("第 12 行", "第 12 行，改过了").Replace("第 20 行\n", "")) }, chat);
            Save("outside", new WorkAct { Kind = WorkActKind.Write, IsNew = true, Target = @"C:\别的地方\新文件.txt", Lines = () => TextDiff.Lines("", "你好\n第二行") }, chat);
            Save("danger", new WorkAct { Kind = WorkActKind.Command, Target = dir, Detail = "powershell -Command \"Remove-Item .\\bin -Recurse -Force\"", Purpose = "清掉旧的编译结果，重新编译" }, new WorkQuestion("危险：递归删除", false));
            Save("unclear", new WorkAct { Kind = WorkActKind.Command, Target = dir, Detail = "powershell -enc RwBlAHQALQBEAGEAdABlAA==", Look = new CommandLook(CommandKind.Unclear, "命令经过编码", "Get-Date") }, new WorkQuestion("无法判断会做什么：命令经过编码", false));
            Save("mcp", new WorkAct { Kind = WorkActKind.Outside, Target = "windows-mcp · Click", Detail = "{\n  \"x\": 100,\n  \"y\": 200\n}" }, chat);
        }

        private static Window Build(WorkAct act, WorkQuestion q, string? dir, IReadOnlyList<DiffLine> lines, string? failed, Action<WorkAnswer> done)
        {
            var win = new Window
            {
                Title = "LolisChat · 需要你确认",
                Width = 640, SizeToContent = SizeToContent.Height, MaxHeight = SystemParameters.WorkArea.Height * 0.9, ResizeMode = ResizeMode.NoResize,
                Topmost = true, ShowInTaskbar = true, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = ChatLook.WindowBg, FontSize = 14,
            };
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            panel.Children.Add(new TextBlock { Text = "她想" + act.Title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = ChatLook.Text });
            panel.Children.Add(Line("询问原因", q.Why, act.Look.Kind == CommandKind.Danger ? ChatLook.Bad : ChatLook.Text));
            if (!string.IsNullOrWhiteSpace(act.Purpose)) panel.Children.Add(Line("她说的目的", Txt.Brief(act.Purpose, 200)));

            string where = act.Kind switch { WorkActKind.Command => "所在目录", WorkActKind.Outside => "使用的工具", WorkActKind.Memory => "", _ => "文件位置" };
            if (where.Length > 0) panel.Children.Add(Line(where, act.Target + (act.Outside(dir) ? "　（在项目文件夹外面）" : ""), act.Outside(dir) ? ChatLook.Bad : ChatLook.Text));
            if (act.Detail.Length > 0) panel.Children.Add(Box(act.Detail));
            if (act.Look.Decoded is { Length: > 0 } decoded) { panel.Children.Add(Small("解码后的内容：")); panel.Children.Add(Box(decoded)); }
            if (failed != null) panel.Children.Add(Small("无法和现在的内容比较：" + failed));
            else if (act.Lines != null) panel.Children.Add(Changes(act, lines));

            int left = TimeoutSeconds, waited = 0;
            var no = ChatLook.Button($"不允许（{left}）", secondary: true);
            no.IsDefault = no.IsCancel = true;
            var once = ChatLook.Button("允许这一次");
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            void Finish(WorkAnswer a) { timer.Stop(); done(a); win.Close(); }
            if (q.CanAllowAll)
            {
                var all = ChatLook.Button("这一轮不再问", secondary: true);
                all.ToolTip = "这一轮里不再问，危险的命令除外";
                all.Click += (_, __) => Finish(WorkAnswer.All);
                row.Children.Add(all);
            }
            no.Margin = once.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(no);
            row.Children.Add(once);
            panel.Children.Add(row);
            win.Content = panel;

            timer.Tick += (_, __) =>
            {
                waited++;
                if (!win.IsMouseOver || waited > LongestSeconds) left--;
                no.Content = $"不允许（{Math.Max(0, left)}）";
                if (left <= 0) { Log.Write("确认窗口：没人点，按不允许处理"); Finish(WorkAnswer.No); }
            };
            no.Click += (_, __) => Finish(WorkAnswer.No);
            once.Click += (_, __) => Finish(WorkAnswer.Once);
            win.Closed += (_, __) => { timer.Stop(); done(WorkAnswer.No); };   // 点过的早就定了，这里只管直接关窗口的
            win.Loaded += (_, __) => timer.Start();
            return win;
        }

        private static FrameworkElement Line(string label, string text, Brush? color = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(new TextBlock { Text = label, Width = 88, Foreground = ChatLook.SubText });
            row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = color ?? ChatLook.Text });
            return row;
        }

        private static TextBlock Small(string text) => new TextBlock { Text = text, FontSize = 12, Foreground = ChatLook.SubText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };

        private static TextBox Box(string text) => new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = 13, MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8), Margin = new Thickness(0, 10, 0, 0), Background = ChatLook.CardBg, BorderBrush = ChatLook.Divider,
        };

        private static readonly Brush AddedBg = Soft(0xE6, 0xF5, 0xEC), RemovedBg = Soft(0xFB, 0xE9, 0xE7);
        private static Brush Soft(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }

        /// <summary>逐行增删，最多 400 行。</summary>
        private static FrameworkElement Changes(WorkAct act, IReadOnlyList<DiffLine> lines)
        {
            var (added, removed) = TextDiff.Count(lines);
            var list = new StackPanel();
            foreach (var d in lines.Take(MaxLines))
                list.Children.Add(new TextBlock
                {
                    Text = d.Kind switch { DiffKind.Added => "+ " + d.Text, DiffKind.Removed => "− " + d.Text, DiffKind.Folded => $"…… 相同的 {d.Count} 行 ……", _ => "   " + d.Text },
                    FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(8, 1, 8, 1),
                    Foreground = d.Kind is DiffKind.Same or DiffKind.Folded ? ChatLook.SubText : ChatLook.Text,
                    Background = d.Kind switch { DiffKind.Added => AddedBg, DiffKind.Removed => RemovedBg, _ => Brushes.Transparent },
                });
            if (lines.Count > MaxLines) list.Children.Add(new TextBlock { Text = $"还有 {lines.Count - MaxLines} 行没有显示", Foreground = ChatLook.Bad, Padding = new Thickness(8, 4, 8, 4) });
            var box = new StackPanel();
            box.Children.Add(Small(act.IsNew ? $"新文件，{added} 行" : added + removed == 0 ? "内容没有变化" : $"增加 {added} 行，删除 {removed} 行"));
            box.Children.Add(new Border
            {
                Background = ChatLook.CardBg, BorderBrush = ChatLook.Divider, BorderThickness = new Thickness(1), Margin = new Thickness(0, 6, 0, 0),
                Child = new ScrollViewer { MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list },
            });
            return box;
        }
    }
}
