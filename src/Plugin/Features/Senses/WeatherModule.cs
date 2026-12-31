using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Senses;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 天气（设置的「weather」节）：设了城市就每半小时问一次 open-meteo（<see cref="OpenMeteo"/>），回来的原文存在 state\weather.json，
    /// 重启后先用存着的（不急着再查）。没设城市就不查，她也不提天气。
    ///   · 实况里带一句（不带城市名）
    ///   · 一小时内要下雨、下雪：她提醒一句（开口仲裁 + 灵感服务，一场雨一次）
    ///   · 早上的小报带上今天的天气（<see cref="LolisChatPlugin.WeatherToday"/>）
    /// 点子借了「WeatherTalk」，代码是自己写的；不做屏幕特效，也不改她的数值。
    /// </summary>
    internal sealed class WeatherModule : ILolisModule
    {
        private const string AlertTag = "weather-rain";
        private LolisChatPlugin _host;
        private KernelHost _k;
        private readonly RainWatch _rain = new RainWatch();
        private readonly object _sync = new object();
        private WeatherInfo _own;          // 自己查到的
        private string _ownKey;            // 查的是哪个经纬度（换城市就作废）
        private int _fetching;
        private DateTime _journalDay = DateTime.MinValue;   // 哪天的天气已经记进事件簿了
        private DateTime _lastTry = DateTime.MinValue;
        private string _lastError;
        private static readonly HttpClient Http = new HttpClient(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(20) };

        public string Name => "天气";

        private WeatherConfig Cfg => _host.Settings.Weather.Value;
        private string CachePath => _k.Layout.State("weather.json");

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，天气不启动");
            LoadCache();
            host.Weather = this;
            host.WeatherToday = () => Cfg.Enabled && Cfg.Morning ? Current()?.TodayLine() : null;
            host.State.AddFragment(() => Cfg.Enabled && Cfg.InState ? Current()?.Fragment(_k.Clock.Now) : null);
            host.Settings.Weather.Changed += (old, c) => { if (c.Enabled && c.HasCity && Key(c) != _ownKey) _ = RefreshAsync("换了城市"); };
            _k.Heartbeat.EveryAsync("天气", TimeSpan.FromMinutes(5), _ => TickAsync(), TimeSpan.FromSeconds(40));
            _k.Console.RegisterAsync("天气", "天气 [刷新]：她知道的天气、从哪来的；刷新 = 马上查一次（设了城市才查）", async args =>
            {
                if (args.Length > 0 && args[0].Contains("刷新")) await RefreshAsync("调试命令").ConfigureAwait(false);
                return Status();
            });
            var c = Cfg;
            Log.Write($"天气就绪：{(c.HasCity ? "城市已设，每 " + c.RefreshMinutes.ToString("0") + " 分钟查一次" : "还没设城市，不查")}"
                + $"；快下雨提醒={c.RainAlert}，小报={c.Morning}，enabled={c.Enabled}");
        }

        /// <summary>
        /// 现在的天气（实况、卡片、菜单、小报、快下雨提醒都用这个）：设好的城市查到的那份；
        /// 太旧的（3 小时没刷新上）不算，返回 null。按现在的时间扣过「几分钟后下雨」、过了半夜换过今天明天。
        /// </summary>
        public WeatherInfo Current()
        {
            var now = _k.Clock.Now;
            var w = Latest();
            return w != null && w.Fresh(now) ? w.At(now) : null;
        }

        /// <summary>手上最近的一份（可能已经旧了，给调试和状态行看）。</summary>
        private WeatherInfo Latest()
        {
            var c = Cfg;
            WeatherInfo w = null;
            lock (_sync) if (c.HasCity && _own != null && _ownKey == Key(c)) w = _own;
            return w;
        }

        /// <summary>天气从哪来（设置页、调试命令用）。</summary>
        public string Source()
        {
            var c = Cfg;
            if (c.HasCity) return "天气来自 open-meteo · " + (string.IsNullOrWhiteSpace(c.City) ? "已设置的城市" : c.City);
            return "还没有设置城市";
        }

        /// <summary>一行状态：从哪来、现在的天气、什么时候查的、上次出的错。</summary>
        public string Status()
        {
            var w = Latest()?.At(_k.Clock.Now);
            string line = Source() + "\n" + (w == null ? "还没有天气数据" : (w.Fragment(_k.Clock.Now) ?? $"查到的天气已过时（{w.FetchedAt:MM-dd HH:mm}）") + $"\n（{w.FetchedAt:HH:mm} 更新）");
            if (_lastError != null) line += "\n上次查询失败：" + _lastError;
            return line;
        }

        private static string Key(WeatherConfig c) => c.HasCity ? $"{c.Lat:0.####},{c.Lon:0.####}" : null;

        private async Task TickAsync()
        {
            try
            {
                var c = Cfg;
                if (!c.Enabled) return;
                WeatherInfo own;
                lock (_sync) own = _ownKey == Key(c) ? _own : null;
                bool stale = own == null || (_k.Clock.Now - own.FetchedAt).TotalMinutes >= c.RefreshMinutes;
                if (c.HasCity && stale && (_k.Clock.Now - _lastTry).TotalMinutes >= 10) await RefreshAsync(null).ConfigureAwait(false);
                MaybeAlert(c);
            }
            catch (Exception ex) { Log.Write("天气出错：" + ex.Message); }
        }

        /// <summary>马上查一次（设了城市才查）。why 给日志（null = 定时的，不记）。</summary>
        public async Task RefreshAsync(string why)
        {
            var c = Cfg;
            if (!c.Enabled || !c.HasCity || Interlocked.Exchange(ref _fetching, 1) == 1) return;
            _lastTry = _k.Clock.Now;
            try
            {
                string json = await Http.GetStringAsync(OpenMeteo.ForecastUrl(c.Lat.Value, c.Lon.Value)).ConfigureAwait(false);
                var w = OpenMeteo.ParseForecast(json, _k.Clock.Now, c.City);
                if (w == null) { _lastError = "返回的数据无法识别"; Log.Write("天气：open-meteo 回来的数据看不懂"); return; }
                lock (_sync) { _own = w; _ownKey = Key(c); }
                _lastError = null;
                NoteToday(w);
                SaveCache(json, w.FetchedAt, _ownKey);
                if (why != null) Log.Write($"天气：查到了（{why}）→ {w.Fragment(_k.Clock.Now)}");
            }
            catch (Exception ex)
            {
                _lastError = ex is TaskCanceledException ? "超时" : ex.Message;
                Log.Write("天气：没查成 " + _lastError);
            }
            finally { Interlocked.Exchange(ref _fetching, 0); }
        }

        /// <summary>每天第一次查到天气（早上 6 点以后）记一条进事件簿：「她的一天」里能看到那天的天气。</summary>
        private void NoteToday(WeatherInfo w)
        {
            var now = _k.Clock.Now;
            var day = LolisChat.Features.Expression.DayTimeline.DayOf(now);
            if (now.Hour < 6 || _journalDay == day) return;
            string text = w.TodayLine()?.Replace("今天 ", "") ?? w.Now;
            if (string.IsNullOrWhiteSpace(text)) return;
            _journalDay = day;
            _k.Journal.Add(JournalKinds.Weather, "天气 · " + text.Trim());
        }

        /// <summary>搜城市（设置页用）。</summary>
        public static async Task<System.Collections.Generic.List<CityHit>> SearchAsync(string name)
        {
            string json = await Http.GetStringAsync(OpenMeteo.GeocodeUrl(name)).ConfigureAwait(false);
            return OpenMeteo.ParseGeocode(json);
        }

        // ---------------- 给他看：菜单栏、/天气 ----------------

        /// <summary>菜单栏那一项的标题：「天气 · 多云 -3°C」；没有天气是「天气」。</summary>
        public string MenuTitle()
        {
            var w = Current();
            if (w == null || string.IsNullOrWhiteSpace(w.Now)) return "天气";
            return "天气 · " + w.Now + (double.IsNaN(w.Temp) ? "" : " " + Math.Round(w.Temp).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "°C");
        }

        /// <summary>右下角一张天气卡（他点的，安静时也马上弹）：现在、快下雨、今天、明天；底下「刷新」。没设城市就提示去设。只在 UI 线程调。</summary>
        public void ShowCard()
        {
            var c = Cfg;
            var w = Current();
            string where = c.HasCity ? (string.IsNullOrWhiteSpace(c.City) ? "" : " · " + c.City.Split(" · ")[0]) : (w != null ? " · WeatherTalk 的" : "");
            CornerCards.Show(new CornerCard
            {
                Key = "weather",
                Head = "天气" + where,
                Direct = true,
                Body = () =>
                {
                    var panel = new System.Windows.Controls.StackPanel();
                    if (w == null)
                    {
                        panel.Children.Add(SettingsTheme.Body(c.HasCity ? "还没有查到天气（可能刚设置城市，或者没有联网）" : "还没有设置城市"));
                        if (!c.HasCity) panel.Children.Add(PaperCard.Small("设置 → 能力与安全 → 天气，搜索你的城市"));
                        return panel;
                    }
                    var lines = w.CardLines();
                    for (int i = 0; i < lines.Count; i++)
                    {
                        var t = i == 0 ? SettingsTheme.Body(lines[i]) : PaperCard.Small(lines[i], 12);
                        t.TextWrapping = System.Windows.TextWrapping.Wrap;
                        t.Margin = new System.Windows.Thickness(0, 0, 0, 3);
                        panel.Children.Add(t);
                    }
                    panel.Children.Add(PaperCard.Small($"{w.FetchedAt:HH:mm} 更新"));
                    return panel;
                },
                LinkText = c.HasCity ? "刷新" : "去设置城市",
                Link = c.HasCity
                    ? () => _ = Task.Run(async () => { await RefreshAsync("他点了刷新").ConfigureAwait(false); _host.MW.Dispatcher.Invoke(ShowCard); })
                    : () => MainPanel.OpenSettings(_host, LolisChat.Kernel.Settings.SettingsPages.Abilities, "天气"),
            });
        }

        // ---------------- 快下雨提醒 ----------------

        private void MaybeAlert(WeatherConfig c)
        {
            if (!c.RainAlert) return;
            var w = Current();
            var world = _k.World.Current;
            if (!world.InCharge || !_host.ModelReady || _k.Muse.RestingFor(Matter.Talk) != null || !world.MayStart || !world.CanSee) return;
            if (world.Activity == PetActivity.Sleeping) return;
            if (_rain.Check(w, _k.Clock.Now) is not int minutes) return;
            SpeakLog.Write($"天气：{minutes} 分钟后要下了，她提醒一句");
            var now = _k.Clock.Now;
            _k.Voice.Offer(new Utterance("快下雨提醒", async ct =>
            {
                if (Current() is not { } cur) return null;   // 分钟数按现在的算
                var r = await _k.Muse.AskAsync(new MuseRequest(AlertTag, RainWatch.Instruction(cur.RainInMinutes, cur)) { Shape = MuseShape.Line, RecentChat = 4, MaxTokens = 300, Matter = Matter.Talk }, ct).ConfigureAwait(false);
                if (!r.Ok) { SpeakLog.Write("快下雨提醒：没说成 " + r.Error); return null; }
                if (r.Silent) return null;
                return new SpokenLine(r.Text) { Mood = r.Mood, Tag = AlertTag, HistoryStub = "［系统·天气｜快下雨了，你提醒了他一句］", HistoryState = r.StateLine,
                    Settle = said => { if (said) _k.Journal.Add(JournalKinds.HerInitiative, Txt.Brief(r.Text, 80), new System.Collections.Generic.Dictionary<string, string> { ["why"] = "快下雨" }); } };
            })
            {
                Key = "weather:rain",
                Priority = VoicePriority.High,
                Expires = now.AddMinutes(Math.Min(20, Math.Max(1, minutes))),   // 雨下起来之后再提就晚了
                NeedsPresence = true,
                StillValid = () => Cfg.Enabled && Cfg.RainAlert && Current() is { WetNow: false, RainInMinutes: >= 0 },   // 已经下起来、预报撤了、提醒关了：不提
                Dropped = why => SpeakLog.Write("快下雨提醒：这次作罢（" + why + "）"),
            });
        }

        // ---------------- 缓存 ----------------

        private sealed class Cache
        {
            public DateTime FetchedAt { get; set; }
            public string Key { get; set; }
            public string City { get; set; }
            public string Raw { get; set; }
            public DateTime JournalDay { get; set; }
        }

        private void LoadCache()
        {
            // 缓存：读不到就当没有，下次查到了整份重写（不怕盖掉）
            var r = AtomicFile.ReadJson<Cache>(CachePath, KernelJson.Settings);
            if (r.Error != null) Log.Write($"天气：存着的读不出来（{r.State}）" + r.Error);
            var c = r.Value;
            if (c?.Raw == null) return;
            try
            {
                var w = OpenMeteo.ParseForecast(c.Raw, c.FetchedAt, c.City);
                if (w != null) lock (_sync) { _own = w; _ownKey = c.Key; }
                _journalDay = c.JournalDay;
            }
            catch (Exception ex) { Log.Write("天气：存着的读不出来 " + ex.Message); }
        }

        private void SaveCache(string raw, DateTime at, string key)
        {
            try { AtomicFile.Write(CachePath, JsonSerializer.Serialize(new Cache { FetchedAt = at, Key = key, City = Cfg.City, Raw = raw, JournalDay = _journalDay }, KernelJson.Settings)); }
            catch (Exception ex) { Log.Write("天气：没存上 " + ex.Message); }
        }

        public void Dispose() { }
    }
}
