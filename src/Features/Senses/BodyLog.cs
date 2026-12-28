using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Senses
{
    /// <summary>
    /// 身体记事：最近一阵在她身上真实发生的小事（他摸了头、戳了身体、把她拎起来晃、吃了什么）。
    /// 写进实况，给她开口时一点不用编的素材。同一种事合并成「×次、最近一次几分钟前」。
    /// </summary>
    public sealed class BodyLog
    {
        public sealed class Entry { public string Kind; public string Detail; public DateTime At; }

        private readonly object _sync = new object();
        private readonly List<Entry> _items = new List<Entry>();

        public void Add(string kind, string detail, DateTime at)
        {
            if (string.IsNullOrWhiteSpace(kind)) return;
            lock (_sync)
            {
                _items.Add(new Entry { Kind = kind, Detail = detail, At = at });
                if (_items.Count > 200) _items.RemoveRange(0, _items.Count - 200);
            }
        }

        /// <summary>最近 lifeMinutes 分钟的事，拼成一句；没有返回 null。</summary>
        public string Fragment(DateTime now, double lifeMinutes = 20)
        {
            List<Entry> recent;
            lock (_sync)
            {
                _items.RemoveAll(e => (now - e.At).TotalMinutes > Math.Max(lifeMinutes, 60));
                recent = _items.Where(e => (now - e.At).TotalMinutes <= lifeMinutes).ToList();
            }
            if (recent.Count == 0) return null;
            var parts = new List<string>();
            foreach (var g in recent.GroupBy(e => e.Kind + "|" + e.Detail).OrderByDescending(g => g.Max(e => e.At)))
            {
                var first = g.First();
                int n = g.Count();
                string what = Describe(first.Kind, first.Detail);
                if (what == null) continue;
                parts.Add(what + (n > 1 ? $" {n} 次" : "") + "（" + Ago(now - g.Max(e => e.At)) + "）");
            }
            return parts.Count == 0 ? null : "身上刚发生的：" + string.Join("、", parts) + "（是真事，提不提随你）";
        }

        public static string Describe(string kind, string detail) => kind switch
        {
            "head" => "他摸了摸你的头",
            "body" => "他戳了戳你",
            "raised" => "被他拎起来晃了晃",
            MoraleWhy.HighFive => "他和你击了掌",
            MoraleWhy.Hug => "他抱了抱你",
            MoraleWhy.Pinky => "他和你拉了钩",
            "eat" => string.IsNullOrWhiteSpace(detail) ? "吃了点东西" : $"吃了「{detail}」",
            "drink" => string.IsNullOrWhiteSpace(detail) ? "喝了点东西" : $"喝了「{detail}」",
            "drug" => string.IsNullOrWhiteSpace(detail) ? "吃了药" : $"吃了药「{detail}」",
            "gift" => string.IsNullOrWhiteSpace(detail) ? "收到一件礼物" : $"收到礼物「{detail}」",
            _ => null,
        };

        private static string Ago(TimeSpan t) => t.TotalMinutes < 1 ? "刚刚" : $"{(int)t.TotalMinutes} 分钟前";
    }
}
