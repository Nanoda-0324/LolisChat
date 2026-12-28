using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;

/// <summary>桌宠本体：自理、夜间睡眠、存档自检、实况补全。</summary>
internal static partial class Program
{
    private static void SelfCareTests()
    {
        Console.WriteLine("[自理] 歇够才挑、各种不挑的情况、按心情挑、倍率、正在干什么");
        DateTime At(int h, int m, int s = 0) => new DateTime(2026, 11, 30, h, m, s);
        var cfg = new LolisChat.Features.Life.SelfCareConfig { RestMinMinutes = 5, RestMaxMinutes = 5, UserQuietMinutes = 3 };
        var env = new LolisChat.Features.Life.SelfCareEnv { PetState = "Nomal", Mode = "Nomal", FoodRatio = 1, DrinkRatio = 1 };
        var L = new LolisChat.Features.Life.SelfCareLogic(new Random(1));

        Check(!L.Tick(cfg, At(10, 0), env).Pick, "刚闲下来不挑");
        Check(!L.Tick(cfg, At(10, 4), env).Pick, "歇不满 5 分钟不挑");
        Check(L.Tick(cfg, At(10, 5), env).Pick, "歇满就挑");
        L.NotePicked(At(10, 5), true);
        Check(!L.Tick(cfg, At(10, 6), env).Pick, "挑过以后重新歇");

        var busy = env; busy.PetState = "Work";
        L.Tick(cfg, At(10, 20), busy);
        Check(!L.Tick(cfg, At(10, 21), env).Pick, "干完活回到空闲：从头歇");
        Check(L.Tick(cfg, At(10, 26), env).Pick, "又歇满 5 分钟：挑");

        L.NoteUserSpoke(At(10, 27));
        L.NotePicked(At(10, 20), true);
        L.Tick(cfg, At(10, 20), env);
        Check(!L.Tick(cfg, At(10, 28), env).Pick, "他刚说过话不挑");
        Check(L.Tick(cfg, At(10, 30), env).Pick, "安静 3 分钟后挑");

        L.NotePicked(At(10, 30), false);
        L.Tick(cfg, At(10, 30), env);
        Check(!L.Tick(cfg, At(10, 36), env).Pick, "开工失败退避 10 分钟");
        Check(L.Tick(cfg, At(10, 41), env).Pick, "退避完再试");

        L.RestFor(At(10, 41), 20);
        L.Tick(cfg, At(10, 41), env);
        Check(!L.Tick(cfg, At(10, 55), env).Pick && L.Tick(cfg, At(11, 1), env).Pick, "她决定歇着：20 分钟内不再挑");
        Check(L.PreferLocal(cfg), "她说过一次歇着 → 下次本地挑，不再问她");
        L.ResetRests();
        Check(!L.PreferLocal(cfg), "开了活就清零，下次照常问她");

        // 工作频率调低以后一歇一两个小时：改档位、没开成工、她说先歇着，都不该再白歇一整轮
        var slow = new LolisChat.Features.Life.SelfCareConfig { RestMinMinutes = 60, RestMaxMinutes = 60, UserQuietMinutes = 3 };
        var S = new LolisChat.Features.Life.SelfCareLogic(new Random(1));
        S.Tick(slow, At(10, 0), env);
        Check(!S.Tick(slow, At(10, 20), env).Pick && S.Tick(cfg, At(10, 20), env).Pick, "歇到一半把工作频率调高：马上按新的算，不等旧的歇完");
        S.NotePicked(At(10, 20), false);
        Check(!S.Tick(slow, At(10, 29), env).Pick && S.Tick(slow, At(10, 30), env).Pick, "开工失败：10 分钟后就再试，不从头歇");
        S.RestFor(At(10, 30), 20);
        Check(!S.Tick(slow, At(10, 49), env).Pick && S.Tick(slow, At(10, 50), env).Pick, "她说先歇着：到点就本地挑，不再多歇一整轮");
        S.NotePicked(At(10, 50), true);
        S.Tick(slow, At(10, 51), busy);
        Check(!S.Tick(slow, At(11, 40), env).Pick && !S.Tick(slow, At(12, 39), env).Pick && S.Tick(slow, At(12, 40), env).Pick, "真干完一件：照样歇满");

        var night = env; night.Night = true;
        var d = L.Tick(cfg, At(23, 30), night);
        Check(!d.Pick && d.Log != null && d.Log.Contains("夜里"), "夜里不挑，记一句");
        Check(L.Tick(cfg, At(23, 31), night).Log == null, "同一原因不重复记");
        var hungry = env; hungry.FoodRatio = 0.1;
        Check(!L.Tick(cfg, At(11, 0), hungry).Pick, "饿了不挑");
        var foreign = env; foreign.YieldingTo = "VPet.Plugin.SelfCare";
        Check(L.Tick(cfg, At(11, 0), foreign).Log.Contains("VPet.Plugin.SelfCare"), "别的自理 mod 在就让路");
        Check(cfg.YieldingTo(new[] { "VPet-Simulator.Core", "VPet.Plugin.SelfCare" }) == "VPet.Plugin.SelfCare" && cfg.YieldingTo(new[] { "VPet-Simulator.Core" }) == null
            && new LolisChat.Features.Life.SelfCareConfig { YieldTo = "A.Care，B.Care; " }.YieldList().Count == 2, "让路名单：默认认得工坊 SelfCare，能写好几个（逗号、分号都行）");
        var ill = env; ill.Mode = "Ill";
        Check(!L.Tick(cfg, At(11, 0), ill).Pick, "生病不挑");

        var opts = new List<LolisChat.Features.Life.ActOption>
        {
            new LolisChat.Features.Life.ActOption { Kind = LolisChat.Features.Life.ActKind.Work, Name = "文案", LevelLimit = 0, Minutes = 30 },
            new LolisChat.Features.Life.ActOption { Kind = LolisChat.Features.Life.ActKind.Study, Name = "学书法", LevelLimit = 0, Minutes = 20 },
            new LolisChat.Features.Life.ActOption { Kind = LolisChat.Features.Life.ActKind.Play, Name = "看电视", LevelLimit = 0, Minutes = 15 },
            new LolisChat.Features.Life.ActOption { Kind = LolisChat.Features.Life.ActKind.Play, Name = "高级游戏", LevelLimit = 999, Minutes = 15 },
        };
        var rnd = new Random(7);
        bool allPlay = Enumerable.Range(0, 30).All(_ => LolisChat.Features.Life.SelfCareLogic.Choose(opts, 10, 0.3, 0.66, rnd).Name == "看电视");
        Check(allPlay, "心情低只挑玩耍，等级不够的不挑");
        var picks = Enumerable.Range(0, 60).Select(_ => LolisChat.Features.Life.SelfCareLogic.Choose(opts, 10, 0.9, 0.66, rnd).Name).ToList();
        Check(picks.Contains("文案") && picks.Contains("学书法") && !picks.Contains("看电视"), "心情好在工作/学习里挑（修了 2/3 整数除法）");
        Check(LolisChat.Features.Life.SelfCareLogic.Choose(opts.Where(o => o.LevelLimit > 10).ToList(), 10, 0.9, 0.66, rnd) == null, "一件都够不着返回 null（不死循环）");
        Check(LolisChat.Features.Life.SelfCareLogic.Multiplier(260, 10) == 13 && LolisChat.Features.Life.SelfCareLogic.Multiplier(5, 10) == 1
            && LolisChat.Features.Life.SelfCareLogic.Multiplier(9999, 0) == 400, "倍率：260级清屏 13 倍；等级不够 1 倍；封顶 4000");
        Check(LolisChat.Features.Life.SelfCareLogic.Find(opts, "书法")?.Name == "学书法" && LolisChat.Features.Life.SelfCareLogic.Find(opts, "看电视吧")?.Name == "看电视",
            "按名字找：包含 / 被包含都认");

        L.SetPendingSource(LolisChat.Features.Life.ActSource.Self);
        L.OnWorkStart("学书法", LolisChat.Features.Life.ActKind.Study, 20, At(12, 0));
        Check(L.Fragment(At(12, 8), true) == "你正在学：学书法（自己想做的，大概还要 12 分钟）", "实况：自己挑的 + 剩余时间");
        Check(L.Fragment(At(12, 8), false) == null, "不在干活就不报");
        L.OnWorkEnd();
        L.OnWorkStart("文案", LolisChat.Features.Life.ActKind.Work, 30, At(13, 0));
        Check(L.Fragment(At(13, 1), true).Contains("不是你挑的"), "没登记来源的算别人让干的");

        var mc = new LolisChat.Features.Life.SelfCareConfig { ModelPickChance = 1, ModelPickDailyCap = 2 };
        bool Use(DateTime t) => L.WantModel(mc, t) && L.UseModel(mc, t);
        Check(Use(At(9, 0)) && Use(At(9, 1)) && !Use(At(9, 2)), "模型挑活按天封顶");
        Check(L.WantModel(mc, At(9, 3).AddDays(1)), "第二天重新计数");
        // 专项复查 02：今天的次数存盘，重启（新对象）后接着算
        var l2 = new LolisChat.Features.Life.SelfCareLogic(new Random(1));
        bool U2(DateTime t) => l2.WantModel(mc, t) && l2.UseModel(mc, t);
        U2(At(10, 0)); U2(At(10, 1));
        var l3 = new LolisChat.Features.Life.SelfCareLogic(new Random(1));
        l3.RestoreModelUse(l2.ModelUse.day, l2.ModelUse.count);
        Check(!l3.WantModel(mc, At(10, 2)), "模型挑活：重启后接着算，用完的不会又能用");
        Check(!l3.WantModel(mc, At(10, 2)) && l3.ModelUse.count == 2, "只掷骰子不占次数");
        // 专项复查 08：请求在路上时他开口了 / 自理关了，回来的挑活作废
        var l4 = new LolisChat.Features.Life.SelfCareLogic(new Random(1));
        var cq = new LolisChat.Features.Life.SelfCareConfig();
        Check(l4.StillWanted(cq, At(11, 0), At(11, 1)), "没人打扰：照常开工");
        l4.NoteUserSpoke(At(11, 0).AddSeconds(30));
        Check(!l4.StillWanted(cq, At(11, 0), At(11, 1)), "请求在路上时他开口了：作废");
        Check(!new LolisChat.Features.Life.SelfCareLogic().StillWanted(new LolisChat.Features.Life.SelfCareConfig { Enabled = false }, At(11, 0), At(11, 1)), "自理被关了：作废");
        Check(new LolisChat.Features.Life.SelfCareConfig().ModelPickChance == 0.3, "默认三成问她");
        string p = LolisChat.Features.Life.SelfCareLogic.ModelPrompt(At(14, 5), 0.5);
        string sysP = LolisChat.Features.Life.SelfCareLogic.SilentSystem(opts, 10);
        Check(sysP.Contains("学习：学书法(20分)") && !sysP.Contains("高级游戏") && sysP.Length < 200 && p == "14:05，心情 50%",
            "挑活请求最小：一句规矩 + 够得着的活；user 只有时间和心情");
        Check(LolisChat.Features.Life.SelfCareLogic.ParsePick(opts, 10, "学书法")?.Name == "学书法"
            && LolisChat.Features.Life.SelfCareLogic.ParsePick(opts, 10, "「学书法」。")?.Name == "学书法"
            && LolisChat.Features.Life.SelfCareLogic.ParsePick(opts, 10, "歇") == null
            && LolisChat.Features.Life.SelfCareLogic.ParsePick(opts, 10, "高级游戏") == null, "认回复：带括号也认；「歇」和够不着的不开");
        var cheer = new List<LolisChat.Features.Life.ActOption> { new LolisChat.Features.Life.ActOption { Kind = LolisChat.Features.Life.ActKind.Work, Name = "\\应援/", Minutes = 60 } };
        Check(LolisChat.Features.Life.SelfCareLogic.ParsePick(cheer, 10, "/应援/")?.Name == "\\应援/", "符号写反了也认（\\应援/ ↔ /应援/）");
        var lowChance = new LolisChat.Features.Life.SelfCareConfig { ModelPickChance = 0 };
        Check(!new LolisChat.Features.Life.SelfCareLogic().WantModel(lowChance, At(9, 0)), "比例 0 = 从不问、全部本地挑");
    }

