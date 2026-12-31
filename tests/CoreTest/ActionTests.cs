using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;

/// <summary>她的动作：动作标签认得出、按形象里的动画对得上、给她的说明只列做得出来的、低心气配的动作。</summary>
internal static partial class Program
{
    private static void ActionTests()
    {
        Console.WriteLine("[动作] 标签、对动画、给她的说明、默认动作");

        // 标签：表情和动作都认，只认开头那一个
        Check(MoodTag.Parse("[打哈欠]好困……") == ("打哈欠", "好困……") && MoodTag.Parse("【撇头】才不是为了你") == ("撇头", "才不是为了你") && MoodTag.Parse("［害羞］嗯") == ("害羞", "嗯"),
            "开头的动作、表情标签都拆出来（全角括号也认）");
        Check(MoodTag.Parse("好困[打哈欠]") == (null, "好困[打哈欠]") && MoodTag.Parse("[跳楼]哈") == (null, "哈") && MoodTag.Parse("[他凶][不服气]哼") == (null, "哼"), "不在开头的不动；她自己编的标签去掉，不念给他看");
        Check(MoodTag.Parse("[注意] 先存盘") == (null, "[注意] 先存盘") && MoodTag.Parse("[结论]能用").text == "[结论]能用" && MoodTag.Parse("[不服气][害羞]哼") == ("害羞", "哼"), "小标题留着；编的后面跟着真的，真的那个照做");
        Check(MoodTag.Parse("【注意】别点") == (null, "【注意】别点") && MoodTag.Parse("[不服气]") == (null, "[不服气]") && MoodTag.Parse("[C盘]满了") == (null, "[C盘]满了"), "像标题的、后面没话的、不全是汉字的不当标签");
        Check(MoodTag.IsAction("打哈欠") && !MoodTag.IsAction("害羞") && !MoodTag.IsAction(null), "分得清动作和说话表情");

        // 动作表
        Check(MoodActions.All.Select(a => a.Tag).Distinct().Count() == MoodActions.All.Count && MoodActions.All.All(a => a.Meaning.Length > 0 && a.Graphs.Length > 0)
            && !MoodActions.All.Any(a => MoodTag.Moods.Contains(a.Tag)), "动作表：标签不重复、和说话表情不撞、每个都写了什么时候用和动画名");
        var map = MoodActions.Resolve(new[] { "Yawning", "squat", "like520", "SWITCH_HUNGER", "tennis", "wavehi", "self", "shy" });
        Check(map.Count == 6 && map["打哈欠"] == "yawning" && map["蹲下"] == "squat" && map["贴贴"] == "like520" && map["饿了"] == "switch_hunger"
            && map["玩球"] == "tennis" && map["招手"] == "wavehi" && !map.ContainsKey("撇头") && !map.ContainsKey("点头"),
            "按形象里实际有的动画对（不分大小写）；没有的（没装动作包）不列");
        var underscored = MoodActions.All.SelectMany(a => a.Graphs).Where(g => g.Contains('_') && !g.StartsWith("switch_")).ToList();
        Check(underscored.Count == 0, "动画名不带下划线：VPet 只认文件夹名最后一截，写全了永远对不上 " + string.Join("、", underscored));
        Check(MoodActions.All.SelectMany(a => a.Graphs).Select(g => g.ToLowerInvariant()).Distinct().Count() == MoodActions.All.Sum(a => a.Graphs.Length), "两个动作不共用一个动画");
        string whole = MoodTag.ActionRule(MoodActions.All.Select(a => a.Tag));
        Check(MoodActions.All.Where(a => a.LowOnly).All(a => !whole.Contains(a.Tag)) && whole.Contains("[打哈欠]") && whole.Contains("[悄悄话]"), "规矩里不列低落专用的：平时发给模型的字不变");
        Check(whole.Length < 700, $"装了动作包、三十多个动作全列上，规矩也不超过 700 字（现在 {whole.Length}）");
        Check(new[] { "点头", "欢呼", "委屈" }.All(t => !MoodActions.Fits(t, low: true, drawn: false) && MoodActions.Fits(t, low: false, drawn: false) && MoodActions.Fits(t, low: true, drawn: true)),
            "动作包里的动作：她低落时，有为低落画的那一份才做；平时照做");
        Check(new[] { "贴贴", "转圈", "乐" }.All(t => !MoodActions.Fits(t, low: true, drawn: false) && MoodActions.Fits(t, low: false, drawn: false)) && MoodActions.Fits("撇头", low: true, drawn: true, sad: false) && MoodActions.Fits("害羞", low: true, drawn: false),
            "VPet 自带的动作：低落时没有低落那份画的不做（不然会笑着转圈），有的照做；说话表情不拦");
        Check(new[] { "捂耳朵", "抹眼泪", "背过身去", "揪衣角" }.All(t => MoodActions.Fits(t, low: true, drawn: true) && !MoodActions.Fits(t, low: true, drawn: false) && !MoodActions.Fits(t, low: false, drawn: true) && !MoodActions.Fits(t, low: false, drawn: false)),
            "低落专用的：低落时有画才做，平时不做");
        Check(!MoodActions.Fits("捂耳朵", low: true, drawn: true, sad: false) && MoodActions.Fits("委屈", low: true, drawn: true, sad: false), "没伤心、只是饿久了身体差：低落专用的不做，有低落那份画的照做");
        // 低落时实况里加的一句
        var have = new[] { "捂耳朵", "抹眼泪", "撇头", "蹲下", "点头", "委屈" };
        string note = MoodActions.LowNote(have, t => t is not ("点头" or "抹眼泪"));
        Check(note == "你低落着，动作标签这会儿只做得出 [撇头] [蹲下] [委屈]，另外多了 [捂耳朵]不想听他说教", "低落时实况里说清楚做得出哪些：" + note);
        Check(MoodActions.LowNote(have, t => t == "撇头") == "你低落着，动作标签这会儿只做得出 [撇头]", "没有低落专用的：只说前半句");
        Check(MoodActions.LowNote(new[] { "撇头", "蹲下", "喵" }, _ => true) == null && MoodActions.LowNote(null, _ => true) == null, "没装动作包：不加这一句");
        Check(new[] { "点头", "探头", "击掌", "悄悄话" }.All(t => MoodActions.Find(t).Packed) && MoodActions.All.Where(a => a.With.Length > 0).All(a => !a.Packed), "动作包里的都标上了，借 VPet 动画的不算");
        Check(MoodActions.Resolve(null).Count == 0, "一个动画都没读到：没有动作");
        // 并掉的旧标签
        Check(MoodActions.Merged.All(m => MoodActions.All.All(a => a.Tag != m.Key) && MoodActions.All.Any(a => a.Tag == m.Value && a.Kept)) && MoodActions.Now("叹气") == "泄气" && MoodActions.Now("点头") == "点头" && MoodActions.Now(null) == null,
            "并掉的旧标签都有去处，去处都单列进规矩");
        Check(MoodTag.Parse("[叹气]算了") == ("泄气", "算了") && MoodTag.Parse("【揉眼睛】早") == ("打哈欠", "早") && MoodActions.Find("跺脚").Tag == "鼓脸" && MoodTag.IsAction("蹲着画圈") && !MoodTag.ActionRule(MoodActions.All.Select(a => a.Tag)).Contains("懒腰]"),
            "她照旧写法标的（聊天记录里还有）认成新的，不念出来；给她的说明里只有新的");
        var both = MoodActions.Resolve(new[] { "chuckle", "amusement", "pinch", "like520", "nestle", "heartdouble" });
        Check(both["乐"] == "chuckle" && both["鼓脸"] == "pinch" && both["贴贴"] == "nestle" && both["双手比心"] == "heartdouble", "挑出来的官方画面在就放它，没有（换了形象）就用后备的那段");

        // 做完动作接着说话时的表情
        Check(MoodActions.All.All(a => MoodTag.Moods.Contains(MoodActions.FaceOf(a.Tag))) && MoodActions.FaceOf("委屈") == "害羞" && MoodActions.FaceOf("欢呼") == "闪亮" && MoodActions.FaceOf("打哈欠") == "自若"
            && MoodActions.FaceOf("认真") == "认真" && MoodActions.FaceOf(null) == null, "每个动作都有合得来的说话表情；说话表情就是它自己");

        // 给她的说明
        Check(MoodTag.ActionRule(Array.Empty<string>()) == "", "没有动作就不提");
        string rule = MoodTag.ActionRule(new[] { "打哈欠", "撇头", "不存在的" });
        Check(rule.Contains("[打哈欠]困了") && rule.Contains("[撇头]傲娇") && !rule.Contains("不存在的") && rule.Contains("最多一个"), "只列做得出来的动作，各带一句什么时候用：" + rule);
        var before = MoodTag.Actions;
        MoodTag.Actions = new[] { "喵" };
        Check(MoodTag.Rule.StartsWith(MoodTag.HeartAvailable ? MoodTag.RuleWithHeart : MoodTag.RuleNoHeart) && MoodTag.Rule.Contains("[喵]撒娇"), "规矩 = 表情那段 + 动作那段");
        MoodTag.Actions = Array.Empty<string>();
        Check(MoodTag.Rule == (MoodTag.HeartAvailable ? MoodTag.RuleWithHeart : MoodTag.RuleNoHeart), "动作关着：规矩和原来一字不差");
        MoodTag.Actions = before;

        // 心气掉档时配的动作
        Check(MoraleStyle.Action(MoraleStyle.Angry) == "鼓脸" && MoraleStyle.Action(MoraleStyle.Sharp) == "撇头" && MoraleStyle.Action(MoraleStyle.Clingy) == "喵"
            && MoraleStyle.Action(MoraleStyle.Sad) == "蹲下" && MoraleStyle.Action(MoraleStyle.Persona) == null && MoraleStyle.Action(null) == null,
            "掉档嘀咕配的动作：失落蹲下、撒娇喵、生气鼓脸、毒舌撇头；照人设交给她");
        Check(new[] { "鼓脸", "撇头", "喵", "蹲下", "饿了", "渴了" }.All(MoodTag.IsAction), "默认配的动作都在动作表里");
    }
}
