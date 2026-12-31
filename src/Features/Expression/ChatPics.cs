#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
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
    public sealed record ChatPic(string Name, string Use, string Mood, IReadOnlyList<string> Words, (int from, int to)? Hours, (int from, int to)? Days, string Photo)
    {
        /// <summary>他自己加的（<see cref="MyPics"/>），不是图库里解锁的。</summary>
        public bool Mine { get; init; }
    }

    /// <summary>她现在怎么样：挑哪些图看它。Bright：VPet 的状态是开心；Unwell：心气还行，身子不舒服（饿着、病着）。</summary>
    public enum PicMood { Fine, Bright, Unwell, Low, Hurt, Asleep }

    /// <summary>
    /// 聊天里的表情图（纯逻辑）：解锁了的里头哪些能发、这一轮给她哪几张挑、什么时候给。图是 VPet 照片图库里的，加上他自己放的（<see cref="MyPics"/>），
    /// 发不发、发哪张由她定；这里只按他说的话、她的心气、钟点挑出几张递过去，省得每轮都把一百多张念一遍。
    /// </summary>
    public static class ChatPics
    {
        /// <summary>一轮给她几张挑。</summary>
        public const int Offer = 8;
        /// <summary>其中最多几张是照着他说的事挑的。</summary>
        public const int OnTopic = 4;
        /// <summary>他指名了心情时，最多几张是那种的；听出他的情绪时，最多几张配那个的。</summary>
        public const int OnNamed = 6, OnFeel = 3;
        /// <summary>最近发过的这么多张先不给（解锁得少就少避几张）。</summary>
        public const int Avoid = 10;
        /// <summary>图库里标了这个的才算表情图。</summary>
        public const string Tag = "表情包";

        /// <summary>欢快的：她高兴时多给，难受时不给。</summary>
        private static readonly string[] Cheerful = { "happy", "love", "proud" }, Laughing = { "happy", "proud", "tease" };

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
        public static bool GoodName(string name) => name.Length is > 0 and <= 12 && name.IndexOfAny(BadInName.ToCharArray()) < 0 && name.Trim() == name;
        public const string BadInName = "（）()[]［］【】、：:｜他\r\n";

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

        /// <summary>这个钟点、这一天能不能用这张。</summary>
        public static bool InTime(ChatPic p, DateTime now) => Within(p.Hours, now.Hour, false) && Within(p.Days, now.Month * 100 + now.Day, true);

        // ---------------- 什么时候给、给哪几张 ----------------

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

        /// <summary>心气还行时，再看 VPet 的状态档：饿着病着不笑嘻嘻的，开心时多笑笑。</summary>
        public static PicMood Feel(PicMood mood, string? mode) => mood != PicMood.Fine ? mood : mode switch { "PoorCondition" or "Ill" => PicMood.Unwell, "Happy" => PicMood.Bright, _ => mood };

        /// <summary>是不是欢快的那几种。</summary>
        public static bool Cheers(string mood) => Cheerful.Contains(mood);

        /// <summary>他这句说到了这张图的事。自己加的没写话题词，拿文件名当（一个字的不算，太容易碰上）。</summary>
        public static bool Hits(ChatPic p, string? his) => his != null && (p.Words.Any(w => his.Contains(w, StringComparison.OrdinalIgnoreCase)) || p.Mine && p.Name.Length > 1 && his.Contains(p.Name, StringComparison.OrdinalIgnoreCase));

        /// <summary>这句话有图可配：说到了哪张图的事，或者听得出情绪。说得长的不算，长了什么字都碰得上。</summary>
        public static bool Fits(IEnumerable<ChatPic> usable, string? his, PicCue cue) => cue.Felt.Count > 0 || his is { Length: <= PicCues.Brief } && usable.Any(p => Hits(p, his));

        /// <param name="his">他这几句的原话；她自己开口的回合是 null。</param>
        /// <param name="cue">从他话里听出来的（<see cref="PicCues.Read"/>）。他开口要、对得上的一张都没有，就从手上有的里随便拿几张（她低落、伤心着就不凑了）。</param>
        public static List<ChatPic> Choose(IReadOnlyList<ChatPic> usable, string? his, PicMood mood, DateTime now, IReadOnlyList<string> recent, Random rng, PicCue? cue = null)
        {
            cue ??= PicCue.None;
            var skip = recent.Take(Math.Min(Avoid, usable.Count / 2)).ToHashSet();
            var fit = usable.Where(p => !skip.Contains(p.Name) && InTime(p, now) && Suits(p.Mood, mood)).OrderBy(p => rng.NextDouble() * (p.Mine ? 0.5 : 1)).ToList();   // 他自己加的排前面些，别淹没在一百多张里
            var chosen = new List<ChatPic>();
            // 每种心情轮着来一张，一共添 most 张
            void Add(int most, Func<string, bool> which)
            {
                int full = Math.Min(Offer, chosen.Count + most);
                var groups = fit.Where(p => p.Mood != Topic && which(p.Mood) && !chosen.Contains(p)).GroupBy(p => p.Mood).Select(g => new Queue<ChatPic>(g))
                    .OrderBy(g => mood == PicMood.Bright && Cheers(g.Peek().Mood) ? 0 : 1).ThenBy(_ => rng.Next()).ToList();
                while (chosen.Count < full && groups.Count > 0)
                {
                    foreach (var g in groups) if (chosen.Count < full) chosen.Add(g.Dequeue());
                    groups.RemoveAll(g => g.Count == 0);
                }
            }
            Add(OnNamed, cue.Named.Contains);   // 指名要的在前，再是说到的事、配得上他情绪的，剩下的什么心情都有，好让她有得挑
            chosen.AddRange(fit.Where(p => Hits(p, his) && !chosen.Contains(p)).Take(Math.Min(OnTopic, Offer - chosen.Count)).ToList());
            Add(OnFeel, cue.Felt.Contains);
            Add(Offer, _ => true);
            if (cue.Asked && chosen.Count == 0 && mood is not (PicMood.Low or PicMood.Hurt)) chosen = usable.Where(p => !skip.Contains(p.Name) && p.Days == null && Suits(p.Mood, mood)).OrderBy(_ => rng.Next()).Take(Offer).ToList();
            return chosen;
        }

        private static bool Suits(string pic, PicMood mood) => mood switch
        {
            PicMood.Asleep => pic == Sleep,
            PicMood.Hurt => pic is "sad" or "sulk",
            PicMood.Unwell => !Laughing.Contains(pic),
            PicMood.Low => pic is "sad" or "sulk" or "tired" or "no" or "ask",
            _ => true,
        };

        /// <summary>写进这一轮实况的那段。</summary>
        public static string Line(IReadOnlyList<ChatPic> pics, bool asked) =>
            (asked ? "他想看你发表情图：在整句话最后写 [发图：名字]，只能从这几张里选最合适的，括号里是说明、不用写：" : "这次可以顺手发一张表情图：想发就在整句话最后写 [发图：名字]，只能从这几张里选，括号里是说明、不用写，都不合适就不发：")
            + string.Join("、", pics.Select(p => p.Name + "（" + p.Use + "）"));

        /// <summary>他在桌面上跟她要，没开着聊天页，桌面表情也没开。接在 <see cref="Line"/> 后面。</summary>
        public const string Elsewhere = "。图只在主面板的聊天页里看得到，他这会儿没开着，顺口告诉他去那儿看";

        /// <summary>他发来一张：告诉她这是图，接意思就行。</summary>
        public const string HeSent = "他发来的是一张表情图（括号里是图上的样子）：接图里的意思，不用念图名";

        /// <summary>他要，可是手上没有能发的。</summary>
        public const string None = "他想看你发表情图，可你手上这会儿没有能发的：表情图来自 VPet 的照片图库，多解锁几张才有，他也可以在设置「发表情」里自己加";
    }
}
