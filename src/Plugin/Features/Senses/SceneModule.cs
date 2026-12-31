using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Senses;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 桌面场景感知：每分钟（心跳，采样在后台线程上跑）采一次前台程序、播放器标题、CPU 占用。
    ///   场景切换 / 连续很久 → 下一轮实况提一次（一次性），切换时给开口欲加一截（中场休息正好搭话）；
    ///   正在放的歌 → 实况里一直带着（歌名会随对话发给模型接口，senses.json 的 music 可关）；
    ///   CPU 连续高负载 → 实况里带着；开机超过 12 小时 → 每 6 小时提一次。
    /// 场景只用进程名和路径，不读窗口标题；播放器标题只认常见播放器。
    /// </summary>
    internal sealed class SceneModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private KernelHost _k;
        private readonly SceneTracker _scene = new SceneTracker();
        private readonly LoadTracker _load = new LoadTracker();
        private readonly object _sync = new object();
        private string _sceneNote, _song, _loadNote, _uptimeNote;
        private DateTime _lastUptimeNote = DateTime.MinValue;
        private long _lastIdle, _lastTotal;

        public string Name => "场景感知";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.Scenes = this;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，场景感知不启动");
            // 设置可能在两次采样之间关掉，实况按此刻的开关决定能带什么。
            var senses = host.Settings.Senses;
            host.State.AddOneShot(() => { lock (_sync) { var s = _sceneNote; _sceneNote = null; return senses.Value.Scene ? s : null; } });
            host.State.AddOneShot(() => { lock (_sync) { var s = _uptimeNote; _uptimeNote = null; return senses.Value.Machine ? s : null; } });
            host.State.AddFragment(() => { lock (_sync) return !senses.Value.Music || _song == null ? null : "他在放的歌：" + _song; });
            host.State.AddFragment(() => { lock (_sync) return senses.Value.Machine ? _loadNote : null; });
            _k.Heartbeat.EveryAsync("场景感知", TimeSpan.FromMinutes(1), _ => Task.Run(Tick), TimeSpan.FromSeconds(30));
            _k.Console.Register("场景", "场景：最近一次采到的前台场景、在放的歌、电脑负载", _ =>
            {
                lock (_sync)
                    return $"场景 {LastScene ?? "-"}，歌 {_song ?? "-"}，{_loadNote ?? "负载正常"}，开机 {Environment.TickCount64 / 3600000.0:0.#} 小时";
            });
            Log.Write("场景感知就绪：前台场景、播放器歌名、CPU 负载、开机时长（开关 senses.json）");
        }

        private void Tick()
        {
            try
            {
                var cfg = _host.Settings.Senses.Value;
                var now = _k.Clock.Now;

                if (cfg.Scene)
                {
                    string kind = Look();
                    bool away = _k.World.Current.IsAway;
                    if (kind != null)
                    {
                        LastScene = kind;
                        string note = _scene.Feed(kind, now, away, out bool pulse);
                        if (note != null)
                        {
                            lock (_sync) _sceneNote = note;
                            Log.Write("场景感知：" + note);
                            if (pulse) _host.SpeakDrive?.Bump(10, _host.ProactiveConfig.Drive);
                        }
                    }
                    Sampled?.Invoke(kind, away);
                }
                else
                {
                    lock (_sync) _sceneNote = null;
                    LastScene = null;
                    _scene.Reset();
                }

                string song = cfg.Music ? CurrentSong() : null;
                lock (_sync)
                {
                    if (song != _song && song != null) Log.Write("场景感知：在放《" + song + "》");
                    _song = song;
                    LastSong = song;
                }

                if (cfg.Machine)
                {
                    double cpu = CpuPercent();
                    string ln = cpu >= 0 ? _load.Feed(cpu, now) : null;
                    lock (_sync) _loadNote = ln;
                    double upH = Environment.TickCount64 / 3600000.0;
                    if (upH >= 12 && (now - _lastUptimeNote).TotalHours >= 6)
                    {
                        _lastUptimeNote = now;
                        lock (_sync) _uptimeNote = $"电脑已经开了 {(int)upH} 小时没关机了";
                    }
                }
                else lock (_sync) { _loadNote = null; _uptimeNote = null; }
            }
            catch (Exception ex) { Log.Write("场景感知异常：" + ex.Message); }
        }

        /// <summary>每个播放器上一次在不在出声：变了才记一行日志。</summary>
        private static readonly Dictionary<string, bool> _lastAudible = new Dictionary<string, bool>();

        /// <summary>每分钟采一次前台就报一次：（场景，他在不在）；读不到、或者他正对着 VPet 时场景是 null。「场景切换」关着时不报。后台线程上来。</summary>
        internal event Action<string, bool> Sampled;

        /// <summary>现在前台是什么场景；读不到、或者前台就是 VPet（她自己）是 null。</summary>
        internal static string Look() =>
            Desktop.Foreground() is var (pid, proc, _) && pid != Environment.ProcessId ? Scene.Classify(proc, Desktop.PathOf(pid), Desktop.IsFullscreen()) : null;

        /// <summary>最近一次采到的前台场景（每分钟更新；给世界快照用，不用自己再采）。「场景切换」关着是 null。</summary>
        internal static volatile string LastScene;
        /// <summary>最近一次采到的真的在放的歌（没在放为 null）。</summary>
        internal static volatile string LastSong;

        /// <summary>正在放的歌（「歌名 - 歌手」）；没在放返回 null。会枚举播放器进程和窗口，别在 UI 线程上调。</summary>
        internal static string CurrentSong()
        {
            var players = new Dictionary<int, string>();
            foreach (var name in Scene.Players)
            {
                Process[] ps;
                try { ps = Process.GetProcessesByName(name); } catch { continue; }
                foreach (var p in ps) using (p) players[p.Id] = name;
            }
            if (players.Count == 0) return null;
            var titles = Desktop.Titles(players.Keys);   // 收进托盘的也读得到
            foreach (var name in Scene.Players)
            {
                string s = Scene.SongIn(name, titles.Where(t => players[t.pid] == name).Select(t => t.title));
                if (s == null) continue;
                // 暂停了标题还挂着歌名：要这个播放器真的在出声才算（歌与歌之间的空档 20 秒内不算停）
                bool audible = AudioSessions.Audible(name);
                if (!_lastAudible.TryGetValue(name, out bool was) || was != audible)
                {
                    _lastAudible[name] = audible;
                    Log.Write($"放歌识别：{name} 窗口挂着「{s}」，" + (audible ? "在出声，算在放" : "没在出声（暂停了），不算在放"));
                }
                if (audible) return s;
            }
            return null;
        }

        /// <summary>两次采样之间的 CPU 占用率（第一次返回 -1）。</summary>
        private double CpuPercent()
        {
            if (!Desktop.CpuTimes(out long idle, out long total)) return -1;
            long di = idle - _lastIdle, dt = total - _lastTotal;
            bool first = _lastTotal == 0;
            _lastIdle = idle; _lastTotal = total;
            if (first || dt <= 0) return -1;
            return Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
        }

        public void Dispose() { }
    }
}
