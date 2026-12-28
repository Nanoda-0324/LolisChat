using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 活动结算记录。歌舞应援 / 更多互动跑完活儿会往桌宠头顶丢一句结算，比如
    ///   「学书法完成啦, 累计获得 2274.53 经验 共计花费了20分钟」
    /// 这不是萝莉斯说的话，但是个好话头。这里拆成「什么活 / 多久 / 拿了多少」存下来，两处用：
    ///   1. 实况行的「刚干完」——还没当过搭话由头的，提不提由模型定；
    ///   2. 活动搭话（IActivityEventSource）——一批新活儿换一次搭话机会，用过就标 Nudged。
    /// 存在 activity_events.json。
    /// </summary>
    public sealed class ActivityLog : IActivityEventSource
    {
        public sealed class Item
        {
            public DateTime At { get; set; }
            public string Activity { get; set; } = "";
            public string Reward { get; set; } = "";
            public string Cost { get; set; } = "";
            public string Raw { get; set; } = "";
            /// <summary>已经当过搭话由头（不再触发新搭话，也不再出现在实况里）。</summary>
            public bool Nudged { get; set; }
        }

        private const int MaxKeep = 24;
        private static readonly Regex RxDone = new Regex(@"^\s*(.+?)\s*(?:完成啦|完成了|做完了|搞定啦|搞定)");
        private static readonly Regex RxReward = new Regex(@"(?:累计获得|累计赚了|获得|赚了)\s*([0-9][0-9\.]*)\s*([^\s，,。；;0-9]{1,6})?");
        private static readonly Regex RxCost = new Regex(@"共计花费了?\s*([0-9]+(?:\.[0-9]+)?)\s*(分钟|小时|秒)?");
        private static readonly char[] TrimChars = { '\\', '/', '|', '-', '—', '·', '・', ' ', '\t', '　', '【', '】', '[', ']' };

        private readonly Func<DateTime> _clock;
        private readonly object _lock = new object();
        private readonly StateFile<List<Item>> _state;

        public ActivityLog(string path, Func<DateTime> clock = null)
        {
            _clock = clock ?? (() => DateTime.Now);
            _state = new StateFile<List<Item>>(path, JsonOptions.Config, Log.Write, l => l.RemoveAll(i => i == null));
            Prune(24 * 60);
        }

        public IReadOnlyList<Item> Items { get { lock (_lock) return _state.Value.ToList(); } }

        /// <summary>是不是 VPet 的活动结算气泡（规则在共用件 <see cref="VPetText.IsActivityResult"/>）。</summary>
        public static bool IsActivityResult(string text) => VPetText.IsActivityResult(text);

        /// <summary>看一句气泡文本；是结算就记下并返回 true。</summary>
        public bool Observe(string text)
        {
            if (!IsActivityResult(text)) return false;
            string raw = text.Trim();
            var it = new Item { At = _clock(), Raw = raw };
            var m = RxDone.Match(raw);
            if (m.Success) it.Activity = TrimName(m.Groups[1].Value);
            m = RxReward.Match(raw);
            if (m.Success)
            {
                string unit = m.Groups[2].Value.Trim();
                it.Reward = unit.Length > 0 ? m.Groups[1].Value + " " + unit : m.Groups[1].Value;
            }
            m = RxCost.Match(raw);
            if (m.Success)
            {
                string unit = m.Groups[2].Value.Trim();
                it.Cost = m.Groups[1].Value + (unit.Length > 0 ? unit : "分钟");
            }
            if (it.Activity.Length == 0) it.Activity = raw.Length > 20 ? raw.Substring(0, 20) : raw;

            lock (_lock)
            {
                if (!_state.TryReload()) return false;
                // 同一条结算有时会被推两遍：一分钟内同名同收益只留一条
                var prev = _state.Value.LastOrDefault();
                if (prev != null && prev.Activity == it.Activity && prev.Reward == it.Reward && Later.Within(prev.At, it.At, TimeSpan.FromMinutes(1)))
                    return true;
                _state.Value.Add(it);
                while (_state.Value.Count > MaxKeep) _state.Value.RemoveAt(0);
                Save();
            }
            Log.Write("活动结算：记下一件事（" + Describe(it, true) + "）");
            return true;
        }

        /// <summary>实况行里的一段，如「你刚干完（…）：19:33 学书法 20分钟」；没有就返回 null。不带收益数字。</summary>
        public string StateFragment(double lifeMinutes, int maxItems = 3)
        {
            lock (_lock)
            {
                if (!_state.TryReload()) return null;
                Prune(lifeMinutes);
                var fresh = _state.Value.Where(i => !i.Nudged).ToList();
                if (fresh.Count == 0) return null;
                return "你刚干完（他多半没看见，提不提随你）：" + string.Join("、", fresh.Skip(Math.Max(0, fresh.Count - maxItems)).Select(i => Describe(i, false)));
            }
        }

        // ---- IActivityEventSource（给 ProactiveScheduler 的活动搭话线） ----

        public bool HasFresh(double lifeMinutes)
        {
            lock (_lock) { if (!_state.TryReload()) return false; Prune(lifeMinutes); return _state.Value.Any(i => !i.Nudged); }
        }

        /// <summary>{events} 的正文：最近几件还没提过的，每行一件。不带挣了多少：写了她就照着报数字。</summary>
        public string NudgeText(double lifeMinutes)
        {
            lock (_lock)
            {
                if (!_state.TryReload()) return "";
                Prune(lifeMinutes);
                return string.Join("\n", _state.Value.Where(i => !i.Nudged).TakeLast(3).Select(i => "- " + Describe(i, false)));
            }
        }

        public void MarkNudged(double lifeMinutes)
        {
            lock (_lock)
            {
                if (!_state.TryReload()) return;
                Prune(lifeMinutes);
                foreach (var i in _state.Value) i.Nudged = true;
                Save();
            }
        }

        // ---- 内部 ----

        private static string Describe(Item it, bool withReward)
        {
            var sb = new StringBuilder(it.At.ToString("HH:mm", CultureInfo.InvariantCulture)).Append(' ').Append(it.Activity);
            if (withReward)
            {
                if (it.Cost.Length > 0) sb.Append("，做了 ").Append(it.Cost);
                if (it.Reward.Length > 0) sb.Append("（").Append(it.Reward).Append("）");
            }
            else if (it.Cost.Length > 0) sb.Append(' ').Append(it.Cost);
            return sb.ToString();
        }

        private static string TrimName(string s)
        {
            string t = (s ?? "").Trim().Trim(TrimChars);
            return t.Trim('\\', '/', ' ');
        }

        private void Prune(double lifeMinutes)
        {
            if (lifeMinutes <= 0) return;
            DateTime floor = _clock().AddMinutes(-lifeMinutes);
            _state.Value.RemoveAll(i => i.At < floor);
        }

        private void Save() => _state.Save();
    }
}
