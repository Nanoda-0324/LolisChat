using System;
using System.Collections.Specialized;
using System.Linq;
using LolisChat.Core;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 桌宠本体的事件：在这里统一挂到 VPet 上、退出时统一摘掉，模块只管订。
    /// 每个订阅者单独 try，出错不连累 VPet 和别的模块。摸、碰（<see cref="Touched"/>）和 <see cref="GraphShown"/> 多半在后台线程上，别的都在界面线程上触发。
    /// </summary>
    internal sealed class PetEvents : IDisposable
    {
        private readonly IMainWindow _mw;
        private readonly Action<GraphHelper.Work> _start;
        private readonly Action<WorkTimer.FinishWorkInfo> _end;
        private readonly Action _head, _body;
        private readonly Action<GraphInfo> _graph;
        private readonly Action<Food, int, string> _itemFrom;
        private int _inRaise;   // 1 = 正拎着；动画的回调会从好几个线程来

        /// <summary>开了一件活。</summary>
        public event Action<GraphHelper.Work> WorkStarted;
        /// <summary>收工（干到时间、手动停、状态不够）。</summary>
        public event Action<WorkTimer.FinishWorkInfo> WorkEnded;
        /// <summary>他碰了她：head 摸头 / body 戳身体 / raised 拎起来晃。在 VPet 的后台线程上触发，连着点会同时来：别直接碰界面。</summary>
        public event Action<string> Touched;
        /// <summary>他接了她伸出来的手：击掌、抱抱、拉钩（<see cref="MoraleWhy"/> 里的说法）。界面线程上触发。</summary>
        public event Action<string> HandTaken;
        /// <summary>
        /// 她吃了、喝了、收到了一件东西，带着 VPet 报的来源（<see cref="FoodInfo.Source"/>）：可能是他喂的，也可能是 VPet 自动买的。只买进背包、没吃的不报（<see cref="ShopBag"/>）。
        /// 要分「是不是他喂的」（心气、委托、心愿）就订这个，用 <see cref="LolisChatPlugin.FedByHim"/> 判断。
        /// </summary>
        public event Action<FoodInfo> TookItemFrom;
        /// <summary>VPet 要换一段动画了（在调 Main.Display 的那个线程上，多半是后台）：别在里面碰界面。</summary>
        public event Action<GraphInfo> GraphShown;
        /// <summary>他在 VPet 原版的选项对话里挑了一句。</summary>
        public event Action<string> Picked;

        public PetEvents(IMainWindow mw)
        {
            _mw = mw;
            _start = w => LolisEvents.Raise(WorkStarted, w, nameof(WorkStarted));
            _end = i => LolisEvents.Raise(WorkEnded, i, nameof(WorkEnded));
            _head = () => LolisEvents.Raise(Touched, "head", nameof(Touched));
            _body = () => LolisEvents.Raise(Touched, "body", nameof(Touched));
            _graph = g =>
            {
                if (g != null) LolisEvents.Raise(GraphShown, g, nameof(GraphShown));
                // 拎着晃时每段动画都会来一次：按「拎起来一次」算——拎起来那一下算，放下（换成别的动画）再拎才算下一次
                bool raised = g != null && g.Type.ToString().StartsWith("Raised");
                if (!raised) { if (g != null) System.Threading.Interlocked.Exchange(ref _inRaise, 0); return; }
                if (System.Threading.Interlocked.Exchange(ref _inRaise, 1) == 1) return;
                LolisEvents.Raise(Touched, "raised", nameof(Touched));
            };
            _itemFrom = (f, count, from) => { object o = f; if (o == null || ShopBag.OnlyBought(o, from)) return; var info = FoodInfo.From(o); info.Source = from ?? ""; LolisEvents.Raise(TookItemFrom, info, nameof(TookItemFrom)); };
            VPetPatches.Apply(VPetPatches.ShopBag);
            mw.Dispatcher.Invoke(() =>
            {
                mw.Main.Event_WorkStart += _start;
                mw.Main.Event_WorkEnd += _end;
                mw.Main.Event_TouchHead += _head;
                mw.Main.Event_TouchBody += _body;
                mw.Main.GraphDisplayHandler += _graph;
                mw.Event_TakeItemHandle += _itemFrom;
            });
        }

        /// <summary>VPet 都准备好了：开始听它的活动记录。读存档时旧记录会一条条放回来，早听就会当成刚挑的。</summary>
        public void Loaded() => _mw.Dispatcher.Invoke(() => _mw.ActivityLogs.CollectionChanged += OnLogged);

        private void OnLogged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems == null) return;
            foreach (var log in e.NewItems.OfType<ActivityLog>())
                if (log.Type == "hostsay") LolisEvents.Raise(Picked, log.Description ?? "", nameof(Picked));   // 只有选项对话会记这一种
        }

        /// <summary>他接了她的手（<see cref="PoseTalk"/> 认出来的，VPet 没有这个事件）。</summary>
        public void RaiseHandTaken(string what) => LolisEvents.Raise(HandTaken, what, nameof(HandTaken));

        /// <summary>手上正干着的活；没在干返回 null。启动时用：VPet 存档恢复出来的活不会再触发 WorkStarted。</summary>
        public GraphHelper.Work Current => _mw.Dispatcher.Invoke(() => _mw.Main.State == Main.WorkingState.Work ? _mw.Main.NowWork : null);

        public void Dispose()
        {
            VPetPatches.Remove(VPetPatches.ShopBag);
            try
            {
                _mw.Dispatcher.Invoke(() =>
                {
                    _mw.Main.Event_WorkStart -= _start;
                    _mw.Main.Event_WorkEnd -= _end;
                    _mw.Main.Event_TouchHead -= _head;
                    _mw.Main.Event_TouchBody -= _body;
                    _mw.Main.GraphDisplayHandler -= _graph;
                    _mw.Event_TakeItemHandle -= _itemFrom;
                    _mw.ActivityLogs.CollectionChanged -= OnLogged;
                });
            }
            catch { }
        }
    }

    /// <summary>VPet 的一件物品。Food 的基类在 Panuon.WPF 里（没引用），属性走反射读，免得多拖一个程序集。</summary>
    internal sealed class FoodInfo
    {
        public string Name, Type;
        /// <summary>VPet 报的来源：betterbuy 他在商店里买、用的；autoitem / autofeel VPet 自己买的；friend 联机好友喂的。只有 TookItemFrom 带。</summary>
        public string Source = "";
        public double Price;
        /// <summary>节日限定（端午的粽子这类），平时商店里搜不到。</summary>
        public bool Limited;

        public static FoodInfo From(object food)
        {
            string P(string n) { try { return food.GetType().GetProperty(n)?.GetValue(food)?.ToString(); } catch { return null; } }
            string name = P("TranslateName"), holiday = P("Holiday");
            double price = 0;   // 直接拿数值，不经过字符串（逗号当小数点的系统上 1.5 会被读成 15）
            try { if (food.GetType().GetProperty("Price")?.GetValue(food) is object pv) price = Convert.ToDouble(pv, System.Globalization.CultureInfo.InvariantCulture); } catch { }
            return new FoodInfo
            {
                Name = string.IsNullOrWhiteSpace(name) ? P("Name") : name, Type = P("Type"), Price = price,
                Limited = !string.IsNullOrEmpty(holiday) && holiday != "None" && holiday != "0",
            };
        }
    }
}
