#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她睡着时，不为一点小事起身：
    ///   · 摸她：接着睡，摸到了照样算（在 <see cref="TouchSwap"/> 里）
    ///   · 叫她玩小游戏、从 VPet 菜单派她去工作学习、用背包里的玩具（球拍、逗猫棒、泡泡枪、指南针）：一律回绝。只冒一句气泡，她接着睡，什么动作都不做
    ///   · 聊天记录里隔一阵插一行小字，告诉他真要做该怎么办
    /// 都走 VPet 留给 mod 的口子：<see cref="Main.WorkCheck"/>（开活前问一声）、<see cref="Item.UseAction"/>（用道具时依次问，谁说「我来」就到谁为止）。
    /// 喂她、VPet 日程表到点开的活不拦。
    /// VPet 装完插件才把自己的检查写进 WorkCheck，会把我们的盖掉，所以等它都装好了再挂一次（<see cref="Loaded"/>）。
    /// 道具的用法它登记得更晚，用的还是不许重名的 Add：谁抢先建了「Toy」那一格，它就报错停下，玩具、邮件、工具全都用不了。
    /// 所以这里只往它建好的格子里插，没建好就等（<see cref="HangToys"/>）。
    /// </summary>
    internal sealed class AsleepModule : ILolisModule
    {
        private const string Toys = "Toy", Tools = "Tool", Compass = "指南针";   // 指南针在 VPet 里算工具，用了她会走来走去

        private LolisChatPlugin _host = null!;
        private Func<GraphHelper.Work, bool>? _work, _wasWork;
        private bool _checking;
        private volatile bool _disposed;
        private Func<IMainWindow, Item, bool>? _toy, _tool;
        private DispatcherTimer? _wait;
        private DateTime _hinted = DateTime.MinValue;

        public string Name => "睡着时";

        private Main Main => _host.MW.Main;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.MW.Dispatcher.Invoke(() =>
            {
                TakeWork();
                _toy = (_, __) => Refuse("玩");
                _tool = (_, item) => item?.Name == Compass && Refuse("玩");
                if (HangToys()) return;
                _wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _wait.Tick += (_, __) => { if (HangToys()) _wait?.Stop(); };
                _wait.Start();
            });
            host.Asleep = this;
        }

        /// <summary>VPet 和别的插件都装好了。UI 线程。</summary>
        public void Loaded() => TakeWork();

        /// <summary>插到 VPet 登记好的用法前面。它还没登记（「Tool」是最后一格）就返回 false，过会儿再来；绝不替它建格子。</summary>
        private bool HangToys()
        {
            if (!Item.UseAction.TryGetValue(Tools, out var tools) || !Item.UseAction.TryGetValue(Toys, out var toys)) return false;
            toys.Insert(0, _toy!);
            tools.Insert(0, _tool!);
            return true;
        }

        private void TakeWork()
        {
            if (_disposed || _work != null && Main.WorkCheck == _work) return;
            // 后来的模组可能还握着旧包装。每一层只转给自己接手时的前任。
            var previous = Main.WorkCheck;
            Func<GraphHelper.Work, bool>? check = null;
            check = work => !_disposed && _work == check ? MayWork(work, previous) : previous?.Invoke(work) ?? true;
            _wasWork = previous;
            Main.WorkCheck = _work = check;
        }

        /// <summary>她睡着就回绝，返回 true；醒着什么都不做。UI 线程。</summary>
        /// <param name="what">等她醒了再做什么（「玩」「去」）。</param>
        public bool Refuse(string what)
        {
            if (Main.State != Main.WorkingState.Sleep) return false;
            _host.Speech.Notice(SleepRefusal.Line(what));
            Hint();
            return true;
        }

        /// <summary>聊天记录里的那行小字：一阵只插一次。</summary>
        public void Hint()
        {
            var now = _host.Now;
            if (!SleepRefusal.Due(_hinted, now)) return;
            _hinted = now;
            _host.Note("sys", SleepRefusal.Hint(_host.NightAt(now)));
        }

        /// <summary>要开活了。先问我们，再问原来挂着的（VPet 自己的、别的 mod 的）。</summary>
        private bool MayWork(GraphHelper.Work work, Func<GraphHelper.Work, bool>? previous)
        {
            if (_checking) return true;   // 别的 mod 把我们包在里面，又被我们问到：这一圈已经问过了
            if (Main.State == Main.WorkingState.Sleep && Main.Dispatcher.CheckAccess() && !ByTimetable() && Refuse("去")) return false;
            _checking = true;
            try { return previous?.Invoke(work) ?? true; }
            finally { _checking = false; }
        }

        /// <summary>是 VPet 日程表到点开的，不是他从菜单派的。它俩走同一个口子，只能看是谁叫过来的（睡着时才看，不费事）。</summary>
        private bool ByTimetable() => _host.MW.ScheduleTask?.IsOn == true
            && new StackTrace(false).GetFrames().Any(f => f.GetMethod()?.DeclaringType is Type t && (t == typeof(ScheduleTask) || t.DeclaringType == typeof(ScheduleTask)));

        public void Dispose()
        {
            if (_host == null) return;
            _disposed = true;
            _host.Asleep = null;
            try
            {
                _host.MW.Dispatcher.Invoke(() =>
                {
                    if (Main.WorkCheck == _work) Main.WorkCheck = _wasWork;
                    _wait?.Stop();
                    if (_toy != null && Item.UseAction.TryGetValue(Toys, out var toys)) toys.Remove(_toy);
                    if (_tool != null && Item.UseAction.TryGetValue(Tools, out var tools)) tools.Remove(_tool);
                });
            }
            catch (Exception ex) { Log.Write("睡着时：收尾没做完 " + ex.Message); }
        }
    }
}
