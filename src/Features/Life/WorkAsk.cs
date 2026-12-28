#nullable enable
using System;
using System.Text.RegularExpressions;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 没签套餐，她想去工作、学习：先来问他一句，他点了头才去（纯逻辑：什么时候能来问、问到哪一步了、他答了什么）。
    /// 一次只有一件在问：想话的时候（<see cref="Open"/>）→ 说出口、等他答（<see cref="Said"/>）→ 答了、没理、没说成。
    /// 从几个线程来，所以有锁。
    /// </summary>
    public sealed class WorkAsk
    {
        /// <summary>问过以后至少隔这么久；他没答应或者没理，一次比一次久，最多三倍。</summary>
        public const double GapMinutes = 60;
        /// <summary>没说成（他正好全屏了、没想出话）：不占次数，过这么久再试。</summary>
        public const double RetryMinutes = 10;
        /// <summary>说出口以后，卡片等他多久。</summary>
        public const double WaitMinutes = 3;
        /// <summary>想话、排队最多这么久，过了当没说成。</summary>
        public const double SayMinutes = 5;
        /// <summary>他说了先不去，这么久以内聊天时她还记着。</summary>
        public const double RememberMinutes = 15;

        private readonly object _sync = new object();
        private DateTime _last = DateTime.MinValue, _day = DateTime.MinValue, _openAt, _saidAt, _refusedAt = DateTime.MinValue;
        private int _today, _misses;
        private bool _missed, _said;
        private ActOption? _open;
        private string _refused = "";

        public int Today(DateTime now) { lock (_sync) return now.Date == _day ? _today : 0; }

        /// <summary>正在问的那件（在想话，或者等他答）；没有是 null。</summary>
        public ActOption? Asking { get { lock (_sync) return _open; } }

        /// <summary>说出口了，在等他答。</summary>
        public bool Waiting { get { lock (_sync) return _open != null && _said; } }

        /// <summary>过了时候：等了几分钟没理，或者话一直没说出来。</summary>
        public bool Late(DateTime now)
        {
            lock (_sync) return _open != null && (_said ? !Later.Within(_saidAt, now, TimeSpan.FromMinutes(WaitMinutes)) : !Later.Within(_openAt, now, TimeSpan.FromMinutes(SayMinutes)));
        }

        /// <summary>按次数和间隔，这会儿能不能来问（他方不方便由外面看）。</summary>
        public bool CanAsk(DateTime now, int dailyCap)
        {
            lock (_sync)
            {
                if (_open != null || (now.Date == _day ? _today : 0) >= dailyCap) return false;
                return !Later.Within(_last, now, TimeSpan.FromMinutes(_missed ? RetryMinutes : GapMinutes * Math.Min(3, 1 + _misses)));
            }
        }

        /// <summary>刚才没说成，先别马上再试（日程到点来问的不看次数和间隔，只看这个）。</summary>
        public bool Resting(DateTime now) { lock (_sync) return _missed && Later.Within(_last, now, TimeSpan.FromMinutes(RetryMinutes)); }

        /// <summary>要问这件了：占上今天的一次。已经在问别的返回 false。</summary>
        public bool Open(ActOption o, DateTime now)
        {
            lock (_sync)
            {
                if (_open != null) return false;
                if (now.Date != _day) { _day = now.Date; _today = 0; }
                _today++;
                _open = o;
                _openAt = _last = now;
                _said = _missed = false;
                return true;
            }
        }

        /// <summary>那句说出口了：开始等他答。已经不是在问这件（他中途让她去干别的了）返回 false。</summary>
        public bool Said(ActOption o, DateTime now)
        {
            lock (_sync)
            {
                if (!ReferenceEquals(_open, o)) return false;
                _said = true;
                _saidAt = now;
                return true;
            }
        }

        /// <summary>他答了：yes 去、false 先不去、null 没理。返回问的是哪件（没在等他答返回 null）。</summary>
        public ActOption? Answer(bool? yes, DateTime now)
        {
            lock (_sync)
            {
                if (_open == null || !_said) return null;
                var o = _open;
                _open = null;
                _last = now;
                _misses = yes == true ? 0 : _misses + 1;
                if (yes == false) { _refused = o.Name; _refusedAt = now; }
                return o;
            }
        }

        /// <summary>没说成，或者用不着问了（他让她去干别的了、她睡了）：今天的次数还回来，过一会儿再试。</summary>
        public void Drop(ActOption o, DateTime now)
        {
            lock (_sync)
            {
                if (!ReferenceEquals(_open, o)) return;
                _open = null;
                _last = now;
                _missed = true;
                if (now.Date == _day && _today > 0) _today--;
            }
        }

        /// <summary>她开工了（谁让的都算）：先前「先不去」那句过去了，不再提。</summary>
        public void Went() { lock (_sync) _refusedAt = DateTime.MinValue; }

        /// <summary>实况里的一句：刚问过在等他答，或者他刚说先不去。没有是 null。</summary>
        public string? Fragment(DateTime now)
        {
            lock (_sync)
            {
                if (_open != null && _said) return $"你刚问他能不能去「{_open.Name}」，在等他点头";
                return (now - _refusedAt).TotalMinutes is >= 0 and < RememberMinutes ? $"你刚才想去「{_refused}」，他让你先别去" : null;
            }
        }

        // 只认整句就是在答她的；长一点的、说别的事的都不算，照常发给她，她自己听
        private static readonly Regex Yes = new Regex("^(好|好的|好呀|好啊|好吧|行|行吧|行啊|可以|可以去|可以啊|去吧|去吧去吧|你去吧|快去吧|快去|去|准了|批准|批准了|同意|允许|没问题|嗯去吧|嗯嗯去吧|好去吧|行去吧|ok|okay|yes)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex No = new Regex("^(不行|不可以|不准|不许|不准去|不许去|别去|别去了|先别去|先别|先不去|不要去|不去|不用去|不用|晚点再去|等会再去|等会儿再去|等下再去|no)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>她问完以后他打的这句：去吧（true）、先别去（false）、在说别的（null）。</summary>
        public static bool? Read(string? text)
        {
            string t = Regex.Replace(text ?? "", @"[\p{P}\p{S}\s]+", "");
            return Yes.IsMatch(t) ? true : No.IsMatch(t) ? false : null;
        }

        /// <summary>来问他的那一句给模型的说明。</summary>
        /// <param name="planned">是日程上排的，到点了。</param>
        public static string Instruction(ActOption o, bool planned = false)
        {
            string what = o.Kind == ActKind.Work ? "去干活挣点钱" : "去学点东西";
            return $"{(planned ? $"给你排好的日程到点了，该{what}" : $"你闲着，想{what}")}：{o.Name}{(o.Minutes > 0 ? $"（大概 {o.Minutes} 分钟）" : "")}。你还没去，要他点头才去。问他一句：说清想去干什么，行不行，一句就好。";
        }
    }
}
