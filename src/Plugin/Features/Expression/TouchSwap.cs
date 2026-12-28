#nullable enable
using System;
using System.Linq;
using System.Reflection;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Time;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 他摸她的头、身体时她做什么。VPet 自己是一处一段，摸几下都一样；这里每回从「碰她时」的几样里挑一个，当场就做，轮到「VPet 原版」才照它的来。
    /// 不管做哪样，摸到了都照样算：扣体力、加心情、摸头次数、头边冒心和平时一样。这几种时候只算数、不换动画：
    ///   · 她睡着：接着睡，不站起来
    ///   · 正吃着喝着、正拆礼物：让她吃完、看完
    ///   · 正要开口、正在小游戏里出手：别把那一下弄没了
    ///   · 上一个反应还没做完：把它做完（VPet 自己也是这样，一轮只算一次摸头）
    /// 走的是 VPet 留给 mod 的口子 <see cref="Main.DisplayTouchHead"/> / <see cref="Main.DisplayTouchBody"/>，点一下、来回摸都从这里过，多半在后台线程上。
    /// 事件只有 VPet 自己能发，要反射去拿；哪天拿不到了，就照 VPet 原来的来。
    /// </summary>
    internal sealed class TouchSwap : IDisposable
    {
        private readonly LolisChatPlugin _host;
        private readonly Main _main;
        private volatile bool _disposed;
        private readonly Func<Poke, string?> _pick;
        private readonly Action _head, _body, _wasHead, _wasBody;
        private (Poke at, string graph)? _doing;
        private readonly Func<bool> _asleep;
        private DateTime _peeked = DateTime.MinValue;

        /// <param name="pick">这一下挑哪个动作；照 VPet 原版来的是 <see cref="ActBook.Native"/> 或 null。界面线程上问。</param>
        /// <param name="asleep">睡着时摸她做不做反应（睁一下眼，见 <see cref="Peek"/>）。</param>
        public TouchSwap(LolisChatPlugin host, Func<Poke, string?> pick, Func<bool> asleep)
        {
            _asleep = asleep;
            _host = host;
            _pick = pick;
            _main = host.MW.Main;
            _wasHead = _main.DisplayTouchHead;
            _wasBody = _main.DisplayTouchBody;
            _head = Wrap(Poke.Head, _wasHead, nameof(Main.Event_TouchHead));
            _body = Wrap(Poke.Body, _wasBody, nameof(Main.Event_TouchBody));
            _main.DisplayTouchHead = _head;
            _main.DisplayTouchBody = _body;
        }

        /// <summary>正做着的反应是因为他摸了哪儿；没在做是 null。UI 线程。</summary>
        public Poke? Doing => _doing is { } d && _host.Speech.Showing(d.graph) ? d.at : null;

        /// <summary>睡下了，或者 VPet 自己打的小盹。</summary>
        private bool Asleep => _main.State == Main.WorkingState.Sleep || _main.State == Main.WorkingState.Nomal && _main.DisplayType?.Type == GraphInfo.GraphType.Sleep;

        /// <summary>照 VPet 原来的 / 算一次摸到了 / 只加数值，不算新的一次。</summary>
        private enum Way { Stock, Count, Same }

        private static GraphInfo.GraphType Stock(Poke at) => at == Poke.Head ? GraphInfo.GraphType.Touch_Head : GraphInfo.GraphType.Touch_Body;

        private Action Wrap(Poke at, Action was, string name)
        {
            var field = typeof(Main).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) Log.Write($"摸她：VPet 里找不到 {name}（多半是 VPet 更新了），照它原来的来");
            return () =>
            {
                var (way, act) = _disposed || field == null ? (Way.Stock, null) : _main.Dispatcher.Invoke(() => Decide(at));
                if (_disposed || way == Way.Stock) { was(); return; }
                _main.CountNomal = 0;
                _main.ApplyTouchAttributes();
                if (way == Way.Same) return;
                (field!.GetValue(_main) as Action)?.Invoke();
                if (act != null) _main.Dispatcher.Invoke(() => { if (!_disposed) Do(at, act); });
            };
        }

        private (Way way, string? act) Decide(Poke at)
        {
            if (_disposed) return (Way.Stock, null);
            if (Asleep || FoodShow.On(_main)) { if (_main.State == Main.WorkingState.Sleep) Peek(); return (Way.Count, null); }
            if (Doing == at) return (Way.Same, null);
            if (_main.DisplayType?.Type == Stock(at)) return (Way.Stock, null);   // 正放着 VPet 那一段：一直摸就一直转下去，别半路换成我们的
            if (!_host.Speech.CanDrop) return (Way.Stock, null);
            if (_host.Speech.Opening || _host.Speech.Performing || _host.Pose?.Reaching == true) return (Way.Count, null);
            return _pick(at) switch
            {
                null => (Way.Stock, null),
                ActBook.Native => at == Poke.Body && _wasBody.Target == _main ? (Way.Count, ActBook.Native) : (Way.Stock, null),
                string act => (Way.Count, act),
            };
        }

        /// <summary>睡着时摸她：睁一下眼又睡过去，不起身，做完接着睡。一直摸着也只睁一回，隔一分钟才再来。正在躺下、正说着梦话的不打断。</summary>
        private void Peek()
        {
            if (_main.DisplayType is not { Type: GraphInfo.GraphType.Sleep, Animat: GraphInfo.AnimatType.B_Loop } || _host.Pose?.Now != null || Later.Within(_peeked, _host.Now, TimeSpan.FromMinutes(1)) || !_asleep()) return;
            bool done = _host.Speech.Perform("sleeppeek", () => _main.Dispatcher.BeginInvoke(() =>
            {
                if (_main.State == Main.WorkingState.Sleep) _main.Display(GraphInfo.GraphType.Sleep, GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce);
                else _main.DisplayToNomal();
            }), chain: true);
            if (!done) return;
            _peeked = _host.Now;
            Log.Write("身体语言：睡着时被摸，睁了一下眼");
        }

        private void Do(Poke at, string act)
        {
            if (FoodShow.On(_main)) return;
            if (act == ActBook.Native) { Native(at); return; }
            _doing = _host.Speech.Answer(act) is string graph ? (at, graph) : null;
            if (_doing != null) Log.Write($"身体语言：被摸{(at == Poke.Head ? "头" : "身体")}，做了「{act}」");
        }

        /// <summary>
        /// 放 VPet 那一段：起手、转、收尾，和它自己放的一样。自己放是因为它抽哪一套时不看有没有画：
        /// 「摸身体」有一套只画了生病时的，平时抽中就一动不动。
        /// </summary>
        private void Native(Poke at)
        {
            if (_main.Core is not { Graph: { } graphs, Save: { } save } || !graphs.GraphsName.TryGetValue(Stock(at), out var names) || names == null) return;
            var can = names.Where(n => graphs.FindGraph(n, GraphInfo.AnimatType.A_Start, save.Mode) != null).ToList();
            if (can.Count == 0) return;
            _main.Display(can[Random.Shared.Next(can.Count)], GraphInfo.AnimatType.A_Start, (Action<string>)(a => _main.Display(a, GraphInfo.AnimatType.B_Loop, (Action<string>)(b => _main.DisplayCEndtoNomal(b)))));
        }

        public void Dispose()
        {
            _disposed = true;
            if (_main.DisplayTouchHead == _head) _main.DisplayTouchHead = _wasHead;
            if (_main.DisplayTouchBody == _body) _main.DisplayTouchBody = _wasBody;
        }
    }
}
