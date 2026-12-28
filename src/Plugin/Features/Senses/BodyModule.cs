using System;
using LolisChat.Core;
using LolisChat.Features.Senses;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 身体记事：摸头、摸身体、吃东西、被拎起来，写进实况「身上刚发生的：…」（最近 20 分钟）。
    /// 摸头、摸身体、拎起来、接她伸出来的手肯定是他干的，算理她（心气小涨、不算冷落）。
    /// 吃喝可能是 VPet 自动买的，实况里只写「吃了「X」」，不写「他喂的」；VPet 报了是他在商店里买的（见 <see cref="LolisChatPlugin.FedByHim"/>），
    /// 算理她（心气小涨，见设置「陪伴 · 心气」的「喂她也算理她」）。
    /// </summary>
    internal sealed class BodyModule : ILolisModule
    {
        private readonly BodyLog _log = new BodyLog();

        public string Name => "身体记事";

        public void Start(LolisChatPlugin host)
        {
            void Touched(string kind, string why)
            {
                var now = host.Now;
                _log.Add(kind, null, now);
                var m = host.ProactiveConfig.Morale;
                if (m.Enabled) host.Morale?.Petted(now, m, why);
            }
            host.Pet.Touched += kind => Touched(kind, kind == "head" ? MoraleWhy.Pat : kind == "raised" ? MoraleWhy.Raised : MoraleWhy.Body);
            host.Pet.HandTaken += what => Touched(what, what);
            host.Pet.TookItemFrom += f =>
            {
                _log.Add(f.Type switch { "Drink" => "drink", "Drug" => "drug", "Gift" => "gift", _ => "eat" }, f.Name, host.Now);
                var m = host.ProactiveConfig.Morale;
                var c = host.Settings.Moments.Value;
                if (m.Enabled && c.Feed && host.Morale != null && host.FedByHim(f))
                    host.Morale.Fed(host.Now, m, c.FeedGain * LolisChat.Features.Companion.Moments.FoodFactor(f.Type), c.FeedCooldownMinutes, f.Type == "Gift" ? MoraleWhy.Gift : MoraleWhy.Fed);
            };
            host.State.AddFragment(() => _log.Fragment(host.Now));
            host.Kernel?.Console.Register("身体", "身体：最近 20 分钟被摸、被拎、吃喝的记录（实况里那句）", _ => _log.Fragment(host.Now) ?? "最近 20 分钟没有");
            Log.Write("身体记事就绪：摸头、摸身体、拎起来、吃喝 → 实况（最近 20 分钟）");
        }

        public void Dispose() { }
    }
}
