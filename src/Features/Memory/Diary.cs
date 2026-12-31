using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LolisChat.Core;

namespace LolisChat.Features.Memory
{
    /// <summary>
    /// 日记：把某一天的对话浓缩成两三行，记成一条常用记忆（最近 3 篇常驻摘要，更早的进档案）。
    /// 纯逻辑：挑哪天要写、把那天的对话整理成材料、拼请求、解析回复。真正发请求由插件层做。
    /// </summary>
    public static class Diary
    {
        public const int MinLines = 4;
        public const int MaxChars = 7000;

        /// <summary>今天之前、最近 lookback 天里，有对话但还没写日记的那些天（从早到晚）。</summary>
        public static List<DateTime> PendingDays(IReadOnlyList<Msg> history, Func<DateTime, bool> hasDiary, DateTime now, int lookback = 3)
        {
            var days = new List<DateTime>();
            for (int i = lookback; i >= 1; i--)
            {
                var d = now.Date.AddDays(-i);
                if (hasDiary(d)) continue;
                if (Transcript(history, d).Count >= MinLines) days.Add(d);
            }
            return days;
        }

        /// <summary>那天的对话：他说的、她说的（写日记的是她，她自己写成「我」；去掉实况行；系统发起的轮只留一个标记；工具过程不要）。</summary>
        public static List<string> Transcript(IReadOnlyList<Msg> history, DateTime day)
        {
            var lines = new List<string>();
            bool mutter = false;
            foreach (var m in history)
            {
                if (m == null || m.At.Date != day.Date || string.IsNullOrWhiteSpace(m.Content)) continue;
                if (m.Role == "user")
                {
                    string t = ChatLog.StripState(m.Content);
                    mutter = t.StartsWith("［系统·自言自语");
                    if (mutter) continue;
                    if (t.StartsWith("［系统·搭话机会")) lines.Add($"{m.At:HH:mm} （系统：你刚干完活）" + Txt.Brief(t.Substring(t.IndexOf('］') + 1), 300));
                    else if (ChatLog.IsSystem(t)) lines.Add($"{m.At:HH:mm} （系统：你自己开口的时机）");
                    else lines.Add($"{m.At:HH:mm} 他：{Txt.Brief(HisPic.Told(t), 300)}");
                }
                else if (m.Role == "assistant")
                {
                    lines.Add($"{m.At:HH:mm} 我{(mutter ? "（自己嘀咕）" : "")}：{Txt.Brief(m.Content, 300)}");
                    mutter = false;
                }
            }
            return lines;
        }

        /// <summary>写日记的说明。</summary>
        /// <param name="ours">顺带留意只有他们俩懂的话（「和你的默契」开着时）。</param>
        public static string Instruction(bool ours) => Rules + (ours ? OursRule + Format[..^1] + OursFormat : Format);

        private const string OursRule = @"- ours：那天冒出来的、只有你们俩懂的话或玩笑，最多一条；大多数日子没有，没有就填 null，平常话不算。
  say 从对话里原样抄那几个字（3 到 12 个字，抄的字里不带引号），mean 用 20 字以内写它是什么意思、怎么来的。
";
        private const string OursFormat = @",""ours"":{""say"":""……"",""mean"":""……""}}";

        private const string Rules =
@"

【这一次】你在写日记，不是在对他说话。下面是你和他某一天的对话记录，只写里面真有的事：
- diary：两三句，不超过 120 字，中间不换行；第一人称「我」，称他「他」。写那天真正值得记的：他在忙什么、在意什么、情绪如何，你们之间有意思的事或说定的事。技术细节、路径、配置不写，不写流水账。
- summary：20 字以内的摘要。
- loops：他自己的事里，那天随口提到、过几天值得问一句的（他要去做、在等结果、打算弄完的），最多 2 件，没有就填 []。你想要的、你跟他讨过的不算。
  what 用一句话写清是什么事（15 字内），ask 是哪天问（MM-dd，那天之后 1~7 天）。
";
        private const string Format = @"只输出一个 JSON 对象，不加解释、不加代码块：{""diary"":""……"",""summary"":""……"",""loops"":[{""what"":""……"",""ask"":""MM-dd""}]}";

        /// <summary>回复里的那段 JSON；读不出来是 null。ours 抄的是原话，常带着没转义的引号：因为它读不出来时，去掉它再读一次，日记和惦记的事不受连累。</summary>
        public static JsonNode Read(string reply)
        {
            string text = reply ?? "";
            int a = text.IndexOf('{'), z = text.LastIndexOf('}');
            if (a < 0 || z <= a) return null;
            string json = text.Substring(a, z - a + 1);
            try { return JsonNode.Parse(json); } catch (JsonException) { }
            int ours = json.LastIndexOf(",\"ours\"", StringComparison.Ordinal);
            if (ours < 0) return null;
            try { return JsonNode.Parse(json.Substring(0, ours) + "}"); } catch (JsonException) { return null; }
        }

        /// <summary>回复里那句只有他们俩懂的话；没有是 null。</summary>
        public static (string say, string mean)? Ours(string reply)
        {
            try
            {
                var o = Read(reply)?["ours"] as JsonObject;
                string say = o?["say"]?.GetValue<string>()?.Trim(), mean = o?["mean"]?.GetValue<string>()?.Trim();
                return string.IsNullOrEmpty(say) || string.IsNullOrEmpty(mean) ? null : (say, mean);
            }
            catch (InvalidOperationException) { return null; }
        }

        /// <param name="known">已经记着、或者这几天聊到过的事：不让她换个说法又列一遍。没有就一个字不多。</param>
        public static string Material(DateTime day, List<string> transcript, IReadOnlyList<string> known = null)
        {
            var sb = new StringBuilder($"{day:yyyy-MM-dd}（{Txt.WeekDay(day)}）的对话：\n");
            // 太长就留后面（一天里越晚的越像当天的结论）
            var tail = new List<string>();
            int n = 0;
            for (int i = transcript.Count - 1; i >= 0 && n < MaxChars; i--) { tail.Insert(0, transcript[i]); n += transcript[i].Length; }
            if (tail.Count < transcript.Count) sb.AppendLine($"（前面 {transcript.Count - tail.Count} 句省略）");
            foreach (var l in tail) sb.AppendLine(l);
            if (known?.Count > 0) sb.AppendLine("（对话到这里。这些事你已经记着，或者已经问过他了，换个说法也不要再写进 loops：" + string.Join("；", known) + "）");
            return sb.ToString();
        }

        /// <summary>解析回复；解析不出就把整段当日记、自动截摘要。</summary>
        public static (string diary, string summary) Parse(string reply, DateTime day)
        {
            string text = (reply ?? "").Trim();
            if (Read(text) is { } o)
            {
                try
                {
                    string d = o["diary"]?.GetValue<string>()?.Trim();
                    string s = o["summary"]?.GetValue<string>()?.Trim();
                    if (!string.IsNullOrEmpty(d)) return ($"{day:MM-dd} 日记：{d}", string.IsNullOrEmpty(s) ? MemoryStore.AutoSummary(d, 24) : s);
                }
                catch { }
            }
            return string.IsNullOrEmpty(text) ? (null, null) : ($"{day:MM-dd} 日记：{text}", MemoryStore.AutoSummary(text, 24));
        }
    }
}
