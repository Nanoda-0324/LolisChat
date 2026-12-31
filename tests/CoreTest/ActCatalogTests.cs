#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;

/// <summary>动作库：形象里有的都列得出来、认得出是谁家的，搜得到，右键看得出用在哪。</summary>
internal static partial class Program
{
    private static void ActCatalogTests()
    {
        // 真的名单：动作包的文件夹，加上从 VPet 自带的画里挑出来的几段（带 ! 的只有低落的画，带 + 的另有低落的一份），和 VPet 1.1 加旅行 DLC 载出来的动画（名字:类型）
        const string pack = "blushhide cheer cheerup clap+ coverears! desire dice dreamtalk dreamtalkhold fighton giggle headpat heartdouble highfive "
            + "highfivegot highfivereach hug+ huggot+ hugreach+ idea intrigued listen mumble! nod note peek+ pillow! pinky pinkygot pinkyreach pout pray proud rpspaper rpsready rpsrock "
            + "rpsscissors salute search shake shoo! showcard showcardhold shrug sittalk sittalkhold sleeppeek sleeptalk sleeptalkhold smug snack speechless squatstay! "
            + "surprised talkwhisper talkwhisperhold tea tugsleeve! wavebye wavehi";
        const string stock = "amusement:Idel aside:Idel bday:Common boring:Idel bubbles:Idel calligraphy:Work climb.left:Move climb.right:Move climb.top.left:Move climb.top.right:Move crawl.left:Move "
            + "crawl.right:Move default:Default drink:Common drink_back_lay:Common drink_front_lay:Common eat:Common eat_back_lay:Common eat_back_lay_2:Common eat_front_lay:Common "
            + "eat_front_lay_2:Common fall.left:Move fall.right:Move fixmenu:Work gift:Common gift_back_lay:Common gift_front_lay:Common grilledsausage:Work levelup:Common like520:Idel "
            + "meow:Idel meowlook:Idel music:Common newyear:StartUP pinch:Common playone:Work playwater:Work raise:Raised_Dynamic removeobject:Work ropeskipping:Work self:Say serious:Say "
            + "shining:Say shutdown:Shutdown shy:Say sidehide_left_main:SideHide_Left_Main sidehide_left_rise:SideHide_Left_Rise sidehide_right_main:SideHide_Right_Main "
            + "sidehide_right_rise:SideHide_Right_Rise sleep:Sleep squat:Idel startup:StartUP state:StateONE study:Work studypaint:Work studytwo:Work switch_down:Switch_Down "
            + "switch_hunger:Switch_Hunger switch_thirsty:Switch_Thirsty switch_up:Switch_Up tennis:Idel think:Common touch_body:Touch_Body touch_head:Touch_Head "
            + "travelpet_General_Subject_Broom:Common travelpet_General_Subject_Carpet:Common travelpet_General_Subject_Sword:Common travelpet_Racing_Subject_RacingCar:Common "
            + "travelpet_Return_Subject:Common travelpet_Seabed_Subject_DolphinRider:Common travelpet_Seabed_Subject_Submarine:Common travelpet_Sea_Ground:Common "
            + "travelpet_Sea_Subject_Yacht:Common travelpet_Single_Subject:Common travelpet_Street_Street_House:Common travelpet_Street_Subject_ArmoredCar:Common "
            + "travelpet_Street_Subject_Convertible:Common travelpet_Street_Subject_Foot:Common travelpet_Street_Subject_GhostFire:Common travelpet_Street_Subject_Scooter:Common "
            + "travelpet_Street_Subject_Tricycle:Common travelsay:Common turn:Touch_Body walk.left:Move walk.left.faster:Move walk.left.slow:Move walk.right:Move walk.right.faster:Move "
            + "walk.right.slow:Move wanttravel:Common workclean:Work workone:Work worktwo:Work yawning:Idel letdown:Common chuckle:Common puff:Common nestle:Common";
        ActArt Cut(ActArt a) => a with { From = OfficialCuts.From.GetValueOrDefault(a.Graph), Mixed = OfficialCuts.Blends(a.Graph) };   // 插进形象里的那几段，照插件层的写法
        var ours = pack.Split(' ').Select(x => Cut(new ActArt(x.TrimEnd('!', '+'), "Common", x.EndsWith('!'), null, x.EndsWith('+')))).ToList();
        var theirs = stock.Split(' ').Select(x => x.Split(':')).Select(x => new ActArt(x[0], x[1], false, x[0] == "workone" ? "文案" : x[1] == "Work" ? "活" + x[0] : null)).Select(Cut).ToList();
        var all = ActCatalog.List(ours.Concat(theirs).Append(new ActArt("ohhhh", "Work", false, "应援")).Append(new ActArt("tb1", "Touch_Body")).Append(new ActArt("文案", "Idel")));
        int Shelf(ActShelf s) => all.Count(e => e.Shelf == s && e.Of == null);
        Check(Shelf(ActShelf.Ours) + Shelf(ActShelf.Low) == 55 && Shelf(ActShelf.Low) == 7, $"动作库：动作包的 55 个都在（平常 {Shelf(ActShelf.Ours)}、低落 {Shelf(ActShelf.Low)}），停住的半段不另算");
        var bare = all.Where(e => e.Shelf != ActShelf.Other && e.Name.All(char.IsAscii)).Select(e => e.Graph).ToList();
        Check(bare.Count == 0 && all.Where(e => e.Shelf == ActShelf.Other).Select(e => e.Graph).SequenceEqual(new[] { "ohhhh", "tb1", "文案" }), "…VPet 自带的都认得、有中文名，别的 mod 的归「其他」" + string.Join("、", bare) + "；" + string.Join("、", all.Where(e => e.Shelf == ActShelf.Other).Select(e => e.Graph)));
        Check(!all.Any(e => e.Graph.Contains("_lay") || e.Graph is "travelpet_Sea_Ground") && all.Any(e => e.Name == "开游艇") && Shelf(ActShelf.Stock) >= 70, $"…碗筷那一层、旅行的布景不算她的动作；VPet 自带 {Shelf(ActShelf.Stock)} 个");
        Check(all.Select(e => e.Name).Distinct().Count() == all.Count && all.Any(e => e.Name == "文案（文案）") && !all.Any(e => !e.Tag && (MoodTag.Moods.Contains(e.Name) || MoodActions.IsAction(e.Name))), "…名字不重，也不和她说话的标签撞");
        var both = all.Where(e => e.Of != null).ToList();
        Check(both.Select(e => e.Name).SequenceEqual(new[] { "低落·鼓掌", "低落·探头", "低落·抱抱", "低落·张手等抱", "低落·抱到了" }) && both.All(e => e is { Shelf: ActShelf.Low, Ours: true, Addable: false }), "…平常也做、低落时换一套画的：低落那一排另有一份，带前缀：" + string.Join("、", both.Select(e => e.Name)));

        // 开关：平常的、低落的各管各的，VPet 自带的没有
        var shut = new ActSwitches(all, new[] { "鼓掌", "低落·抱抱", "抹眼泪", "捂耳朵", "打哈欠" });
        Check(shut.Off("clap", false) && !shut.Off("clap", true) && shut.Off("hug", true) && !shut.Off("hug", false) && shut.Off("COVEREARS", true) && !shut.Off("yawning", false) && !shut.Off(null, true) && !ActSwitches.None.Off("clap", false), "单独关：平常那份、低落那份互不牵连，VPet 自带的关不着");
        Check(ActCatalog.IsOurs("低落·鼓掌") && ActCatalog.IsOurs("掷骰子") && !ActCatalog.IsOurs("打哈欠") && !ActCatalog.IsOurs("低落·喵") && ActCatalog.IsStock("发呆") && ActCatalog.IsStock("喵") && !ActCatalog.IsStock("ohhhh"), "哪些是我们的、哪些是 VPet 自带的，按名字分得清");
        var poses = Poses.All.Where(p => p != Poses.Whisper).Concat(Hands.All.Select(h => h.Reach)).ToList();
        Check(poses.All(p => ActCatalog.NameOf(p) != null) && ActCatalog.NameOf("SitTalk") == "坐着聊" && ActCatalog.NameOf(Poses.Whisper) == null && ActCatalog.NameOf("ohhhh") == null && ActCatalog.NameOf(null) == null,
            "写日志时每个姿势都叫得出名字；悄悄话有标签，不在这里叫，免得记两遍", string.Join("、", poses.Select(p => p + "=" + ActCatalog.NameOf(p))));

        // 触发：我们的每一个都有用到的地方
        var used = ActBook.All.SelectMany(o => o.Acts).ToHashSet();
        var idle = all.Where(e => e.Ours && e.Of == null && !used.Contains(e.Name) && ActPlaces.Of(e.Graph) == null).Select(e => e.Name).ToList();
        Check(idle.Count == 0, "我们的 55 个动作，每个都至少有一处会用到" + string.Join("、", idle));
        Check(ActPlaces.All.SelectMany(p => p.Graphs).All(g => all.Any(e => e.Graph == g && e.Ours)) && LolisChat.Features.Expression.Poses.All.All(p => ActPlaces.Of(p) != null)
            && LolisChat.Features.Expression.Hands.All.All(h => ActPlaces.Of(h.Reach) != null && ActPlaces.Of(h.Got) != null) && LolisChat.Features.Play.Games.All.All(g => ActPlaces.Of(g.Graph!) != null), "…固定用在一处的：姿势、伸手、小游戏的都写进去了");

        // 图鉴
        var recut = all.Where(e => e.From != null).ToList();
        Check(recut.Select(e => e.Name).OrderBy(x => x).SequenceEqual("泄气 乐 贴贴 鼓脸 双手比心 探头 骄傲 捂脸 灵机一动 坐着聊 一直蹲着".Split(' ').OrderBy(x => x)) && recut.Where(e => e.Mixed).Select(e => e.Name).SequenceEqual(new[] { "坐着聊" }) && !recut.Any(e => e.Of != null),
            "原版改编：从 VPet 自带的画里挑出来的都写着用的哪一段，只有坐着聊是一半一半", string.Join("、", recut.Select(e => e.Name)));
        Check(OfficialCuts.Always.Concat(OfficialCuts.WithPack).Select(c => c.Graph).Distinct().Where(g => g != Poses.Hold(Poses.Sit)).OrderBy(x => x).SequenceEqual(OfficialCuts.From.Keys.OrderBy(x => x)) && OfficialCuts.From.Values.All(t => t.StartsWith('「') && t.Length <= 24),
            "…挑了几段就写了几句，一句不长", string.Join("、", OfficialCuts.From.Keys));
        var atlas = ActAtlas.Of(all.Where(e => e.Shelf == ActShelf.Stock && e.From == null));
        Check(E("被捏脸").Graph == "pinch" && E("凑凑的爱").Graph == "like520" && !atlas.Any(g => g.Name == "别的"), "…原来那几段照样在图鉴里");
        Check(atlas.Sum(g => g.Acts.Count) == all.Count(e => e.Shelf == ActShelf.Stock && e.From == null) && atlas[^1].Name == "旅行" && atlas.All(g => g.When.Length > 0) && atlas.First(g => g.Name == "碰她").Acts.Count == 5, "图鉴：VPet 自带的都分到了类，每类写着什么时候放：" + string.Join("、", atlas.Select(g => g.Name + g.Acts.Count)));
        ActEntry E(string name) => all.First(e => e.Name == name);
        Check(E("发呆").Addable && E("文案").Addable && E("掷骰子").Addable && !new[] { "睡觉", "往左走", "被拎起来", "躲左边", "退场", "站着", "吃东西", "说梦话" }.Any(n => E(n).Addable), "…走着、睡着、被拎着才有的，加不进规矩");

        string Found(string text) => string.Join(" ", ActCatalog.Search(all, text).Select(e => e.Name));
        Check(ActCatalog.Search(all, " ").Count == all.Count && Found("点头") == "点头" && Found("NOD").Split(' ')[0] == "点头" && Found("猜拳").Split(' ').Length == 4 && Found("猜拳").StartsWith("准备猜拳") && Found("拉钩 伸").StartsWith("伸手等拉钩") && Found("没有这个") == "", "搜动作：名字、意思、原名都认，几个词都要对上：" + Found("猜拳") + "；" + Found("NOD"));

        string Links(string name, ActRules rules, string style = MoraleStyle.Clingy) => string.Join(" ", ActLinks.Of(E(name), rules, style).Select(l => l.Where.Key + (l.Stock ? "*" : "") + (l.On ? "" : "-")));
        var none = ActRules.Usual;
        Check(Links("捂脸", none).Split(' ')[..2].SequenceEqual(new[] { "碰她/摸头", "碰她/摸身体" }) && Links("坐着聊", none) == "" && Links("睡觉", none) == "", "关联：写在哪几条里就列哪几条，没写的是空的：" + Links("捂脸", none));
        Check(Links("病着被摸", none) == "碰她/摸身体*" && Links("收礼物", none) == "碰她/收到礼物*" && Links("吃东西", none) == "碰她/喂她*" && Links("跳舞", none) == "" && Links("被摸头", none) == "", "…单子上写着「VPet 原版」的，原版那几段也算：" + Links("病着被摸", none));
        var head = ActBook.Get(ActBook.Touch, "摸头");
        var mine = new ActRules(none.With(head, on: false, acts: new[] { "掷骰子" }));
        Check(Links("掷骰子", mine) == "碰她/摸头-" && !Links("捂脸", mine).Contains("碰她/摸头") && !Links("鼓脸", none).Contains("心气低") && Links("鼓脸", none, MoraleStyle.Angry).Contains("心气低") && Links("撇头", none, MoraleStyle.Angry) == "" && Links("低落·抱抱", none).Contains("说话/要抱") && Links("打哈欠", none).Contains("闲着/睡觉前*"), "…照他改过的算，关着的标出来；没选的那几种低落样子不列：" + Links("掷骰子", mine) + "；" + Links("撇头", none, MoraleStyle.Angry) + "；" + Links("打哈欠", none));
    }
}
