using System;
using LolisChat.Features.Companion;

/// <summary>样子跟着心气：开心 / 平常 / 低落怎么分，健康低时不插手。</summary>
internal static partial class Program
{
    private static void MoodLookTests()
    {
        Console.WriteLine("[样子跟着心气] 分档、换档留余量、健康优先");
        var mc = new MoraleConfig();
        Check(mc.LookByMorale && MoodLook.Of(65, false, mc, null) == Look.Happy && MoodLook.Of(64.9, false, mc, null) == Look.Normal && MoodLook.Of(10, false, mc, null) == Look.Normal,
            "样子：心气 65 以上开心，别的时候平常（低落见 HurtTests）");
        Check(MoodLook.Of(63.5, false, mc, Look.Happy) == Look.Happy && MoodLook.Of(62.9, false, mc, Look.Happy) == Look.Normal && MoodLook.Of(64, false, mc, Look.Normal) == Look.Normal, "样子：在线边上晃不来回切，要多走两点才换");
        Check(MoodLook.Of(80, false, mc, Look.Low) == Look.Happy && MoodLook.Of(80, true, mc, Look.Happy) == Look.Low, "样子：一下变很多就直接到位");
        // 被哄好：先拦着，等她闲站着再换样子
        var t = new System.DateTime(2026, 12, 24, 15, 0, 0);
        System.DateTime S(double sec) => t.AddSeconds(sec);
        var cheer = new CheerUp();
        Check(!cheer.Hold(Look.Low, Look.Low, t, t) && !cheer.Hold(Look.Normal, Look.Happy, t, t) && !cheer.Hold(null, Look.Normal, t, t) && !cheer.Hold(Look.Low, null, t, t) && !cheer.Waiting, "被哄好：不是从低落缓过来的、这会儿不归心气管的，不拦");
        Check(!cheer.Hold(Look.Low, Look.Normal, t.AddMinutes(-11), t) && !cheer.Hold(Look.Low, Look.Normal, System.DateTime.MinValue, t), "被哄好：最近没人理她，是自己缓过来的，不拦");
        Check(cheer.Hold(Look.Low, Look.Normal, t.AddMinutes(-3), t) && cheer.Waiting && cheer.Hold(Look.Low, Look.Happy, t.AddMinutes(-3), S(59)), "被哄好：先拦着，变得很开心也一样");
        Check(!cheer.Hold(Look.Low, Look.Low, t, S(59.5)) && !cheer.Waiting && cheer.Hold(Look.Low, Look.Normal, t, S(100)) && cheer.Hold(Look.Low, Look.Normal, t, S(159)), "被哄好：等的时候又低落下去就作罢，下回重新等");
        cheer.Played(S(160));
        Check(!cheer.Waiting && !cheer.Hold(Look.Low, Look.Normal, S(7100), S(7100)) && cheer.Hold(Look.Low, Look.Normal, S(7400), S(7400)), "被哄好：演过以后两小时内照换，不再拦");
        Check(!cheer.Hold(Look.Low, Look.Normal, S(7400), S(7460)) && !cheer.Hold(Look.Low, Look.Normal, S(7461), S(7461)), "被哄好：60 秒还没等到就只换样子，不会又从头拦起");
        Check(MoodLook.HealthDecides(60, 0) && !MoodLook.HealthDecides(60.1, 0) && MoodLook.HealthDecides(54, 40) && !MoodLook.HealthDecides(55, 40) && MoodLook.HealthDecides(48, 80) && !MoodLook.HealthDecides(49, 80),
            "样子：健康低（生病、状态差）仍由 VPet 按健康算，线和 VPet 一致");
    }
}
