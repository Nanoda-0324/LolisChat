#nullable enable
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Companion
{
    /// <summary>一个动作用在哪一条规矩里。</summary>
    /// <param name="Stock">单子上写的是「VPet 原版」，这个动作是原版里的一样。</param>
    public readonly record struct ActLink(ActOccasion Where, bool On, bool Stock);

    /// <summary>一个动作关联到哪几条规矩：动作库里右键看的就是它。</summary>
    public static class ActLinks
    {
        /// <param name="style">「心气低时的样子」选着哪种：没选的那几种用不上，不算。</param>
        public static IReadOnlyList<ActLink> Of(ActEntry act, ActRules rules, string? style) =>
            ActBook.All.Where(o => BodyLanguage.InStyle(o, style)).Select(o =>
            {
                var chosen = rules.Chosen(o);
                bool named = chosen.Contains(act.Of ?? act.Name);
                return (o, named, stock: !named && chosen.Contains(ActBook.Native) && (o.Own != null ? o.Own == act.Name : IsStock(o, act)));
            }).Where(x => x.named || x.stock).Select(x => new ActLink(x.o, rules.On(x.o), x.stock)).ToList();

        /// <summary>这一条照 VPet 原版来时，会不会放到这一段。</summary>
        private static bool IsStock(ActOccasion o, ActEntry act) => o.Group switch
        {
            ActBook.Idle => act.Kind is "Idel" or "StateONE",
            ActBook.Touch => o.Name switch
            {
                "摸头" => act.Kind == "Touch_Head",
                "收到礼物" => act.Graph.ToLowerInvariant() == "gift",
                "喂她" => act.Graph.ToLowerInvariant() is "eat" or "drink",
                "摸身体" => act.Kind == "Touch_Body",
                _ => false,
            },
            _ => false,
        };
    }
}
