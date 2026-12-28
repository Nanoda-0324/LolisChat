using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 自己听他在她身上的点击，松开鼠标就算（VPet 的摸头事件慢半拍，摸头动画播着时还不发）：
    ///   · 她伸着手：接上（<see cref="PoseTalk.Clicked"/>）。VPet 半秒后认出这一下时，由垫在最前面的一块点击区收下，不让它再去摸头
    ///   · 点在头上、身上：告诉小委托，头边冒心
    ///   · 摸头动画播着时又点：算进 VPet 的统计（「疯狂摸摸摸」的简版）
    /// 只在 UI 线程上调。
    /// </summary>
    internal sealed class PetClicks : IDisposable
    {
        private readonly LolisChatPlugin _host;
        private readonly Action<string> _heart;
        private readonly OwedClicks _owed = new OwedClicks();
        private readonly MouseButtonEventHandler _down, _up;
        private TouchArea _cover;
        private long _downAt;
        private Point _downPos;
        private bool _downOnUi;

        /// <param name="heart">点到她了：在头边冒心（说法见 <see cref="MoraleWhy"/>）。</param>
        public PetClicks(LolisChatPlugin host, Action<string> heart)
        {
            _host = host;
            _heart = heart;
            _down = (_, e) => OnDown(e);
            _up = (_, e) => { try { OnUp(e); } catch (Exception ex) { Log.Write("点击：没处理好 " + ex.Message); } };
        }

        private Main Main => _host.MW.Main;

        public void Hook()
        {
            Main.MainGrid.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, _down, true);
            Main.MainGrid.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, _up, true);
            // 盖住整个窗口、排在最前面。VPet 在后台线程上问，这里只查账；没有收下过的就当没有这一块
            _cover = new TouchArea(new Point(-1e5, -1e5), new Size(2e5, 2e5), () => _owed.Settle(Environment.TickCount64));
            _host.MW.Core.TouchEvent.Insert(0, _cover);
            Log.Write("表现：在听她身上的点击（摸头每点一下都冒心）");
        }

        private void OnDown(MouseButtonEventArgs e)
        {
            // 点在 VPet 自己的界面上（右键弹出的对话输入框、菜单、气泡、干活计时）不算摸她
            _downOnUi = OnVpetUi(e.OriginalSource as DependencyObject);
            _downAt = Environment.TickCount64;
            _downPos = e.GetPosition(Main.MainGrid);
            if (!_downOnUi) CountRapidPat();
        }

        private void OnUp(MouseButtonEventArgs e)
        {
            if (_downOnUi || OnVpetUi(e.OriginalSource as DependencyObject)) return;
            // 短按、没拖动才算摸（长按是拎起来，VPet 自己会处理）
            int press = _host.MW.Core.Controller.PressLength;
            long now = Environment.TickCount64;
            if (now - _downAt >= press) return;
            if (_host.Pose?.Clicked() == true) { _owed.Owe(_downAt + press); return; }   // 手抖拖了一点也算：VPet 那边不看拖没拖
            var up = e.GetPosition(Main.MainGrid);
            if (Math.Abs(up.X - _downPos.X) > 12 || Math.Abs(up.Y - _downPos.Y) > 12) return;
            var gc = _host.MW.Core.Graph.GraphConfig;
            // 和 VPet 一样的判定顺序：先头后身体
            string what = new TouchArea(gc.TouchHeadLocate, gc.TouchHeadSize, null).Touch(_downPos) ? MoraleWhy.Pat
                : new TouchArea(gc.TouchBodyLocate, gc.TouchBodySize, null).Touch(_downPos) ? MoraleWhy.Body : null;
            if (what == null) return;
            try { _host.ClickPatted?.Invoke(what); } catch { }
            if (_host.Settings.Bubble.Value.FloatText) _heart(what);
        }

        /// <summary>
        /// 这下点在 VPet 的界面层上（UIGrid / UIGrid_Back：对话输入框、菜单、气泡、计时器），或者点在输入框、按钮这类控件上。
        /// 这些都盖在她身上（输入框正好在头的位置），不能当成摸头。
        /// </summary>
        private bool OnVpetUi(DependencyObject d)
        {
            for (int i = 0; d != null && i < 64; i++)
            {
                if (ReferenceEquals(d, Main.UIGrid) || ReferenceEquals(d, Main.UIGrid_Back) || ReferenceEquals(d, Main.MainGrid)) return !ReferenceEquals(d, Main.MainGrid);
                if (d is System.Windows.Controls.Primitives.TextBoxBase || d is System.Windows.Controls.Primitives.ButtonBase || d is System.Windows.Controls.PasswordBox) return true;
                d = d is Visual || d is Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        // ---- 连点 ----
        private long _lastRapidPat;
        private bool? _touchReplay;

        /// <summary>「疯狂摸摸摸」（插件 VPet.Plugin.TouchReplay）在跑：它也算连点，这里让开，免得一下算两次。插件清单启动后就不变，查一次。</summary>
        private bool TouchReplayRunning()
        {
            if (_touchReplay is bool b) return b;
            try { _touchReplay = _host.MW.Plugins?.Any(p => p?.GetType().Assembly.GetName().Name == "VPet.Plugin.TouchReplay") == true; }
            catch { _touchReplay = false; }
            return _touchReplay.Value;
        }

        /// <summary>
        /// 「疯狂摸摸摸」的简版：摸头 / 摸身体的动画正在播（开头或循环）时又点了一下，算进 VPet 的统计（VPet 自己一轮动画只算一次）。
        /// 和那个 mod 一样的判定（动画类型 + 50 毫秒防抖）；装了它就让开，不重复算。
        /// </summary>
        private void CountRapidPat()
        {
            try
            {
                // 做着我们的反应（TouchSwap）时那个 mod 认不出来，它在也由这里算
                var ours = _host.Touch?.Doing;
                if (!_host.Settings.Bubble.Value.RapidPatStats || ours == null && TouchReplayRunning()) return;
                var dt = Main.DisplayType;
                if (dt == null || ours == null && dt.Animat != GraphInfo.AnimatType.A_Start && dt.Animat != GraphInfo.AnimatType.B_Loop) return;
                string stat = ours == Poke.Head || dt.Type == GraphInfo.GraphType.Touch_Head ? "stat_touch_head" : ours == Poke.Body || dt.Type == GraphInfo.GraphType.Touch_Body ? "stat_touch_body" : null;
                long now = Environment.TickCount64;
                if (stat == null || now - _lastRapidPat < 50) return;
                _lastRapidPat = now;
                VPetStats.Add(_host.MW, stat);
            }
            catch { }
        }

        public void Dispose()
        {
            Main.MainGrid.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, _down);
            Main.MainGrid.RemoveHandler(UIElement.PreviewMouseLeftButtonUpEvent, _up);
            if (_cover != null) _host.MW.Core.TouchEvent.Remove(_cover);
        }
    }
}
