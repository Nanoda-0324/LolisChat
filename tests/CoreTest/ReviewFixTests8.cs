using System;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Expression;
using LolisChat.Features.Companion;

/// <summary>12-23 部署前复验（Astra）还没修好的几处。气泡被别人顶掉、听打字被打断后的动画在 PluginRig pose 里看，关掉称呼后的整条请求在 PluginRig work 里看。</summary>
internal static partial class Program
{
    private static void ReviewFix8Tests()
    {
        FixNoteAfterOpen();
        FixGitDashes();
        FixProjectMoved();
        FixDraftPiece();
        FixListenOnce();
        FixPromptStamp();
    }

    private static void FixNoteAfterOpen()
    {
        Console.WriteLine("[复审8·提醒] 气泡已经开了才关小助手：让它说完，备注不进历史");
        using var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold };
        rig.Desk.Due(new NudgeCall { Key = "timer:3", Source = "提醒", Tag = "timer", At = NudgeRig.T0.AddSeconds(5), Text = "到点了", HistoryStub = "［备注］" });
        while (rig.Held.Count == 0) rig.Run(1);
        var receipt = rig.Held[0].receipt;
        Check(receipt.Before(last: false) && receipt.Before(last: true), "气泡开了、第一个字还没出来");
        rig.TurnOff();
        Check(!receipt.After(true), "这时关了小助手：字出来了，备注不补");
        rig.Run(40);
        Check(rig.Held.Count == 1 && rig.Cards.Count == 0 && rig.Stubs.All(s => s == null), "…只响这一次，没有多余的卡片，历史里没有备注");
    }

    private static void FixGitDashes()
    {
        Console.WriteLine("[复审8·危险命令] 「--」是前一个选项的值时，后面的还是选项");
        foreach (string bad in new[] { "git clean -e -- -fd", "git clean --exclude -- -fd", "git push -o -- --force", "git checkout -- a.txt", "git checkout main -- a.txt", "git clean -fd -- src",
            // 缩写：--ex 是 --exclude，会吃掉后面的「--」；checkout 的 --rec 是 --recurse-submodules，不吃
            "git clean --ex -- -fd", "git clean --e -- -fd", "git checkout --rec -- README", "git clean --f -d", "git reset --ha", "git clean -n --no-dry-run -fd",
            "git restore --staged --no-staged README", "git checkout --theirs README", "git checkout --conflict merge README", "git checkout --pathspec-from-file=list" })
            Check(CommandCheck.Look(bad, CommandShell.Cmd).Kind == CommandKind.Danger, "要问：" + bad);
        foreach (string fine in new[] { "git clean -n -- -fd", "git clean -e -- -n", "git push origin main --", "git log -- -f",
            "git clean --dr -fd", "git clean --ex -- -n -fd", "git push --rec=check origin main", "git checkout --orphan docs", "git checkout --rec main" })
            Check(CommandCheck.Look(fine, CommandShell.Cmd).Kind == CommandKind.Plain, "不用问：" + fine);
    }

    private static void FixProjectMoved()
    {
        Console.WriteLine("[复审8·打开项目] 切的那一下他正好换了文件夹、改了名字");
        string here = Path.GetTempPath(), other = Path.Combine(here, "虚构的另一个");
        foreach (var (what, change) in new (string, Action<WorkProject>)[] { ("换了文件夹", p => p.Dir = other), ("改了名字", p => p.Name = "乙") })
        {
            var p = new WorkProject { Name = "甲", Dir = " " + here + " ", History = "a" };
            // 和插件里一样：轮到界面线程时，拿现在的项目和开始时记下的对
            var hands = new FakeHands { OnSwitch = (name, dir) => { change(p); return p.Name == name && ProjectOpening.Folder(p) == dir ? null : "它刚改过，再打开一次"; } };
            var r = ProjectOpening.Run(p, "默认", hands);
            Check(!r.Done && r.Text == "没有切到「甲」：它刚改过，再打开一次" && hands.Did == "切甲", what + "：不切，也不去开旧的文件夹：" + hands.Did);
        }
        var same = new WorkProject { Name = "甲", Dir = " " + here + " ", History = "a" };
        var ok = new FakeHands { OnSwitch = (name, dir) => same.Name == name && ProjectOpening.Folder(same) == dir ? null : "对不上" };
        Check(ProjectOpening.Run(same, "默认", ok).Done && ok.Did == "切甲 开", "没改过（文件夹前后有空格也一样）：照常打开");
    }

    private static void FixDraftPiece()
    {
        Console.WriteLine("[复审8·逐项确认] 旧稿的一截只在刚删光时认");
        var c = new WorkConsent();
        c.Bring("整理一下下载文件夹"); c.Typed(""); c.Typed("整理一下", undo: true);
        Check(c.FromChat, "删光以后马上撤销、只回来一截：还是她带来的");
        c.Typed(""); c.End();
        c.Typed("下载好了吗"); c.Typed("下载", undo: true);
        Check(!c.FromChat, "切了项目，自己写的撤销到「下载」：不算");
        c = new WorkConsent();
        c.Bring("整理一下下载文件夹"); c.End(); c.Typed("");
        c.Typed("下载好了吗"); c.Typed("下载", undo: true);
        Check(!c.FromChat, "切项目时草稿还在、后来才删掉：一样不算");
        c.Typed(""); c.Typed("整理一下下载文件夹", undo: true);
        Check(c.FromChat, "…一路撤销回到整份旧稿：还是要问");
    }

    private static void FixListenOnce()
    {
        Console.WriteLine("[复审8·听他打字] 听到一半被打断：这次输入不再听");
        var t0 = new DateTime(2026, 12, 23, 20, 0, 0);
        var w = new TypingWatch();
        double at = 0;
        bool Type(double seconds) { bool on = false; for (double end = at + seconds; at < end; at += 0.2) { w.Changed(t0.AddSeconds(at), true); on = w.Tick(t0.AddSeconds(at)); } return on; }
        Check(Type(1), "打了一秒：在听");
        w.Interrupted();
        Check(!w.On && !Type(5) && !Type(5), "被摸头打断，他接着打：不抢回来");
        w.Changed(t0.AddSeconds(at), false); at += 1; w.Tick(t0.AddSeconds(at));
        Check(Type(1), "框清空过、重新打：又听");
        w.Sent(); w.Interrupted(); at += 1;
        Check(Type(1), "发出去时收掉的不算打断：下一句照样听");
    }

    private static void FixPromptStamp()
    {
        Console.WriteLine("[复审8·称呼] 称呼、名字变了，下一条请求就是新的");
        var (host, name) = (Who.HostSource, Who.NameSource);
        try
        {
            string his = null, hers = "小测";
            int built = 0;
            Who.HostSource = () => his; Who.NameSource = () => hers;
            var asm = new PromptAssembler(() => { built++; return Who.Persona("你是小测。"); });
            string Sent() => asm.Build(new[] { Msg.User("在吗") })[0].Content;
            string plain = Sent();
            Check(Sent() == plain && built == 1, "没变：一直用同一份，不多拼");
            his = "虚构昵称";
            Check(Sent().Contains("虚构昵称") && Sent().Contains("虚构昵称") && built == 2, "打开称呼：下一条就有，只重拼一次");
            his = null;
            Check(Sent() == plain && built == 3, "关掉：下一条里就没有了，和没打开过一字不差");
            hers = "小改";
            Check(Sent().Contains("你叫「小改」"), "在 VPet 里给她改了名：下一条就是新名字");
            // 拼到一半他打开又关上：拼出来的和记着的得是同一份，不然以后一直发着带称呼的
            hers = "小测";
            var flick = new PromptAssembler(() => { his = "虚构昵称"; string s = Who.Persona("你是小测。"); his = null; return s; });
            Check(flick.SystemText == plain && flick.SystemText == plain, "拼的那一下打开又关上：不会留着带称呼的");
            Check(Who.With(new Who.Names("小改", ""), () => Who.Name + Who.With(new Who.Names("小测", ""), () => Who.Name) + Who.Name) == "小改小测小改" && Who.Name == "小测", "…只管拼的那一段，拼完照旧");
        }
        finally { (Who.HostSource, Who.NameSource) = (host, name); }
    }
}
