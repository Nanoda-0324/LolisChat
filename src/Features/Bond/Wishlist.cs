using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 馋嘴心愿单：隔几天从 VPet 的食物和礼物里挑一件她想要的，写进实况（八小时最多提一次；实现一件后歇两天再馋下一件）。
    /// 哪天她真吃到了（不管是他喂的还是自己买的），就是一次惊喜：心气大涨、记一笔记忆，然后换下一件。
    /// 文件 wishlist.json。
    /// </summary>
    public sealed class Wishlist
    {
        public sealed class Item
        {
            public string Name { get; set; }
            public double Price { get; set; }
            public string Type { get; set; }
            /// <summary>节日限定（VPet 的 lholiday，如端午的粽子）：平时商店里搜不到，不挑。</summary>
            public bool Limited { get; set; }
        }

        public sealed class State
        {
            public string Name { get; set; }
            public double Price { get; set; }
            public string Type { get; set; }
            public DateTime Since { get; set; }
            public DateTime LastMention { get; set; }
            public string LastFulfilled { get; set; }
            public string FulfilledType { get; set; }
            public DateTime FulfilledAt { get; set; }
            /// <summary>实现的是哪一个心愿：从什么时候开始惦记的、哪一件。没存上、重启后又实现一遍的，认得出是同一个。</summary>
            public string FulfilledId { get; set; }
            /// <summary>实现的那件，奖励给过了（以前的版本没有这一项）。</summary>
            public bool Rewarded { get; set; }
            /// <summary>上次让嘀咕看到心愿的时间（和正经提起分开算）。</summary>
            public DateTime LastPeek { get; set; }
            internal State Copy() => (State)MemberwiseClone();
        }

        public const double RefreshDays = 3;
        /// <summary>这一件惦记到什么时候：连开始那天一共 RefreshDays 天，在零点换，不在半天当中。</summary>
        public static DateTime Until(State w) => w.Since == default ? default : w.Since.Date.AddDays(RefreshDays);
        /// <summary>跟他说话时最多隔这么久提一次。</summary>
        public const double MentionEveryHours = 8;
        /// <summary>自己嘀咕时最多隔这么久想起一次。</summary>
        public const double PeekEveryHours = 8;
        /// <summary>一个心愿实现后，歇这么久才开始馋下一件（不然吃到一件马上又惦记一件，显得老在要东西）。</summary>
        public const double RestDaysAfterFulfilled = 2;
        private static readonly HashSet<string> Wantable = new HashSet<string> { "Meal", "Snack", "Drink", "Gift" };

        private static bool Eligible(Item i) => i != null && !string.IsNullOrWhiteSpace(i.Name) && i.Price > 0
            && double.IsFinite(i.Price) && !i.Limited && Wantable.Contains(i.Type ?? "");

        private List<Item> Matches(IEnumerable<Item> items) => (items ?? Enumerable.Empty<Item>())
            .Where(i => Eligible(i) && i.Name == Now.Name && (string.IsNullOrEmpty(Now.Type) || i.Type == Now.Type)
                && (Now.Price <= 0 || i.Price == Now.Price)).Take(2).ToList();

        private readonly object _sync = new object();
        private readonly StateFile<State> _state;
        public State Now => _state.Value;

        public Wishlist(string path)
        {
            _state = new StateFile<State>(path, JsonOptions.Data, Log.Write);
        }

        /// <summary>
        /// 从候选里挑一件「想要」的：只挑正餐/零食/饮料/礼物，价格在中位数以上（便宜的不值得惦记），避开刚吃到的那件；
        /// 节日限定的不挑（商店平时不卖，他搜不到）。
        /// </summary>
        public static Item Pick(IEnumerable<Item> candidates, Random rng, string avoid = null)
        {
            var list = (candidates ?? Enumerable.Empty<Item>())
                .Where(c => Eligible(c) && c.Name != avoid)
                .GroupBy(c => (c.Name, c.Type, c.Price)).Where(g => g.Count() == 1).Select(g => g.First()).ToList();
            if (list.Count == 0) return null;
            var prices = list.Select(c => c.Price).OrderBy(p => p).ToList();
            double median = prices[prices.Count / 2];
            var pricey = list.Where(c => c.Price >= median).ToList();
            var pool = pricey.Count > 0 ? pricey : list;
            return pool[rng.Next(pool.Count)];
        }

        /// <summary>
        /// 这件有多难得，0~1：能当心愿的东西里排在中间的是 0，最贵的是 1，按倍数算（价钱从几十到一万多，按差价算的话除了最贵的几样全是 0）。
        /// </summary>
        public static double Rarity(double price, IEnumerable<Item> candidates)
        {
            var prices = (candidates ?? Enumerable.Empty<Item>()).Where(c => c.Price > 0 && !c.Limited && Wantable.Contains(c.Type ?? "")).Select(c => c.Price).OrderBy(p => p).ToList();
            if (prices.Count == 0 || price <= 0) return 0;
            double median = prices[prices.Count / 2], top = prices[^1];
            return top <= median ? 0 : Math.Clamp(Math.Log(price / median) / Math.Log(top / median), 0, 1);
        }

        /// <summary>
        /// 刚实现、奖励还没给的那件（一天以内的），取走就算给了；没有是 null。
        /// 换上这一版之前实现的也会取到一次：那时只加固定的一点，现在按难得的程度补上。
        /// </summary>
        public string TakeReward(DateTime now)
        {
            lock (_sync)
            {
                if (Now.Rewarded || string.IsNullOrEmpty(Now.LastFulfilled) || !_state.Ready) return null;
                Now.Rewarded = true;
                Save();
                return Later.Within(Now.FulfilledAt, now, TimeSpan.FromHours(24)) ? Now.LastFulfilled : null;
            }
        }

        /// <summary>旧版存下的心愿没记类型（礼物还是吃的）：从物品表里按名字补上。</summary>
        public void FillType(IEnumerable<Item> candidates)
        {
            lock (_sync)
            {
                if (string.IsNullOrEmpty(Now.Name) || !string.IsNullOrEmpty(Now.Type)) return;
                var hits = Matches(candidates);
                if (hits.Count != 1) return;
                Now.Type = hits[0].Type;
                Now.Price = hits[0].Price;
                Save();
            }
        }

        /// <summary>没有心愿、或者惦记到头了（<see cref="Until"/>）：换一件。返回是否换了。</summary>
        public bool Refresh(IEnumerable<Item> candidates, DateTime now, Random rng)
        {
            lock (_sync)
            {
                if (!_state.TryReload()) return false;   // 原来的心愿暂时读不到：先不换
                var shop = candidates?.ToList();
                if (shop == null || !shop.Any(i => i != null && !string.IsNullOrWhiteSpace(i.Name))) return false;
                bool missing = !string.IsNullOrEmpty(Now.Name) && Matches(shop).Count == 0;
                // 没记价格的旧档认不准原件，照原来的期限再换，不能刚补读就拿候选覆盖。
                if ((!missing || Now.Price <= 0) && !string.IsNullOrEmpty(Now.Name) &&
                    Later.Within(Now.Since, now, Until(Now) - Now.Since)) return false;
                if (string.IsNullOrEmpty(Now.Name) && !string.IsNullOrEmpty(Now.LastFulfilled) && Later.Within(Now.FulfilledAt, now, TimeSpan.FromDays(RestDaysAfterFulfilled))) return false;
                var it = Pick(shop, rng, Now.Name ?? Now.LastFulfilled);
                if (it == null)
                {
                    if (!missing) return false;
                    Now.Name = null; Now.Price = 0; Now.Type = null;
                    Save();
                    return true;
                }
                Now.Name = it.Name; Now.Price = it.Price; Now.Type = it.Type; Now.Since = now; Now.LastMention = DateTime.MinValue;
                Save();
                return true;
            }
        }

        // 每小时才挑下一件。已到期的不能再提或兑现，旧档没有起始日时仍交给刷新处理。
        private bool Ended(DateTime now) => Now.Since != default && now >= Until(Now);

        /// <summary>实况片段：刚吃到心愿 90 分钟内说惊喜；否则两小时最多提一次她在馋什么。</summary>
        public string Fragment(DateTime now, double money)
        {
            lock (_sync)
            {
                if (!string.IsNullOrEmpty(Now.LastFulfilled) && Later.Within(Now.FulfilledAt, now, TimeSpan.FromMinutes(90)))
                    return $"刚{Got(Now.FulfilledType)}心心念念的「{Now.LastFulfilled}」（心愿单上那件，可高兴了）";
                if (Ended(now) || string.IsNullOrEmpty(Now.Name) || Later.Within(Now.LastMention, now, TimeSpan.FromHours(MentionEveryHours))) return null;
                Now.LastMention = now;
                Save();
                string purse = money >= Now.Price ? (Now.Type == "Gift" ? "钱是够的，就是还没买" : "钱是够的，就是还没吃上") : $"还差 {Now.Price - money:0} 金币";
                return $"最近一直{(Now.Type == "Gift" ? "想要" : "馋")}「{Now.Name}」（{Now.Price:0} 金币，{purse}；这是你心里的事，不跟他讨，聊到了才带一句；别另外编商店里没有的东西）";
            }
        }

        /// <summary>
        /// 嘀咕这类旁路用：不占跟他说话那边的次数，但自己也有间隔（PeekEveryHours），不然每次嘀咕都在念叨。
        /// 刚实现的那 90 分钟不限。
        /// </summary>
        public string Peek(DateTime now, double money)
        {
            lock (_sync)
            {
                if (!string.IsNullOrEmpty(Now.LastFulfilled) && Later.Within(Now.FulfilledAt, now, TimeSpan.FromMinutes(90)))
                    return $"刚{Got(Now.FulfilledType)}心心念念的「{Now.LastFulfilled}」，还美着呢";
                if (Ended(now) || string.IsNullOrEmpty(Now.Name) || Later.Within(Now.LastPeek, now, TimeSpan.FromHours(PeekEveryHours))) return null;
                Now.LastPeek = now;
                Save();
                return $"心里一直{(Now.Type == "Gift" ? "想要" : "馋")}「{Now.Name}」（{Now.Price:0} 金币）";
            }
        }

        /// <summary>礼物说「收到了」，吃的喝的说「吃到了」。</summary>
        public static string Got(string type) => type == "Gift" ? "收到了" : "吃到了";

        // 同名的东西未必是她惦记的那一件。旧档也只有在物品表里能认准时才兑现。
        internal bool Accept(Item given, IEnumerable<Item> shop, DateTime now)
        {
            lock (_sync)
            {
                if (Ended(now) || !Eligible(given) || given.Name != Now.Name) return false;
                var hits = Matches(shop);
                if (hits.Count != 1 || hits[0].Type != given.Type || hits[0].Price != given.Price) return false;
                Now.Type = given.Type;
                return Ate(given.Name, now);
            }
        }

        /// <summary>她吃了/收到了一件东西：是心愿就记成实现了，返回 true。</summary>
        public bool Ate(string name, DateTime now)
        {
            lock (_sync)
            {
                if (Ended(now) || string.IsNullOrEmpty(Now.Name) || string.IsNullOrEmpty(name) || name.Trim() != Now.Name) return false;
                var before = Now.Copy();
                Now.FulfilledId = Now.Since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "|" + Now.Name;
                Now.LastFulfilled = Now.Name; Now.FulfilledType = Now.Type; Now.FulfilledAt = now; Now.Rewarded = false; Now.Name = null; Now.Price = 0; Now.Type = null;
                if (_state.Save()) return true;
                _state.Replace(before);
                return false;
            }
        }

        internal bool TryReload() { lock (_sync) return _state.TryReload(); }

        private bool _paying;

        // 先存下实现的是哪一件，事件写成才销账。中途退出时凭原编号查重。
        internal bool Award(JournalBook journal, string text, Reward reward, bool retry)
        {
            State wish;
            lock (_sync)
            {
                if (_paying || Now.Rewarded || string.IsNullOrEmpty(Now.FulfilledId)) return false;
                _paying = true;
                wish = Now.Copy();
            }
            try
            {
                bool seen = false;
                if (retry)
                {
                    var day = wish.FulfilledAt.Date;
                    if (!journal.TryRead(day, day.AddDays(1), e => e.Kind == JournalKinds.WishMet
                        && e.Get(JournalKeys.WishId) == wish.FulfilledId, out var matches)) return false;
                    seen = matches.Count > 0;
                }
                var data = reward.ToData();
                data[JournalKeys.WishId] = wish.FulfilledId;
                if (!seen && !journal.TryAdd(JournalKinds.WishMet, text, data, wish.FulfilledAt)) return false;
                lock (_sync)
                {
                    if (Now.FulfilledId != wish.FulfilledId) return false;
                    Now.Rewarded = true;
                    Save();
                }
                return true;
            }
            finally { lock (_sync) _paying = false; }
        }

        private void Save() => _state.Save();
    }
}
