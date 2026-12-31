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
    /// <summary>
    /// 工作台：她干活的地方（类似 Claude Code）。顶部状态栏（在想 / 在跑哪个工具、用时、第几步、花费、停下），
    /// 中间是实时过程（她说的话、每次工具调用一张可展开的卡片），底下输入框。
    /// 用的是 host.WorkAgent：单独的历史 work_history.json、单独的提示和全套工具；叫停时已做的步骤会留在历史里。
    /// 是主面板的一栏；关掉主面板不会停下正在跑的活，没发的草稿也留着，再打开会接着显示。
    /// </summary>
    internal sealed partial class WorkbenchView : Grid, IPanelTab
    {
        private static WorkbenchView _open;
        private static string _left = "";   // 关面板时输入框里没发的字
        private static string _waiting;     // 她带来、还等他决定换不换的那件：关了面板再开接着问

        private readonly LolisChatPlugin _host;
        private readonly bool _preview;
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(22, 4, 22, 8) };
        private readonly ScrollViewer _scroll;
        private readonly TextBox _input;
        private readonly Composer _composer;
        private readonly TextBlock _status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock _meta = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, Margin = new Thickness(12, 0, 0, 0) };
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly Dictionary<string, (TextBlock state, TextBox output)> _cards = new Dictionary<string, (TextBlock, TextBox)>();

        // 本次任务的进度（只在 UI 线程上读写）。静态的：面板关了再开，接着显示同一件活
        private static CancellationTokenSource _cts;
        private static DateTime _taskStart;
        private static int _step;
        private static double _cost;
        private DateTime _phaseStart;
        private string _phase = "空闲";

        /// <summary>打开主面板的「工作台」。prefill：她带来的任务；输入框里有他没发的草稿时不动草稿，问他换不换，这时返回 false。</summary>
        public static bool Open(LolisChatPlugin host, string prefill = null)
        {
            MainPanel.Open(host, MainPanel.Workbench);
            if (_open == null) return true;   // 这一栏没搭出来：原因写在栏里和日志里
            bool filled = string.IsNullOrWhiteSpace(prefill) || _open.Bring(prefill.Trim());   // prefill 只有她从聊天带来的活：会改东西的每一项都先问
            if (string.IsNullOrWhiteSpace(prefill)) _open._input.Focus();   // 她带活来时不抢焦点：他可能正在打字，一按回车就发出去了
            return filled;
        }

        // 她带来的任务碰上他没发的草稿：输入框上面一条，他点了才换
        private readonly Border _offer = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(10, 10, 10, 0), Visibility = Visibility.Collapsed }.Follow(Border.BackgroundProperty, nameof(PanelDress.Paper));

        private bool Bring(string task)
        {
            if (string.IsNullOrWhiteSpace(_input.Text) || _input.Text.Trim() == task) { Fill(task); return true; }
            _waiting = task;
            var swap = ChatLook.Button("换成新任务");
            var keep = ChatLook.Button("保留草稿", secondary: true);
            swap.Click += (_, __) => { Fill(task); _input.Focus(); };
            keep.Click += (_, __) => Decided();
            var text = new TextBlock { Text = "她带来一个新任务。输入框里有你没发送的草稿，没有改动它：\n" + Txt.Brief(task, 120), TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = ChatLook.Text, Margin = new Thickness(0, 0, 0, 8) };
            var panel = new StackPanel();
            panel.Children.Add(text);
            panel.Children.Add(ChatLook.ActionRow(keep, swap));
            _offer.Child = panel;
            _offer.Visibility = Visibility.Visible;
            return false;
        }

        private void Fill(string task)
        {
            _input.Text = task;
            _input.CaretIndex = task.Length;
            Decided();
            Consent.Bring(task);
        }

        private void Decided()
        {
            _waiting = null;
            _offer.Visibility = Visibility.Collapsed;
        }

        /// <summary>弹对话框时的主人：这一栏所在的窗口。</summary>
        private Window Host => Window.GetWindow(this);

        /// <param name="preview">调试渲染用的那一份：不当成正开着的那个。</param>
        /// <param name="folded">项目栏上次收着。</param>
        public WorkbenchView(LolisChatPlugin host, bool preview = false, bool folded = false, Action<bool> folding = null)
        {
            _host = host;
            _preview = preview;
            if (!preview) _open = this;
            Background = Brushes.Transparent;   // 底由主面板刷（皮肤）
            System.Windows.Documents.TextElement.SetFontSize(this, 14);

            // 顶栏只剩状态：在想/在跑哪个工具、用时、第几步、花费；闲着时显示项目目录
            _unfold = Chevron("\uE76C", _current, "展开项目栏", () => Fold(false));
            _unfold.Margin = new Thickness(-10, -4, 10, -4);
            var topBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 14, 18, 8), Children = { _unfold, _status, _meta } };

            _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Background = Brushes.Transparent };
            _composer = new Composer("输入要做的任务…", host.WorkbenchDir, Send, _offer, _consent);
            _input = _composer.Box;
            if (!preview) _input.Text = _left;   // 上次关面板时没发的字；还算不算她带来的，Consent 自己记着
            // 发送和停下是同一个键：干活时变成「停下」
            _input.TextChanged += (_, e) => { if (!_preview) Consent.Typed(_input.Text, e.UndoAction is UndoAction.Undo or UndoAction.Redo); };   // 她带来的字被他全删掉：就是他自己的活了；撤销回来又是她的

            var main = new DockPanel();
            DockPanel.SetDock(topBar, Dock.Top);
            DockPanel.SetDock(_composer, Dock.Bottom);
            main.Children.Add(topBar);
            main.Children.Add(_composer);
            main.Children.Add(_scroll);

            _side = BuildProjectPanel();
            Fold(folded);
            _folding = folding;   // 上面那下是照上次的摆，不用再记
            var root = new DockPanel();
            DockPanel.SetDock(_side, Dock.Left);
            root.Children.Add(_side);
            root.Children.Add(main);
            Children.Add(root);

            var agent = host.WorkAgent;
            agent.StepStarted += OnStep;
            agent.RequestCompleted += OnRequest;
            agent.AssistantMessage += OnAssistant;
            agent.ToolCallStarted += OnToolStart;
            agent.ToolCallFinished += OnToolDone;
            agent.ContentDelta += OnContent;
            agent.ReasoningDelta += OnReasoning;
            Consent.Changed += OnConsent;
            RefreshConsent();
            if (!preview && _waiting != null) Bring(_waiting);
            _tick.Tick += (_, __) => RefreshMeta();

            RenderHistory();
            if (_host.WorkBusy) { SetBusy(true); SetPhase("正在做任务（重新打开窗口之前开始的）"); }
            else SetPhase("空闲");
        }

        public void Shown() { }

        public void Detach()
        {
            var agent = _host.WorkAgent;
            Consent.Changed -= OnConsent;
            agent.ContentDelta -= OnContent; agent.ReasoningDelta -= OnReasoning;
            agent.StepStarted -= OnStep; agent.RequestCompleted -= OnRequest; agent.AssistantMessage -= OnAssistant;
            agent.ToolCallStarted -= OnToolStart; agent.ToolCallFinished -= OnToolDone;
            _tick.Stop();
            if (_open != this) return;
            _left = _input.Text;
            _open = null;
        }

        // ---------------- 发送 / 停下 / 清空 ----------------

        private void Send()
        {
            string text = _input.Text.Trim();
            if (text.Length == 0 || _host.WorkBusy) return;
            // 项目的文件夹不在了：不开工，话留在输入框里
            if (_host.ProjectMissing() is string missing) { AddNote("（没有开始：" + missing + "）", ChatLook.Bad); return; }
            Consent.Send();   // 这一轮算不算「从聊天带来的」就此定下（要在清空输入框之前）
            _input.Clear();
            Decided();
            AddUser(text);
            _host.Events.RaiseUserSpoke("");         // 他在跟她打交道：主动搭话、夜间睡眠这些照常算互动；活的内容不拿去闪回记忆、判断凶没凶她
            _host.WorkEvents.RaiseUserSpoke(text);   // 工作台模块记下任务
            _host.ReloadConfig();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _taskStart = DateTime.Now; _step = 0; _cost = 0;
            SetBusy(true);
            SetPhase("思考中…");
            string state = _host.WorkStateLine();
            _host.WorkSending(true);
            Task.Run(async () =>
            {
                string err = null, end = "完成";
                try
                {
                    await _host.WorkAgent.RunTurnAsync(text, state, ct, "work").ConfigureAwait(false);
                    end = _host.WorkAgent.LastEnd switch { TurnEnd.Stopped => "已停止", TurnEnd.OutOfSteps => "步数已用完，任务没有做完", TurnEnd.Unfinished => "回答超过了长度上限，没有写完", _ => end };
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { end = "已停止"; }
                catch (Exception ex) { err = ex.Message; end = "任务没有做完"; Log.Write(Diagnosis.WorkFailure(ex)); }
                // 收尾在 UI 线程上一口气做完，做完才算不忙：不然他马上又发一件，这一轮的收尾会把新那件的「先问他」清掉
                Dispatcher.Invoke(() =>
                {
                    Consent.Finish();
                    _host.WorkSending(false);
                    var w = _open ?? this;   // 中途关掉又打开过：收尾要收在现在开着的那一份上
                    if (err != null) w.AddNote("（出错了：" + err + "）", ChatLook.Bad);
                    w.SetBusy(false);
                    w.SetPhase(Num.Format($"{end}　用时 {Fmt(DateTime.Now - _taskStart)}，{_step} 步，约 ¥{_cost:F4}"));
                });
            });
        }

        private void SetBusy(bool busy)
        {
            _composer.Stop = busy ? () => { _cts?.Cancel(); SetPhase("正在停止…"); } : null;
            _projects.IsEnabled = !busy;
            if (busy) _tick.Start(); else _tick.Stop();
            RefreshMeta();
        }

        private void SetPhase(string phase)
        {
            _phase = phase;
            _phaseStart = DateTime.Now;
            RefreshMeta();
        }

        private void RefreshMeta()
        {
            bool busy = _host.WorkBusy;
            _status.Text = busy ? $"● {_phase}　{Fmt(DateTime.Now - _phaseStart)}" : _phase;
            if (busy) _status.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            else _status.Foreground = ChatLook.SubText;
            _meta.Text = busy ? Num.Format($"总用时 {Fmt(DateTime.Now - _taskStart)}　第 {_step} 步　约 ¥{_cost:F4}") : "";
            _status.ToolTip = "项目：" + _host.Projects.CurrentProject.Name + "\n目录：" + _host.WorkbenchDir();
        }

        private static string Fmt(TimeSpan t) => t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}分{t.Seconds:00}秒" : $"{t.TotalSeconds:0}秒";

        // ---------------- 进度事件（后台线程 → UI） ----------------

        // 流式：这一步正在生成的正文 / 思考（一步结束就清掉）
        private TextBox _live;
        private TextBlock _liveThink;

        private void OnStep(int step) => Dispatcher.InvokeAsync(() => { _step = step; _live = null; _liveThink = null; SetPhase(step == 1 ? "思考中…" : $"正在想下一步…"); });

        private void OnContent(string d) => Dispatcher.InvokeAsync(() =>
        {
            if (_live == null) { _live = AddAssistant(""); SetPhase("回复中…"); }
            _live.AppendText(d);
            _scroll.ScrollToEnd();
        });

        private void OnReasoning(string d) => Dispatcher.InvokeAsync(() =>
        {
            if (_liveThink == null)
            {
                _liveThink = new TextBlock { Foreground = Brushes.Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 40, 2), FontStyle = FontStyles.Italic };
                _list.Children.Add(_liveThink);
                SetPhase("思考中…");
            }
            _liveThink.Text += d;
            _scroll.ScrollToEnd();
        });

        private void OnRequest(ChatResult r) => Dispatcher.InvokeAsync(() =>
        {
            try { _cost += _host.UsageBook().CostCny(r, DateTime.Now); } catch { }
            RefreshMeta();
        });

        private void OnAssistant(Msg m) => Dispatcher.InvokeAsync(() =>
        {
            // 流式时正文已经边生成边显示了，这里只把最终文本校正一遍
            if (_live != null) { if (!string.IsNullOrWhiteSpace(m.Content)) _live.Text = m.Content.Trim(); }
            else if (!string.IsNullOrWhiteSpace(m.Content)) AddAssistant(m.Content);
            _live = null; _liveThink = null;
            if (m.HasToolCalls) foreach (var c in m.ToolCalls) AddToolCard(c, null, null);
        });

        private void OnToolStart(ToolCall c) => Dispatcher.InvokeAsync(() =>
        {
            SetPhase($"正在运行 {c.Name}");
            if (_cards.TryGetValue(c.Id, out var card)) { card.state.Text = "运行中…"; card.state.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink)); }
        });

        private void OnToolDone(ToolCall c, string output, TimeSpan took) => Dispatcher.InvokeAsync(() =>
        {
            if (!_cards.TryGetValue(c.Id, out var card)) { AddToolCard(c, output, took); return; }
            bool bad = LooksFailed(output);
            card.state.Text = (bad ? "✗ " : "✓ ") + took.TotalSeconds.ToString("0.0", Num.Culture) + " 秒";
            card.state.Foreground = bad ? ChatLook.Bad : ChatLook.Ok;
            card.output.Text = output ?? "";
            SetPhase("正在想下一步…");
        });

        private static bool LooksFailed(string o) =>
            o != null && (o.StartsWith("错误") || o.StartsWith("找不到") || o.IndexOf("没同意", StringComparison.Ordinal) is >= 0 and < 20 || o.StartsWith("没写") || o.StartsWith("没改") || o.Contains("[超时") || System.Text.RegularExpressions.Regex.IsMatch(o, @"\[退出码 [1-9]"));
    }
}
