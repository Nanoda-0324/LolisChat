#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    // 全放在实验室层：旅行还没单独做完，这张卡先不摆在设置里，照默认的跑
    [SettingsSection("travel", "她的生活", "旅行", Summary = "她旅行回来写一段游记，需要旅行 DLC。", Order = 5)]
    public sealed class TravelConfig
    {
        [Setting("回来写游记", Level = SettingLevel.Lab, Costs = true, Hint = "每趟消耗一次小请求")]
        public bool Notes { get; set; } = true;
        [Setting("出门不到多久不写", Unit = "分钟", Min = 0, Max = 600, Level = SettingLevel.Lab)]
        public int MinMinutes { get; set; } = 10;
        [Setting("每天最多写几篇", Unit = "篇", Min = 1, Max = 20, Level = SettingLevel.Lab)]
        public int DailyMax { get; set; } = 3;
        [Setting("写好后弹出卡片", Level = SettingLevel.Lab, Keywords = "写好了弹卡片")]
        public bool Card { get; set; } = true;
        [Setting("记进记忆", Level = SettingLevel.Lab, Hint = "以后聊天、写日记会提到")]
        public bool Remember { get; set; } = true;
    }

    /// <summary>一趟旅行（从事件簿的「旅行回来」那条读出来）。</summary>
    public sealed class TravelTrip
    {
        /// <summary>去哪；VPet 没给就是 null。</summary>
        public string? Destination { get; init; }
        /// <summary>回来的时间。</summary>
        public DateTime End { get; init; }
        public double Minutes { get; init; }
        public string? Region { get; init; }
        public string? Vehicle { get; init; }
        /// <summary>这一趟的结局叫什么（DLC 起的名字）。</summary>
        public string? Result { get; init; }
        /// <summary>路上碰到的事，一条一行；DLC 没报就是空的。</summary>
        public IReadOnlyList<string> Events { get; init; } = Array.Empty<string>();

        public DateTime Start => End.AddMinutes(-Minutes);

        /// <summary>从「旅行回来」那条事件读；不是这类事件返回 null。</summary>
        public static TravelTrip? From(JournalEntry? e)
        {
            if (e?.Kind != JournalKinds.TravelEnded) return null;
            double.TryParse(e.Get("minutes"), NumberStyles.Float, CultureInfo.InvariantCulture, out double m);
            string? where = e.Get("destination");
            return new TravelTrip
            {
                Destination = string.IsNullOrWhiteSpace(where) ? null : where!.Trim(), End = e.At, Minutes = Math.Max(0, m),
                Region = e.Get("region"), Vehicle = e.Get("vehicle"), Result = e.Get("result"),
                Events = e.Get("events")?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>(),
            };
        }
    }

    /// <summary>她写过的最近一篇游记（state\travel.json）：一天写了几篇、实况里提过没有。</summary>
    public sealed class TravelNoteState
    {
        public string Day { get; set; } = "";
        public int Today { get; set; }
        public string? Title { get; set; }
        public string? Text { get; set; }
        public DateTime At { get; set; }
        /// <summary>写好以后，实况里提过她了。</summary>
        public bool Told { get; set; }
    }

    /// <summary>
    /// 游记：她旅行回来，用这一趟的事（去哪、什么时候出的门、走了多久）当素材，用自己的口吻写一小段，配一个小标题。
    /// 存成 .md（研究笔记的文件夹里的「游记」子文件夹），回忆册「旅行」那栏、角落卡片、记忆都从这里来。纯逻辑。
    /// 旅途中遇到的事（DLC 的旅行日志）在「旅行回来」那条里带着，有就照着写，没有就不编。
    /// </summary>
    public static class TravelNote
    {
        /// <summary>走了多久：不到一个半小时写分钟，再长写小时。</summary>
        public static string Duration(double minutes) => minutes >= 90
            ? (minutes / 60).ToString("0.#", CultureInfo.InvariantCulture) + " 小时"
            : Math.Max(0, minutes).ToString("0", CultureInfo.InvariantCulture) + " 分钟";

        /// <summary>「去海边」；不知道去哪：「出门转了一圈」。</summary>
        public static string Where(TravelTrip t) => t.Destination == null ? "出门转了一圈" : "去" + t.Destination;

        /// <summary>这一趟值不值得写：开着、够久、今天还没写满。</summary>
        public static string? WhyNot(TravelConfig cfg, TravelTrip trip, TravelNoteState state, DateTime now)
        {
            if (!cfg.Notes) return "游记关着";
            if (trip.Minutes < cfg.MinMinutes) return $"只出去了 {Duration(trip.Minutes)}，不到 {cfg.MinMinutes} 分钟";
            if (state.Day == now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) && state.Today >= Math.Max(1, cfg.DailyMax)) return $"今天已经写了 {state.Today} 篇";
            return null;
        }

        private static string PartOfDay(DateTime t) => t.Hour switch
        {
            < 5 => "深夜",
            < 11 => "上午",
            < 13 => "中午",
            < 18 => "下午",
            _ => "晚上",
        };

        /// <summary>给灵感服务的指令：第一行标题，后面正文。</summary>
        public static string Instruction(TravelTrip t) =>
            (t.Destination == null ? "你刚出门旅行回来（去了哪没记下来）" : $"你刚从{t.Destination}旅行回来")
            + (t.Region != null && t.Region != t.Destination ? $"（在{t.Region}）" : "")
            + $"，{PartOfDay(t.Start)}出的门，走了 {Duration(t.Minutes)}" + (t.Vehicle == null ? "" : $"，坐的是{t.Vehicle}") + (t.Result == null ? "" : $"，这一趟的结局是「{t.Result}」") + "。用你自己的口吻写一小段游记给他看。"
            + "第一行写一个小标题，不超过 12 个字，不加书名号；第二行起写正文：三到五句，不超过 150 个字，" + (t.Destination == null ? "写" : "写那个地方大概的样子、") + "路上的心情，可以写想到了他。"
            + (t.Events.Count == 0 ? "路上具体遇到的事和人你没记下来，只写感受。"
                : "路上真的碰到了这些，只从里面挑一两件有意思的写，不用报数字：\n" + string.Join("\n", t.Events));

        /// <summary>灵感服务写回来的：第一行当标题（去掉 #、书名号、引号），后面当正文；只有一行就拿去哪当标题。</summary>
        public static (string title, string text) Parse(string reply, TravelTrip t)
        {
            var lines = (reply ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return (Where(t), "");
            string head = lines[0].TrimStart('#').Trim().Trim('《', '》', '「', '」', '“', '”', '"').Trim();
            if (head.StartsWith("标题", StringComparison.Ordinal)) head = head.Substring(2).TrimStart('：', ':', ' ').Trim();
            if (lines.Count == 1 || head.Length == 0 || head.Length > 20) return (Where(t), string.Join("\n", lines));
            return (head, string.Join("\n", lines.Skip(1)));
        }

        /// <summary>文件名：「游记_20261225_1135_海边的风.md」（时间是回来的时间，回忆册按它排）。</summary>
        public static string FileName(TravelTrip t, string title)
        {
            var bad = Path.GetInvalidFileNameChars();
            string safe = new string(title.Where(c => !bad.Contains(c) && !char.IsControl(c)).ToArray()).Trim().TrimEnd('.');
            if (safe.Length > 20) safe = safe.Substring(0, 20);
            if (safe.Length == 0) safe = "游记";
            return $"游记_{t.End.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}_{safe}.md";
        }

        /// <summary>旁注那一行：「12-25 11:35 回来 · 去海边 · 走了 1.6 小时」。</summary>
        public static string Meta(TravelTrip t) => $"{t.End.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)} 回来 · {Where(t)} · 走了 {Duration(t.Minutes)}";

        public static string Markdown(TravelTrip t, string title, string text) => $"# {title}\n\n{Meta(t)}\n\n{text.Trim()}\n";

        /// <summary>记成一条记忆：全文、摘要、主题。</summary>
        public static (string content, string summary, string topic) Memory(TravelTrip t, string title, string text) =>
            ($"{t.End.ToString("MM-dd", CultureInfo.InvariantCulture)} {Where(t)}旅行，走了 {Duration(t.Minutes)}，回来写了游记《{title}》：{Brief(text, 80)}",
             $"{Where(t)}旅行，写了游记《{title}》", "旅行");

        /// <summary>
        /// 写好以后三个小时里，实况里提她一句（提一次就算）：她自然地接上这个话头，不用特意汇报。
        /// </summary>
        public static string? Fragment(TravelNoteState? s, DateTime now)
        {
            if (s?.Title == null || s.Told || now - s.At > TimeSpan.FromHours(3) || now < s.At) return null;
            s.Told = true;
            return $"你 {s.At.ToString("HH:mm", CultureInfo.InvariantCulture)} 旅行回来，写了篇游记《{s.Title}》：{Brief(s.Text ?? "", 60)}（他问起或者聊到了就顺口提，不用特意汇报）";
        }

        private static string Brief(string text, int max)
        {
            string one = (text ?? "").Replace("\n", " ").Trim();
            return one.Length <= max ? one : one.Substring(0, max) + "…";
        }
    }
}
