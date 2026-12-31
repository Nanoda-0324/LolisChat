#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>形象里的一段动画，照 VPet 载进来的样子。</summary>
    /// <param name="Kind">VPet 分的类（GraphInfo.GraphType 的名字）。</param>
    /// <param name="LowOnly">只有低落时的画。</param>
    /// <param name="Job">是干活的动画：那份活叫什么。</param>
    /// <param name="Low">平常的画以外，另有专门为低落画的一份。</param>
    /// <param name="From">是从 VPet 自带的画里挑出来、另外安排的：用的哪一段，给他看的一句。</param>
    /// <param name="Mixed">只有一种心情换成了 VPet 的画，别的心情还是动作包自己的。</param>
    public sealed record ActArt(string Graph, string Kind, bool LowOnly = false, string? Job = null, bool Low = false, string? From = null, bool Mixed = false);

    /// <summary>动作库分的几排：动作包里平常的、低落时的，VPet 自带的，别的 mod 带来的。</summary>
    public enum ActShelf { Ours, Low, Stock, Other }

    /// <summary>动作库里的一样。</summary>
    /// <param name="Name">给他看的名字，规矩里也按它存；库里不重名。</param>
    /// <param name="About">一句话：什么意思，或者什么时候会看到。</param>
    /// <param name="Tag">有标签的（<see cref="MoodActions"/>）：她说话时会自己挑。</param>
    /// <param name="Addable">能加进规矩：站着就能从头做到尾的。走路、睡觉、被拎着这些不行。</param>
    public sealed record ActEntry(string Name, string Graph, string Kind, ActShelf Shelf, string About, bool Tag, bool Addable)
    {
        /// <summary>平常也做的动作，低落时换的那一份画：平常那份叫什么。不是就是 null。</summary>
        public string? Of { get; init; }
        /// <summary>从 VPet 自带的画里挑出来、另外安排的：用的哪一段。不是就是 null。</summary>
        public string? From { get; init; }
        /// <summary>只有一种心情用 VPet 的画，别的心情还是我们画的。</summary>
        public bool Mixed { get; init; }
        /// <summary>我们画的：每个都能单独关（<see cref="ActSwitches"/>）。VPet 自带的、别的 mod 的只当图鉴看。</summary>
        public bool Ours => Shelf is ActShelf.Ours or ActShelf.Low;
    }

    /// <summary>
    /// 动作库：形象里有的动画全摆出来，不用一个个登记。有标签的用标签的名字，认得的照下面的表起中文名，不认得的（别的 mod 带来的）用原名。
    /// 新加的动作不写进表里也会列出来，只是名字是文件夹名。
    /// </summary>
    public static class ActCatalog
    {
        /// <summary>和平常的重名，低落时的那一份名字前面加这个。</summary>
        public const string LowMark = "低落·";
        /// <summary>画的是平常的样子，但只有从低落里缓过来时才用得上，归在低落那一排。</summary>
        private const string Cheered = "cheerup";

        private const string Walk = "走动时", Edge = "躲在屏幕边上时", Trip = "旅行时";

        /// <summary>没有标签、但认得的：动画名、中文名、什么时候会看到。这一张是动作包里的，下一张是 VPet 自带的。</summary>
        private static readonly (string graph, string name, string about, bool add)[] Pack =
        {
            ("cheerup", "被哄好", "低落时被你哄好了", true),
            ("listen", "听你说", "姿势：你打字时", true),
            ("sittalk", "坐着聊", "姿势：坐下来说话", true),
            ("showcard", "举牌子", "姿势：给你看画和笔记", false),
            ("sleeptalk", "躺着说话", "姿势：躺下以后说话", false),
            ("dreamtalk", "说梦话", "姿势：睡着时嘟囔", false),
            ("sleeppeek", "睡着睁眼", "睡着时摸她，睁一下眼接着睡", false),
            ("highfivereach", "伸手等击掌", "伸着手等你来接", true),
            ("highfivegot", "击到掌了", "你接了她的击掌", true),
            ("hugreach", "张手等抱", "张开手等你来接", true),
            ("huggot", "抱到了", "你接了她的抱抱", true),
            ("pinkyreach", "伸手等拉钩", "伸着小指等你来接", true),
            ("pinkygot", "拉上钩了", "你接了她的拉钩", true),
            ("rpsready", "准备猜拳", "和她玩：猜拳", true),
            ("rpsrock", "出石头", "和她玩：猜拳", true),
            ("rpsscissors", "出剪刀", "和她玩：猜拳", true),
            ("rpspaper", "出布", "和她玩：猜拳", true),
            ("dice", "掷骰子", "和她玩：掷骰子", true),
            ("squatstay", "一直蹲着", "低落时没人理，蹲着不走", true),
        };

        private static readonly (string graph, string name, string about, bool add)[] Stock =
        {
            ("default", "站着", "平时", false),
            ("state", "发呆", "闲着时", true),
            ("self", "自若地说", "说话时的表情", true),
            ("serious", "认真地说", "说话时的表情", true),
            ("shining", "闪亮地说", "说话时的表情", true),
            ("shy", "害羞地说", "说话时的表情", true),
            ("touch_head", "被摸头", "摸她的头，VPet 原版那一段", true),
            ("touch_body", "病着被摸", "生病时摸她身上，VPet 原版那一段", false),
            ("eat", "吃东西", "喂她吃的", false),
            ("drink", "喝东西", "喂她喝的", false),
            ("gift", "收礼物", "送她礼物", false),
            ("levelup", "升级", "VPet 等级升了", true),
            ("bday", "过生日", "生日那天", true),
            ("switch_up", "精神来了", "状态变好时", true),
            ("switch_down", "没精神了", "状态变差时", true),
            ("pinch", "被捏脸", "捏她的脸", true),
            ("amusement", "闲着笑", "闲着时", true),
            ("like520", "凑凑的爱", "闲着时", true),
            ("sleep", "睡觉", "睡觉时", false),
            ("raise", "被拎起来", "拎着她时", false),
            ("startup", "出场", "VPet 启动时", false),
            ("newyear", "新年出场", "VPet 新年时启动", false),
            ("shutdown", "退场", "VPet 退出时", false),
            ("walk.left", "往左走", Walk, false), ("walk.right", "往右走", Walk, false),
            ("walk.left.slow", "往左慢走", Walk, false), ("walk.right.slow", "往右慢走", Walk, false),
            ("walk.left.faster", "往左快走", Walk, false), ("walk.right.faster", "往右快走", Walk, false),
            ("crawl.left", "往左爬", Walk, false), ("crawl.right", "往右爬", Walk, false),
            ("climb.left", "爬左边", Walk, false), ("climb.right", "爬右边", Walk, false),
            ("climb.top.left", "顶上往左爬", Walk, false), ("climb.top.right", "顶上往右爬", Walk, false),
            ("fall.left", "往左掉", Walk, false), ("fall.right", "往右掉", Walk, false),
            ("sidehide_left_main", "躲左边", Edge, false), ("sidehide_right_main", "躲右边", Edge, false),
            ("sidehide_left_rise", "左边探头", Edge, false), ("sidehide_right_rise", "右边探头", Edge, false),
            ("wanttravel", "想去旅行", Trip, true), ("travelsay", "说旅行的事", Trip, true),
            ("travelpet_single_subject", "拿着旅行单", Trip, false), ("travelpet_return_subject", "旅行回来", Trip, false),
            ("travelpet_general_subject_broom", "骑扫帚", Trip, false), ("travelpet_general_subject_carpet", "坐飞毯", Trip, false),
            ("travelpet_general_subject_sword", "御剑", Trip, false), ("travelpet_racing_subject_racingcar", "开赛车", Trip, false),
            ("travelpet_seabed_subject_dolphinrider", "骑海豚", Trip, false), ("travelpet_seabed_subject_submarine", "坐潜水艇", Trip, false),
            ("travelpet_sea_subject_yacht", "开游艇", Trip, false), ("travelpet_street_subject_foot", "走路去旅行", Trip, false),
            ("travelpet_street_subject_armoredcar", "坐装甲车", Trip, false), ("travelpet_street_subject_convertible", "开敞篷车", Trip, false),
            ("travelpet_street_subject_ghostfire", "骑鬼火", Trip, false), ("travelpet_street_subject_scooter", "骑小摩托", Trip, false),
            ("travelpet_street_subject_tricycle", "骑三轮车", Trip, false),
        };

        /// <summary>VPet 自带的活；名字用活自己的，这里只用来分排。</summary>
        private static readonly HashSet<string> Jobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "workone", "worktwo", "workclean", "study", "studytwo", "studypaint", "playone", "removeobject", "fixmenu", "ropeskipping", "calligraphy", "grilledsausage", "playwater",
        };

        /// <summary>一整个动作才算；吃喝时手前手后的那一层、旅行的布景，不是她。</summary>
        private static readonly Regex Layer = new Regex(@"_(front|back)_lay(_\d+)?$|^travelpet_(?!.*subject)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>动作包以前有、现在并掉或者换成官方画面的：动作包还没更新的人那里还在，不列。</summary>
        private static readonly HashSet<string> Retired = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "sigh", "stamp", "drawcircle", "drawcirclestay", "drawcirclestayhold", "sleepyrub", "stretch" };

        /// <summary>站着做不来的几类：在走、在睡、被拎着、躲着、进场退场。</summary>
        private static bool Stands(string kind) =>
            !new[] { "Move", "Sleep", "Default", "StartUP", "Shutdown" }.Contains(kind) && !kind.StartsWith("SideHide", StringComparison.Ordinal) && !kind.StartsWith("Raised", StringComparison.Ordinal);

        /// <summary>把形象里的动画排成动作库：有标签的在前（照登记的顺序），再是认得的，再是别的。</summary>
        public static IReadOnlyList<ActEntry> List(IEnumerable<ActArt> arts)
        {
            var have = arts.Where(a => !Layer.IsMatch(a.Graph) && !Retired.Contains(a.Graph)).GroupBy(a => a.Graph, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            // 「坐着聊」「举牌子」这些闭着嘴停住的半段，和它自己算一个
            foreach (string half in have.Keys.Where(k => k.EndsWith("hold", StringComparison.OrdinalIgnoreCase) && have.ContainsKey(k[..^4])).ToList()) have.Remove(half);
            var lows = have.Values.Where(a => a.Low && !a.LowOnly).Select(a => a.Graph).ToHashSet();
            var list = new List<ActEntry>();
            var names = new HashSet<string>(MoodActions.All.Select(a => a.Tag).Concat(MoodTag.Moods)) { "原生", "VPet 原版" };
            string Unique(string name, string graph)
            {
                if (names.Add(name)) return name;
                string candidate = $"{name}（{graph}）";
                for (int n = 2; !names.Add(candidate); n++) candidate = $"{name}（{graph}·{n}）";
                return candidate;
            }
            void Put(ActArt art, string name, string about, ActShelf shelf, bool tag, bool add)
            {
                have.Remove(art.Graph);
                if (!tag) name = Unique(name, art.Graph);
                list.Add(new ActEntry(name, art.Graph, art.Kind, shelf, about, tag, add) { From = art.From, Mixed = art.Mixed });
            }
            foreach (var (tag, graph) in MoodActions.Resolve(have.Keys.ToList()))
                if (have.TryGetValue(graph, out var art) && MoodActions.Find(tag) is { } a) Put(art, tag, a.Meaning, a.LowOnly ? ActShelf.Low : a.Packed ? ActShelf.Ours : ActShelf.Stock, true, true);
            foreach (var x in Pack) if (have.TryGetValue(x.graph, out var art)) Put(art, x.name, x.about, art.LowOnly || x.graph == Cheered ? ActShelf.Low : ActShelf.Ours, false, x.add && x.graph != Cheered);
            // 低落时换一套画的：另列一份，单独开关。加进规矩的还是平常那个名字，她低落时自己换画
            foreach (var e in list.Where(e => e.Shelf == ActShelf.Ours && lows.Contains(e.Graph)).ToList())
                list.Add(e with { Name = Unique(LowMark + e.Name, e.Graph), Shelf = ActShelf.Low, Addable = false, Of = e.Name, From = null });
            foreach (var x in Stock) if (have.TryGetValue(x.graph, out var art)) Put(art, x.name, x.about, ActShelf.Stock, false, x.add);
            foreach (var art in have.Values.OrderBy(a => !Jobs.Contains(a.Graph)).ThenBy(a => a.Graph, StringComparer.OrdinalIgnoreCase).ToList())
                Put(art, art.Job ?? art.Graph, art.Job != null ? "干这份活时" : "别的 mod 带来的", Jobs.Contains(art.Graph) ? ActShelf.Stock : ActShelf.Other, false, Stands(art.Kind));
            return list;
        }

        /// <summary>没有标签、但认得的动画叫什么（sittalk → 坐着聊），写日志用；有标签的、不认得的是 null。</summary>
        public static string? NameOf(string? graph) =>
            Pack.Concat(Stock).Where(x => string.Equals(x.graph, graph, StringComparison.OrdinalIgnoreCase)).Select(x => x.name).FirstOrDefault();

        /// <summary>这个名字是我们画的动作（低落的那一份也算），不管现在装没装。</summary>
        public static bool IsOurs(string name)
        {
            string bare = name.StartsWith(LowMark, StringComparison.Ordinal) ? name[LowMark.Length..] : name;
            return MoodActions.Find(bare) is { Packed: true } || Pack.Any(x => x.name == bare);
        }

        /// <summary>这个名字是 VPet 自带的动作。</summary>
        public static bool IsStock(string name) => MoodActions.Find(name) is { Packed: false } || Stock.Any(x => x.name == name);

        /// <summary>按他打的字找：名字对上的在前，再是说明里有的、动画原名里有的；几个词用空格隔开，都要有。没打字就是全部。</summary>
        public static IReadOnlyList<ActEntry> Search(IEnumerable<ActEntry> all, string text)
        {
            var words = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return all.ToList();
            static bool Has(string where, string word) => where.Contains(word, StringComparison.OrdinalIgnoreCase);
            return all.Where(e => words.All(w => Has(e.Name, w) || Has(e.About, w) || Has(e.Graph, w)))
                .OrderBy(e => e.Name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : words.All(w => Has(e.Name, w)) ? 1 : words.All(w => Has(e.About, w)) ? 2 : 3).ToList();
        }
    }
}
