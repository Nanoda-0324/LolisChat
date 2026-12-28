#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Senses
{
    /// <summary>
    /// 天气的设置（settings.json 的「weather」节）。城市在设置页上搜（手搭的一块写 City / Lat / Lon），
    /// 没设城市就不查。
    /// </summary>
    [SettingsSection("weather", "能力与安全", "天气", Summary = "快下雨时提醒你，聊天时也会提到。只把城市的经纬度发给 open-meteo。", Order = 1.5)]
    public sealed class WeatherConfig
    {
        [Setting("天气", Hint = "在下面填了城市才查", Switch = true)]
        public bool Enabled { get; set; } = true;
        /// <summary>城市的显示名（「西湖区 · 浙江」），设置页搜城市时写。</summary>
        public string City { get; set; } = "";
        public double? Lat { get; set; }
        public double? Lon { get; set; }
        [Setting("快下雨时提醒你", Hint = "一场雨只说一次", Level = SettingLevel.Tune)]
        public bool RainAlert { get; set; } = true;
        [Setting("晨间小报带上今天的天气", Level = SettingLevel.Tune)]
        public bool Morning { get; set; } = true;
        [Setting("聊天时她知道天气", Hint = "不会带上城市名", Level = SettingLevel.Tune)]
        public bool InState { get; set; } = true;
        [Setting("多久查一次", Unit = "分钟", Level = SettingLevel.Lab, Min = 15, Max = 360)]
        public double RefreshMinutes { get; set; } = 30;

        public bool HasCity => Lat is double a && Lon is double b && !double.IsNaN(a) && !double.IsNaN(b) && Math.Abs(a) <= 90 && Math.Abs(b) <= 180;
    }

    /// <summary>搜城市搜到的一个地方。</summary>
    public sealed record CityHit(string Name, string Admin, string Country, double Lat, double Lon)
    {
        /// <summary>「西湖区 · 浙江 · 中国」（重复的、空的不写）。</summary>
        public string Label => string.Join(" · ", new[] { Name, Admin, Country }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
    }

    /// <summary>
    /// open-meteo（https://open-meteo.com，免费、不用密钥）：拼请求地址、解析回来的 JSON。不联网，联网在插件层。
    /// 天气代码是 WMO 的标准写法（0 晴、61 小雨、95 雷阵雨……）。
    /// </summary>
    public static class OpenMeteo
    {
        public static string ForecastUrl(double lat, double lon) =>
            "https://api.open-meteo.com/v1/forecast?latitude=" + F(lat) + "&longitude=" + F(lon)
            + "&current=temperature_2m,apparent_temperature,weather_code,is_day"
            + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max"
            + "&minutely_15=precipitation&forecast_minutely_15=16&timezone=auto&forecast_days=2";

        public static string GeocodeUrl(string name) =>
            "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString((name ?? "").Trim()) + "&count=8&language=zh&format=json";

        private static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>WMO 天气代码 → 中文。</summary>
        public static string Describe(int code) => code switch
        {
            0 => "晴",
            1 => "晴间多云",
            2 => "多云",
            3 => "阴",
            45 or 48 => "有雾",
            51 or 53 => "毛毛雨",
            55 => "毛毛雨（密）",
            56 or 57 => "冻毛毛雨",
            61 => "小雨",
            63 => "中雨",
            65 => "大雨",
            66 or 67 => "冻雨",
            71 => "小雪",
            73 => "中雪",
            75 => "大雪",
            77 => "米雪",
            80 => "小阵雨",
            81 => "阵雨",
            82 => "强阵雨",
            85 => "小阵雪",
            86 => "大阵雪",
            95 => "雷阵雨",
            96 or 99 => "雷阵雨带冰雹",
            _ => "",
        };

        /// <summary>这个代码算不算在下（毛毛雨、雨、雪、阵雨、雷雨都算；WMO 在 51~99 里只定义了这些）。</summary>
        public static bool IsWet(int code) => code >= 51 && code <= 99;

        /// <summary>
        /// 解析天气预报。现在的时间按那个地方自己的钟（JSON 里 current.time）算，「多少分钟后下雨」看接下来 3 小时每 15 分钟的降水（≥ 0.1 毫米算下）。
        /// 解析不了返回 null。fetchedAt 是查到的时刻（本机的钟）。
        /// </summary>
        public static WeatherInfo? ParseForecast(string json, DateTime fetchedAt, string city = "")
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("current", out var cur)) return null;
                int code = Int(cur, "weather_code");
                var daily = root.TryGetProperty("daily", out var d) ? d : default;
                double DayD(string k, int i) => daily.ValueKind == JsonValueKind.Object && daily.TryGetProperty(k, out var a) && a.GetArrayLength() > i && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : double.NaN;
                int DayI(string k, int i) { double v = DayD(k, i); return double.IsNaN(v) ? -1 : (int)Math.Round(v); }
                int rain = -1;
                if (cur.TryGetProperty("time", out var ct) && DateTime.TryParse(ct.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var localNow)
                    && root.TryGetProperty("minutely_15", out var m15) && m15.TryGetProperty("time", out var times) && m15.TryGetProperty("precipitation", out var pr))
                    rain = RainIn(localNow, times.EnumerateArray().Select(t => DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var x) ? x : DateTime.MinValue).ToList(),
                        pr.EnumerateArray().Select(p => p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0).ToList());
                int todayCode = DayI("weather_code", 0), tomorrowCode = DayI("weather_code", 1);
                return new WeatherInfo
                {
                    City = city ?? "",
                    Now = Describe(code),
                    WetNow = IsWet(code),
                    Temp = Num(cur, "temperature_2m"),
                    FeelsLike = Num(cur, "apparent_temperature"),
                    Today = todayCode >= 0 ? Describe(todayCode) : "",
                    TodayMax = DayD("temperature_2m_max", 0),
                    TodayMin = DayD("temperature_2m_min", 0),
                    PopToday = DayI("precipitation_probability_max", 0),
                    RainInMinutes = rain,
                    Tomorrow = tomorrowCode >= 0 ? Describe(tomorrowCode) : "",
                    TomorrowMax = DayD("temperature_2m_max", 1),
                    TomorrowMin = DayD("temperature_2m_min", 1),
                    FetchedAt = fetchedAt,
                };
            }
            catch (JsonException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        /// <summary>接下来 3 小时里第一段降水 ≥ 0.1 毫米的离现在几分钟（正在下就是 0）；不下返回 -1。</summary>
        public static int RainIn(DateTime now, IReadOnlyList<DateTime> times, IReadOnlyList<double> precip)
        {
            int n = Math.Min(times.Count, precip.Count);
            for (int i = 0; i < n; i++)
            {
                if (times[i] == DateTime.MinValue || times[i] < now.AddMinutes(-15)) continue;
                if (times[i] > now.AddHours(3)) break;
                if (precip[i] >= 0.1) return (int)Math.Max(0, Math.Round((times[i] - now).TotalMinutes));
            }
            return -1;
        }

        /// <summary>解析搜城市的结果；没有或解析不了返回空列表。</summary>
        public static List<CityHit> ParseGeocode(string json)
        {
            var list = new List<CityHit>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("results", out var rs) || rs.ValueKind != JsonValueKind.Array) return list;
                foreach (var r in rs.EnumerateArray())
                {
                    double lat = Num(r, "latitude"), lon = Num(r, "longitude");
                    if (double.IsNaN(lat) || double.IsNaN(lon)) continue;
                    list.Add(new CityHit(Str(r, "name"), Str(r, "admin1"), Str(r, "country"), lat, lon));
                }
            }
            catch (JsonException) { }
            return list;
        }

        private static double Num(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
        private static int Int(JsonElement e, string k) { double v = Num(e, k); return double.IsNaN(v) ? -1 : (int)Math.Round(v); }
        private static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    /// <summary>
    /// 快下雨提醒的规矩：一小时内要下、现在还没下，提一次；看到这场雨下起来了（或预报里没了）才算下一场。
    /// 另外两次提醒至少隔 3 小时（预报来回跳的时候别反复说）。线程：只在一个线程上调。
    /// </summary>
    public sealed class RainWatch
    {
        public const int WithinMinutes = 60;
        private bool _armed = true;
        private DateTime _last = DateTime.MinValue;

        /// <summary>这次要不要提：要提返回还有几分钟下；不提返回 null。</summary>
        public int? Check(WeatherInfo? w, DateTime now)
        {
            if (w == null) return null;
            // 正在下（这场雨来了）或者预报里没雨了：这一场算完，下一场还能提（两次之间照样至少隔 3 小时）
            if (w.WetNow || w.RainInMinutes < 0) { _armed = true; return null; }
            if (!_armed || w.RainInMinutes > WithinMinutes || Later.Within(_last, now, TimeSpan.FromHours(3))) return null;
            _armed = false;
            _last = now;
            return w.RainInMinutes;
        }

        /// <summary>让她提醒那一句的说明。</summary>
        public static string Instruction(int minutes, WeatherInfo w) =>
            $"看天气预报，{(minutes <= 10 ? "马上" : $"大约 {minutes} 分钟后")}要下{(w.Today.Contains("雪") || w.Now.Contains("雪") ? "雪" : "雨")}了（现在{w.Now}" + (double.IsNaN(w.Temp) ? "" : $"，{Math.Round(w.Temp)}°C") + "）。顺口提醒他一声，一到两句。";
    }
}
