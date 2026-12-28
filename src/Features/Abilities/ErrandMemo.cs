#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 小助手跨着几句话记的东西：这一轮办过什么、问过他几点没有、下一轮要告诉她一次的话（他点了卡片、她说错了）。
    /// 开关每拨一次就换一批，上一批的全不算：没说出去的不再说，还在路上的（点了卡片正在打开、那一轮还没说完）到了也不收。
    /// 这样关掉以后，发出去的请求里不会冒出小助手的话。
    ///
    /// 要动手的事（启动程序、写收藏、弹卡片）也按批算：开始时记下 <see cref="Batch"/>，<b>动手的那一下</b>经过 <see cref="Act"/>，批号对不上就不做；
    /// 在等网络的（上网查、看图）拿这一批的 <see cref="Token"/>，关掉时马上停。所以「刚按下关，她还是把东西打开了」不会发生。线程安全。
    /// </summary>
    public sealed class ErrandMemo
    {
        /// <summary>问过他「多久以后叫」，他接着只报个时间也算数，过了这么久就不算了。</summary>
        private const double AskedMinutes = 10;
        /// <summary>查到的网站过这么久就不能再照着记了。</summary>
        private const double FoundMinutes = 10;

        private readonly object _sync = new object();
        private bool _on;
        private int _batch;
        private CancellationTokenSource _stop = new CancellationTokenSource();
        private object? _doneIn, _unopenedIn, _unkeptIn, _lookedIn;
        private DateTime _asked = DateTime.MinValue;
        private string? _note;
        private SiteFound? _found;
        /// <summary>网上的文字里出现过的域名，按先后；多了丢最早的。</summary>
        private const int MaxSeen = 500;
        private readonly LinkedList<string> _seen = new LinkedList<string>();
        private (DateTime at, string words)? _askedLook;

        public void Switch(bool on)
        {
            CancellationTokenSource old;
            lock (_sync)
            {
                _on = on;
                _batch++;
                old = _stop;
                _stop = new CancellationTokenSource();
                _doneIn = _unopenedIn = _unkeptIn = _lookedIn = null;
                _askedLook = null;
                _asked = DateTime.MinValue;
                _note = null;
                _found = null;
                _seen.Clear();
            }
            old.Cancel();   // 锁外取消：取消回调（断开请求）不在锁里跑
        }

        /// <summary>现在是第几批：要过一会儿才 <see cref="Tell"/> 的，开始时先记下。</summary>
        public int Batch { get { lock (_sync) return _batch; } }
        /// <summary>这一批的取消信号：开关一拨就取消。</summary>
        public CancellationToken Token { get { lock (_sync) return _stop.Token; } }
        /// <summary>开着，而且还是那一批。</summary>
        public bool Current(int batch) { lock (_sync) return _on && batch == _batch; }

        /// <summary>
        /// 动手的那一下：还是那一批、开着才做，做的时候开关拨不动（同一把锁）。返回做没做。
        /// 里面只放很快做完的（交给系统打开、存一行、弹卡片），等网络的别放进来。
        /// </summary>
        public bool Act(int batch, Action act)
        {
            lock (_sync)
            {
                if (!_on || batch != _batch) return false;
                act();
                return true;
            }
        }

        /// <summary>下一轮告诉她一次。batch 不是现在这批、开关关着就不收。</summary>
        public void Tell(int batch, string note) { lock (_sync) if (_on && batch == _batch) _note = note; }

        /// <summary>取走那句，只给一次。</summary>
        public string? Take() { lock (_sync) { var s = _note; _note = null; return s; } }

        /// <summary>这一轮已经开过 / 出过卡片：一轮只办一样。真要动手时用 <see cref="TryClaim"/>。</summary>
        public bool Did(object turn) { lock (_sync) return ReferenceEquals(_doneIn, turn); }
        public void SetDid(object turn) { lock (_sync) if (_on) _doneIn = turn; }
        /// <summary>占住这一轮的那一样：一步做完，同时来两个只有一个占得到。已经办过、小助手关了返回 false。</summary>
        public bool TryClaim(int batch, object turn)
        {
            lock (_sync)
            {
                if (!_on || batch != _batch || ReferenceEquals(_doneIn, turn)) return false;
                _doneIn = turn;
                return true;
            }
        }

        /// <summary>这一轮的结果是没打开（等他点、失败）；后来打开了传 false。</summary>
        public void SetUnopened(object turn, bool unopened) { lock (_sync) if (_on) _unopenedIn = unopened ? turn : null; }

        /// <summary>这一轮查到了网站，还没记进收藏；记好了传 false。</summary>
        public void SetUnkept(object turn, bool unkept) { lock (_sync) if (_on) _unkeptIn = unkept ? turn : null; }

        /// <summary>
        /// 这一轮说完了：事情没办成、她却说成办好了，就下一轮提醒她一次。
        /// opened、kept：她话里说成打开了、记进收藏了的那半句，没有是 null。
        /// </summary>
        public bool TurnEnded(string? opened, string? kept = null)
        {
            lock (_sync)
            {
                if (_unopenedIn == null) opened = null;
                if (_unkeptIn == null) kept = null;
                _unopenedIn = _unkeptIn = null;
                if (opened == null && kept == null) return false;
                _note ??= opened != null
                    ? $"你上一句说「{opened}」，其实那时还没打开（在等他点卡片，或者没找到）。以后照工具的结果说"
                    : $"你上一句说「{kept}」，其实没有记进收藏。真要记就用 add_favorite，记完再说";
                return true;
            }
        }

        /// <summary>刚替他查到的几个网站。查要几秒，batch 是开始查时记下的：这中间关过就不收。</summary>
        public void SetFound(int batch, SiteFound found) { lock (_sync) if (_on && batch == _batch) _found = found; }
        public SiteFound? Found(DateTime now) { lock (_sync) return _found != null && (now - _found.At).TotalMinutes is >= 0 and <= FoundMinutes ? _found : null; }

        /// <summary>他要的那样已经记好了：查到的还留着（他说记错了时还用得上），只是不再算「他在找的那样」。</summary>
        public void Settled() { lock (_sync) if (_found != null) _found = _found with { Asked = null, Told = Array.Empty<Uri>() }; }

        /// <summary>正在替他找网站时，她这句话里说了哪几个域名：他接着点头，说的就是它。</summary>
        public void Heard(string? reply)
        {
            var sites = SiteAddress.InText(reply);
            lock (_sync) if (_found != null && sites.Count > 0) _found = _found with { Told = sites };
        }

        /// <summary>搜索结果、网页、图里写着这些域名：以后她再填，就不算自己想到的。batch 是开始查时记下的。</summary>
        public void Saw(int batch, string? text)
        {
            var hosts = SiteAddress.InText(text).Select(SiteAddress.Show).Distinct().ToList();
            lock (_sync)
            {
                if (!_on || batch != _batch) return;
                foreach (string h in hosts.Where(h => !_seen.Contains(h))) _seen.AddLast(h);
                while (_seen.Count > MaxSeen) _seen.RemoveFirst();
            }
        }
        public bool HasSeen(Uri site) { lock (_sync) return _seen.Contains(SiteAddress.Show(site)); }

        /// <summary>他说不用了：她问过、等他点头的都不算了，后面他说的「好」是说别的。</summary>
        public void Dropped() { lock (_sync) { _askedLook = null; if (_found != null) _found = _found with { Told = Array.Empty<Uri>() }; } }

        /// <summary>他没说要给她看屏幕，让她先问一句：记下他原来说的，他答应了就照那句看。没问过、过了十分钟是 null。</summary>
        public string? AskedLook(DateTime now) { lock (_sync) return _askedLook is var (at, words) && (now - at).TotalMinutes is >= 0 and <= AskedMinutes ? words : null; }
        public void SetAskedLook(DateTime now, string words) { lock (_sync) if (_on) _askedLook = (now, words); }

        /// <summary>这一轮已经请他框过屏幕：一轮只弹一次，他取消了也不再弹。</summary>
        public bool Looked(object turn) { lock (_sync) return ReferenceEquals(_lookedIn, turn); }
        public void SetLooked(object turn) { lock (_sync) if (_on) { _lookedIn = turn; _askedLook = null; } }

        /// <summary>刚问过他几点叫。</summary>
        public bool Asked(DateTime now) { lock (_sync) return (now - _asked).TotalMinutes is >= 0 and <= AskedMinutes; }
        public void SetAsked(DateTime? now) { lock (_sync) _asked = now ?? DateTime.MinValue; }
    }
}
