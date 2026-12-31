#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Bond
{
    /// <summary>包里写的一个日子：那天白送哪几件。Name 是 null：用她本来就会过的那个（Id 对得上）。</summary>
    /// <param name="On">公历哪天（<see cref="PackDate.Parse"/>）；Name 是 null 时也是 null。</param>
    /// <param name="Hint">她写祝贺时给她看的一句说明：这天是做什么的。</param>
    public sealed record PackDay(string Id, string? Name, Func<int, DateTime?>? On, string Hint);

    /// <summary>读出来的一个内容包。Problems 是说给做包的人看的：哪一件没用上、为什么。</summary>
    public sealed record LookPack(string Id, string Name, string Author, IReadOnlyList<LookItem> Looks, IReadOnlyList<PackDay> Days, IReadOnlyList<string> Knowledge, IReadOnlyList<string> Problems);

    /// <summary>读包时要问外面的事。</summary>
    /// <param name="Size">包文件夹里这个文件多大（字节）；没有是 null。</param>
    /// <param name="KnownDay">她本来就会过的日子（xmas、spring……）。</param>
    public sealed record PackWorld(Func<string, long?> Size, Func<string, bool> KnownDay);

    /// <summary>
    /// 内容包（一个文件夹：pack.json 加几张小图）怎么读。只有数据：样子、日子、资料；没有代码，没有她固定说的话，给不了星糖。
    /// 写错的那一件跳过，记一条看得懂的问题，别的照用；整个文件读不了抛 <see cref="FormatException"/>。纯逻辑，图画成什么样归插件层。
    /// 我们自己的样子也是这么一份（mod/lolischat），多认一样「第几枚贴纸」。写法见 docs/改装指南.md。
    /// </summary>
    public static partial class LookPacks
    {
        /// <summary>写法的版本：以后改了不兼容的地方才加一，旧的照样认。</summary>
        public const int Format = 1;
        public const int MaxLooks = 60, MaxDays = 20, MaxFiles = 10, MaxPrice = 200;
        public const long MaxArtBytes = 256 * 1024, MaxTextBytes = 200 * 1024;
        /// <summary>字的颜色：边没写时把底往它那边挪一点。</summary>
        private static readonly LookColor Night = new LookColor(0x2E, 0x32, 0x38);
        private const int NameLength = 6, AboutLength = 24, HintLength = 60;

        private static readonly JsonDocumentOptions Loose = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 16 };

        public static LookPack Read(string json, PackWorld world, bool ours = false)
        {
            JsonObject root;
            try { root = JsonNode.Parse(json, null, Loose) as JsonObject ?? throw new FormatException("最外面要是一对大括号"); _ = root.Count; }
            catch (JsonException ex) { throw new FormatException($"第 {ex.LineNumber + 1} 行附近格式有误，请检查是否缺少逗号、引号或括号"); }
            catch (ArgumentException) { throw new FormatException("有重复的名字"); }

            string id = Text(root, "id") ?? "";
            if (!Regex.IsMatch(id, "^[a-z0-9_-]{2,32}$")) throw new FormatException("必须写 id：2～32 个小写字母、数字、横线，发布以后不要改");
            if (root.TryGetPropertyValue("format", out var version))
            {
                if (version is not JsonValue v || !v.TryGetValue<int>(out int f) || f < 1)
                    throw new FormatException("format 要写正整数，当前版本是 1");
                if (f > Format) throw new FormatException("这个内容包的格式比当前的 LolisChat 新，请先更新 LolisChat");
            }
            var problems = new List<string>();
            var looks = new List<LookItem>();
            var days = new List<PackDay>();
            string Full(string own) => ours ? own : id + "/" + own;

            foreach (var (o, label) in Rows(root, "looks", MaxLooks, problems))
                Try(label, problems, () =>
                {
                    var look = Look(o, world, ours, Full, m => problems.Add($"{label}：{m}")) with { Pack = ours ? "" : id };
                    if (looks.Any(l => l.Id == look.Id)) throw new FormatException("id 和前面的重复");
                    looks.Add(look);
                });

            foreach (var (o, label) in Rows(root, "days", MaxDays, problems))
                Try(label, problems, () =>
                {
                    string own = Need(o, "id");
                    bool known = world.KnownDay(own);
                    if (!known && days.Any(d => d.Id == Full(own))) throw new FormatException($"日期 id「{own}」和前面的重复");
                    if (!known && Text(o, "name") == null) throw new FormatException("无法识别这个日子。要新加一个，请写上 name、on、hint");
                    var day = known ? new PackDay(own, null, null, "") : new PackDay(Full(own), Short(Need(o, "name"), 8, "name"), PackDate.Parse(Need(o, "on")), Line(Text(o, "hint") ?? "", HintLength));
                    int from = Number(o, "from") is double y ? (int)y : 0;
                    foreach (string gift in Strings(o, "gifts"))
                    {
                        int at = looks.FindIndex(l => l.Id == Full(gift));
                        if (at < 0) { problems.Add($"{label}：没有「{gift}」这一件，无法赠送"); continue; }
                        if (looks[at].At > 0) { problems.Add($"{label}：「{gift}」是攒贴纸解锁的，不当节日专属"); continue; }
                        var item = looks[at];
                        int first = Math.Max(item.First, from);
                        if (item.First > 0 && from > 0 && item.First != from)
                            problems.Add($"{label}：「{gift}」的 from 不一致，同一件共用起始年，按较晚的 {first} 年算");
                        looks[at] = item with { Days = item.Days.Append(day.Id).ToArray(), First = first };
                    }
                    if (!known) days.Add(day);
                });

            // 没写价钱的：节日专属过了再换，贵一点
            looks = looks.Select(l => l.Price >= 0 ? l : l with { Price = Math.Min(MaxPrice, Looks.PriceOf(l.Kind) + (l.Days.Length > 0 ? 20 : 0)) }).ToList();

            var files = new List<string>();
            foreach (string file in Strings(root, "knowledge").Take(MaxFiles))
                Try($"资料「{file}」", problems, () => { File(file, world, MaxTextBytes, ".txt", ".md"); files.Add(file); });
            return new LookPack(id, Line(Text(root, "name") ?? id, 20), Line(Text(root, "author") ?? "", 20), looks, days, files, problems);
        }

        // ---------------- 一件 ----------------

        private static LookItem Look(JsonObject o, PackWorld world, bool ours, Func<string, string> full, Action<string> note)
        {
            string own = Need(o, "id");
            if (!Regex.IsMatch(own, @"^[\p{L}\p{N}_-]{1,32}$")) throw new FormatException("id 只能有字母、汉字、数字、横线，最多 32 个");
            string word = Need(o, "kind");
            var kind = word switch
            {
                "bubble" => LookKind.Bubble, "pat" => LookKind.Pat, "paper" => LookKind.Paper, "chat" => LookKind.Chat, "panel" => LookKind.Panel,
                _ => throw new FormatException($"无法识别 kind 的值「{word}」，只能填 bubble、pat、paper、chat、panel"),
            };
            string name = Short(Need(o, "name"), NameLength, "name");
            string about = Line(Text(o, "about") ?? "", AboutLength);
            int at = 0;
            if (Number(o, "at") is double n)
            {
                if (ours) at = (int)n; else note("at（第几枚贴纸）只有自带的内容包能写，已忽略");
            }
            int price = -1;
            if (Number(o, "price") is double p)
            {
                price = (int)Math.Clamp(p, 0, MaxPrice);
                if (p != price) note($"price 只能是 0～{MaxPrice}，按 {price} 算");
            }
            var look = new LookItem(full(own), at, kind, name, about) { Price = at > 0 ? 0 : price };
            return kind == LookKind.Pat ? Pat(look, o, world, note) : look with { Dress = Dress(o, kind, world, note) };
        }

        /// <summary>摸头特效：冒哪几种图案、怎么走、多大，「摸摸头 ×N」那行字配什么图、什么颜色。</summary>
        private static LookItem Pat(LookItem look, JsonObject o, PackWorld world, Action<string> note)
        {
            double asked = Number(o, "size") ?? 1, size = Math.Clamp(asked, 0.5, 1.5);
            if (size != asked) note($"size 只能是 0.5～1.5，按 {size} 算");
            LookColor? word = Color(o, "word") is { } c ? c.AsInk(LookColor.White) : null;   // 字外面是一圈白光
            if (word != Color(o, "word")) note($"word 太淡，看不清，调深成 {word}");
            var art = Art(o, world);
            return look with { Art = art, Bursts = Bursts(o), Size = size, Word = word, Sign = Text(o, "sign") is string file ? Picture(file, world) : art[0].File };
        }

        /// <summary>摸头冒的往上飘（rise，不写就是）还是喷出来再落下（burst）。</summary>
        private static bool Bursts(JsonObject o) => (Text(o, "move") ?? "rise") switch
        {
            "rise" => false, "burst" => true,
            var other => throw new FormatException($"无法识别 move 的值「{other}」，只能填 rise（向上飘，默认）或 burst（从头顶两侧喷出再落下）"),
        };

        private static LookArt[] Art(JsonObject o, PackWorld world)
        {
            if (o["art"] is not JsonArray { Count: > 0 and <= 6 } list) throw new FormatException("art 要写 1～6 张图：[{ \"file\": \"art/note.svg\" }]");
            return list.Select(x =>
            {
                var one = x as JsonObject ?? throw new FormatException("art 里每一项写成 { \"file\": \"…\" }");
                return new LookArt(Picture(Need(one, "file"), world), Math.Clamp(Number(one, "share") ?? 1, 0.01, 100));
            }).ToArray();
        }

        private static LookDress Dress(JsonObject o, LookKind kind, PackWorld world, Action<string> note)
        {
            LookColor Color(string key) => LookPacks.Color(o, key) ?? throw new FormatException($"缺少 {key}");
            LookColor? Maybe(string key) => LookPacks.Color(o, key);
            LookColor Paper(string key, LookColor c)
            {
                var lit = c.AsPaper(kind == LookKind.Panel ? LookColor.PanelLight : LookColor.LightEnough);
                if (lit != c) note($"{key} 太深，上面的字看不清，调淡成 {lit}");
                return lit;
            }
            var fill = Paper("fill", Color("fill"));
            string pattern = Text(o, "pattern") ?? "";
            if (pattern is not ("" or "grid" or "lines" or "dots")) throw new FormatException($"无法识别 pattern 的值「{pattern}」，只能填 grid、lines、dots");
            return new LookDress(fill, Color("edge"))
            {
                Title = kind == LookKind.Bubble ? (Maybe("title") ?? LookColor.Black).AsInk(fill) : null,
                Hers = kind == LookKind.Chat ? Talk(fill, Color("edge"), "") : null,
                His = kind == LookKind.Chat ? His() : null,
                Cap = kind == LookKind.Chat ? Icon("cap") : null, Hang = kind == LookKind.Chat ? Icon("hang") : null,
                Side = kind == LookKind.Panel ? Maybe("side") is { } side ? Paper("side", side) : fill.Toward(Color("edge"), 0.3).AsPaper(LookColor.PanelLight) : null,
                Edge2 = Maybe("edge2"),
                Pattern = pattern,
                Ink = pattern.Length > 0 ? Paper("ink", Maybe("ink") ?? Color("edge").Toward(fill, 0.7)) : null,
                Mark = Icon("mark"),
                Accent = kind == LookKind.Panel ? Button() : null,
                Tile = kind == LookKind.Panel ? Sheet("tile") : null, Trim = kind == LookKind.Panel ? Sheet("trim") : null,
                Bead = kind == LookKind.Panel ? Icon("bead") : null, Scene = kind == LookKind.Panel ? Icon("scene") : null,
                Fall = kind == LookKind.Panel ? Strings(o, "fall").Take(FallPlan.MaxKinds).Select(f => File(f, world, MaxArtBytes, ".svg")).ToArray() : Array.Empty<string>(),
                Live = kind == LookKind.Panel ? Live(o, world, note) : null,
            };

            // 对话框的一边：他那边的键后面都带 Mine。边没写就把底压深一点
            LookTalk Talk(LookColor paper, LookColor edge, string who) =>
                new LookTalk(paper, edge) { Stitch = Maybe("stitch" + who), Tile = Sheet("tile" + who), Top = Sheet("top" + who), Bottom = Sheet("bottom" + who), Mark = Icon("mark" + who) };
            LookTalk His()
            {
                var paper = Paper("mine", Maybe("mine") ?? fill);
                return Talk(paper, Maybe("edgeMine") ?? paper.Toward(Night, 0.06), "Mine");
            }

            // 强调色上要写小号的白字：太淡的换成同一个色相的深色
            LookColor Button()
            {
                if (Maybe("accent") is not { } own) return Color("edge").Deep();
                if (LookColor.Contrast(own, LookColor.White) >= LookColor.OnButton) return own;
                var deep = own.Deep();
                note($"accent 太淡，上面的白字看不清，调深成 {deep}");
                return deep;
            }
            // 要接起来铺的，大小照 viewBox：只收 svg
            string? Sheet(string key) => Text(o, key) is string file ? File(file, world, MaxArtBytes, ".svg") : null;
            string? Icon(string key) => Text(o, key) is string file ? Picture(file, world) : null;
        }

        // ---------------- 文件 ----------------

        private static string Picture(string file, PackWorld world) => File(file, world, MaxArtBytes, ".svg", ".png");

        /// <summary>包文件夹里的一个文件：不准跑到外面去，不准太大。</summary>
        private static string File(string file, PackWorld world, long max, params string[] ends)
        {
            string f = file.Replace('\\', '/').Trim();
            if (f.StartsWith("/") || f.Contains(':') || f.Split('/').Any(p => p is "" or "." or "..")) throw new FormatException($"「{file}」要写成包文件夹里面的路径，比如 art/star.svg");
            if (!ends.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))) throw new FormatException($"「{file}」要是 {string.Join(" 或 ", ends)}");
            long size = world.Size(f) ?? throw new FormatException($"没找到「{file}」");
            return size <= max ? f : throw new FormatException($"「{file}」太大（{size / 1024} KB），最多 {max / 1024} KB");
        }

        // ---------------- 取值 ----------------

        private static IEnumerable<(JsonObject o, string label)> Rows(JsonObject root, string key, int max, List<string> problems)
        {
            if (root[key] is null) yield break;
            if (root[key] is not JsonArray list) { problems.Add($"{key} 要写成一对方括号"); yield break; }
            if (list.Count > max) problems.Add($"{key} 最多 {max} 个，超出的部分没有读取");
            for (int i = 0; i < Math.Min(list.Count, max); i++)
            {
                string where = (key == "looks" ? "第 " : "days 第 ") + (i + 1) + " 件";
                if (list[i] is not JsonObject o) { problems.Add($"{where}：要写成一对大括号"); continue; }
                string? name = null;
                try { name = Text(o, "name") ?? Text(o, "id"); } catch (Exception) { }
                yield return (o, name == null ? where : $"「{Line(name, 12)}」");
            }
        }

        private static void Try(string label, List<string> problems, Action read)
        {
            try { read(); }
            catch (FormatException ex) { problems.Add($"{label}没有生效：{ex.Message}"); }
            catch (ArgumentException) { problems.Add($"{label}没有生效：有重复的名字"); }
        }

        private static string? Text(JsonObject o, string key) =>
            o[key] is not JsonNode n ? null : n is JsonValue v && v.TryGetValue(out string? s) ? (s!.Trim() is { Length: > 0 } t ? t : null) : throw new FormatException($"{key} 要写成带引号的字");

        private static string Need(JsonObject o, string key) => Text(o, key) ?? throw new FormatException($"缺少 {key}");

        private static LookColor? Color(JsonObject o, string key) =>
            Text(o, key) is not string text ? null : LookColor.Parse(text) ?? throw new FormatException($"{key} 要写成 #RRGGBB");

        private static double? Number(JsonObject o, string key) =>
            o[key] is not JsonNode n ? null : n is JsonValue v && v.TryGetValue(out double d) ? d : throw new FormatException($"{key} 要写成数字，不带引号");

        private static IReadOnlyList<string> Strings(JsonObject o, string key)
        {
            if (o[key] is not JsonNode n) return Array.Empty<string>();
            if (n is not JsonArray list || list.Any(x => x is not JsonValue v || !v.TryGetValue(out string? _))) throw new FormatException($"{key} 要写成 [\"…\", \"…\"]");
            return list.Select(x => x!.GetValue<string>().Trim()).Where(x => x.Length > 0).ToList();
        }

        /// <summary>名字：太长放不下，不替他截。</summary>
        private static string Short(string text, int max, string key)
        {
            string t = Line(text, 200);
            return t.Length > max ? throw new FormatException($"{key} 最多 {max} 个字") : t.IndexOfAny(new[] { '[', ']', '［', '］', '【', '】', '「', '」', '<', '>' }) >= 0 ? throw new FormatException($"{key} 里不能用括号") : t;
        }

        /// <summary>压成一行，太长的截掉。</summary>
        private static string Line(string text, int max)
        {
            string t = Regex.Replace(new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()), @"\s+", " ").Trim();
            return t.Length <= max ? t : t[..max];
        }
    }

    /// <summary>包里的日子怎么写：「10-24」「农历 08-15」「11月第4个周四」。</summary>
    public static class PackDate
    {
        public static Func<int, DateTime?> Parse(string text)
        {
            string t = Regex.Replace(text, @"\s+", "");
            if (Regex.Match(t, @"^(农历)?([0-9]{1,2})(?:-|月)([0-9]{1,2})日?$") is { Success: true } m)
            {
                bool lunar = m.Groups[1].Success;
                int month = int.Parse(m.Groups[2].Value), day = int.Parse(m.Groups[3].Value);
                if (month is >= 1 and <= 12 && day >= 1 && day <= (lunar ? 30 : DateTime.DaysInMonth(2024, month)))
                    return lunar ? y => LunarIn(y, month, day) : y => day <= DateTime.DaysInMonth(y, month) ? new DateTime(y, month, day) : null;
            }
            if (Regex.Match(t, @"^([0-9]{1,2})月第([1-4一二三四])个(?:周|星期)([一二三四五六日天])$") is { Success: true } w && int.Parse(w.Groups[1].Value) is >= 1 and <= 12 and var mm)
            {
                int nth = "一二三四".IndexOf(w.Groups[2].Value, StringComparison.Ordinal) is >= 0 and var c ? c + 1 : int.Parse(w.Groups[2].Value);
                int weekday = "日一二三四五六".IndexOf(w.Groups[3].Value.Replace('天', '日'), StringComparison.Ordinal);
                return y => new DateTime(y, mm, 1).AddDays((weekday - (int)new DateTime(y, mm, 1).DayOfWeek + 7) % 7 + 7 * (nth - 1));
            }
            throw new FormatException($"无法识别 on 的值「{text}」，请写成「10-24」「农历 08-15」或「11月第4个周四」");
        }

        /// <summary>落在公历 y 年里的那天：腊月的多半已经是下一个公历年了，上一个农历年的也要看。</summary>
        private static DateTime? LunarIn(int y, int month, int day) =>
            new[] { Kernel.World.Lunar.Date(y - 1, month, day), Kernel.World.Lunar.Date(y, month, day) }.FirstOrDefault(d => d?.Year == y);
    }
}
