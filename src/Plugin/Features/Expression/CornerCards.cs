using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>右下角的一张卡片要显示什么：补看（她说了几句你还没看）、小纸条，以后的晨间小报也是一张。</summary>
    internal sealed class CornerCard
    {
        /// <summary>同一种卡再来就换掉内容、不排第二张（补看用「replay」）；每张纸条一个自己的。</summary>
        public string Key;
        /// <summary>顶上一行小字（「她说了 3 句，你还没看」）。</summary>
        public string Head;
        /// <summary>一般的、小纸条、她说过的话。</summary>
        public CardLook Look;
        /// <summary>卡片的内容，显示时现搭。</summary>
        public Func<FrameworkElement> Body;
        /// <summary>底下右边一个淡淡的入口（「已收进回忆册 · 打开看看」）：点了先收起卡片再做。</summary>
        public string LinkText;
        public Action Link;
        /// <summary>有就带一个回话框（回车发送、Esc 关掉），回的话交给它。</summary>
        public Action<string> Reply;
        /// <summary>回话框里打了一半的字。</summary>
        internal string Draft = "";
        /// <summary>卡片收起了（点了 ×、回了话、点了入口、或者被叫收起）。排着队没轮到就被收起的也算。</summary>
        public Action Closed;
        /// <summary>他刚做的事的直接回应（截图这类）：安静一会儿时也马上弹；别的卡开着就先让到后面（不关、不丢）。</summary>
        public bool Direct;
    }

    /// <summary>
    /// 角落卡片：补看和小纸条合成同一种，右下角同时只有一张，别的排队，这张收起了再弹下一张（卡片上写着「还有 N 张」）。
    /// 不抢焦点弹出、不自动关：点 ×、Esc、回一句、点底下的入口才收起。
    /// 他让她安静一会儿时新来的先攒着（<see cref="Held"/>），安静完再弹；全屏时开着的、新来的都藏着，退出全屏稳住几秒再露出来（不关、不丢，见 <see cref="FullscreenGate"/>）。
    /// 必须在 UI 线程调用。
    /// </summary>
    internal static class CornerCards
    {
        private static Window _window;
        private static CornerCard _current;
        private static readonly List<CornerCard> _queue = new List<CornerCard>();
        private static DispatcherTimer _timer;
        private static readonly FullscreenGate _gate = new FullscreenGate();

        static CornerCards() => Outfit.Changed += Draw;   // 换了贴纸样式、皮肤：开着的那张跟着换

        /// <summary>现在先别弹（他让她安静一会儿）：模块启动时接上；返回 true 时新来的卡片排着。</summary>
        public static Func<bool> Held = () => false;

        /// <summary>全屏时要不要把开着的卡片藏起来（设置里「全屏时只记录，不弹出」）。</summary>
        public static Func<bool> HideOnFullscreen = () => true;

        /// <summary>排着队还没弹的有几张。</summary>
        public static int Waiting => _queue.Count;

        /// <summary>弹一张卡：同一种的正开着就换掉内容；同一种的在排队就换掉排队那张；别的开着、或者现在先别弹，就排到后面。</summary>
        public static void Show(CornerCard card)
        {
            if (_current != null && _current.Key == card.Key) { card.Draft = _current.Draft; _current = card; Draw(); return; }
            int i = _queue.FindIndex(c => c.Key == card.Key);
            if (i >= 0) { _queue[i] = card; return; }
            if (card.Direct && _current != null) { _queue.Insert(0, _current); _current = card; Draw(); return; }
            if (_current != null || (Held() && !card.Direct)) { _queue.Add(card); Draw(); StartTimer(); return; }
            Open(card);
        }

        /// <summary>这一种卡开着就收起，排着队的也去掉（他在别处跟她说上话了，补看就不用弹了）。</summary>
        public static void Close(string key)
        {
            foreach (var c in _queue.Where(c => c.Key == key).ToList())
            {
                _queue.Remove(c);
                try { c.Closed?.Invoke(); } catch (Exception ex) { Log.Write("角落卡片：收尾出错 " + ex.Message); }
            }
            if (_current?.Key == key) Dismiss();
            else Draw();
        }

        /// <summary>这一种卡正开着。</summary>
        public static bool IsShowing(string key) => _current?.Key == key;

        /// <summary>这一种卡开着或者在排队。</summary>
        public static bool Has(string key) => IsShowing(key) || _queue.Exists(c => c.Key == key);

        /// <summary>mod 关掉时：全收起。</summary>
        public static void CloseAll()
        {
            _queue.Clear();
            Dismiss(showNext: false);
            _timer?.Stop();
        }

        private static void Open(CornerCard card)
        {
            _current = card;
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
                ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false,
            };
            // 大小随内容变（换了内容、少了「还有 N 张」）：每次都贴回右下角
            w.SizeChanged += (_, __) => Place(w);
            w.Closed += (_, __) =>
            {
                if (_window != w) return;   // Dismiss 主动关的，已经在收尾
                _window = null;
                Dismiss(showNext: false);   // 系统直接关窗，下一拍再弹，免得退出时又开窗口
            };
            _window = w;
            Draw();
            Appear();   // 全屏时先不露面
            StartTimer();
        }

        /// <summary>贴到右下角：她在哪块屏幕就贴哪块（多显示器、跨屏 mod 把她带到副屏时，卡片跟过去）；找不到她的窗口就用主屏。</summary>
        private static void Place(Window w)
        {
            var pet = Application.Current?.MainWindow;
            Rect wa = pet != null && pet != w && pet.IsLoaded ? PetPlace.WorkArea(pet) : SystemParameters.WorkArea;
            w.Left = Math.Max(wa.Left + 8, wa.Right - w.ActualWidth - 10);   // 窗口自己四周还有一圈透明的（PaperCard.Around）
            w.Top = Math.Max(wa.Top + 8, wa.Bottom - w.ActualHeight - 10);
        }

        /// <summary>按当前那张重画窗口内容（排队数变了也重画）。</summary>
        private static void Draw()
        {
            if (_window == null || _current == null) return;
            try { _window.Content = Build(_current, _queue.Count); }
            catch (Exception ex) { Log.Write("角落卡片：画不出来 " + ex.Message); }
        }

        /// <summary>收起当前那张：通知它，再看排队的下一张。</summary>
        private static void Dismiss(bool showNext = true)
        {
            var card = _current;
            var w = _window;
            _current = null;
            _window = null;
            try { w?.Close(); } catch { }
            if (card != null)
            {
                try { card.Closed?.Invoke(); } catch (Exception ex) { Log.Write("角落卡片：收尾出错 " + ex.Message); }
            }
            if (showNext) Next();
        }

        private static void Next()
        {
            if (_current != null || _queue.Count == 0 || Held()) return;
            var card = _queue[0];
            _queue.RemoveAt(0);
            Open(card);
        }

        /// <summary>看一眼最前面的窗口，开着的那张该藏就藏、该露就露。没开着也看：他是不是刚离开全屏，下一张要用。</summary>
        public static void Appear()
        {
            var front = HideOnFullscreen() ? Desktop.Front() : FrontWindow.Plain;
            _gate.Feed(front, DateTime.UtcNow);
            if (_window == null || _current == null) return;
            var want = _gate.MayShow(front, _current.Direct, _window.IsVisible) ? Visibility.Visible : Visibility.Hidden;
            if (_window.Visibility != want) _window.Visibility = want;
        }

        /// <summary>有卡片开着、排着时一秒看五次：进全屏要马上藏；安静完了、上一张收了，把排着的放出来。都没事就停。</summary>
        private static void StartTimer()
        {
            if (_timer == null)
            {
                _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.2) };
                _timer.Tick += (_, __) => Tick();
            }
            if (!_timer.IsEnabled) _timer.Start();
        }

        private static void Tick()
        {
            try
            {
                Appear();
                if (_window == null) Next();
                if (_window == null && _queue.Count == 0) _timer.Stop();
            }
            catch (Exception ex) { Log.Write("角落卡片：检查出错 " + ex.Message); }
        }

        /// <summary>一张卡的样子（渲染预览也用它）。</summary>
        public static FrameworkElement Build(CornerCard card, int waiting) => PaperCard.Build(card, waiting, () => Dismiss());
    }

    /// <summary>
    /// 补看卡片：「她说了 N 句，你还没看」+ 最近几句 + 回话框。卡片开着（或排着）时又有新的，就并进同一张，不会把前面的冲掉。
    /// 他自己收起（或回了、或在别处跟她说上话了）才算看过，清空。
    /// </summary>
    internal static class ReplayCard
    {
        public const string Key = "replay";
        private static readonly List<MissedLine> _lines = new List<MissedLine>();

        public static bool IsOpen => CornerCards.IsShowing(Key);

        public static void Show(List<MissedLine> incoming, Action<string> onReply)
        {
            if (!CornerCards.Has(Key)) _lines.Clear();
            foreach (var m in incoming)
                if (!_lines.Exists(x => x.At == m.At && x.Text == m.Text)) _lines.Add(m);
            CornerCards.Show(Card(new List<MissedLine>(_lines), onReply));
        }

        public static void Close() => CornerCards.Close(Key);

        /// <summary>一张补看卡（预览也用它）。</summary>
        public static CornerCard Card(List<MissedLine> list, Action<string> onReply) => new CornerCard
        {
            Key = Key,
            Head = "她说了 " + list.Count + " 句，你还没看",
            Look = CardLook.Said,
            Body = () => Lines(list),
            Reply = onReply,
            Closed = () => _lines.Clear(),
        };

        private static FrameworkElement Lines(List<MissedLine> list)
        {
            var panel = new StackPanel();
            int start = Math.Max(0, list.Count - BubbleReplayLogic.MaxShow);
            if (start > 0)
            {
                var more = PaperCard.Small("……前面还有 " + start + " 句（可以在聊天记录里查看）");
                more.Margin = new Thickness(0, 0, 0, 6);
                panel.Children.Add(more);
            }
            for (int i = start; i < list.Count; i++)
                panel.Children.Add(PaperCard.Said(Txt.Cut(list[i].Text, 200), list[i].At.ToString("HH:mm", CultureInfo.InvariantCulture)));
            return panel;
        }
    }
}
