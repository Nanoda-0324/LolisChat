using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Core
{
    /// <summary>
    /// 线路看护：当前档案（主线路）实在连不上时，这一次改走备用档案（config.json 的 BackupProfile），他那边照常聊。
    ///   · 秒断（连接被重置）先原地再试两次，多半只是抖一下；等到超时才失败的不原地试。
    ///   · 换过去后 5 分钟内直接走备用，免得他每句都陪着等；到点再试主线路，还不通就隔 10、20、30 分钟。主线路一通就换回来。
    ///   · 算连不上：网络错误、超时、返回的不是接口数据、5xx、408、429。密钥不对、没余额、参数错（其余 4xx）不切，直接报给他。
    ///   · 流式已经开始出字的不切。
    ///   · 两条都不通时歇一会儿（隔多久和上面一样）：歇着的时候她自己发起的请求不发（<see cref="Resting"/>，调用方先问），他发起的照发、但只试一次。
    /// 状态一条线路（档案 + 地址）一份：换了档案，还在路上的旧请求改不到新线路的状态；看图走的单独接口不通，也不连累聊天。
    /// 给他看的（<see cref="Text"/>、<see cref="Changed"/>）只说现在聊天用的那条。各客户端在各自线程上调，内部上锁，事件在锁外发。
    /// </summary>
    public sealed class LineGuard
    {
        public enum Line { Ok, Backup, Down }

        /// <summary>给主线路的配置，返回备用线路的；没有备用返回 null。</summary>
        public Func<LolisConfig, LolisConfig> Backup { get; set; }
        /// <summary>现在聊天用的是哪份档案；没给就当最近一次请求用的那份。</summary>
        public Func<LolisConfig> Main { get; set; }
        /// <summary>线路变了：连上主线路 / 换到备用 / 都不通。</summary>
        public event Action<Line> Changed;

        internal Func<DateTime> Clock = () => DateTime.Now;
        internal Func<TimeSpan, CancellationToken, Task> Wait = Task.Delay;

        /// <summary>一条线路现在怎么样。</summary>
        private sealed class Track
        {
            public string Name, Backup, Why;
            public Line State = Line.Ok;
            public DateTime Since, RetryAt = DateTime.MinValue;
            public int Fails;
            /// <summary>主线路通过几次：一次请求失败时，要是这个数比它开始那会儿大，说明别的请求刚证实过主线路是通的，它的结果过时了。</summary>
            public int Proofs;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Track> _tracks = new Dictionary<string, Track>();
        private string _last;             // 最近一次请求的线路（没给 Main 时用）
        private Line _told = Line.Ok;     // 上一次通知出去的状态，和是哪条线路的
        private Track _toldOf;

        public Line Current { get { lock (_sync) return Shown()?.State ?? Line.Ok; } }

        /// <summary>给他看的一句：「「A」16:58 起无法连接（超时），先用「B」」；线路正常返回 null。</summary>
        public string Text() { lock (_sync) return Describe(Shown()); }

        /// <summary>两条线路都不通、还没到再试的时候：返回一句「几点再试」；能试返回 null。她自己发起的请求发之前先问，占次数、拼实况都放在后面。</summary>
        public string Resting(LolisConfig main)
        {
            lock (_sync)
                return main != null && _tracks.TryGetValue(KeyOf(main), out var t) && t.State == Line.Down && Clock() < t.RetryAt
                    ? $"线路无法连接，{t.RetryAt:HH:mm} 再试" : null;
        }

        /// <summary>他换了接口、或者测通了：之前的判断作废，下一次先试主线路。还在路上的旧请求改不了新的状态。</summary>
        public void Reset()
        {
            lock (_sync) _tracks.Clear();
            try { Cleared?.Invoke(); } catch (Exception ex) { Log.Write("线路重新算时出错：" + ex.Message); }
        }

        /// <summary><see cref="Reset"/> 过了：之前提醒过他的也不算数。</summary>
        public event Action Cleared;

        private static string Describe(Track t)
        {
            if (t == null || t.State == Line.Ok) return null;
            string head = $"「{t.Name}」{t.Since:HH:mm} 起无法连接（{t.Why}）";
            return t.State == Line.Backup ? head + $"，暂时使用「{t.Backup}」" : head + (t.Backup == null ? "，没有设置备用线路" : $"，备用「{t.Backup}」也无法连接");
        }

        /// <summary>给他看的那条（锁里调）。</summary>
        private Track Shown() => ShownKey() is string key && _tracks.TryGetValue(key, out var t) ? t : null;

        private string ShownKey()
        {
            try { return Main?.Invoke() is LolisConfig c ? KeyOf(c) : _last; }
            catch { return _last; }
        }

        /// <summary>这次请求要记在哪条线路上：开始时拿住，结束时它已经不在表里（Reset 过）就不算数。</summary>
        private Track TrackOf(LolisConfig main)
        {
            lock (_sync)
            {
                _last = KeyOf(main);
                if (!_tracks.TryGetValue(_last, out var t)) _tracks[_last] = t = new Track { Name = NameOf(main) };
                return t;
            }
        }

        public static Task<T> RunAsync<T>(LineGuard line, LolisConfig main, Func<LolisConfig, Task<T>> send, CancellationToken ct, Func<bool> canSwitch = null) =>
            line == null ? send(main) : line.RunAsync(main, line.ResolveBackup(main), send, ct, canSwitch ?? (() => true));

        private LolisConfig ResolveBackup(LolisConfig main)
        {
            try { return Backup?.Invoke(main)?.Copy(); }
            catch (Exception ex) { Log.Write("线路：取不到备用档案 " + ex.Message); return null; }
        }

        // 每轮独有。第一步照常试主备，拿到回复后，工具回执只能交给这条线路。
        internal sealed class Turn
        {
            private readonly LineGuard _line;
            private readonly LolisConfig _main, _backup;
            private LolisConfig _chosen;

            internal Turn(LineGuard line, LolisConfig main)
            {
                _line = line;
                _main = main.Copy();
                _backup = line?.ResolveBackup(_main);
            }

            // 这次只允许在原主线路重问。换了档案、密钥、线路，或线路已重置、离线时都停在首答。
            internal bool CanRepeat(LolisConfig sent, LineGuard line, LolisConfig now)
            {
                if (!ReferenceEquals(sent, _main) || !ReferenceEquals(line, _line) || now == null
                    || sent.Profile != now.Profile || sent.ApiBaseUrl != now.ApiBaseUrl || sent.Model != now.Model
                    || string.IsNullOrWhiteSpace(now.ApiKey) || sent.ApiKey != now.ApiKey) return false;
                if (line == null) return true;
                lock (line._sync) return line._tracks.TryGetValue(KeyOf(sent), out var t) && t.State == Line.Ok;
            }

            internal Task<ChatResult> SendAsync(Func<LolisConfig, Task<ChatResult>> send, CancellationToken ct, Func<bool> canSwitch)
            {
                if (_chosen != null || _line == null) return send(_chosen ?? _main);
                return _line.RunAsync(_main, _backup, async cfg =>
                {
                    var result = await send(cfg).ConfigureAwait(false);
                    _chosen = cfg;
                    return result;
                }, ct, canSwitch);
            }
        }

        private async Task<T> RunAsync<T>(LolisConfig main, LolisConfig backup, Func<LolisConfig, Task<T>> send, CancellationToken ct, Func<bool> canSwitch)
        {

            var track = TrackOf(main);
            bool skipMain, once;
            int seen;
            lock (_sync)   // 跳不跳过主线路和「到这会儿证实过几回」要一起看：中间它要是通了，备用的回包不能再改回去
            {
                seen = track.Proofs;
                bool early = Clock() < track.RetryAt;
                skipMain = backup != null && track.State == Line.Backup && early;   // 刚换到备用不久，这次别再等主线路了
                once = track.State == Line.Down && early;                          // 两条都不通还在歇：他自己来说话才会走到这，试一次就够，别让他等三遍
            }
            Exception why = null;
            for (int i = 0; !skipMain; i++)
            {
                seen = Proofs(track);
                var sw = Stopwatch.StartNew();
                try
                {
                    var r = await send(main).ConfigureAwait(false);
                    MainOk(track);
                    return r;
                }
                catch (Exception ex) when (Unreachable(ex, ct) && canSwitch()) { why = ex; }
                if (once || i >= 2 || sw.Elapsed.TotalSeconds > 5) break;
                await Wait(TimeSpan.FromMilliseconds(600 * (i + 1)), ct).ConfigureAwait(false);
            }
            if (backup == null)
            {
                Trouble(track, Line.Down, null, why, seen);
                throw new HttpRequestException($"「{NameOf(main)}」无法连接（{Reason(why)}）", why, (why as HttpRequestException)?.StatusCode);
            }

            try
            {
                var r = await send(backup).ConfigureAwait(false);
                Trouble(track, Line.Backup, backup, why, seen);
                return r;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && canSwitch())
            {
                // 这次跳过了主线路的话，备用不行时再给主线路一次机会
                if (skipMain)
                {
                    seen = Proofs(track);
                    try
                    {
                        var r = await send(main).ConfigureAwait(false);
                        MainOk(track);
                        return r;
                    }
                    catch (Exception again) when (Unreachable(again, ct) && canSwitch()) { why = again; }
                }
                Trouble(track, Line.Down, backup, why, seen);
                throw new HttpRequestException($"「{NameOf(main)}」无法连接（{Reason(why)}），备用「{NameOf(backup)}」也无法连接（{Reason(ex)}）", ex);
            }
        }

        /// <summary>这个错是不是「线路不通」（换条线路可能就好）。他叫停的不算。</summary>
        public static bool Unreachable(Exception ex, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return false;
            // 3xx：让转去别家、没跟过去（StayHome）
            if (ex is HttpRequestException h) return h.StatusCode == null || (int)h.StatusCode is >= 500 or >= 300 and < 400 or 408 or 429;
            return ex is OperationCanceledException || ex is IOException || ex is TimeoutException;
        }

        /// <summary>原因说成一句人话。</summary>
        public static string Reason(Exception ex)
        {
            if (ex == null) return "之前已经无法连接";
            if (ex is OperationCanceledException || ex is TimeoutException) return "超时";
            if (ex is HttpRequestException { StatusCode: { } status })
            {
                // 接口可能原样退回密钥，即便只有几个字也不直接拿来写日志。
                if ((int)status is >= 300 and < 400)
                {
                    var redirect = System.Text.RegularExpressions.Regex.Match(ex.Message,
                        StayHome.Turned + @" (?:https?://)?[a-zA-Z0-9.\-:\[\]]+(?=，没跟过去)");
                    if (redirect.Success) return $"接口返回 {(int)status}，{redirect.Value}，没有跳转";
                }
                return "接口返回 " + (int)status;
            }
            var e = ex;
            while (e.InnerException != null) e = e.InnerException;
            if (e is OperationCanceledException || e is TimeoutException) return "超时";
            if (e is System.Net.Sockets.SocketException s && s.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionReset) return "连接被重置";
            return Txt.Brief(e.Message, 60);
        }

        private static string NameOf(LolisConfig c) => string.IsNullOrWhiteSpace(c.Profile) ? PrivacyGuard.HostOf(c.ChatEndpoint) : c.Profile;
        private static string KeyOf(LolisConfig c) => c.Profile + "|" + c.ChatEndpoint;

        private void MainOk(Track t)
        {
            string log = null;
            bool raise;
            lock (_sync)
            {
                if (!Alive(t)) return;
                if (t.State != Line.Ok) log = $"线路：「{t.Name}」通了，换回来（{t.Since:MM-dd HH:mm} 起不通）";
                t.Proofs++;
                t.State = Line.Ok; t.Fails = 0; t.RetryAt = DateTime.MinValue;
                raise = Tell(t);
            }
            if (log != null) Log.Write(log);
            if (raise) Raise(Line.Ok);
        }

        private int Proofs(Track t) { lock (_sync) return t.Proofs; }

        /// <param name="why">主线路这次的错；null = 这次没试主线路（还在等待期里）。</param>
        /// <param name="seen">这次试主线路（没试就是整个请求）开始时的 <see cref="Track.Proofs"/>。</param>
        private void Trouble(Track t, Line state, LolisConfig backup, Exception why, int seen)
        {
            bool changed, raise;
            string text;
            lock (_sync)
            {
                if (!Alive(t) || t.Proofs != seen) return;   // 作废了；或者别的请求刚证实主线路通了
                var now = Clock();
                if (t.State == Line.Ok) { t.Since = now; t.Fails = 0; t.RetryAt = DateTime.MinValue; }
                changed = t.State != state;
                t.State = state; t.Backup = backup == null ? null : NameOf(backup);
                if (why != null)
                {
                    t.Why = Reason(why);
                    // 还没到再试的时候又失败了一次（他接着说话试的）：不往后推，不然他多试几次就越歇越久
                    if (now >= t.RetryAt) t.RetryAt = now.AddMinutes(Math.Min(30, 5 * Math.Pow(2, Math.Min(t.Fails++, 4))));
                }
                text = Describe(t);
                raise = Tell(t);
            }
            if (changed) Log.Write("线路：" + text);
            if (raise) Raise(state);
        }

        private bool Alive(Track t) => _tracks.ContainsValue(t);

        /// <summary>要不要通知（锁里调）：是给他看的那条，而且和上次说的不一样。</summary>
        private bool Tell(Track t)
        {
            if (!ReferenceEquals(t, Shown()) || (_told == t.State && (t.State == Line.Ok || ReferenceEquals(t, _toldOf)))) return false;
            _told = t.State;
            _toldOf = t;
            return true;
        }

        private void Raise(Line s) { try { Changed?.Invoke(s); } catch (Exception ex) { Log.Write("线路提示出错：" + ex.Message); } }
    }
}