    private static void StateExtrasTests()
    {
        Console.WriteLine("[实况补全] 困倦度、离开标记、回复模式、前台开关");
        DateTime At(int h, int m, int s = 0) => new DateTime(2026, 11, 30, h, m, s);
        Check(StateExtras.Nightly(At(14, 0)) == null && StateExtras.Nightly(At(7, 30)) == null, "白天没有困倦");
        Check(StateExtras.Nightly(At(22, 10)).Contains("撑得住") && StateExtras.Nightly(At(0, 30)).Contains("刚开始犯困")
            && StateExtras.Nightly(At(2, 0)).Contains("困得厉害") && StateExtras.Nightly(At(4, 0)).Contains("迷糊")
            && StateExtras.Nightly(At(6, 0)).Contains("天快亮"), "夜越深越困（22/0/2/4/6 点）");

        var a = StateExtras.Away("2026-11-30 01:00:00|monitor-off", At(1, 0, 30), 0);
        Check(a.Away && !a.Delete && a.At == At(1, 0), "刚熄屏 1 分钟内：算离开（手还在鼠标上不算回来）");
        Check(StateExtras.Away("2026-11-30 01:00:00", At(1, 10), 300).Away, "10 分钟没动：仍离开");
        var back = StateExtras.Away("2026-11-30 01:00:00", At(1, 10), 5);
        Check(!back.Away && back.Delete, "过了 1 分钟又动了键鼠：当他回来，删标记");
        Check(StateExtras.Away("2026-11-29 12:00:00", At(1, 0), 9999).Delete, "超过 12 小时：作废");
        Check(StateExtras.Away("乱写的", At(1, 0), 9999).Delete, "读不出时间：作废");
        Check(!StateExtras.Away(null, At(1, 0), 0).Away, "没文件：不离开");
        Check(StateExtras.AwayFragment.StartsWith("他熄屏走了"), "离开片段：不带几点走的（写了她就提自己等了多久）");

        Check(StateExtras.ReplyMode("verbose").StartsWith("回复：详尽") && StateExtras.ReplyMode(" 详细 ") != null, "详尽模式出现在实况");
        Check(StateExtras.ReplyMode(null) == null && StateExtras.ReplyMode("concise") == null, "默认精简不占实况");
        Check(StateExtras.ForegroundOff("off") && StateExtras.ForegroundOff("关") && !StateExtras.ForegroundOff(null) && !StateExtras.ForegroundOff("on"), "前台开关");
    }

