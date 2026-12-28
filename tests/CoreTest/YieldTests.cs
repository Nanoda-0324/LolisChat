using System;
using LolisChat.Features.Maintenance;

/// <summary>全屏时让路：什么时候让、什么时候恢复。</summary>
internal static partial class Program
{
    private static void YieldTests()
    {
        Console.WriteLine("[全屏让路] 稳住才让，一退出就恢复");
        var t = new DateTime(2026, 12, 26, 20, 0, 0);
        var y = new YieldLogic();
        bool? At(double s, bool full) => y.Step(t.AddSeconds(s), full);
        Check(At(0, false) == null && At(2, true) == null && At(4, false) == null && At(6, true) == null && At(10, true) == null && !y.On, "闪一下、没稳住：不动");
        Check(At(12, true) == true && y.On && At(14, true) == null, "稳住六秒：让一次，之后不重复");
        Check(At(16, false) == false && !y.On && At(18, false) == null, "一退出就恢复");
        Check(At(20, true) == null && At(-100, true) == null && At(-96, true) == null && At(-94, true) == true, "钟往回拨：重新数，不会卡住");
        Check(At(-200, true) == null && y.On, "让着的时候拨钟：还让着");
        Check(new YieldConfig().Enabled, "默认开");
    }
}
