using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 新手引导：第一次装上、还没接模型时自动打开，五步——认识她、接上模型（不接也能走完）、在哪跟她聊、她自己的生活（开关、黏人程度、预算档位）、去哪找她；
    /// 点「开始吧」她跟你打个招呼。走完（或点「跳过」）记一笔，以后不再自动打开；想再看在主面板「设置 → 概览 → 快捷」里点「新手引导」。
    /// 每一步都是现搭的（WelcomeWindow.Steps.cs）：接上模型那步嵌的是设置里同一个模型档案编辑区，开关改的是同一份设置。
    /// 这个文件管窗口本身：换步、离开时收尾、最后打招呼。
    /// </summary>
    internal sealed partial class WelcomeWindow : Window
    {
        private static WelcomeWindow _open;
        private static readonly string[] Steps = { "认识她", "接上模型", "在哪跟她聊", "她自己的生活", "去哪找她" };

        private readonly LolisChatPlugin _host;
        private readonly bool _preview;
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(16, 22, 10, 16) };
        private readonly ContentControl _page = new ContentControl { Focusable = false };
        private readonly Button _back, _next;
        private readonly List<Func<bool>> _leave = new List<Func<bool>>();
        private System.Threading.CancellationTokenSource _greetCts;
        private Border _greetBox;
        private TextBlock _greetHead, _greetAdvice;
        private readonly UnsavedWork _modelWork = new UnsavedWork();
        private bool _closeConfirmed;
        private bool _closed;
        private int _step;

        /// <summary>还没接模型（config.json 没密钥、模型档案里也没有带密钥的）、也没走过引导：打开。启动后调一次。</summary>
        public static void OpenIfNeeded(LolisChatPlugin host)
        {
            try
            {
                if (Done() || !NeedsModel(host)) return;
                Log.Write("新手引导：第一次用、还没接模型，打开引导");
                Open(host);
            }
            catch (Exception ex) { Log.Write("新手引导打不开：" + ex.Message); }
        }

        public static void Open(LolisChatPlugin host, int step = 0)
        {
            if (_open == null)
            {
                _open = new WelcomeWindow(host, preview: false);
                _open.Show();
            }
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Go(step);
            _open.Activate();
        }

        /// <summary>
        /// 还没有能用的模型：现在用的那份档案没有密钥。别的档案填了密钥也不算——没设为当前，她照样说不出话
        /// （和模型客户端、<see cref="LolisChatPlugin.ModelReady"/> 一个判断）。
        /// </summary>
        public static bool NeedsModel(LolisChatPlugin host) => !host.ModelReady;

        private static string StatePath => Path.Combine(LolisChatPlugin.DataDir, "state", "welcome.json");

        private sealed class Mark { public bool Done { get; set; } }

        /// <summary>引导走完（或跳过）了没有。记录暂时读不到也算走完了：别一启动又弹出来。</summary>
        private static bool Done()
        {
            var r = AtomicFile.ReadJson<Mark>(StatePath, KernelJson.State);
            return !r.CanOverwrite || r.Value?.Done == true;
        }

        private static void MarkDone(string how)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
                AtomicFile.Write(StatePath, new JsonObject { ["done"] = true, ["at"] = DateTime.Now.ToString("s"), ["how"] = how }.ToJsonString());
                Log.Write("新手引导：" + how + "，以后不再自动打开");
            }
            catch (Exception ex) { Log.Write("新手引导：没记上 " + ex.Message); }
        }

        private WelcomeWindow(LolisChatPlugin host, bool preview)
        {
            _host = host;
            _preview = preview;
            Title = "LolisChat · 开始";
            Width = 880; Height = 620; MinWidth = 700; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = PanelDress.Plain.Paper;
            FontFamily = SettingsTheme.Font;
            UseLayoutRounding = true;
            if (preview) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -6000; Top = -6000; ShowActivated = false; ShowInTaskbar = false; }

            _back = SettingsTheme.Button("上一步");
            _back.Click += (_, __) => Go(_step - 1);
            _next = SettingsTheme.Button("下一步", primary: true);
            _next.Margin = new Thickness(0);
            _next.Click += (_, __) =>
            {
                if (_step < Steps.Length - 1) { Go(_step + 1); return; }
                _ = GreetAndFinishAsync();
            };
            var skip = SettingsTheme.LinkButton("跳过引导", SettingsTheme.Faint, SettingsTheme.BodySize - 1);
            skip.VerticalAlignment = VerticalAlignment.Center;
            skip.ToolTip = "想再看，去「设置 → 概览」";
            void ConfirmClose(bool skipGuide)
            {
                _closeConfirmed = true;   // 可能选了「不要了」，Closed 里不能再存一遍
                Close();
                if (_closed && skipGuide && !_preview) MarkDone("跳过了");
            }
            skip.Click += (_, __) => _modelWork.Leave(() => ConfirmClose(true));
            Closing += (_, e) =>
            {
                if (_closeConfirmed || _preview || MainPanel.Quitting || Dispatcher.HasShutdownStarted) return;
                if (_modelWork.MustAsk(() => ConfirmClose(false))) e.Cancel = true;
            };
            var bar = new DockPanel { Margin = new Thickness(24, 10, 24, 16) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { _back, _next } };
            DockPanel.SetDock(right, Dock.Right);
            bar.Children.Add(right);
            bar.Children.Add(skip);

            var left = new Border { Width = 168, Background = PanelDress.Plain.Side, BorderBrush = PanelDress.Plain.Edge, BorderThickness = new Thickness(0, 0, 1, 0), Child = _list };
            var body = new DockPanel();
            DockPanel.SetDock(bar, Dock.Bottom);
            body.Children.Add(bar);
            var asking = SettingsView.UnsavedBar(_modelWork);
            DockPanel.SetDock(asking, Dock.Top);
            body.Children.Add(asking);
            body.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(28, 22, 28, 8), Child = _page }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var root = new DockPanel();
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);
            root.Children.Add(body);
            Content = root;
            Closed += (_, __) => { _closed = true; var cts = _greetCts; _greetCts = null; cts?.Cancel(); _forward = false; Leave(canBlock: false); if (_open == this) _open = null; };
        }

        private bool _forward;   // 正要往下走（不是往回走、关窗口）

        private bool Leave(bool canBlock)
        {
            foreach (var check in _leave.ToList())
            {
                try
                {
                    if (!check() && canBlock) return false;
                }
                catch (Exception ex) { Log.Write("新手引导：收尾出错 " + ex.Message); }
            }
            _leave.Clear();
            _modelWork.Clear();
            return true;
        }

        private void Go(int step)
        {
            var old = _greetCts;
            _greetCts = null;
            old?.Cancel();
            _forward = step > _step;
            if (!Leave(canBlock: true)) return;
            _next.IsEnabled = true;
            _back.IsEnabled = true;
            _step = Math.Clamp(step, 0, Steps.Length - 1);
            _list.Children.Clear();
            for (int i = 0; i < Steps.Length; i++)
            {
                bool on = i == _step, done = i < _step;
                var num = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 10, 0),
                    Background = on ? PanelDress.Plain.Accent : done ? PanelDress.Plain.Soft : Brushes.Transparent,
                    BorderBrush = on || done ? Brushes.Transparent : SettingsTheme.Faint, BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = done ? "✓" : (i + 1).ToString(), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = on ? Brushes.White : done ? SettingsTheme.Darken(SettingsTheme.BlueGray, 0.7) : SettingsTheme.SubText },
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14), Cursor = Cursors.Hand };
                row.Children.Add(num);
                row.Children.Add(new TextBlock { Text = Steps[i], FontSize = SettingsTheme.BodySize, VerticalAlignment = VerticalAlignment.Center, Foreground = on ? SettingsTheme.Text : SettingsTheme.SubText, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal });
                int target = i;
                row.MouseLeftButtonUp += (_, __) => Go(target);
                _list.Children.Add(row);
            }
            _back.Visibility = _step == 0 ? Visibility.Hidden : Visibility.Visible;
            _next.Content = _step == Steps.Length - 1 ? "开始吧" : "下一步";
            FrameworkElement page;
            try
            {
                page = _step switch
                {
                    0 => Hello(),
                    1 => Model(),
                    2 => WhereToTalk(),
                    3 => Life(),
                    _ => WhereToFind(),
                };
            }
            catch (Exception ex)
            {
                Log.Write("新手引导：这一步搭不出来 " + ex);
                page = SettingsTheme.Body("这一步出错了：" + ex.Message, SettingsTheme.Bad);
            }
            _page.Content = page;
        }

        // ---------------- 走完 ----------------

        /// <summary>走完引导：先等打招呼拿到结果（失败就停在窗口里说清哪一步不通和去哪改），成功再交给开口仲裁说出来。</summary>
        private async Task GreetAndFinishAsync()
        {
            if (_preview) { Close(); MainPanel.Open(_host, MainPanel.Chat); return; }
            var k = _host.Kernel;
            if (k == null)
            {
                ShowGreetError("内部组件没有启动", "内核没建起来", "请看日志，或到主面板「设置 → 概览 → 导出诊断报告」排查。");
                return;
            }
            if (!_host.ModelReady)   // 不接也能用：这一页上写着，没有招呼可打
            {
                MarkDone("走完了，先没接模型");
                Close();
                MainPanel.Open(_host, MainPanel.Day);
                return;
            }

            _next.IsEnabled = false;
            _back.IsEnabled = false;
            _next.Content = "正在打招呼…";
            if (_greetBox != null) _greetBox.Visibility = Visibility.Collapsed;
            var prev = _greetCts;
            _greetCts = null;
            prev?.Cancel();
            var cts = _greetCts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(25));
            try
            {
                var r = await k.Muse.AskAsync(new LolisChat.Kernel.Muse.MuseRequest("welcome", "他刚把 LolisChat 装好、走完了新手引导，这是你们第一次这样见面。跟他打个招呼，一两句，自然一点，不要介绍功能。") { RecentChat = 0, MaxTokens = 300, ByUser = true }, cts.Token);
                if (_closed || cts != _greetCts) return;
                bool silent = r.Ok && (r.Silent || string.IsNullOrWhiteSpace(r.Text));
                if (!r.Ok || silent)
                {
                    // MuseService 会把取消转成「取消了」，这里区分成超时
                    string err = cts.IsCancellationRequested ? "超时（25 秒没有响应）" : r.Error;
                    Log.Write("新手引导：招呼没打成（" + (err ?? "没出声") + "）");
                    var (kind, where) = ConnectTrouble.Greeting(modelReady: _host.ModelReady, overBudget: r.OverBudget, error: err, silent: silent);
                    ShowGreetError(kind, err, where);
                    return;
                }
                string text = r.Text.Trim();
                Log.Write("新手引导：她打了个招呼「" + Txt.Brief(text, 30) + "」");
                k.Voice.Offer(new LolisChat.Kernel.Voice.Utterance("新手引导", _ => Task.FromResult(new LolisChat.Kernel.Voice.SpokenLine(text) { Mood = r.Mood }))
                {
                    Key = "welcome:hello", Priority = LolisChat.Kernel.Voice.VoicePriority.High, Expires = k.Clock.Now.AddMinutes(5), NeedsPresence = false, Asked = true, AllowInQuiet = true,
                });
                MarkDone("走完了");
                Close();
                MainPanel.Open(_host, MainPanel.Chat);
            }
            catch (OperationCanceledException)
            {
                if (_closed || cts != _greetCts) return;
                const string err = "超时（25 秒没有响应）";
                Log.Write("新手引导：招呼没打成（" + err + "）");
                var (kind, where) = ConnectTrouble.Greeting(modelReady: true, overBudget: false, error: err, silent: false);
                ShowGreetError(kind, err, where);
            }
            catch (Exception ex)
            {
                if (_closed || cts != _greetCts) return;
                string err = LineGuard.Reason(ex);
                Log.Write("新手引导：招呼没打成（" + err + "）");
                var (kind, where) = ConnectTrouble.Greeting(modelReady: _host.ModelReady, overBudget: false, error: err, silent: false);
                ShowGreetError(kind, err, where);
            }
            finally
            {
                bool current = !_closed && cts == _greetCts;
                if (cts == _greetCts) _greetCts = null;
                cts.Dispose();
                if (current)
                {
                    _next.IsEnabled = true;
                    _back.IsEnabled = true;
                    if (_step == Steps.Length - 1) _next.Content = _greetBox?.Visibility == Visibility.Visible ? "重试打招呼" : "开始吧";
                }
            }
        }

        private void ShowGreetError(string kind, string detail, string where)
        {
            if (_greetBox == null || _greetHead == null || _greetAdvice == null) return;
            _greetHead.Text = string.IsNullOrWhiteSpace(detail) ? kind : $"{kind}：{Txt.Brief(detail, 120)}";
            _greetAdvice.Text = where;
            _greetBox.Visibility = Visibility.Visible;
        }

        // ---------------- 调试：渲染 ----------------

        /// <summary>调试：屏幕外开一个，五步各渲染一张 PNG（welcome_1.png …），不记「走过了」。</summary>
        public static async Task RenderAll(LolisChatPlugin host, string dir)
        {
            Directory.CreateDirectory(dir);
            var w = new WelcomeWindow(host, preview: true);
            try
            {
                w.Show();
                for (int i = 0; i < Steps.Length; i++)
                {
                    w.Go(i);
                    w.UpdateLayout();
                    await Task.Delay(700);
                    UiPreview.Save(w, Path.Combine(dir, $"welcome_{i + 1}.png"));
                }
            }
            finally { w.Close(); }
        }
    }
}
