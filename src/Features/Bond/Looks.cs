#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    /// <summary>能换的几种：摸头时冒的、气泡的样子、回忆册里贴纸的纸、聊天的话框、主面板的皮肤。</summary>
    public enum LookKind { Pat, Bubble, Paper, Chat, Panel }

    /// <summary>摸头特效里的一种图案：哪个文件，占几份。</summary>
    public sealed record LookArt(string File, double Share);

    /// <summary>气泡、贴纸样式、对话框、主面板皮肤的一身颜色。Fill、Edge 都有；别的按种类用。</summary>
    public sealed record LookDress(LookColor Fill, LookColor Edge)
    {
        /// <summary>气泡上她的名字。</summary>
        public LookColor? Title { get; init; }
        /// <summary>对话框的两边：她说的、他说的。坐在她那边上沿的一枚（猫耳、太阳），吊在下沿的一枚。只有对话框用。</summary>
        public LookTalk? Hers { get; init; }
        public LookTalk? His { get; init; }
        public string? Cap { get; init; }
        public string? Hang { get; init; }
        /// <summary>贴纸的边是两色斜条时的第二色。</summary>
        public LookColor? Edge2 { get; init; }
        /// <summary>主面板左边那条栏目的底。</summary>
        public LookColor? Side { get; init; }
        /// <summary>贴纸、主面板底上的花纹：grid、lines、dots，空的是没有；Ink 是花纹的颜色。</summary>
        public string Pattern { get; init; } = "";
        public LookColor? Ink { get; init; }
        /// <summary>角上那枚图案的文件。</summary>
        public string? Mark { get; init; }

        // ---- 只有主面板皮肤用 ----

        /// <summary>唯一的强调色：发送键、选着的那一栏、心气条。上面写白字看得清。</summary>
        public LookColor? Accent { get; init; }
        /// <summary>页面底上铺开的淡花纹、横着接起来的花边、心气条头上的小图、输入框里的一小幅景：都是文件，没有是 null。</summary>
        public string? Tile { get; init; }
        public string? Trim { get; init; }
        public string? Bead { get; init; }
        public string? Scene { get; init; }
        /// <summary>页面上慢慢飘落的小东西，几种图轮着用；没有是空的。</summary>
        public string[] Fall { get; init; } = Array.Empty<string>();
        /// <summary>会动的那几样；没有是 null（有 <see cref="Fall"/> 的照样飘、照平常的样子堆）。</summary>
        public LookLive? Live { get; init; }

        /// <summary>这一身用到的图。</summary>
        public IEnumerable<string> Files => new[] { Mark, Tile, Trim, Bead, Scene, Cap, Hang, Hers?.Tile, Hers?.Top, Hers?.Bottom, Hers?.Mark, His?.Tile, His?.Top, His?.Bottom, His?.Mark }.OfType<string>().Concat(Fall).Concat(Live?.Files ?? Array.Empty<string>());
    }

    /// <summary>对话框的一边。Stitch：边里面再走一圈虚线的颜色；底上的淡花纹、上沿和下沿接起来的花边、角上一枚都是文件，没有是 null。</summary>
    public sealed record LookTalk(LookColor Fill, LookColor Edge)
    {
        public LookColor? Stitch { get; init; }
        public string? Tile { get; init; }
        public string? Top { get; init; }
        public string? Bottom { get; init; }
        public string? Mark { get; init; }
    }

    /// <summary>一件样子。都从内容包里读（<see cref="LookPacks"/>）。</summary>
    /// <param name="Id">存盘用的名字，定了别改。别人包里的前面带「包Id/」。</param>
    /// <param name="At">攒到第几枚贴纸解锁；0 = 不走贴纸，用星糖换或者过节送。</param>
    /// <param name="Name">给他看的名字。</param>
    /// <param name="About">一句话说是什么样子（卡片上写，也说给她听）。</param>
    public sealed record LookItem(string Id, int At, LookKind Kind, string Name, string About)
    {
        /// <summary>几颗星糖。0 表示免费，有日期限制的仍按日期开放。</summary>
        public int Price { get; init; }
        /// <summary>哪几个日子白送（<see cref="PackDay"/>、SpecialDays 的 Id）；空 = 平时就能换。</summary>
        public string[] Days { get; init; } = Array.Empty<string>();
        /// <summary>从哪一年起送：那之前的不算「错过了」。</summary>
        public int First { get; init; }
        /// <summary>哪个包的；空 = 自带的。</summary>
        public string Pack { get; init; } = "";
        public LookArt[] Art { get; init; } = Array.Empty<LookArt>();
        /// <summary>摸头冒出来的像礼炮一样喷出去再落下，不是往上飘。</summary>
        public bool Bursts { get; init; }
        /// <summary>摸头冒的图案放大、缩小几成；1 = 和小心一样大。</summary>
        public double Size { get; init; } = 1;
        /// <summary>「摸摸头 ×N」那行字前头的一枚（没写就是头一种图案）和字的颜色（没写照旧粉色）。</summary>
        public string? Sign { get; init; }
        public LookColor? Word { get; init; }
        public LookDress? Dress { get; init; }

        /// <summary>画这一件要预读的图。独立标图不参与摸头图案的抽取。</summary>
        internal IEnumerable<string> Files => Art.Select(a => a.File).Concat(Dress?.Files ?? Array.Empty<string>())
            .Append(Sign).OfType<string>().Distinct(StringComparer.Ordinal);
    }

    /// <summary>state\looks.json。</summary>
    public sealed class LookState
    {
        /// <summary>报过的（报过就算解锁了，委托簿坏了重新数也不收回）。</summary>
        public List<string> Told { get; set; } = new List<string>();
        /// <summary>他选着的气泡、摸头特效、贴纸样式、对话框、主面板皮肤；null = 原来的。那个包停用了也留着，再启用自己回来。</summary>
        public string? Bubble { get; set; }
        public string? Pat { get; set; }
        public string? Paper { get; set; }
        public string? Chat { get; set; }
        public string? Panel { get; set; }

        public string? Of(LookKind kind) => kind switch { LookKind.Bubble => Bubble, LookKind.Pat => Pat, LookKind.Paper => Paper, LookKind.Chat => Chat, _ => Panel };

        public void Put(LookKind kind, string? id)
        {
            switch (kind)
            {
                case LookKind.Bubble: Bubble = id; break;
                case LookKind.Pat: Pat = id; break;
                case LookKind.Paper: Paper = id; break;
                case LookKind.Chat: Chat = id; break;
                case LookKind.Panel: Panel = id; break;
            }
        }

        /// <summary>抄一份选着的（报过哪些不抄）。</summary>
        public LookState Outfit() => new LookState { Bubble = Bubble, Pat = Pat, Paper = Paper, Chat = Chat, Panel = Panel };

        public static void Fix(LookState s) => (s.Told ??= new List<string>()).RemoveAll(string.IsNullOrEmpty);
    }

    /// <summary>
    /// 样子的目录，和它们怎么到手、怎么换上。纯逻辑：贴纸数到了没有、该报哪几件、下一件是什么、换不换得上。
    /// 目录是内容包读出来的（插件启动时 <see cref="Load"/>）；她本来就有的动作、特效、气泡一样都不锁，这里全是另加的。贴纸只数个数，不花掉；星糖的账在 <see cref="Stars"/>。
    /// 「小约定」（称呼、口头禅、小话题）是另一套，见 <see cref="QuestBook.UnlockPlan"/>。
    /// </summary>
    public static class Looks
    {
        private static volatile IReadOnlyList<LookItem> _all = Array.Empty<LookItem>();

        /// <summary>全部，自带的在前。整份换，读的人拿到的那份不会变。</summary>
        public static IReadOnlyList<LookItem> All => _all;

        /// <summary>攒贴纸解锁的，按第几枚排。</summary>
        public static IEnumerable<LookItem> BySticker => _all.Where(l => l.At > 0).OrderBy(l => l.At);

        public static void Load(IEnumerable<LookItem> all) => _all = all.ToArray();

        /// <summary>没写价钱的，这一种多少颗。</summary>
        public static int PriceOf(LookKind kind) => kind switch { LookKind.Pat or LookKind.Paper => 60, LookKind.Panel => 120, _ => 100 };

        public static LookItem? Find(string? id) => _all.FirstOrDefault(l => l.Id == id);

        public static string Label(LookKind kind) => kind switch { LookKind.Pat => "摸头特效", LookKind.Bubble => "气泡", LookKind.Paper => "贴纸样式", LookKind.Chat => "对话框", _ => "主面板皮肤" };

        /// <summary>是他的了没有：贴纸数够了、早就报过、换来的或者过节送的（got）、本来就给的。</summary>
        public static bool Unlocked(LookItem look, int stickers, LookState s, ICollection<string>? got = null) =>
            look.At > 0 ? stickers >= look.At || s.Told.Contains(look.Id) : got?.Contains(look.Id) == true || look is { Price: 0, Days.Length: 0 };

        /// <summary>数够了、还没跟他说过的。</summary>
        public static IReadOnlyList<LookItem> News(int stickers, LookState s) => BySticker.Where(l => stickers >= l.At && !s.Told.Contains(l.Id)).ToList();

        /// <summary>下一件；都解锁了是 null。</summary>
        public static LookItem? Next(int stickers, LookState s) => BySticker.FirstOrDefault(l => !Unlocked(l, stickers, s));

        /// <summary>选着的是不是这件。</summary>
        public static bool Worn(LookItem look, LookState s) => s.Of(look.Kind) == look.Id;

        /// <summary>换上一件；id 是 null 就换回原来的。还不是他的、不是这一种的不换。返回换了没有。</summary>
        public static bool Wear(LookState s, LookKind kind, string? id, int stickers, ICollection<string>? got = null)
        {
            if (id != null && !(Find(id) is { } look && look.Kind == kind && Unlocked(look, stickers, s, got))) return false;
            s.Put(kind, id);
            return true;
        }

        /// <summary>说给他看：气泡「奶油」、主面板皮肤「猫窝」。</summary>
        public static string Title(LookItem look) => $"{Label(look.Kind)}「{look.Name}」";
    }
}
