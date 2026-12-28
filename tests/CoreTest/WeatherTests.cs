using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Expression;
using LolisChat.Features.Senses;

/// <summary>自己的天气：open-meteo 的地址和解析、几分钟后下雨、快下雨提醒、早上小报那行。</summary>
internal static partial class Program
{
    private static void WeatherTests()
    {
        Console.WriteLine("[天气] open-meteo 解析、几分钟后下雨、快下雨提醒、小报那行");
        var t0 = new DateTime(2026, 12, 16, 17, 0, 0);

        // 地址
        string url = OpenMeteo.ForecastUrl(30.2741, 120.1551);
        Check(url.StartsWith("https://api.open-meteo.com/v1/forecast?latitude=30.2741&longitude=120.1551") && url.Contains("minutely_15=precipitation") && url.Contains("timezone=auto"),
            "预报地址：经纬度用小数点（不跟系统语言走）、要 15 分钟降水、按当地时区");
        Check(OpenMeteo.GeocodeUrl(" 西湖区 ").Contains("name=%E8%A5%BF%E6%B9%96%E5%8C%BA") && OpenMeteo.GeocodeUrl("x").Contains("language=zh"), "搜城市：名字转码、要中文结果");

        // 解析预报（当地时间 17:00；17:30 开始有降水）
        string json = @"{""current"":{""time"":""2026-12-16T17:00"",""temperature_2m"":-9.4,""apparent_temperature"":-13.6,""weather_code"":3,""is_day"":0},
""daily"":{""time"":[""2026-12-16"",""2026-12-17""],""weather_code"":[3,73],""temperature_2m_max"":[-7.2,-9.0],""temperature_2m_min"":[-14.1,-16.3],""precipitation_probability_max"":[20,80]},
""minutely_15"":{""time"":[""2026-12-16T16:45"",""2026-12-16T17:00"",""2026-12-16T17:15"",""2026-12-16T17:30"",""2026-12-16T17:45""],""precipitation"":[0,0,0.05,0.3,0.6]}}";
        var w = OpenMeteo.ParseForecast(json, t0, "西湖区 · 浙江");
        Check(w != null && w.Now == "阴" && Math.Round(w.Temp) == -9 && Math.Round(w.FeelsLike) == -14 && !w.WetNow, "现在：阴 -9°C，体感 -14°C，没在下");
        Check(w.Today == "阴" && Math.Round(w.TodayMin) == -14 && Math.Round(w.TodayMax) == -7 && w.PopToday == 20 && w.Tomorrow == "中雪" && Math.Round(w.TomorrowMin) == -16, "今天、明天");
        Check(w.RainInMinutes == 30, "30 分钟后开始下（0.05 毫米不算，0.1 毫米起算）：" + w.RainInMinutes);
        Check(w.Fragment(t0) == "天气（他那儿）：阴 -9°C（体感 -14°C），大约 30 分钟后下雨，今天 -14~-7°C" && !w.Fragment(t0)!.Contains("西湖"), "实况那句不带城市名：" + w.Fragment(t0));
        Check(w.At(t0.AddMinutes(20)).RainInMinutes == 10 && w.At(t0.AddMinutes(45)).RainInMinutes == -1 && w.At(t0).RainInMinutes == 30, "过一会儿再看：几分钟后下按过去的时间扣，扣过头当不知道");
        Check(OpenMeteo.ParseForecast("{}", t0) == null && OpenMeteo.ParseForecast("不是 json", t0) == null, "解析不了返回 null");
        var dry = OpenMeteo.ParseForecast(@"{""current"":{""time"":""2026-12-16T17:00"",""temperature_2m"":5,""apparent_temperature"":4,""weather_code"":61}}", t0);
        Check(dry != null && dry.WetNow && dry.Now == "小雨" && dry.RainInMinutes == -1 && dry.Today == "" && double.IsNaN(dry.TodayMax), "只有 current 也能解析：正在下小雨");
        Check(OpenMeteo.RainIn(t0, new[] { t0.AddMinutes(-15), t0.AddHours(4) }, new[] { 1.0, 1.0 }) == 0 && OpenMeteo.RainIn(t0, new[] { t0.AddHours(4) }, new[] { 1.0 }) == -1,
            "正在下（上一刻有降水）算 0 分钟；3 小时以外的不算");
        Check(OpenMeteo.Describe(0) == "晴" && OpenMeteo.Describe(95) == "雷阵雨" && OpenMeteo.Describe(1234) == "" && OpenMeteo.IsWet(61) && OpenMeteo.IsWet(75) && !OpenMeteo.IsWet(3) && !OpenMeteo.IsWet(45),
            "天气代码：WMO 标准写法");

