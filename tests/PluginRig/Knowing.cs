using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

/// <summary>成长台架里的见识、默契：笔记放进文件夹、话记下以后，从他按发送走到请求里那一句；回忆册里看得到、忘得掉；日记里多要的那一项。规矩在 CoreTest 里测。</summary>
internal static partial class Program
{
    private const string Joke = "猫饼侦探";

    private static async Task Knowing(object mod, Func<string, Task<string>> ask, Func<string, Task<string>> command, Func<Task<string>> album, Action<bool, string, string> ok)
    {
        object cfg = Get(Get(Get(mod, "Settings"), "Growth"), "Value"), rapport = Get(mod, "Rapport");
        string notes = Folder("笔记");
        File.WriteAllText(Path.Combine(notes, "研究_20261215_0155_企鹅.md"), "# 企鹅光脚踩冰\n\n闲话一句。查完才发现，脚本来就很冷。\n\n—— 小测 · 12-15\n\n> 选题：自己好奇的；资料：网上搜了「为什么企鹅站在冰上脚不会冻僵」\n");
        File.WriteAllText(Path.Combine(notes, "我的待办.md"), "# 企鹅玩偶\n\n下单\n");
        string list = await command("见识");
        ok(list.Contains("为什么企鹅站在冰上脚不会冻僵：查完才发现") && !list.Contains("玩偶"), "见识：只认她写的研究笔记", list);
        string chat = await ask("今天好累啊"), hit = await ask("企鹅的脚不冷吗"), next = await ask("企鹅的脚真的不冷吗");
        ok(!chat.Contains("研究过") && hit.Contains("你自己研究过「为什么企鹅站在冰上脚不会冻僵」，弄明白的是：查完才发现，脚本来就很冷。") && !next.Contains("研究过「"), "…说到了给一句，闲聊、刚提过的不给", hit + "\n" + next);

        await Jotting(mod, notes, command, ok);

        var day = Fixed.Date.AddDays(-5);
        Call(rapport, "Learn", (Joke, "找文件时给她起的外号"), day, new[] { "他：" + Joke + "出动" }, (Func<string, int>)(_ => 1));
        ok(!(await album()).Contains(Joke), "默契：只出现过一天，回忆册里先没有", null);
        string said = await ask(Joke + "，来活了"), twice = await ask(Joke + "人呢");
        ok(said.Contains($"「{Joke}」是你们俩之间的话：找文件时给她起的外号（12 月 17 日来的") && !twice.Contains("之间的话"), "…隔天他又说到：给一句，三天里不重复", said);
        string page = await album();
        ok(page.Contains("你们之间的话") && page.Contains(Joke) && page.Contains("见识 · 弄明白了 1 个问题"), "…回忆册「成长」里有这句，也有见识那行", page);
        await Ui(() => Call(rapport, "Forget", Joke));
        ok(!(await album()).Contains("你们之间的话"), "…点忘掉就没了", null);

        cfg.GetType().GetProperty("Lore").SetValue(cfg, false); cfg.GetType().GetProperty("Rapport").SetValue(cfg, false);
        _skew += TimeSpan.FromDays(3.01);   // 别拨过今天：聊天记录上是真的日期，拨过去了她会顺手把今天的日记写掉
        string off = await ask("企鹅的脚不冷吗");
        ok(!off.Contains("研究过") && !(await album()).Contains("见识 · "), "两个开关关掉：都没有", off);
        cfg.GetType().GetProperty("Lore").SetValue(cfg, true); cfg.GetType().GetProperty("Rapport").SetValue(cfg, true);
        ok((await ask("企鹅的脚不冷吗")).Contains("研究过「"), "…再打开、过了三天：又想得起来", null);
        _skew -= TimeSpan.FromDays(3.01);
    }

