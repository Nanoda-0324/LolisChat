#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Kernel.World
{
    /// <summary>搭配 mod 的键：功能里用 <c>partners.Has(PartnerKeys.Cheer)</c> 问在不在。</summary>
    public static class PartnerKeys
    {
        public const string Cheer = "cheer";
        /// <summary>我们自己的动作 mod。</summary>
        public const string Actions = "actions";
    }

    /// <summary>
    /// 一个 LolisChat 搭配着用的 mod（我们自己的子 mod，或者专门适配过的别家 mod）：怎么认出来、装了以后她多了什么、没装时少了什么。
    /// 认法三选一就算在：创意工坊编号、info.lps 里的 mod 名、插件程序集名（带代码的 mod 要真的加载了才算，只开着没给代码权限不算）。
    /// </summary>
    public sealed class PartnerMod
    {
        public string Key { get; init; } = "";
        /// <summary>给人看的名字（创意工坊上的标题）。</summary>
        public string Name { get; init; } = "";
        /// <summary>创意工坊编号。</summary>
        public ulong[] ItemIds { get; init; } = Array.Empty<ulong>();
        /// <summary>info.lps 里 vupmod# 的名字（比较时不分大小写）。</summary>
        public string[] ModNames { get; init; } = Array.Empty<string>();
        /// <summary>插件程序集名。有它的 mod 要程序集真的加载了才算在（mod 开着但 VPet 没给代码权限时插件不会跑）。</summary>
        public string[] Assemblies { get; init; } = Array.Empty<string>();
        /// <summary>装了、开着时 LolisChat 多做什么（给设置页、诊断、创意工坊介绍用）。</summary>
        public string Adds { get; init; } = "";
        /// <summary>没装时怎样（给设置页看）。</summary>
        public string Without { get; init; } = "";

        /// <summary>我们自己做的子 mod：设置里单独列在前面。</summary>
        public bool Ours { get; init; }

        /// <summary>带代码的 mod：只看程序集，不看名字和编号。</summary>
        public bool HasCode => Assemblies.Length > 0;
    }

    /// <summary>
    /// LolisChat 适配过的 mod 清单。加一个适配：在这里登记一行，功能里用 <see cref="PartnerSet.Has"/> 判断，
    /// 在就做、不在就当这块不存在（见 CONTRIBUTING.md「适配一个别家 mod」）。
    /// </summary>
    public static class Partners
    {
        public static readonly IReadOnlyList<PartnerMod> All = new[]
        {
            new PartnerMod
            {
                // 只认名字不认程序集：它的画不用代码权限，没给权限时照样在
                Key = PartnerKeys.Actions, Name = "LolisActions 动作", ModNames = new[] { "LolisActions" }, Ours = true,
                Adds = "点头、招手、比心、喝茶，低落时捂耳朵、抱着枕头",
                Without = "装了以后，她会多三十多个动作",
            },
            new PartnerMod
            {
                Key = PartnerKeys.Cheer, Name = "\\歌舞应援/!", ItemIds = new ulong[] { 3023632682 }, ModNames = new[] { "\\歌舞应援/!" },
                Adds = "你放歌时，她会去应援",
                Without = "装了以后，你放歌时她会去应援",
            },
        };

        public static PartnerMod? Find(string key) => All.FirstOrDefault(p => p.Key == key);
    }

    /// <summary>VPet 里开着的一个 mod（检测用的最小信息）。</summary>
    public readonly record struct ModSeen(string Name, ulong ItemId);

    /// <summary>这次启动认出了哪些搭配 mod。启动时认一次（VPet 换 mod 要重启），之后只读。</summary>
    public sealed class PartnerSet
    {
        private readonly Dictionary<string, bool> _has = new Dictionary<string, bool>();

        public static PartnerSet Empty => new PartnerSet();

        /// <summary>按开着的 mod 和已加载的程序集认。</summary>
        public static PartnerSet Detect(IEnumerable<ModSeen> mods, IEnumerable<string> assemblies, IEnumerable<PartnerMod>? catalog = null)
        {
            var modList = (mods ?? Enumerable.Empty<ModSeen>()).ToList();
            var names = new HashSet<string>(modList.Select(m => (m.Name ?? "").Trim()), StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<ulong>(modList.Select(m => m.ItemId).Where(i => i != 0));
            var asms = new HashSet<string>((assemblies ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrEmpty(a)), StringComparer.OrdinalIgnoreCase);
            var set = new PartnerSet();
            foreach (var p in catalog ?? Partners.All)
                set._has[p.Key] = p.HasCode ? p.Assemblies.Any(asms.Contains) : p.ItemIds.Any(ids.Contains) || p.ModNames.Any(names.Contains);
            return set;
        }

        /// <summary>这个搭配 mod 在不在（没登记的键当不在）。</summary>
        public bool Has(string key) => _has.TryGetValue(key, out bool b) && b;

        /// <summary>在的那些。</summary>
        public IReadOnlyList<PartnerMod> Present => Partners.All.Where(p => Has(p.Key)).ToList();

        /// <summary>一行一个：「✓ 名字：装了多什么」或「· 名字（没装）：没装时怎样」。</summary>
        public IReadOnlyList<string> Lines()
        {
            var list = new List<string>();
            foreach (var p in Partners.All)
                list.Add(Has(p.Key) ? $"✓ {p.Name}：{p.Adds}" : $"· {p.Name}（没装）：{p.Without}");
            return list;
        }

        /// <summary>一句话总结（日志、诊断用）：「认出 3 个：A、B、C」。</summary>
        public string Summary()
        {
            var p = Present;
            return p.Count == 0 ? "一个也没认出来" : $"认出 {p.Count} 个：" + string.Join("、", p.Select(x => x.Name));
        }
    }
}
