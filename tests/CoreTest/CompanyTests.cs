#nullable enable
using System;
using System.IO;
using System.Linq;
using LolisChat.Features.Bond;

/// <summary>陪伴多少小时：从 Steam 的配置里取哪个数、后来才加的一样怎么补、换了来源怎么算。</summary>
internal static partial class Program
{
    private static void CompanyMilestones()
    {
        Console.WriteLine("[里程碑] 陪伴多少小时");
        const string Vdf = """
            "UserLocalConfigStore"
            {
            	"friends" { "1920960" { "Playtime" "1" } "名字" "带 \"引号\" 和 { 括号" }
            	"Software"
            	{
            		"Valve"
            		{
            			"Other" { "apps" { "1920960" { "Playtime" "2" } } }
            			"steam"
            			{
            				"apps"
            				{
            					"730" { "Playtime" "3" }
            					"1920960"
            					{
            						"LastPlayed"		"1798000000"
            						"cloud" { "Playtime" "4" }
            						"Playtime"		"75491"
            					}
            				}
            			}
            		}
            	}
            	"apptickets" { "1920960" "0a0b" }
            	"apps" { "1920960" { "Playtime" "5" } }
            }
            """;
        string? Find(string text, string app = "1920960") => SteamVdf.Find(new StringReader(text), "Software", "Valve", "Steam", "apps", app, "Playtime");
        Check(Find(Vdf) == "75491" && Find(Vdf, "730") == "3", "同一个编号在好几处出现：只认那条路径上的", Find(Vdf));
        Check(Find(Vdf, "999") == null && Find("") == null && Find(Vdf.Substring(0, Vdf.IndexOf("\"cloud\"", StringComparison.Ordinal))) == null && Find("}}}\"a\"") == null, "没装过、空的、写到一半的：没有，不出错");

        var day = new DateTime(2026, 12, 25);
        MilestoneCounts Hours(double? h, string from = "steam:1") => new MilestoneCounts { SongMinutes = 700, Company = h is double x ? new CompanyTime(x, from) : null };
        string Names(MilestoneState s) => string.Join("、", s.Reached.Where(r => r.Key == "company").Select(r => Milestones.NameOf(r) + (r.Day == null ? "" : " " + r.Day)));
        // 旧的状态文件：别的几样数过了，没有「陪伴」这一样
        var (old, _) = Milestones.Check(new MilestoneState(), Hours(null), day);
        old.Counted = null;
        var (wait, none) = Milestones.Check(old, Hours(null), day);
        Check(none.Count == 0 && Names(wait) == "" && Milestones.Rows(wait, Hours(null), day).All(r => !r.Name.Contains("陪伴")), "还没读到多久：先不数，回忆册里也不列");
        var (first, news) = Milestones.Check(wait, Hours(1258.2), day);
        Check(news.Count == 0 && Names(first) == "陪伴 100 小时、陪伴 500 小时、陪伴 1000 小时" && !Milestones.Same(wait, first), "头一回数：早就到了的直接补上，不当成今天到的，不发奖", Names(first));
        Check(string.Join("｜", Milestones.Rows(first, Hours(1258.2), day).Where(r => r.Name.Contains("陪伴")).Select(r => r.Name + "：" + r.Tip)) == "陪伴 1000 小时：已经达成｜陪伴 2000 小时：还差 742 小时", "回忆册里列着，写着离下一枚还差多少");
        var (later, hit) = Milestones.Check(first, Hours(2000), day.AddDays(40));
        Check(hit.Single() is { Key: "company", At: 2000, Day: "2027-02-03" }, "以后真到了的：算那天到的");
        Check(Milestones.Check(later, Hours(null), day.AddDays(41)) is { news.Count: 0 } gone && Milestones.Same(gone.state, later)
            && Milestones.Rows(later, Hours(null), day).Single(r => r.Name.Contains("陪伴")).Name == "陪伴 2000 小时", "一时读不到：到过的留着");
        var (other, jump) = Milestones.Check(later, Hours(3100, "vpet"), day.AddDays(42));
        Check(jump.Count == 0 && Names(other).EndsWith("陪伴 3000 小时"), "换了账号、改用 VPet 自己的统计，数字一下跳过去：补上，不发奖");
        Check(Milestones.Check(other, Hours(5001, "vpet"), day.AddDays(99)).news.Single().At == 5000 && Milestones.Check(other, Hours(80, "steam:2"), day.AddDays(99)) is { news.Count: 0 } less && Names(less.state) == Names(other), "之后照常；变小了也不收回");
        var (fresh, all) = Milestones.Check(new MilestoneState(), Hours(120), day);
        Check(all.Any(n => n.Key == "company" && n.Day == null) && fresh.Counted!["company"] == "steam:1", "全新装上：和别的一起补，弹一张卡");
    }
}