    /// <summary>翻资料和研究各走一遍：翻资料两次请求、记一条小记；研究三次、写一篇笔记。</summary>
    private static async Task Jotting(object mod, string notes, Func<string, Task<string>> command, Action<bool, string, string> ok)
    {
        object research = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ResearchModule"), cfg = Get(Get(Get(mod, "Settings"), "Outputs"), "Value");
        void Set(string name, object v) => cfg.GetType().GetProperty(name).SetValue(cfg, v);
        bool was = (bool)Get(cfg, "Enabled"), web = (bool)Get(cfg, "Web");
        Set("Enabled", true); Set("Web", false);
        var asked = new System.Collections.Generic.List<string>();
        _aside = body =>
        {
            string said = string.Join("\n", body["messages"].AsArray().Select(m => m["content"] is JsonValue v && v.TryGetValue(out string s) ? s : ""));
            if (!said.Contains("做功课")) return null;
            asked.Add(said);
            return said.Contains("给三个不一样的题目") ? "石头为什么会变圆｜在河边看见的｜石头\n糖为什么拉丝｜好玩｜糖\n风筝怎么飞｜想放｜风筝"
                : said.Contains("要点，每条一行") ? "- 水流带着石头互相碰\n- 棱角先磨掉\n- 要很多很多年"
                : "# 石头是被水磨圆的\n\n原来是水推着石头你碰我我碰你，棱角先没了。人家觉得它们是互相磨合出来的喵。\n\n—— 小测 · 12-22";
        };
        async Task<string[]> Do(string work)
        {
            asked.Clear();
            var before = Directory.GetFiles(notes);
            object job = Activator.CreateInstance(T("LolisChat.Features.Life.CraftJob"));
            job.GetType().GetProperty("Work").SetValue(job, work); job.GetType().GetProperty("Minutes").SetValue(job, 25.0);
            int steps = ((System.Collections.ICollection)Call(research, "Plan", job)).Count;
            await (Task)Call(research, "BeginAsync", job);
            for (int i = 0; i < steps; i++) await (Task)Call(research, "StepAsync", job, i);
            await (Task)Call(research, "FinishAsync", job, true, "到点");
            return Directory.GetFiles(notes).Except(before).Select(Path.GetFileName).ToArray();
        }
        var jot = await Do("翻资料");
        ok(jot.Length == 1 && jot[0].StartsWith("小记_") && asked.Count == 2 && asked[1].Contains("记一条小记") && !asked[1].Contains("要点："), "翻资料：选题、直接记两三句，两次请求，存成小记", $"{asked.Count} 次；{string.Join("、", jot)}\n{string.Join("\n――\n", asked)}");
        var note = await Do("研究");
        ok(note.Length == 1 && note[0].StartsWith("研究_") && asked.Count == 3 && asked[2].Contains("要点："), "研究：选题、记要点、写笔记，三次请求，存成研究笔记", $"{asked.Count} 次；{string.Join("、", note)}");
        string journal = await command("事件 12");
        ok(journal.Contains("小记 · 石头是被水磨圆的") && journal.Contains("研究笔记 · 石头是被水磨圆的"), "事件簿里也分得开", journal);
        _aside = null; Set("Enabled", was); Set("Web", web);
        foreach (string f in jot.Concat(note)) File.Delete(Path.Combine(notes, f));   // 后面几条只看原来那一篇
    }

    /// <summary>重启、过了一天：写昨天的日记，顺带要那句话。</summary>
    private static async Task Diaries(object mod, Func<string, Task<string>> ask, Func<string, Task<string>> command, Action<bool, string, string> ok)
    {
        // 模拟明天可能跨到月初，回顾会抢走给这轮聊天准备的回复。
        object recap = Get(Get(Get(mod, "Settings"), "Recap"), "Value");
        foreach (string name in new[] { "Yearly", "Monthly" }) recap.GetType().GetProperty(name).SetValue(recap, false);
        foreach (string said in new[] { "你烧烤呢", "写完了", "早点休息" }) await ask(said);
        string asked = "";
        _aside = body =>
        {
            if ((string)body["messages"][0]["content"] is not { } rules || !rules.Contains("你在写日记")) return null;
            asked = rules;
            return new JsonObject { ["diary"] = "他问我烧烤", ["summary"] = "烧烤", ["loops"] = new JsonArray(new JsonObject { ["what"] = "钢琴考级的结果", ["ask"] = DateTime.Today.AddDays(1).ToString("MM-dd") }), ["ours"] = new JsonObject { ["say"] = "你烧烤呢", ["mean"] = "随口一问" } }.ToJsonString();
        };
        _skew = DateTime.Today.AddDays(1.5) - Fixed;   // 聊天记录上的时间是这台电脑真的时间，不跟台架的钟
        string done = await command("日记");
        for (int i = 0; i < 40 && done == "正在写"; i++) { await Task.Delay(250); done = await command("日记"); }   // 钟一拨，她自己那半小时一次的也正好去写了：等它写完
        _aside = null;
        ok(asked.Contains("- ours："), "写日记时顺带要一句你们之间的话", done);
        ok((await command("默契")).Contains("「你烧烤呢」随口一问（1 天，再出现一天才算）"), "…记下了，先不算数", await command("默契"));

        // 日记里记下的一件事：她问过一遍，隔几个小时不再挂出来
        var ev = Get(mod, "Events");
        foreach (string tag in new[] { "timer", "quest", "monologue" })
        {
            object info = Activator.CreateInstance(T("LolisChat.Core.TurnInfo"));
            info.GetType().GetProperty("Tag").SetValue(info, tag);
            info.GetType().GetProperty("Reply").SetValue(info, "钢琴考级马上开始了。");
            ev.GetType().GetMethod("RaiseTurnCompleted", Any).Invoke(ev, new[] { info });
        }
        _script.Enqueue("钢琴考级考得怎么样啦？");
        string first = await ask("我回来了");
        _skew += TimeSpan.FromHours(4);
        string second = await ask("在忙吗");
        ok(first.Contains("你记着想问") && first.Contains("钢琴考级的结果") && !second.Contains("钢琴考级的结果"), "惦记的事到日子挂出来，她问过就不再挂", first + "\n" + second);

        string log = ReadShared((string)T("LolisChat.Plugin.LolisChatPlugin").GetMethod("DataFile", Any).Invoke(null, new object[] { "log.txt" }));
        ok(!log.Contains("默契出错") && !log.Contains("见识出错") && !log.Contains("读笔记出错") && !log.Contains("日记失败"), "日志里没有报错", string.Join("\n", log.Split('\n').Where(l => l.Contains("出错") || l.Contains("失败"))));
    }
}
