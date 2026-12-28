#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Expression
{
    /// <summary>说明表里的一行（mod\lolischat\chatpics.json，写法见那份文件开头）。</summary>
    public sealed class ChatPicRow
    {
        public string Photo { get; set; } = "";
        public string Name { get; set; } = "";
        public string Use { get; set; } = "";
        public string Mood { get; set; } = "";
        public string Words { get; set; } = "";
        public string At { get; set; } = "";
        public string Days { get; set; } = "";
        public bool Skip { get; set; }
    }

    public sealed class ChatPicTable
    {
        public List<ChatPicRow> Pics { get; set; } = new List<ChatPicRow>();

        /// <summary>读不懂会抛 JsonException。</summary>
        public static ChatPicTable Parse(string json) => JsonSerializer.Deserialize<ChatPicTable>(json, JsonOptions.Config) ?? new ChatPicTable();
    }

    /// <summary>VPet 照片图库里解锁了的一张。Photo 是「相册包名/包里的路径」。</summary>
    public sealed record OpenPhoto(string Photo, string Name, IReadOnlyCollection<string> Tags);

    /// <summary>她能发的一张。</summary>
    public sealed record ChatPic(string Name, string Use, string Mood, IReadOnlyList<string> Words, (int from, int to)? Hours, (int from, int to)? Days, string Photo);

    /// <summary>她现在怎么样：挑哪些图看它。</summary>
    public enum PicMood { Fine, Low, Hurt, Asleep }

    /// <summary>
    /// 聊天里的表情图（纯逻辑）：解锁了的里头哪些能发、这一轮给她哪几张挑、什么时候给。图是 VPet 照片图库里的，
    /// 发不发、发哪张由她定；这里只按他说的话、她的心气、钟点挑出几张递过去，省得每轮都把一百多张念一遍。
    /// </summary>
    public static class ChatPics
    {
        /// <summary>一轮给她几张挑。</summary>
        public const int Offer = 8;
        /// <summary>其中最多几张是照着他说的事挑的。</summary>
        public const int OnTopic = 4;
        /// <summary>最近发过的这么多张先不给（解锁得少就少避几张）。</summary>
        public const int Avoid = 10;
        /// <summary>图库里标了这个的才算表情图。</summary>
        public const string Tag = "表情包";

        /// <summary>说到那件事才给；别的心情都能拿来凑数。</summary>
        public const string Topic = "topic", Plain = "any", Sleep = "sleep";

        /// <summary>表里能写的心情。</summary>
        public static readonly string[] Moods = { "happy", "love", "shy", "proud", "tease", "ask", "wow", "no", "sulk", "sad", "tired", Sleep, Topic, Plain };

        private static readonly (string tag, string mood)[] TagMoods =
        {
            ("开心", "happy"), ("悲伤", "sad"), ("生气", "sulk"), ("嫌弃", "no"), ("惊讶", "wow"), ("疑问", "ask"), ("休息", "tired"),
        };

        // ---------------- 哪些能发 ----------------

        /// <summary>解锁了的里头能发的：表里写了的照表，没写到、图库里标着「表情包」的（VPet 新出的、别的 mod 加的）用图库里的名字和标签。</summary>
        public static List<ChatPic> Usable(ChatPicTable table, IEnumerable<OpenPhoto> open)
        {
            var rows = new Dictionary<string, ChatPicRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in table.Pics) if (r != null) rows[Key(r.Photo)] = r;
            var taken = new HashSet<string>(table.Pics.Where(r => r is { Skip: false }).Select(r => r.Name));   // 表里的名字留给表里的，没解锁也一样
            var list = new List<ChatPic>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>();   // 表里两张重名的，只认前一张
            foreach (var p in open.OrderBy(p => p.Photo, StringComparer.Ordinal))
            {
                if (!seen.Add(Key(p.Photo))) continue;
                if (rows.TryGetValue(Key(p.Photo), out var r)) { if (!r.Skip && GoodName(r.Name) && names.Add(r.Name)) list.Add(new ChatPic(r.Name, r.Use, r.Mood, Split(r.Words), Span(r.At, '-', int.Parse), Span(r.Days, '~', DayOf), Key(p.Photo))); }
                else if (p.Tags.Contains(Tag) && GoodName(p.Name) && taken.Add(p.Name))
                {
                    var (tag, mood) = TagMoods.FirstOrDefault(t => p.Tags.Contains(t.tag));
                    list.Add(new ChatPic(p.Name, tag ?? "图库里新添的", mood ?? Plain, Array.Empty<string>(), null, null, Key(p.Photo)));
                }
            }
            return list;
        }

        /// <summary>聊天记录里写着的那张是图库里的哪张。后来改成不发的也认：发过的还照样显示。</summary>
        public static string? Photo(ChatPicTable table, IEnumerable<ChatPic> usable, string name)
        {
            if (usable.FirstOrDefault(p => p.Name == name) is { } pic) return pic.Photo;
            return table.Pics.FirstOrDefault(r => r is { Skip: true } && r.Name == name) is { } old ? Key(old.Photo) : null;
        }

        /// <summary>名字要写进实况、再从她的话里认回来：带括号、顿号的认不准，「他」会被换成称呼。</summary>
        public static bool GoodName(string name) => name.Length is > 0 and <= 12 && name.IndexOfAny("（）()[]［］【】、：:｜他\r\n".ToCharArray()) < 0 && name.Trim() == name;

        public static string Key(string photo) => photo.Replace('\\', '/').Trim('/');

        private static string[] Split(string words) => words.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        /// <summary>「22-6」「12-18~12-26」；空着、写坏了的当没写。</summary>
        private static (int, int)? Span(string text, char cut, Func<string, int> read)
        {
            var two = text.Split(cut);
            if (two.Length != 2) return null;
            try { return (read(two[0].Trim()), read(two[1].Trim())); }
            catch (Exception ex) when (ex is FormatException or OverflowException) { return null; }
        }

        private static int DayOf(string monthDay)
        {
            var d = DateTime.ParseExact("2024-" + monthDay, "yyyy-M-d", CultureInfo.InvariantCulture);
            return d.Month * 100 + d.Day;
        }

        /// <summary>在不在这一段里；跨过零点、跨过年底的也认。</summary>
        private static bool Within((int from, int to)? span, int at, bool toIncluded) =>
            span is not var (from, to) || (from <= to ? at >= from && (toIncluded ? at <= to : at < to) : at >= from || (toIncluded ? at <= to : at < to));

        // ---------------- 什么时候给、给哪几张 ----------------

        private static readonly Regex Wants = new Regex("(?:[发来换丢甩要给]|看看|想看)(?!了|过|的).{0,6}?表情(?!管理)|表情[包图](?:呢|有吗|有没有|来一[个张])|^来?斗图", RegexOptions.Compiled);
        /// <summary>同一小句里有这些，就是在说别的：不让她发、说以前那张、说别人、说他自己在弄。</summary>
        private static readonly Regex NotNow = new Regex("(?<!特)别(?!的)|不要|不用|不许|不准|不想|少发|刚才|刚刚|上次|那[个张]|这[个张]|(?<!其)他|她|同事|朋友|群里|(?<!给)我(?:在|正在|去|自己)?[发做存找画]", RegexOptions.Compiled);

        /// <summary>他就是要她发一张：「发个表情包」「来张表情」。提到表情包、不让她发的不算。</summary>
        public static bool Asked(string? his) => his != null && his.Split("，。！？；,.!?;\n".ToCharArray()).Any(s => Wants.IsMatch(s.Trim()) && !NotNow.IsMatch(s));

        /// <summary>最近发过的，新的在前；gap 是从上一张到现在她又说了几句（没发过就是很多句）。</summary>
        public static (List<string> recent, int gap) Sent(IReadOnlyList<Msg> history)
        {
            var recent = new List<string>();
            int gap = int.MaxValue, said = 0;
            for (int i = history.Count - 1; i >= 0 && recent.Count < Avoid; i--)
            {
                if (history[i] is not { Role: "assistant", HasToolCalls: false } m) continue;
                if (!string.IsNullOrEmpty(m.Pic)) { if (recent.Count == 0) gap = said; recent.Add(m.Pic); }
                said++;
            }
            return (recent, gap);
        }

        /// <param name="his">他这几句的原话；她自己开口的回合是 null。</param>
        /// <param name="asked">他开口要的：对得上的一张都没有，就从手上有的里随便拿几张（她低落、伤心着就不凑了）。</param>
        public static List<ChatPic> Choose(IReadOnlyList<ChatPic> usable, string? his, PicMood mood, DateTime now, IReadOnlyList<string> recent, Random rng, bool asked = false)
        {
            var skip = recent.Take(Math.Min(Avoid, usable.Count / 2)).ToHashSet();
            var fit = usable.Where(p => !skip.Contains(p.Name) && Within(p.Hours, now.Hour, false) && Within(p.Days, now.Month * 100 + now.Day, true) && Suits(p.Mood, mood)).OrderBy(_ => rng.Next()).ToList();
            var chosen = fit.Where(p => his != null && p.Words.Any(w => his.Contains(w, StringComparison.OrdinalIgnoreCase))).Take(OnTopic).ToList();
            // 剩下的每种心情轮着来一张，好让她有得挑
            var groups = fit.Where(p => p.Mood != Topic && !chosen.Contains(p)).GroupBy(p => p.Mood).Select(g => new Queue<ChatPic>(g)).OrderBy(_ => rng.Next()).ToList();
            while (chosen.Count < Offer && groups.Count > 0)
            {
                foreach (var g in groups) if (chosen.Count < Offer) chosen.Add(g.Dequeue());
                groups.RemoveAll(g => g.Count == 0);
            }
            if (asked && chosen.Count == 0 && mood is PicMood.Fine or PicMood.Asleep) chosen = usable.Where(p => !skip.Contains(p.Name) && p.Days == null).OrderBy(_ => rng.Next()).Take(Offer).ToList();
            return chosen;
        }

        private static bool Suits(string pic, PicMood mood) => mood switch
        {
            PicMood.Asleep => pic == Sleep,
            PicMood.Hurt => pic is "sad" or "sulk",
            PicMood.Low => pic is "sad" or "sulk" or "tired" or "no" or "ask",
            _ => true,
        };

        /// <summary>写进这一轮实况的那段。</summary>
        public static string Line(IReadOnlyList<ChatPic> pics, bool asked) =>
            (asked ? "他想看你发表情图：在整句话最后写 [发图：名字]，只能从这几张里选最合适的，括号里是说明、不用写：" : "这次可以顺手发一张表情图：想发就在整句话最后写 [发图：名字]，只能从这几张里选，括号里是说明、不用写，都不合适就不发：")
            + string.Join("、", pics.Select(p => p.Name + "（" + p.Use + "）"));

        /// <summary>他在桌面上跟她要，没开着聊天页。接在 <see cref="Line"/> 后面。</summary>
        public const string Elsewhere = "。图只在主面板的聊天页里看得到，他这会儿没开着，顺口告诉他去那儿看";

        /// <summary>他发来一张：告诉她这是图，接意思就行。</summary>
        public const string HeSent = "他发来的是一张表情图（括号里是图上的样子）：接图里的意思，不用念图名";

        /// <summary>他要，可是手上没有能发的。</summary>
        public const string None = "他想看你发表情图，可你手上这会儿没有能发的：表情图来自 VPet 的照片图库，多解锁几张才有";
    }
}
