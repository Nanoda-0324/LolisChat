using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Expression
{
    /// <summary>气泡停留：VPet 的 timeleft 每格 0.2 秒。</summary>
    public static class BubbleHold
    {
        /// <summary>拉到至少 holdSeconds；VPet 本来就停得更久（标点多的长句）就照它的；0 = 不改。</summary>
        public static int Ticks(int vpetTicks, double holdSeconds) =>
            holdSeconds <= 0 ? vpetTicks : Math.Max(vpetTicks, (int)Math.Ceiling(Math.Min(holdSeconds, 3600) * 5));
    }

    /// <summary>错过的一句。</summary>
    public sealed class MissedLine
    {
        public DateTime At;
        public string Text;
        /// <summary>记下时落在"她主动开口"的窗口里（他一开口这些就作废）。</summary>
        public bool Proactive;
    }

    /// <summary>
    /// 气泡补看的判断（纯逻辑，时间/空闲秒数/是否全屏都由外面喂进来）。行为见下ubbleReplay：
    ///   记：气泡说出口那一刻他不在（空闲 ≥ awaySeconds），或在"她主动开口后 180 秒"窗口内 → 记成未读。
    ///       工具过程提示、VPet 系统提示、活动结算、ignoreKeywords 一律不记；连续同一句只记一次；最多留 50 条。
    ///   弹：他刚回来（之前空闲 ≥ away，现在 &lt; 3 秒）或刚退出全屏 → 立刻；
    ///       她主动开口说的、他人在电脑前 → 立刻（不等冷却：他多半在置顶的别的窗口里，气泡看不见）；
    ///       一直在电脑前 → 按 cooldownMinutes 偶尔弹；全屏中只记不弹；
    ///       最后一句说完不到 8 秒先不弹（免得一段话拆几次弹）。
    ///   他开口：作废"主动开口"记下的未读（他马上就会在对话里看到），"他不在时"记下的保留。
    /// 另外收集原生台词（不是 LolisChat 自己回复的那几句），给下一轮实况用。
    /// </summary>
    public sealed class BubbleReplayLogic
    {
        public const double BackSeconds = 3;
        public const double ProactiveWindowSeconds = 180;
        public const double SettleSeconds = 8;
        public const int MaxShow = 5;
        private const int MaxPending = 50;

        private static readonly string[] SystemKeywords = { "邀请你一起玩游戏", "快去响应", "来你的桌宠", "正在你的桌宠", "想和你一起" };
        private static readonly string[] SystemPrefixes = { "你的好友", "好友提醒", "系统提示", "（线路：" };

        private readonly object _sync = new object();
        private readonly List<MissedLine> _pending = new List<MissedLine>();
        private readonly List<string> _native = new List<string>();
        private readonly HashSet<string> _ownLines = new HashSet<string>();
        private readonly HashSet<string> _mutters = new HashSet<string>();
        private DateTime _proactiveUntil = DateTime.MinValue;
        private DateTime _lastPop = DateTime.MinValue;
        private double _lastIdle;
        private bool _lastFullscreen;
        private bool _owed;

        public int PendingCount { get { lock (_sync) return _pending.Count; } }

        /// <summary>这句不算"她说的话"：她自己的过程提示（「（想一想…）」）、VPet 系统提示、活动结算、自定义过滤词。</summary>
        public static bool IsNoise(string t, IEnumerable<string> extraKeywords, IEnumerable<string> ownHints)
        {
            if (string.IsNullOrWhiteSpace(t)) return true;
            if (ownHints != null && ownHints.Contains(t)) return true;
            if (SystemKeywords.Any(k => t.Contains(k)) || SystemPrefixes.Any(p => t.StartsWith(p, StringComparison.Ordinal))) return true;
            if (VPetText.IsActivityResult(t)) return true;
            return extraKeywords != null && extraKeywords.Any(k => t.Contains(k));
        }

        /// <summary>她主动开口了：接下来 180 秒说的话算"她自己在念叨"，人在也记未读。</summary>
        public void NoteProactive(DateTime now) { lock (_sync) _proactiveUntil = now.AddSeconds(ProactiveWindowSeconds); }

        /// <summary>LolisChat 自己的一轮回复（不是原生台词）。气泡里出现这句时不当原生台词收。</summary>
        public void NoteOwnReply(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply)) return;
            lock (_sync)
            {
                if (_ownLines.Count > 50) _ownLines.Clear();
                _ownLines.Add(reply.Trim());
            }
        }

        /// <summary>她自己嘀咕的一句：不是说给他听的，不记未读、回来也不补。</summary>
        public void NoteMonologue(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply)) return;
            lock (_sync)
            {
                if (_mutters.Count > 50) _mutters.Clear();
                _mutters.Add(reply.Trim());
            }
        }

        /// <summary>他开口了：作废主动搭话那批未读，关掉主动窗口。返回作废条数。</summary>
        public int NoteUserSpoke()
        {
            lock (_sync)
            {
                _proactiveUntil = DateTime.MinValue;
                return _pending.RemoveAll(m => m.Proactive);
            }
        }

        /// <summary>桌宠冒了一句气泡。返回 true 表示记成了未读。</summary>
        public bool OnSay(string text, DateTime now, double idleSeconds, BubbleConfig cfg, IEnumerable<string> ownHints = null)
        {
            if (!cfg.Enabled || string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (IsNoise(t, cfg.IgnoreKeywords, ownHints)) return false;
            lock (_sync)
            {
                if (_mutters.Contains(t)) return false;
                bool away = idleSeconds >= cfg.AwaySeconds;
                if ((_proactiveUntil - now).TotalSeconds >= ProactiveWindowSeconds + 60)
                    _proactiveUntil = DateTime.MinValue;
                bool proactive = now <= _proactiveUntil;
                if (!away && !proactive) return false;

                if (cfg.NativeToHistory && !_ownLines.Contains(t) && !_native.Contains(t))
                {
                    _native.Add(t);
                    while (_native.Count > 10) _native.RemoveAt(0);
                }
                if (_pending.Count > 0 && _pending[^1].Text == t) return false;
                _pending.Add(new MissedLine { At = now, Text = t, Proactive = proactive });
                while (_pending.Count > MaxPending) _pending.RemoveAt(0);
                return true;
            }
        }

        /// <summary>每秒一拍。到该弹的时候返回要显示的未读（并清空），否则 null。fullscreenChanged 告诉调用方写日志。</summary>
        public List<MissedLine> Tick(DateTime now, double idleSeconds, bool fullscreen, BubbleConfig cfg, out bool? fullscreenChanged)
        {
            lock (_sync)
            {
                fullscreenChanged = null;
                bool justBack = _lastIdle >= cfg.AwaySeconds && idleSeconds < BackSeconds;
                _lastIdle = idleSeconds;
                bool active = idleSeconds < BackSeconds;

                bool fs = cfg.PauseOnFullscreen && fullscreen;
                bool leftFullscreen = _lastFullscreen && !fs;
                if (fs != _lastFullscreen) { _lastFullscreen = fs; fullscreenChanged = fs; }

                // "刚回来/刚退出全屏"记成欠着一次，直到真弹出去。
                // 旧版只认那一拍：要是那一拍正好卡在"最后一句还没说完 8 秒"，就得等满冷却才补。
                if (justBack || leftFullscreen) _owed = true;
                if (idleSeconds >= cfg.AwaySeconds) _owed = false;   // 又走开了，等下次回来
                if (!cfg.Enabled || fs) return null;

                if (_lastPop - now >= TimeSpan.FromMinutes(1)) _lastPop = DateTime.MinValue;
                bool proactiveWaiting = _pending.Any(p => p.Proactive);
                bool due = _owed
                    || (active && proactiveWaiting)
                    || (active && cfg.NotifyWhileActive && (now - _lastPop).TotalMinutes >= cfg.CooldownMinutes);
                if (_pending.Count == 0) { _owed = false; return null; }
                if (!due) return null;
                if (Later.Within(_pending[^1].At, now, TimeSpan.FromSeconds(SettleSeconds))) return null;

                var list = new List<MissedLine>(_pending);
                _pending.Clear();
                _lastPop = now;
                _owed = false;
                return list;
            }
        }

        /// <summary>
        /// 实况片段：「你刚才自己念叨过：「…」」。取走即清空（每条只告诉她一次）。
        /// 拼进下一轮实况，不在历史里插 assistant 消息，缓存和消息交替都不受影响。
        /// </summary>
        public string TakeNativeFragment()
        {
            lock (_sync)
            {
                if (_native.Count == 0) return null;
                string s = "你刚才自己念叨过：" + string.Join("", _native.Select(n => "「" + Txt.Brief(n, 40) + "」"));
                _native.Clear();
                return s;
            }
        }

        /// <summary>窗口矩形是否正好盖住整块显示器（最大化窗口不算全屏；容差 2 像素）。</summary>
        public static bool IsFullscreenRect(int wl, int wt, int wr, int wb, int ml, int mt, int mr, int mb, bool isMaximized)
        {
            if (isMaximized) return false;
            const int tol = 2;
            return Math.Abs(wl - ml) <= tol && Math.Abs(wt - mt) <= tol && Math.Abs(wr - mr) <= tol && Math.Abs(wb - mb) <= tol;
        }
    }
}