        // 搜城市
        var hits = OpenMeteo.ParseGeocode(@"{""results"":[{""name"":""西湖区"",""latitude"":30.3,""longitude"":120.1,""admin1"":""浙江"",""country"":""中国""},{""name"":""上海"",""latitude"":31.2,""longitude"":121.4,""admin1"":""上海"",""country"":""中国""},{""name"":""坏的""}]}");
        Check(hits.Count == 2 && hits[0].Label == "西湖区 · 浙江 · 中国" && hits[1].Label == "上海 · 中国", "搜城市：名字 · 省 · 国家（重复的不写，缺经纬度的跳过）");
        Check(OpenMeteo.ParseGeocode("{}").Count == 0 && OpenMeteo.ParseGeocode("坏").Count == 0, "没结果、解析不了：空列表");

        // 设置
        Check(!new WeatherConfig().HasCity && new WeatherConfig { Lat = 45.7, Lon = 126.6 }.HasCity && !new WeatherConfig { Lat = 145, Lon = 1 }.HasCity, "没设城市不查；经纬度越界不算");

        // 快下雨提醒
        var rw = new RainWatch();
        Check(rw.Check(w, t0) == 30, "一小时内要下：提一次");
        Check(rw.Check(w.At(t0.AddMinutes(10)), t0.AddMinutes(10)) == null, "同一场雨不再提");
        Check(rw.Check(dry, t0.AddMinutes(40)) == null, "下起来了：不提");
        var clear = w with { RainInMinutes = -1, WetNow = false };
        rw.Check(clear, t0.AddMinutes(90));
        Check(rw.Check(w with { FetchedAt = t0.AddHours(2) }, t0.AddHours(2)) == null, "雨停了又要下，但离上次不到 3 小时：先不提");
        Check(rw.Check(w with { FetchedAt = t0.AddHours(4) }, t0.AddHours(4)) == 30, "过了 3 小时的下一场：再提");
        var rw2 = new RainWatch();
        Check(rw2.Check(w with { RainInMinutes = 90 }, t0) == null && rw2.Check(null, t0) == null, "一小时以外、没数据：不提");
        Check(RainWatch.Instruction(30, w).Contains("30 分钟后") && RainWatch.Instruction(5, w).Contains("马上") && RainWatch.Instruction(30, w with { Today = "中雪" }).Contains("下雪"), "提醒那句的说明");

        // 天气卡片（菜单栏「天气」、/天气）
        var card = w.CardLines();
        Check(card.Count == 4 && card[0] == "现在 阴 -9°C，体感 -14°C" && card[1] == "大约 30 分钟后下雨" && card[2].StartsWith("今天 阴") && card[3] == "明天 中雪 -16~-9°C",
            "卡片：现在、快下雨、今天、明天：" + string.Join(" | ", card));
        Check(dry.CardLines().Single() == "现在 小雨 5°C", "只有现在的数据：一行（正在下就不说「几分钟后下」）");
        Check(LolisChat.Features.Abilities.SlashConfig.Default().Match("/天气")?.Plan()[0].Action == "weather", "内置指令 /天气");

        // 她的一天：每天记一条天气
        var items = DayTimeline.Build(new[] { new LolisChat.Kernel.Journal.JournalEntry { At = t0, Kind = LolisChat.Kernel.Journal.JournalKinds.Weather, Text = "天气 · 阴 -14~-7°C" } });
        Check(items.Count == 1 && items[0].Kind == DayKind.Life && items[0].Text == "天气 · 阴 -14~-7°C", "「她的一天」认那天的天气");

        // 早上的小报
        Check(w.TodayLine() == "今天 阴 -14~-7°C" && (w with { PopToday = 80 }).TodayLine() == "今天 阴 -14~-7°C，降水概率 80%" && new WeatherInfo().TodayLine() == null, "小报那行：今天的天气，降水概率高才写");
        var m = new MorningInput { Weather = "今天 阴 -14~-7°C", PlanToday = new List<string> { "读书" } };
        Check(MorningReport.Sky(m) == "阴 -14~-7°C" && MorningReport.Sky(new MorningInput { Weather = "今天 小雪 -9~-2°C，降水概率 80%" }) == "小雪 -9~-2°C，降水 80%" && MorningReport.Facts(m).Contains("今天 阴") && MorningReport.Sky(new MorningInput()) == null, "小报带上天气，她写早安时也看得到");
    }
}
