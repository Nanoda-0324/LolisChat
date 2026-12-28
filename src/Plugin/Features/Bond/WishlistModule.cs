using System;
using System.IO;
using System.Linq;
using System.Threading;
using LolisChat.Core;
using LolisChat.Kernel.Journal;
using VPet_Simulator.Windows.Interface;
using LolisChat.Features.Bond;
using LolisChat.Features.Memory;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 馋嘴心愿单：每小时（心跳）看一眼，没有心愿或惦记满 3 天就从 VPet 食物表里换一件（实现一件后歇 2 天）；实况里最多八小时提一次，嘀咕也一样。
    /// 她吃到那件 → 心气 +15、心情涨、记一条常用记忆、实况里挂 90 分钟「刚吃到了」。金币从世界快照里拿（不在拼实况时跑去 UI 线程读）。
    /// 开关在 senses.json 的 wishlist。调试台「心愿」看她现在惦记什么。
    /// </summary>
    internal sealed class WishlistModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private Wishlist _wish;
        private KernelHost _k;
        private readonly Random _rng = new Random();
        private int _lastLimited = -1;
        private System.Collections.Generic.List<Wishlist.Item> _items = new System.Collections.Generic.List<Wishlist.Item>();

        public string Name => "心愿单";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，心愿单不启动");
            _wish = new Wishlist(LolisChatPlugin.DataFile("wishlist.json"));
            host.State.AddOneShot(() => Enabled ? _wish.Fragment(_k.Clock.Now, Money()) : null);
            host.State.AddSideOnly(() => Enabled ? _wish.Peek(_k.Clock.Now, Money()) : null);
            host.Pet.TookItemFrom += OnItem;
            host.WishLine = () =>
            {
                if (!Enabled) return null;
                var n = _wish.Now;
                if (!string.IsNullOrEmpty(n.LastFulfilled) && Later.Within(n.FulfilledAt, _k.Clock.Now, TimeSpan.FromMinutes(90)))
                    return ($"已达成「{n.LastFulfilled}」", "刚刚实现的，她还在高兴");
                if (string.IsNullOrEmpty(n.Name)) return null;
                double money = Money();
                string purse = money >= n.Price ? "金币足够" : $"还差 {n.Price - money:0} 金币";
                return ($"{(n.Type == "Gift" ? "想要" : "想吃")}「{n.Name}」", $"{n.Price:0} 金币（{purse}）");
            };
            _k.Heartbeat.EveryAsync("心愿单", TimeSpan.FromHours(1), _ => TickAsync(), TimeSpan.FromSeconds(20));
            _k.Console.Register("心愿", "心愿：她现在惦记什么、什么时候换", _ =>
            {
                var n = _wish.Now;
                if (!Enabled) return "心愿单在设置里关着";
                if (string.IsNullOrEmpty(n.Name))
                    return string.IsNullOrEmpty(n.LastFulfilled) ? "还没有心愿（每小时看一次）"
                        : $"刚实现「{n.LastFulfilled}」（{n.FulfilledAt:MM-dd HH:mm}），歇到 {n.FulfilledAt.AddDays(Wishlist.RestDaysAfterFulfilled):MM-dd HH:mm} 再馋下一件";
                return $"{(n.Type == "Gift" ? "想要" : "想吃")}「{n.Name}」（{n.Price:0} 金币，现在有 {Money():0}），{n.Since:MM-dd HH:mm} 开始惦记，满 {Wishlist.RefreshDays:0} 天换"
                    + (string.IsNullOrEmpty(n.LastFulfilled) ? "" : $"；上次实现「{n.LastFulfilled}」（{n.FulfilledAt:MM-dd HH:mm}）");
            });
            Log.Write("心愿单就绪：" + (string.IsNullOrEmpty(_wish.Now.Name) ? "还没有心愿" : $"在馋「{_wish.Now.Name}」"));
        }

        private bool Enabled => _host.Settings.Wishlist.Value.Enabled;

        private async System.Threading.Tasks.Task TickAsync()
        {
            try
            {
                if (!Enabled) return;
                var items = await _host.MW.Dispatcher.InvokeAsync(Shop).Task.ConfigureAwait(false);
                int limited = items.Count(i => i.Limited);
                if (limited != _lastLimited) { _lastLimited = limited; Log.Write($"心愿单：物品表 {items.Count} 件，其中节日限定 {limited} 件不挑"); }
                _items = items;
                if (!_wish.TryReload()) return;
                _wish.FillType(items);
                var wish = _wish.Now;
                if (!wish.Rewarded && !string.IsNullOrEmpty(wish.FulfilledId))
                {
                    if (items.Count == 0) return;
                    var match = items.Find(i => i.Name == wish.LastFulfilled && i.Type == wish.FulfilledType);
                    Reward(wish.LastFulfilled, match?.Price ?? 0, "补上心愿成真的高兴 · " + wish.LastFulfilled, null, retry: true);
                    if (!_wish.Now.Rewarded) return;
                }
                else if (string.IsNullOrEmpty(wish.FulfilledId) && _wish.TakeReward(_k.Clock.Now) is string before && items.Find(i => i.Name == before) is { } it)
                    Reward(it.Name, it.Price, "补上心愿成真的高兴 · " + it.Name, null);
                if (_wish.Refresh(items, _k.Clock.Now, _rng) && !string.IsNullOrEmpty(_wish.Now.Name))
                {
                    Log.Write($"心愿单：开始馋「{_wish.Now.Name}」（{_wish.Now.Price:0} 金币，候选 {items.Count} 件）");
                    _host.Note("life", $"新心愿 · {_wish.Now.Name}（{_wish.Now.Price:0} 金币）");
                }
            }
            catch (Exception ex) { Log.Write("心愿单刷新失败：" + ex.Message); }
        }

        /// <summary>VPet 现在的物品表。界面线程。</summary>
        private System.Collections.Generic.List<Wishlist.Item> Shop() => _host.MW.Foods.Select(f => FoodInfo.From(f)).Select(f => new Wishlist.Item { Name = f.Name, Price = f.Price, Type = f.Type, Limited = f.Limited }).ToList();

        private double Money() => Math.Max(0, _k.World.Current.Money);

        private void OnItem(FoodInfo f)
        {
            if (!Enabled) return;   // 心愿单关着：旧心愿不算完成、不发奖励
            if (!_host.FedByHim(f)) return;   // 要他买给她的才算实现：VPet 饿了自己买到的不算
            var now = _k.Clock.Now;
            if (f.Name != _wish.Now.Name || string.IsNullOrEmpty(f.Name)) return;
            _items = _host.MW.Dispatcher.Invoke(Shop);
            if (!_wish.Accept(new Wishlist.Item { Name = f.Name, Price = f.Price, Type = f.Type, Limited = f.Limited }, _items, now)) return;
            string got = Wishlist.Got(_wish.Now.FulfilledType);
            Log.Write($"心愿单：{got}「{f.Name}」！");
            _host.Note("life", $"心愿达成 · {f.Name}");
            Reward(f.Name, f.Price, $"心愿达成 · {f.Name}", $"{now:MM-dd} {got}心愿单上惦记好久的「{f.Name}」，开心了一整天。");
        }

        /// <summary>奖励记进事件簿：陪伴加心气（越难得加得越多，见 <see cref="Wishlist.Rarity"/>），表现冒爱心、做动作，记忆记一条，各自订（见 Reward）。</summary>
        private void Reward(string name, double price, string text, string remember, bool retry = false)
        {
            string got = Wishlist.Got(_wish.Now.FulfilledType);
            double level = Wishlist.Rarity(price, _items);
            Log.Write($"心愿单：「{name}」{price:0} 金币，难得的程度 {level:0.00}");
            var reward = new Reward
            {
                Treat = true, Level = level, Why = got + "心心念念的东西", Hearts = 18 + (int)(level * 22), Mood = "欢呼",
                Remember = remember, RememberSummary = $"{got}心心念念的「{name}」", RememberTopic = "心愿单",
            };
            if (string.IsNullOrEmpty(_wish.Now.FulfilledId)) _k.Journal.Add(JournalKinds.WishMet, text, reward.ToData());
            else _wish.Award(_k.Journal, text, reward, retry);
        }

        public void Dispose() { }
    }
}
