#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Kernel.Settings
{
    /// <summary>
    /// 设置页的页：按「你想做什么」分，不按代码模块分。[SettingsSection] 和 [SettingCard] 里写的页名只能是这几个（测试守着）。
    /// </summary>
    public static class SettingsPages
    {
        public const string Overview = "概览";
        public const string Her = "她";
        public const string Companion = "陪伴";
        public const string Life = "她的生活";
        public const string Us = "我们之间";
        public const string Look = "表现";
        public const string Abilities = "能力与安全";
        public const string Connection = "连接与花费";
        public const string Records = "记忆与记录";
        /// <summary>动作 mod 的设置。开着这个 mod 才在左边那一列里；没开时从 <see cref="ParentOf"/> 那一页、VPet 的 mod 设置进。</summary>
        public const string Acts = "LolisActions";
        /// <summary>平时不显示：在概览里连点几下标题打开。</summary>
        public const string Lab = "实验室";
        /// <summary>最后一页：版本，和各种规矩怎么算。</summary>
        public const string About = "关于 LolisChat";

        public static readonly IReadOnlyList<string> All = new[] { Overview, Her, Companion, Life, Us, Look, Abilities, Connection, Records, Acts, Lab, About };

        /// <summary>这一页平时是从哪一页点进去的；一直在左边那一列里的是 null。</summary>
        public static string? ParentOf(string page) => page == Acts ? Overview : null;

        public static bool IsKnown(string page) => All.Contains(page);
    }

    /// <summary>
    /// 一张手搭的卡（模型档案、人设、用量这类不是一项一项设置的内容）：在这里登记页、顺序、说明和搜索词，
    /// 卡里画什么由界面层自己搭。和某一节的卡同名同页的话，手搭的内容放进那张卡里。
    /// </summary>
    public sealed class CardDecl
    {
        public CardDecl(string page, string card, double order, string? summary = null, string? keywords = null, bool fold = false)
        {
            Page = page;
            Card = card;
            Order = order;
            Summary = summary;
            Keywords = keywords;
            Fold = fold;
        }

        public string Page { get; }
        public string Card { get; }
        /// <summary>在页里的顺序：和各节的 Order 比（1、2、3……），想插在两节之间就写 1.5。</summary>
        public double Order { get; }
        public string? Summary { get; }
        /// <summary>搜索用的词（空格分开）。</summary>
        public string? Keywords { get; }
        /// <summary>平时折成一行。</summary>
        public bool Fold { get; }
    }

    /// <summary>设置页上的一张卡：标题、一句说明、总开关、档位、主项 / 细调 / 实验室三层。可以由几节一起凑成（比如「作息」）。</summary>
    public sealed class SettingsCard
    {
        internal SettingsCard(string page, string title, double order)
        {
            Page = page;
            Title = title;
            Order = order;
        }

        public string Page { get; }
        public string Title { get; }
        public string? Summary { get; internal set; }
        public double Order { get; internal set; }
        /// <summary>平时折成一行，点开才看得见里面。</summary>
        public bool Fold { get; internal set; }
        /// <summary>有手搭的内容（界面层按页名 + 卡名找）。</summary>
        public bool HandBuilt { get; internal set; }
        public string? Keywords { get; internal set; }

        internal readonly List<(SectionDescriptor section, SettingDescriptor setting)> Items = new List<(SectionDescriptor, SettingDescriptor)>();
        internal readonly List<(SectionDescriptor section, PresetDescriptor preset)> PresetItems = new List<(SectionDescriptor, PresetDescriptor)>();

        /// <summary>卡里所有的项（按节的顺序，节里按声明顺序），带它属于哪一节。</summary>
        public IReadOnlyList<(SectionDescriptor section, SettingDescriptor setting)> Settings => Items;
        public IReadOnlyList<(SectionDescriptor section, PresetDescriptor preset)> Presets => PresetItems;

        /// <summary>总开关（标了 Switch 的那项）；没有是 null。</summary>
        public (SectionDescriptor section, SettingDescriptor setting)? Switch =>
            Items.Where(x => x.setting.Switch).Select(x => ((SectionDescriptor, SettingDescriptor)?)x).FirstOrDefault();

        /// <summary>摆在最上面的（Order 是负数）：不归总开关管。</summary>
        public IEnumerable<(SectionDescriptor section, SettingDescriptor setting)> Lead => Main.Where(x => x.setting.Order < 0);
        /// <summary>一直看得见的，<see cref="Lead"/> 也在内。</summary>
        public IEnumerable<(SectionDescriptor section, SettingDescriptor setting)> Main => Level(SettingLevel.Main);
        public IEnumerable<(SectionDescriptor section, SettingDescriptor setting)> Tune => Level(SettingLevel.Tune);
        public IEnumerable<(SectionDescriptor section, SettingDescriptor setting)> Lab => Level(SettingLevel.Lab);

        /// <summary>这张卡这会儿用不上的话，是为什么；用得上是 null。</summary>
        /// <param name="current">一节现在的配置对象。</param>
        public string? WhyMoot(Func<SectionDescriptor, object> current) =>
            Items.Select(x => x.section).Distinct().Select(sec => sec.WhyMoot(Title, current(sec))).FirstOrDefault(why => why != null);

        /// <summary>总开关打开会花钱（标题旁边标 ¥）。</summary>
        public bool Costs => Switch?.setting.Costs == true;

        /// <summary>平时（不开实验室）这张卡有没有东西可显示：全是实验室项的卡、「实验室」那一页的卡只在实验室里出现。</summary>
        public bool VisibleWithoutLab => Page != SettingsPages.Lab && (HandBuilt || Presets.Count > 0 || Items.Any(x => x.setting.Level != SettingLevel.Lab));

        private IEnumerable<(SectionDescriptor section, SettingDescriptor setting)> Level(SettingLevel level) =>
            Items.Where(x => x.setting.Level == level && !x.setting.Switch);
    }

    public sealed class SettingsPage
    {
        internal SettingsPage(string name, IReadOnlyList<SettingsCard> cards)
        {
            Name = name;
            Cards = cards;
        }

        public string Name { get; }
        public IReadOnlyList<SettingsCard> Cards { get; }
    }

    /// <summary>搜到的一张卡：卡本身对上了（标题、说明、搜索词），或者卡里有几项对上了。</summary>
    public sealed class SearchHit
    {
        internal SearchHit(SettingsCard card, bool cardMatched, IReadOnlyList<SettingDescriptor> settings)
        {
            Card = card;
            CardMatched = cardMatched;
            Settings = settings;
        }

        public SettingsCard Card { get; }
        public bool CardMatched { get; }
        public IReadOnlyList<SettingDescriptor> Settings { get; }
    }

    /// <summary>
    /// 把各节的设置说明排成设置页：哪页有哪几张卡、卡里有什么、怎么搜。纯逻辑，界面层照着画。
    /// 同一页同名的卡合成一张（「作息」= 陪伴一节的安静时段 + 夜间睡眠一节）；卡在页里按节的 Order 排，节里多张卡按声明顺序。
    /// </summary>
    public sealed class SettingsLayout
    {
        private SettingsLayout(IReadOnlyList<SettingsPage> pages) { Pages = pages; }

        public IReadOnlyList<SettingsPage> Pages { get; }

        public IEnumerable<SettingsCard> Cards => Pages.SelectMany(p => p.Cards);

        public SettingsPage? Page(string name) => Pages.FirstOrDefault(p => p.Name == name);

        public SettingsCard? Card(string page, string title) => Page(page)?.Cards.FirstOrDefault(c => c.Title == title);

        /// <summary>
        /// 排版。页名不在 <see cref="SettingsPages.All"/> 里的也不丢，排在「关于」前面（测试会拦着，不该出现）。
        /// 一张卡标了两个总开关会直接报错——这种错要在测试里就暴露。
        /// </summary>
        public static SettingsLayout Build(IEnumerable<SectionDescriptor> sections, IEnumerable<CardDecl>? handBuilt = null)
        {
            var cards = new List<SettingsCard>();
            SettingsCard Get(string page, string title, double order)
            {
                var c = cards.FirstOrDefault(x => x.Page == page && x.Title == title);
                if (c == null) cards.Add(c = new SettingsCard(page, title, order));
                return c;
            }

            foreach (var sec in sections.OrderBy(s => s.Order).ThenBy(s => s.Key, StringComparer.Ordinal))
            {
                for (int i = 0; i < sec.Cards.Count; i++)
                {
                    var (title, summary, page, order, fold) = sec.Cards[i];
                    var card = Get(page, title, double.IsNaN(order) ? sec.Order + i / 100.0 : order);
                    if (string.IsNullOrWhiteSpace(card.Summary)) card.Summary = summary;
                    card.Fold |= fold;
                }
                foreach (var s in sec.Settings) Get(sec.PageOf(s.Card), s.Card, sec.Order).Items.Add((sec, s));
                foreach (var p in sec.Presets) Get(sec.PageOf(p.Card), p.Card, sec.Order).PresetItems.Add((sec, p));
            }
            foreach (var d in handBuilt ?? Enumerable.Empty<CardDecl>())
            {
                var existing = cards.FirstOrDefault(x => x.Page == d.Page && x.Title == d.Card);
                var card = existing ?? Get(d.Page, d.Card, d.Order);
                card.HandBuilt = true;
                card.Fold |= d.Fold;
                if (string.IsNullOrWhiteSpace(card.Summary)) card.Summary = d.Summary;
                card.Keywords = string.Join(" ", new[] { card.Keywords, d.Keywords }.Where(k => !string.IsNullOrWhiteSpace(k)));
            }
            foreach (var c in cards)
            {
                var switches = c.Items.Where(x => x.setting.Switch).ToList();
                if (switches.Count > 1)
                    throw new InvalidOperationException($"「{c.Page} · {c.Title}」有 {switches.Count} 个总开关：{string.Join("、", switches.Select(x => x.section.Key + "." + x.setting.Path))}");
                if (switches.Count == 1 && switches[0].setting.Kind != SettingKind.Bool)
                    throw new InvalidOperationException($"「{c.Page} · {c.Title}」的总开关 {switches[0].setting.Path} 不是开关");
            }

            int Rank(string page)
            {
                int i = ((IList<string>)SettingsPages.All).IndexOf(page);
                return i < 0 ? SettingsPages.All.Count - 1 : i == SettingsPages.All.Count - 1 ? SettingsPages.All.Count : i;
            }
            var pages = cards.GroupBy(c => c.Page)
                .Select(g => new SettingsPage(g.Key, g.OrderBy(c => c.Order).ToList()))
                .ToList();
            foreach (var name in SettingsPages.All)
                if (pages.All(p => p.Name != name)) pages.Add(new SettingsPage(name, Array.Empty<SettingsCard>()));
            return new SettingsLayout(pages.OrderBy(p => Rank(p.Name)).ThenBy(p => p.Name, StringComparer.Ordinal).ToList());
        }

        /// <summary>
        /// 搜索：空格分开的几个词都要出现（不分大小写）。卡看标题、说明、搜索词、页名；
        /// 项看名字、说明、单位、搜索词、键名，再加上它所在的卡名和页名（「作息 定点」能搜到作息卡里的定点），但至少有一个词得落在项自己身上。
        /// 细调和实验室里的项也搜（界面上搜到就展开）。结果按页、卡的顺序。
        /// </summary>
        public IReadOnlyList<SearchHit> Search(string query)
        {
            var terms = (query ?? "").Split(new[] { ' ', '　', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0) return Array.Empty<SearchHit>();
            var hits = new List<SearchHit>();
            foreach (var card in Cards)
            {
                bool cardHit = Matches(terms, card.Title, card.Summary, card.Keywords, card.Page);
                var settings = card.Settings
                    .Where(x =>
                    {
                        string[] own = { x.setting.Label, x.setting.Hint ?? "", x.setting.Unit ?? "", x.setting.Keywords ?? "", x.setting.Path, x.section.Key + "." + x.setting.Path };
                        return Matches(terms, own.Append(card.Title).Append(card.Page).ToArray()) && terms.Any(t => Matches(new[] { t }, own));
                    })
                    .Select(x => x.setting).ToList();
                if (cardHit || settings.Count > 0) hits.Add(new SearchHit(card, cardHit, settings));
            }
            return hits;
        }

        private static bool Matches(string[] terms, params string?[] fields)
        {
            string all = string.Join("\n", fields.Where(f => !string.IsNullOrEmpty(f)));
            return terms.All(t => all.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
