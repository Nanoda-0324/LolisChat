#nullable enable
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Budget;

namespace LolisChat.Features.Life
{
    /// <summary>手艺台和分时段设置：时段内停用的手艺，她自己去的不开工；他叫她干的、日程上的、已经开了工的照做。</summary>
    public sealed partial class CraftBench
    {
        /// <summary>开工前问它现在合不合适。不接就不拦。</summary>
        public SpendHours? Hours { get; set; }

        /// <summary>
        /// 干这件活要做的手艺现在停用着：一句为什么；能做、不花钱是 null。
        /// 她自己挑活时看它，免得去画了半天什么都没有。
        /// </summary>
        public string? Held(string work)
        {
            if (Hours is not { } hours) return null;
            List<ICraft> crafts;
            lock (_sync) crafts = _crafts.ToList();
            return crafts.Where(c => SafeWants(c, work)).Select(c => hours.Wait(c.Matter)).FirstOrDefault(why => why != null);
        }

        /// <summary>这门手艺这次不开工。</summary>
        private bool Skip(ICraft craft, string work)
        {
            if (Hours?.Wait(craft.Matter) is not { } why) return false;
            _log.Write("手艺", $"{craft.Name}：「{work}」这次不真的做（{why}）");
            return true;
        }
    }
}
