#nullable enable
using System;
using System.IO;
using System.Linq;
using LolisChat.Features.Bond;

/// <summary>皮肤带上 VPet 界面的那套颜色（和 mod\theme 里那份主题文件对着看）；飘落的几个数。</summary>
internal static partial class Program
{
    private static void SkinTests()
    {
        Console.WriteLine("[皮肤] VPet 界面的配色、飘落的几个数");
        string[] keys = "Primary PrimaryLight PrimaryLighter PrimaryDark PrimaryDarker Secondary SecondaryLight SecondaryLighter SecondaryDark SecondaryDarker DARKPrimary DARKPrimaryLight DARKPrimaryLighter DARKPrimaryDark DARKPrimaryDarker ShadowColor".Split(' ');
        string file = File.ReadAllText(Path.Combine(RepoRoot(), "mod", "theme", "lolischat.lps")).Replace("\r", "");
        Check(file == PetPalette.ThemeFile("LolisChat", new LookColor(0x5B, 0x6B, 0x85)), "VPet 主题列表里那份：颜色就是没穿皮肤时主面板的强调色配出来的");
        foreach (var look in Looks.All.Where(l => l.Kind == LookKind.Panel))
        {
            var c = PetPalette.From(look.Dress!.Accent!.Value);
            Check(c.Keys.OrderBy(k => k).SequenceEqual(keys.OrderBy(k => k)), $"「{look.Name}」：VPet 主题要的颜色一个不缺");
            double On(string paper, LookColor ink) => LookColor.Contrast(c[paper], ink);
            Check(new[] { "Primary", "PrimaryLight", "PrimaryLighter", "PrimaryDark", "Secondary", "SecondaryLight", "SecondaryLighter" }.All(k => On(k, LookColor.Black) >= 7)
                && new[] { "DARKPrimary", "DARKPrimaryDark", "DARKPrimaryDarker" }.All(k => On(k, LookColor.White) >= 4.5) && On("PrimaryLighter", c["DARKPrimary"]) >= 3, $"「{look.Name}」：浅底黑字、深底白字、浅底上强调色的字都看得清");
            Check(c["PrimaryLighter"].Light > c["PrimaryLight"].Light && c["PrimaryLight"].Light > c["Primary"].Light && c["Primary"].Light > c["PrimaryDark"].Light && c["PrimaryDark"].Light > c["PrimaryDarker"].Light && c["PrimaryDarker"].Light > c["DARKPrimary"].Light, $"「{look.Name}」：深浅的次序和 VPet 自带的主题一样");
        }

        // 飘落的几个数；怎么飘、怎么堆在 LiveTests
        const double w = 540, h = 680;
        var laid = FallPlan.Scatter(40, 6, w, h, 7);
        Check(laid.Count == 40 && laid.All(p => p.X >= 0 && p.X < w && p.Y >= 0 && p.Y < h && p.Scale is > 0.4 and < 1.2) && laid.Select(p => p.Kind).Distinct().Count() == 6, "小样上不动的那一把：都在纸上，几种图都用到");
        Check(FallPlan.Scatter(40, 6, w, h, 7).SequenceEqual(laid), "种子一样，摆得就一样");
        double near = laid.SelectMany((a, i) => laid.Skip(i + 1).Select(b => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)))).Min();
        Check(near > 25, "散得匀，不挤成一堆", near.ToString("0"));
        Check(FallPlan.PerMillion(4) > FallPlan.PerMillion(12) * 3 && FallPlan.PerMillion(0) <= 170 && FallPlan.PerMillion(500) >= 10, "细碎的多，花瓣那么大的稀稀几片；图画得太大也不会出怪数");
    }
}
