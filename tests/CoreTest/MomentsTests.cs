using System;
using LolisChat.Features.Companion;

/// <summary>心气小事（点子来自「情绪对话」）：喂她算理她、掉档嘀咕。</summary>
internal static partial class Program
{
    private static void MomentsTests()
    {
        Console.WriteLine("[心气小事] 喂她算理她、掉档嘀咕");
        var c = new MomentsConfig();
        var mc = new MoraleConfig();
        var t0 = new DateTime(2026, 12, 16, 15, 0, 0);

        // 喂她
        Check(Moments.ByHim("betterbuy", 9999, 20) && Moments.ByHim("BetterBuy", -1, 20), "商店里买的、用的：算他喂的（不看键鼠）");
        Check(!Moments.ByHim("autoitem", 0, 20) && !Moments.ByHim("autofeel", 0, 20) && !Moments.ByHim("friend", 0, 20),
            "VPet 饿了渴了自己买的、联机好友喂的：不算，哪怕他正在打游戏、键鼠一直在动");
        Check(Moments.ByHim("item", 3, 20) && !Moments.ByHim("", 300, 20) && !Moments.ByHim(null, -1, 20), "没报来源、来源不认识的：退回看他刚动没动过键鼠");
        Check(Moments.FedByHim("betterbuy", 0, c) && !Moments.FedByHim("betterbuy", 0, new MomentsConfig { Feed = false }) && !Moments.FedByHim("autoitem", 0, c),
            "算理她：开关开着、而且是他喂的");
        Check(Moments.FoodFactor("Gift") > Moments.FoodFactor("Snack") && Moments.FoodFactor("Snack") > Moments.FoodFactor("Meal") && Moments.FoodFactor("Drug") < 1 && Moments.FoodFactor(null) == 1,
            "礼物 > 零食 > 正餐、饮料 > 药");
        var m = new Morale(50, null, DateTime.MinValue);
        string moved = null; m.Moved += (d, w) => moved = w + d.ToString("0.#");
        m.Fed(t0, mc, 3, 10);
        Check(m.Value > 50 && m.LastUserTalk == t0 && moved?.StartsWith("喂了她") == true, "喂了：心气涨、算理她（不冷落）");
        double v = m.Value;
        m.Fed(t0.AddMinutes(3), mc, 3, 10, "送了礼物");
        Check(m.Value == v && m.LastUserTalk == t0.AddMinutes(3) && moved == "送了礼物0", "冷却里再喂：不加分，但照样算理她、照样飘一下");

        // 掉档嘀咕
        var mb = new Moments();
        Check(mb.BandDropped(t0, 60, null, c) == null, "第一拍只记下在哪档");
        Check(mb.BandDropped(t0.AddMinutes(1), 45, null, c)?.Name == "有点低落", "从平常掉到平常以下：嘀咕");
        Check(mb.BandDropped(t0.AddMinutes(2), 35, null, c) == null, "隔得不够（默认两小时）：这次不嘀咕");
        Check(mb.BandDropped(t0.AddHours(3), 25, MoraleStyle.Angry, c)?.Name == "很生气", "隔够了再往下掉：按样子换说法");
        Check(mb.BandDropped(t0.AddHours(6), 60, null, c) == null && mb.BandDropped(t0.AddHours(7), 70, null, c) == null, "往上走不嘀咕");
        var mb2 = new Moments();
        mb2.BandDropped(t0, 90, null, c);
        Check(mb2.BandDropped(t0.AddMinutes(1), 70, null, c) == null, "高兴的档位往下落（还在平常以上）：不嘀咕");
        var mb3 = new Moments();
        mb3.BandDropped(t0, 60, null, c);
        Check(mb3.BandDropped(t0.AddMinutes(1), 30, null, new MomentsConfig { BandLine = false }) == null, "关了就不嘀咕");
        Check(Moments.BandInstruction(MoraleBand.Of(25, MoraleStyle.Sharp), "他好久没跟你说话了").Contains(MoraleBand.Of(25, MoraleStyle.Sharp).Mutter) && Moments.BandInstruction(MoraleBand.Of(25), null).Contains(MoraleBand.Of(25).Mutter),
            "给模型的说明：掉到哪档、为什么、带什么情绪");
    }
}
