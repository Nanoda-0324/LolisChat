using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>VPet 原生输入框。他按发送 → Responded → 跑一轮 → 气泡说出来。</summary>
    public class LolisTalkBox : TalkBox
    {
        private readonly LolisChatPlugin _plugin;

        private const string HintFiles = "（翻一下文件…）", HintRecall = "（想一想…）";
        internal const string HintLook = "（我看看…）";
        /// <summary>过程提示：不是她"说的话"，气泡补看不收。</summary>
        internal static readonly string[] Hints = { HintFiles, HintRecall, HintLook };

        private readonly object _sync = new object();
        private readonly List<UserLine> _queue = new List<UserLine>();   // 她还在说别的时候他发来的
        private string _sending;                                       // 正要发的那句（可能还没进历史）
        private bool _draining;

        /// <summary>正在回的那句进历史了没有。他连着说两句一样的，光比字分不清进去的是哪句。</summary>
        internal bool SendingKept { get { lock (_sync) return _sending != null && _plugin.History.Messages.Count > _had; } }
        private int _had;   // 发出去那会儿历史里有几条

        /// <summary>收到了、可能还没进聊天历史的话（聊天记录窗口刷新时接着显示）。</summary>
        internal List<string> Waiting
        {
            get
            {
                lock (_sync)
                {
                    var l = _queue.ConvertAll(q => q.ForModel);
                    if (_sending != null) l.Insert(0, _sending);
                    return l.ConvertAll(LookNote.Short);
                }
            }
        }

        public LolisTalkBox(LolisChatPlugin plugin) : base(plugin)
        {
            _plugin = plugin;
            _plugin.Agent.ToolStarted += OnToolStarted;
            // 原生输入框是 Ctrl+Enter 发送、Enter 换行；改成 Enter 发送、Shift+Enter 换行。
            // 输入法组字时按的 Enter 会以 ImeProcessed 到达，不会被当成发送。
            try
            {
                tbTalk.TextChanged += (_, __) => _plugin.Pose?.Typed(tbTalk.Text.Length > 0);   // 她在听他打字（只看有没有字）
                tbTalk.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key != System.Windows.Input.Key.Enter) return;
                    var mods = System.Windows.Input.Keyboard.Modifiers;
                    if ((mods & System.Windows.Input.ModifierKeys.Shift) != 0)
                    {
                        int at = tbTalk.CaretIndex;
                        tbTalk.Text = tbTalk.Text.Insert(at, Environment.NewLine);
                        tbTalk.CaretIndex = at + Environment.NewLine.Length;
                        e.Handled = true;
                        return;
                    }
                    if (mods != System.Windows.Input.ModifierKeys.None && mods != System.Windows.Input.ModifierKeys.Control) return;
                    e.Handled = true;
                    btnSend.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                };
            }
            catch (Exception ex) { Log.Write("输入框按键改不了，沿用原生的 Ctrl+Enter：" + ex.Message); }
        }

        /// <summary>换上聊天话框的样子；null = 原来的。只在自己身上盖同名的主题色，拿掉就变回 VPet 现在的主题；不挪、不改大小。UI 线程。</summary>
        internal void Wear(ChatDress dress)
        {
            foreach (var (key, brush) in new (string, Brush)[] { ("PrimaryLighter", dress?.Hers.Fill), ("Primary", dress?.Hers.Edge), ("DARKPrimary", dress?.Hers.Edge), ("SecondaryLight", dress?.His.Fill), ("DARKPrimaryDarker", dress?.Button) })
                if (brush == null) Resources.Remove(key);
                else Resources[key] = brush;
            foreach (var old in _trims) MainGrid.Children.Remove(old);
            _trims.Clear();
            if (dress == null) { tbTalk.ClearValue(BackgroundProperty); tbTalk.ClearValue(BorderBrushProperty); return; }
            if (Content is not Border frame) return;   // VPet 换了搭法：只变颜色
            // 花纹、花边垫在底下，打字的地方透出来；挂在角上的压在按钮上面
            tbTalk.Background = tbTalk.BorderBrush = Brushes.Transparent;
            Trim(TalkParts.Page | TalkParts.Lines | TalkParts.Cap, 0);
            Trim(TalkParts.Hang | TalkParts.Mark, MainGrid.Children.Count);

            void Trim(TalkParts parts, int at)
            {
                double scale = TalkFit.Input.Scale;
                var round = new CornerRadius(frame.CornerRadius.TopLeft / scale, frame.CornerRadius.TopRight / scale, frame.CornerRadius.BottomRight / scale, frame.CornerRadius.BottomLeft / scale);
                var trim = new TalkTrim(dress, his: false, parts, round, TalkFit.Input) { Margin = new Thickness(-frame.Padding.Left, -frame.Padding.Top, -frame.Padding.Right, -frame.Padding.Bottom) };
                Grid.SetColumnSpan(trim, 9);
                Grid.SetRowSpan(trim, 9);
                _trims.Add(trim);
                MainGrid.Children.Insert(at, trim);
            }
        }

        private readonly List<TalkTrim> _trims = new List<TalkTrim>();

        public override string APIName => "LolisChat";

        public override void Setting() => _plugin.Setting();

        public override void Responded(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            // 本地指令（如 /2）：拦下就不算聊天
            foreach (var intercept in _plugin.InputInterceptors)
            {
                try { if (intercept(text)) return; }
                catch (Exception ex) { Log.Write("输入拦截出错，照常聊天：" + ex.Message); }
            }
            Chat(text);
        }

        /// <summary>当成他说的一句普通话跑一轮（/5 分数后面接的话也走这里）。note：只给她看的附注，接在后面，不算他说的。source：这句是怎么来的。</summary>
        internal void Chat(string text, string note = null, LineSource source = LineSource.Typed)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            _plugin.Events.RaiseUserSpoke(source == LineSource.Pic ? "" : text);   // 一张图也算理她了，可图名不是他说的话：不拿去判断凶没凶她、翻记忆
            lock (_sync)
            {
                _queue.Add(new UserLine(text.Trim(), _plugin.Now, note, source));
                if (_draining) return;
                _draining = true;
            }
            Task.Run(Drain);
        }

        /// <summary>一轮一轮发出去。她正说着别的（上一句、自己开的口）就等它结束；等的时候他又发来的，并成一条一起发。</summary>
        private async Task Drain()
        {
            while (true)
            {
                await _plugin.Agent.IdleAsync().ConfigureAwait(false);
                string text;
                List<UserLine> lines;
                lock (_sync)
                {
                    if (_queue.Count == 0) { _draining = false; return; }
                    lines = new List<UserLine>(_queue);
                    text = _sending = UserLine.Join(lines);
                    _had = _plugin.History.Messages.Count;
                    _queue.Clear();
                }
                try
                {
                    _plugin.ReloadConfig();
                    _plugin.Think?.Begin(HisPic.Words(text));   // 她在想怎么回：播思考动作（意思明摆着的先当场反应一下），说话前收尾
                    string reply = await _plugin.Agent.RunTurnAsync(text, _plugin.State.Line(his: text), CancellationToken.None, wait: true, lines: lines).ConfigureAwait(false);
                    _plugin.Speech.Say(string.IsNullOrWhiteSpace(reply) ? "……" : reply.Trim(), _plugin.Agent.LastMood, _plugin.DeskPics?.Follow(_plugin.Agent.LastPic));
                }
                catch (Exception ex)
                {
                    // 气泡还可能进入补看和下一轮实况，和诊断日志一样不能带接口回显。
                    string reason = Diagnosis.TurnFailure(ex);
                    Log.Write("这一轮失败：" + reason);
                    Say(ex is InvalidOperationException && ex.Message.EndsWith("还没填密钥。", StringComparison.Ordinal)
                        ? "（先在设置里填好密钥。）" : "（" + reason + "失败，请检查设置。）");
                    if (_plugin.Line?.Current == LineGuard.Line.Down) _plugin.LineTold?.Invoke();
                }
                finally { lock (_sync) _sending = null; _plugin.Think?.End(); }
            }
        }

        private void OnToolStarted(string tool)
        {
            string hint = tool switch
            {
                "read_file" or "list_directory" => HintFiles,
                "recall" => HintRecall,
                _ => null,
            };
            if (hint == null) return;
            lock (_sync) if (_sending == null) return;   // 她自己起的头：过程不念出来（可能正安静着、他全屏着、她还睡着）
            Say(hint);
        }

        private void Say(string text) => _plugin.Say(text);
    }
}
