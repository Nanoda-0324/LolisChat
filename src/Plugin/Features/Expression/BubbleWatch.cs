using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Kernel.Voice;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 看一句话的气泡有没有真的画出来（<see cref="IShowReceipt"/>）。Main.Say 只是交给 VPet：它在后台播说话的起手，播完才画气泡；
    /// 起手被别的动作顶掉，气泡就一直不来。所以从 VPet 开气泡的那一下认（<see cref="VPetPatches.BubbleHold"/>）：
    /// 每句交出去的字都是单独的一份（<see cref="LolisSay"/>），按「是不是同一份」对，两句开头一样、一字不差也不会认错。
    /// 开气泡前再问一次还说不说（第一个字在 150 毫秒以后）；第一个字打出来才算说过。换成我们自己的气泡时，窗口弹出来就算：它不归 VPet 的气泡管，被顶掉也照样说完。
    /// 补丁没挂上（VPet 更新了）就退回去看气泡上的字。只在 UI 线程调。
    /// </summary>
    internal static class BubbleWatch
    {
        /// <summary>这么久还没有就当没画成；要比 NudgeDesk.ShowWaitSeconds 短。</summary>
        private const double GiveUpSeconds = 12;

        private sealed class Waiting
        {
            public LolisSay Say;
            public IShowReceipt Receipt;
            public DispatcherTimer Timer;
            public MessageBar Bar;
        }

        /// <summary>交给 VPet 了、气泡还没开的。</summary>
        private static readonly List<Waiting> Line = new List<Waiting>();
        /// <summary>气泡开了、第一个字还没画上来的。</summary>
        private static Waiting _opened;

        /// <summary>要交给 VPet 了（同一次 UI 调度里，交之前调）。</summary>
        public static void Follow(LolisChatPlugin host, LolisSay say, IShowReceipt receipt)
        {
            var w = new Waiting { Say = say, Receipt = receipt, Timer = new DispatcherTimer() };
            bool hooked = BubbleHoldModule.On;
            long end = Environment.TickCount64 + (long)(GiveUpSeconds * 1000);
            w.Timer.Interval = TimeSpan.FromSeconds(hooked ? GiveUpSeconds : 0.2);
            w.Timer.Tick += (_, __) =>
            {
                bool shown = !hooked && Typing(host, say.Text) != null;
                if (hooked || shown || Environment.TickCount64 >= end) Finish(w, shown);   // 挂着补丁时只响这一次；定时器可能早响几毫秒，不能拿钟再比一遍
            };
            Line.Add(w);
            w.Timer.Start();
        }

        /// <summary>模块关了：等着的都放手（没有结果就是没有，不替谁记账）。</summary>
        internal static void Stop() { foreach (var w in Line.ToArray()) Drop(w); }

        /// <summary>VPet 要开一个气泡了。返回 false：这句不说了，别开。</summary>
        internal static bool Opening(string text)
        {
            Replaced();
            var w = Line.Find(x => ReferenceEquals(x.Say.Text, text));
            if (w == null || w.Receipt.Before(last: true)) return true;
            Drop(w);
            w.Say.Dropped?.Invoke();
            return false;
        }

        /// <summary>气泡换成别的一句了：上一句要是一个字都没打出来，就是没说成。</summary>
        internal static void Replaced()
        {
            if (_opened != null) Finish(_opened, false);
        }

        /// <summary>气泡开了（字还没开始打）。own：换成了我们自己的气泡，弹出来了没有（他在全屏就不弹）；没换是 null。</summary>
        internal static void Opened(MessageBar bar, string text, bool? own)
        {
            var w = Line.Find(x => ReferenceEquals(x.Say.Text, text));
            if (w == null) return;
            if (own is bool popped) { Finish(w, popped); return; }
            w.Bar = bar;
            _opened = w;
            bar.TText.TextChanged += FirstWords;
        }

        private static void FirstWords(object sender, TextChangedEventArgs e)
        {
            var box = (TextBox)sender;
            var w = _opened;
            if (w == null || box.Text.Length == 0) return;
            // 冒出来的得是这句的字，还得是气泡自己一个个打出来的：别的 mod 上一个流式气泡没收尾，VPet 还会把它晚到的字写进来，头几个字可能正好一样
            bool his = w.Say.Text.StartsWith(box.Text, StringComparison.Ordinal);
            if (Typed(w.Bar) is int typed && (typed == 0 || !his)) return;   // 那是别人的字，这句的还没来：接着等
            box.TextChanged -= FirstWords;
            if (!his) { Finish(w, false); return; }
            // VPet 先在后台记「打了几个字」，再排队（Background）把字画上来：这会儿看见的可能还是别人的字，这句的正排着。排到它后面再认，中间被顶掉、被他双击关掉（字还留在框里），就是没说成
            box.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (_opened == w) Finish(w, w.Bar.Visibility == System.Windows.Visibility.Visible && box.Text.Length > 0 && w.Say.Text.StartsWith(box.Text, StringComparison.Ordinal));
            }));
        }

        /// <summary>
        /// VPet 的气泡给现在这句打了几个字；认不出来（VPet 改了字段）是 null。
        /// 别的 mod 换掉了打字的计时器（交流优化 2）时，它不记「打了几个字」，只从「还没打的字」里往外拿：看少了几个。
        /// </summary>
        private static int? Typed(MessageBar bar)
        {
            if (Sample?.GetValue(bar) is not System.Text.StringBuilder typed) return null;
            return typed.Length == 0 && _opened != null && Left?.GetValue(bar) is List<char> left ? Math.Max(0, _opened.Say.Text.Length - left.Count) : typed.Length;
        }
        private static readonly System.Reflection.FieldInfo Sample = Field("outputtextsample"), Left = Field("outputtext");
        private static System.Reflection.FieldInfo Field(string name) => typeof(MessageBar).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private static void Finish(Waiting w, bool shown)
        {
            if (!Drop(w)) return;
            try { w.Receipt.After(shown); }
            catch (Exception ex) { Log.Write("气泡回执：说完没记上 " + ex.Message); }
        }

        private static bool Drop(Waiting w)
        {
            w.Timer.Stop();
            if (w.Bar != null) w.Bar.TText.TextChanged -= FirstWords;
            if (_opened == w) _opened = null;
            SayStart.Done(w.Say.Text);
            return Line.Remove(w);
        }

        /// <summary>这句的字还在一个个往外打；看不到这句的气泡（还没画、已经收了）是 null。</summary>
        public static bool? Typing(LolisChatPlugin host, string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (BubbleHoldModule.OwnTyping?.Invoke(text) is bool own) return own;
            return host.MW.Main.MsgBar is MessageBar { IsVisible: true } bar && !BubbleHoldModule.Covered(bar) && bar.TText.Text.Length > 0 && text.StartsWith(bar.TText.Text, StringComparison.Ordinal)
                ? bar.TText.Text.Length < text.Length : null;
        }

        /// <summary>她身边有气泡（不管哪一句）。</summary>
        public static bool Open(LolisChatPlugin host) => BubbleHoldModule.OwnOpen?.Invoke() == true || host.MW.Main.MsgBar is MessageBar { IsVisible: true } bar && !BubbleHoldModule.Covered(bar);
    }

    /// <summary>
    /// 她说的一句，交给 VPet 的那份。字单独留一份，气泡开的时候认得出是哪一句。
    /// 开着旁白时，气泡显示全文，读出声的是去掉小动作的那份（语音 mod 一律用 GetSayText 取字）。
    /// </summary>
    internal sealed class LolisSay : SayInfoWithOutStream
    {
        private readonly string _aloud;

        public LolisSay(string text, string aloud, string graph, bool force, System.Windows.UIElement content) : base(new string(text.AsSpan()), content, graph, force) { _aloud = aloud == text ? null : aloud; }

        /// <summary>最后一刻决定不说了：气泡没开，起手的动画要收掉。</summary>
        public Action Dropped { get; init; }

        public override System.Threading.Tasks.Task<string> GetSayText() => _aloud == null ? base.GetSayText() : System.Threading.Tasks.Task.FromResult(_aloud);
    }
}