    private static void SaveGuardTests()
    {
        Console.WriteLine("[存档自检] 编号/等级解析、水位判定、挑恢复源、换档目标解析");
        Check(LolisChat.Features.Maintenance.SaveGuard.ParseId("Save_103.lps") == 103 && LolisChat.Features.Maintenance.SaveGuard.ParseId("Save_a1b2c3.lps") == 0
            && LolisChat.Features.Maintenance.SaveGuard.ParseId("x.lps") == 0, "编号：数字认、十六进制 hash 和无下划线给 0");
        Check(LolisChat.Features.Maintenance.SaveGuard.ParseLevel("money#1:|Level#147:|") == 147 && LolisChat.Features.Maintenance.SaveGuard.ParseLevel("money#1") == -1, "等级：Level#N");
        LolisChat.Features.Maintenance.SaveGuard.ParseState("{\n  \"baselineId\": 120,\n  \"baselineLevel\": 147\n}", out int bid, out int blv);
        Check(bid == 120 && blv == 147, "读 state.json 水位");
        string st = LolisChat.Features.Maintenance.SaveGuard.FormatState(130, 150, 0, 42, new DateTime(2026, 11, 30, 1, 2, 3));
        LolisChat.Features.Maintenance.SaveGuard.ParseState(st, out bid, out blv);
        Check(bid == 130 && blv == 150 && st.Contains("\"updatedAt\": \"2026-11-30 01:02:03\""), "写出来的 state.json 能读回");

        var ok = LolisChat.Features.Maintenance.SaveGuard.Judge(125, 148, 120, 147);
        Check(!ok.Foreign && ok.BaseChanged && ok.NewBaseId == 125 && ok.NewBaseLevel == 148, "正常：水位往上抬");
        Check(!LolisChat.Features.Maintenance.SaveGuard.Judge(120, 147, 120, 147).BaseChanged, "没变化不写水位");
        Check(LolisChat.Features.Maintenance.SaveGuard.Judge(125, 1, 120, 147).Foreign, "等级掉到 1：判为别人的档");
        Check(LolisChat.Features.Maintenance.SaveGuard.Judge(3, 147, 120, 147).Foreign, "编号倒退：判为别人的档");
        Check(!LolisChat.Features.Maintenance.SaveGuard.Judge(3, 1, -1, -1).Foreign, "没有水位记录：不判");

        var t0 = new DateTime(2026, 11, 30);
        var cands = new[]
        {
            new LolisChat.Features.Maintenance.SaveCandidate { Path = "a", Level = 147, Time = t0 },
            new LolisChat.Features.Maintenance.SaveCandidate { Path = "b", Level = 147, Time = t0.AddHours(1) },
            new LolisChat.Features.Maintenance.SaveCandidate { Path = "c", Level = 1, Time = t0.AddHours(2) },
            new LolisChat.Features.Maintenance.SaveCandidate { Path = "d", Level = -1, Time = t0.AddHours(3) },
        };
        Check(LolisChat.Features.Maintenance.SaveGuard.PickBest(cands, 147, out _)?.Path == "b", "挑等级最高、同级最新的");
        Check(LolisChat.Features.Maintenance.SaveGuard.PickBest(cands.Skip(2), 147, out string why) == null && why.Contains("不敢"), "最好的也低于水位：不换");
        Check(LolisChat.Features.Maintenance.SaveGuard.PickBest(Array.Empty<LolisChat.Features.Maintenance.SaveCandidate>(), 1, out why) == null && why.Contains("找不到"), "没候选：不换");

        string root = Path.Combine(Path.GetTempPath(), "lolischat_sg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Saves"));
        Directory.CreateDirectory(Path.Combine(root, "Saves_BKP"));
        File.WriteAllText(Path.Combine(root, "Saves", "Save_7.lps"), "x");
        File.WriteAllText(Path.Combine(root, "Saves_BKP", "Save_9.lps"), "x");
        File.WriteAllText(Path.Combine(root, "Saves_BKP", "Save_ff00.lps"), "x");
        Check(LolisChat.Features.Maintenance.SaveGuard.ResolveSavePath(root, "Save_9.lps\r\n多余的行")?.EndsWith("Save_9.lps") == true, "文件名：Saves_BKP 里也找，只认第一行");
        Check(LolisChat.Features.Maintenance.SaveGuard.ResolveSavePath(root, "7")?.EndsWith("Save_7.lps") == true, "纯编号 → Saves\\Save_N.lps");
        Check(LolisChat.Features.Maintenance.SaveGuard.ResolveSavePath(root, "Save_8.lps") == null, "不存在返回 null");
        Check(LolisChat.Features.Maintenance.SaveGuard.MaxIdOnDisk(root) == 9, "磁盘上最大编号（含 BKP，忽略 hash 名）");
        Check(LolisChat.Features.Maintenance.SaveGuard.ReadSaveText(Path.Combine(root, "Saves", "Save_7.lps")) == null, "太短的不当存档");
        File.WriteAllText(Path.Combine(root, "Saves", "Save_7.lps"), "money#1:|Level#5:|" + new string('x', 600));
        Check(LolisChat.Features.Maintenance.SaveGuard.ReadSaveText(Path.Combine(root, "Saves", "Save_7.lps")) != null, "像存档的能读");
        Directory.Delete(root, true);
    }

    private static void NightTests()
    {
        DateTime At(int d, int h, int m, int s = 0) => new DateTime(2026, 11, d, h, m, s);
        var cfg = new LolisChat.Features.Companion.NightSleepConfig();
        var A = LolisChat.Features.Companion.NightAction.Announce;
        var Z = LolisChat.Features.Companion.NightAction.Sleep;
        var N = LolisChat.Features.Companion.NightAction.None;

        Console.WriteLine("[夜间睡眠·窗口] 跨零点、from==to 关闭、写错用默认");
        {
            Check(cfg.InWindow(At(30, 23, 0)) && cfg.InWindow(At(30, 7, 59)) && !cfg.InWindow(At(30, 8, 0)) && !cfg.InWindow(At(30, 22, 59)), "23:00–08:00 跨零点");
            var same = new LolisChat.Features.Companion.NightSleepConfig { From = "01:00", To = "01:00" };
            Check(!same.InWindow(At(30, 1, 0)), "from==to 视为关闭");
            var bad = new LolisChat.Features.Companion.NightSleepConfig { From = "25:99" };
            Check(bad.InWindow(At(30, 23, 30)), "时间写错退回默认 23:00");
            var off = new LolisChat.Features.Companion.NightSleepConfig { Enabled = false };
            Check(!off.InWindow(At(30, 2, 0)), "enabled=false 不干预");
        }

        Console.WriteLine("[夜间睡眠·流程] 一到点就说一句 → 4 秒后睡（不管刚才聊没聊）；被叫醒后静默 15 分钟睡回去，他说话会重来");
        {
            var n = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            Check(n.Tick(cfg, At(30, 22, 59), "Nomal", true).Action == N, "白天不干预");
            n.NoteUserActivity(At(30, 22, 59, 30));
            Check(n.Tick(cfg, At(30, 23, 0), "Nomal", true).Action == A, "23:00 一到：刚聊过也直接说睡前那句");
            Check(n.Tick(cfg, At(30, 23, 0, 6), "Nomal", true).Action == N, "说完等几秒，让她把哈欠打完");
            Check(n.Tick(cfg, At(30, 23, 0, 7), "Nomal", true).Action == Z, "7 秒后躺下");
            Check(n.Tick(cfg, At(30, 23, 0, 10), "Nomal", true).Action == Z, "没睡下去就继续按（隔 3 秒）");
            n.Tick(cfg, At(30, 23, 1), "Sleep", true);
            var d = n.Tick(cfg, At(30, 23, 10), "Nomal", true);
            Check(d.Action == N && d.Log.Contains("被叫醒"), "被摸醒：重新计时");
            n.NoteUserActivity(At(30, 23, 12));
            Check(n.Tick(cfg, At(30, 23, 26), "Nomal", true).Action == N, "醒着时他 23:12 说过话，23:26 还不到 15 分钟");
            Check(n.Tick(cfg, At(30, 23, 27, 1), "Nomal", true).Action == A, "静默满 15 分钟：说一句睡回去");
            Check(n.LieDown(At(30, 23, 27, 5)) && n.Tick(cfg, At(30, 23, 27, 6), "Nomal", true).Action == N && n.Tick(cfg, At(30, 23, 27, 7), "Sleep", true).Action == N && !n.LieDown(At(30, 23, 27, 8)), "那句带的动作做完了：马上躺，不等满几秒，只躺一次");
            Check(n.Tick(cfg, At(30, 8, 0).AddDays(1), "Sleep", true).Action == LolisChat.Features.Companion.NightAction.Wake, "…这样睡下的，天亮照样叫起来");
            var talk = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            talk.Tick(cfg, At(30, 23, 0), "Nomal", true); talk.NoteUserActivity(At(30, 23, 0, 3));
            Check(!talk.LieDown(At(30, 23, 0, 4)), "…那几秒里他又说了话：先不躺");
            var boot = new LolisChat.Features.Companion.NightSleepLogic(At(30, 23, 40));
            Check(boot.Tick(cfg, At(30, 23, 40, 1), "Nomal", true).Action == A, "夜里刚启动（重启）：直接睡，不重新数静默");
        }

        Console.WriteLine("[夜间睡眠·闸门] 她自己挑的活到点停掉；他让干的活/出门不打断且算在用；不归 LolisChat 管时当白天");
        {
            var o = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            o.Tick(cfg, At(30, 22, 50), "Work", true, ownActivity: true);
            var st = o.Tick(cfg, At(30, 23, 0), "Work", true, ownActivity: true);
            Check(st.Action == LolisChat.Features.Companion.NightAction.StopOwnActivity && st.Log.Contains("自己挑的"), "她自己挑的活：到点停下");
            Check(o.Tick(cfg, At(30, 23, 0, 4), "Nomal", true).Action == A, "停下后马上说睡前那句");
            var n = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            n.Tick(cfg, At(30, 23, 0), "Nomal", true);   // 到点：直接说了睡前那句
            Check(n.Tick(cfg, At(30, 23, 30), "Work", true).Action == N, "他让干的活不打断");
            Check(n.Tick(cfg, At(30, 23, 44), "Nomal", true).Action == N, "干完活算刚互动过");
            Check(n.Tick(cfg, At(30, 23, 45, 1), "Nomal", true).Action == A, "干完 15 分钟后重新说睡前那句（不是一声不吭直接睡）");
            var m = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            Check(m.Tick(cfg, At(30, 23, 50), "Nomal", false).Action == N, "选了别的聊天接口时不管");
            Check(m.Tick(cfg, At(30, 23, 51), "Nomal", true).Action == N, "切回来时从切换那刻重新数");
            Check(m.Tick(cfg, At(30, 23, 50), null, true).Action == N, "拿不到状态这拍跳过");
        }

        Console.WriteLine("[夜间睡眠·天亮] 夜里是我们按睡的 → 08:00 叫起来；被摸醒过、或她自己躺的 → 不管");
        {
            var W = LolisChat.Features.Companion.NightAction.Wake;
            var n = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            n.Tick(cfg, At(30, 22, 59), "Nomal", true);
            n.Tick(cfg, At(30, 23, 0), "Nomal", true);
            Check(n.Tick(cfg, At(30, 23, 0, 7), "Nomal", true).Action == Z, "23:00 按睡");
            n.Tick(cfg, At(30, 23, 1), "Sleep", true);
            Check(n.Tick(cfg, At(30, 7, 59), "Sleep", true).Action == N, "天亮前不动");
            Check(n.Tick(cfg, At(30, 8, 0), null, true).Action == N, "08:00 拿不到状态先等");
            var w = n.Tick(cfg, At(30, 8, 0, 1), "Sleep", true);
            Check(w.Action == W && w.Log.Contains("天亮"), "08:00 还睡着：叫起来");
            Check(n.Tick(cfg, At(30, 8, 0, 2), "Nomal", true).Action == N, "叫起来后白天不再动");
            Check(n.Tick(cfg, At(30, 9, 0), "Sleep", true).Action == N, "白天再躺下（摸的）不管");

            var t = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            t.Tick(cfg, At(30, 22, 59), "Nomal", true);
            t.Tick(cfg, At(30, 23, 0), "Nomal", true);
            t.Tick(cfg, At(30, 23, 0, 7), "Nomal", true);
            t.Tick(cfg, At(30, 23, 1), "Sleep", true);
            t.Tick(cfg, At(30, 23, 5), "Nomal", true);        // 被摸醒
            t.Tick(cfg, At(30, 23, 6), "Sleep", true);        // 他又让她躺下（不是我们按的）
            Check(t.Tick(cfg, At(30, 8, 0, 1), "Sleep", true).Action == N, "最后一觉不是我们按的：天亮不叫");

            var s = new LolisChat.Features.Companion.NightSleepLogic(At(30, 20, 0));
            s.Tick(cfg, At(30, 22, 0), "Sleep", true);
            s.Tick(cfg, At(30, 23, 0), "Sleep", true);
            Check(s.Tick(cfg, At(30, 8, 0, 1), "Sleep", true).Action == N, "入夜前就自己睡着的：天亮不叫");
        }
    }
}
