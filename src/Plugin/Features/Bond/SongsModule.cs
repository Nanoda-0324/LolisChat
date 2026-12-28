using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 一起听歌：每分钟看一眼，他在电脑前、真的在放歌（感知那边认出来的，播放器真的在出声才算），就记进「我们听过的歌」。
    /// 同一首听过好几回了，那天第一次放的时候实况里提她一句，让她能偶尔聊聊这首歌。回忆册里能看。
    /// 跟着设置「能力与安全 · 她能感知什么 · 听歌」走：关了就不记。状态 state\songs.json。
    /// </summary>
    internal sealed class SongsModule : ILolisModule
    {
        private readonly object _sync = new object();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _path;
        private StateFile<SongBookState> _state;
        private DateTime _lastSave = DateTime.MinValue;
        private bool _dirty;

        public string Name => "一起听歌";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，一起听歌不启动");
            _path = _k.Layout.State("songs.json");
            _state = new StateFile<SongBookState>(_path, JsonOptions.Data, m => Log.Write("一起听歌：" + m));
            host.TopSongs = n => { lock (_sync) return SongBook.Top(_state.Value, n).Select(Copy).ToList(); };
            host.SongMinutes = () => { lock (_sync) return SongBook.Total(_state.Value); };
            host.State.AddOneShot(() =>
            {
                if (!host.Settings.Senses.Value.Music) return null;
                lock (_sync)
                {
                    string hint = SongBook.Hint(_state.Value, _k.World.Current.Song, DayTimeline.DayOf(_k.Clock.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    if (hint != null) { _dirty = true; Save(); }
                    return hint;
                }
            });
            _k.Heartbeat.Every("一起听歌", TimeSpan.FromMinutes(1), _ => Tick(), TimeSpan.FromSeconds(30));
            _k.Console.Register("听过的歌", "听过的歌：「我们听过的歌」里听得最多的几首", _ =>
            {
                lock (_sync)
                    return _state.Value.Songs.Count == 0 ? "还没一起听过歌" : string.Join("\n", SongBook.Top(_state.Value, 10).Select(s => $"《{s.Title}》{SongBook.Duration(s.Minutes)} · {s.Times} 回 · 最近 {s.LastAt:MM-dd HH:mm}"));
            });
            Log.Write($"一起听歌就绪：记过 {_state.Value.Songs.Count} 首，听歌感知{(host.Settings.Senses.Value.Music ? "开着" : "关着（不记）")}");
        }

        private static SongEntry Copy(SongEntry s) => new SongEntry { Title = s.Title, FirstAt = s.FirstAt, LastAt = s.LastAt, Minutes = s.Minutes, Times = s.Times, HintDay = s.HintDay };

        private void Tick()
        {
            try
            {
                if (!_host.Settings.Senses.Value.Music) return;
                var w = _k.World.Current;
                if (w.Song == null || !w.CanSee || !w.InCharge) { lock (_sync) if (_dirty && (_k.Clock.Now - _lastSave).TotalMinutes >= 5) Save(); return; }
                lock (_sync)
                {
                    if (!_state.TryReload()) return;   // 听过的歌暂时读不到：这一分钟先不记
                    var e = SongBook.Record(_state.Value, w.Song, w.Now, 1);
                    _dirty = true;
                    if (e.Minutes <= 1.01) Log.Write($"一起听歌：第一次一起听《{e.Title}》");
                    if ((_k.Clock.Now - _lastSave).TotalMinutes >= 5) Save();
                }
            }
            catch (Exception ex) { Log.Write("一起听歌出错：" + ex.Message); }
        }

        private void Save()
        {
            if (!_dirty) return;
            if (!_state.Save()) return;
            _dirty = false;
            _lastSave = _k.Clock.Now;
        }

        public void Dispose()
        {
            lock (_sync) Save();
        }
    }
}
