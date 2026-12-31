using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 到点提醒的送达：番茄钟和「二十分钟后叫我」共用。规矩和账都在 <see cref="NudgeDesk"/>，
    /// 这里只接 VPet：他看不看得见、每两秒叫它一次、没看见的画成右下角一张卡片。
    /// </summary>
    internal sealed class NudgeModule : ILolisModule
    {
        private const string CardKey = "nudge";

        private readonly List<Nudge> _onCard = new List<Nudge>();   // 卡片上正写着的（只在 UI 线程）
        private LolisChatPlugin _host;
        private KernelHost _k;
        private NudgeDesk _desk;
        private int _queued;   // 已经往 UI 线程丢了一次还没执行：不再丢

        public string Name => "到点提醒";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，到点提醒不启动");
            var file = new StateFile<NudgeState>(_k.Layout.State("nudges.json"), KernelJson.Settings, m => Log.Write("到点提醒：" + m), NudgeState.Fix);
            _desk = new NudgeDesk(file, _k.Voice, _k.Clock, Seen, m => Log.Write(m));
            host.Nudges = this;
            _k.Heartbeat.Every("到点提醒", TimeSpan.FromSeconds(2), _ => { _desk.Tick(); ShowCard(); }, TimeSpan.FromSeconds(8));
        }

        /// <summary>他现在看得见：没全屏、没熄屏，也没离开键鼠太久（和气泡补看用同一个「离开多久」）。</summary>
        public bool Seen()
        {
            WorldSnapshot w = _k.World.Current;
            return w.CanSee && w.IdleSeconds < _host.Settings.Bubble.Value.AwaySeconds;
        }

        /// <inheritdoc cref="NudgeDesk.Prepare"/>
        public void Prepare(string key, DateTime at, Func<CancellationToken, Task<(string text, string mood)?>> line, Func<bool> still = null) => _desk.Prepare(key, at, line, still);

        /// <inheritdoc cref="NudgeDesk.Due"/>
        public bool Due(NudgeCall call, bool late = false) => _desk.Due(call, late);

        /// <inheritdoc cref="NudgeDesk.Plain"/>
        public void Plain(string prefix) => _desk.Plain(prefix);

        /// <inheritdoc cref="NudgeDesk.Withdraw"/>
        public bool Withdraw(string key) => _desk.Withdraw(key);

        /// <summary>交来了、还没送到的（键以 prefix 开头的那些）。</summary>
        public List<Nudge> Pending(string prefix) => _desk.Pending.Where(n => n.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList();

        // ---------------- 没看见的：一张卡片 ----------------

        private void ShowCard()
        {
            if (!_desk.HasCard || Interlocked.Exchange(ref _queued, 1) == 1) return;
            _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                Interlocked.Exchange(ref _queued, 0);
                var list = _desk.TakeForCard();
                if (list.Count == 0) return;
                bool drawn = false;
                try
                {
                    if (!CornerCards.Has(CardKey)) _onCard.Clear();
                    foreach (var n in list) { _onCard.RemoveAll(x => x.Key == n.Key && x.At == n.At); _onCard.Add(n); }
                    var card = Card(new List<Nudge>(_onCard), _k.Clock.Now);
                    var body = card.Body;
                    card.Body = () => { var b = body(); drawn = true; return b; };   // 前面排着别的卡片时不会画：下一拍再来，轮到它了才算送到
                    CornerCards.Show(card);
                }
                catch (Exception ex) { drawn = false; Log.Write("到点提醒：卡片没弹出来 " + ex.Message); }
                finally { _desk.CardDone(list, drawn); }
            }));
        }

        /// <summary>补看的那张卡（预览也用它）。不是今天的写上日期。</summary>
        internal static CornerCard Card(List<Nudge> list, DateTime now) => new CornerCard
        {
            Key = CardKey,
            Head = list.Count == 1 ? "有一个提醒已到时间，你当时没有看到" : $"有 {list.Count} 个提醒已到时间，你当时没有看到",
            Look = CardLook.Said,
            Direct = true,   // 他自己定的时间：安静一会儿时也补
            Body = () =>
            {
                var panel = new StackPanel();
                foreach (var n in list)
                    panel.Children.Add(PaperCard.Said(n.Text, n.At.Date == now.Date ? Num.Format($"{n.At:HH:mm}") : Num.Format($"{n.At:MM-dd HH:mm}")));
                return panel;
            },
        };

        public void Dispose() => _desk?.Close();
    }
}
