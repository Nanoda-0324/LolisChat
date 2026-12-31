#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;

/// <summary>工作台逐项确认：从聊天带来的活，会改东西的每一项都先问；他自己交代的照平常。</summary>
internal static partial class Program
{
    private sealed class ConsentRig
    {
        public readonly List<(WorkAct act, WorkQuestion q)> Asked = new List<(WorkAct, WorkQuestion)>();
        public WorkAnswer Answer = WorkAnswer.Once;
        public Func<CancellationToken, Task<WorkAnswer>>? Wait;
        public Action? WhileAsking;
        public readonly WorkGate Gate;
        public readonly ConfirmConfig Confirm = new ConfirmConfig();
        public readonly WriteFileTool Write; public readonly EditFileTool Edit; public readonly RunCommandTool Run;
        public WorkConsent C => Gate.Consent;

        public ConsentRig(string dir)
        {
            Gate = new WorkGate((a, q, ct) => { Asked.Add((a, q)); WhileAsking?.Invoke(); return Wait != null ? Wait(ct) : Task.FromResult(Answer); });
            Write = new WriteFileTool(() => dir, Gate.Ask); Edit = new EditFileTool(() => dir, Gate.Ask); Run = new RunCommandTool(() => dir, () => Confirm, Gate.Ask, 20);
        }
        public void FromChat() { C.Bring("她带来的一件"); C.Send(); }
        public Task<string> File(string path, string content, CancellationToken ct = default) => Write.ExecuteAsync(J(new { path, content }), ct);
        public Task<string> Cmd(string command, CancellationToken ct = default) => Run.ExecuteAsync(J(new { command, description = "试一下" }), ct);
        private static JsonElement J(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;
        public Task<string> Change(string path, string old_text, string new_text) => Edit.ExecuteAsync(J(new { path, old_text, new_text }), default);
    }

    private static async Task WorkConsentTests()
    {
        Console.WriteLine("[工作台] 从聊天带来的活：一项一项问，允许只管这一轮，危险的照样问");
        string dir = Path.Combine(Path.GetTempPath(), "lolis_consent_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string At(string f) => Path.Combine(dir, f);
        try
        {
            var r = new ConsentRig(dir);
            r.FromChat();
            foreach (string f in new[] { "1.txt", "2.txt", "3.txt" }) await r.File(f, "一\n二");
            Check(r.Asked.Count == 3 && r.Asked.All(a => a.q.CanAllowAll && a.act.IsNew) && File.ReadAllText(At("3.txt")) == "一\n二", "写三个文件：问三次，允许了才写");
            Check(r.Asked[0].act.Title == "新建文件" && r.Asked[0].act.Lines!().Count == 2 && r.Asked[0].act.Target == At("1.txt"), "给他看的是完整路径和要写的内容");
            r.Answer = WorkAnswer.All; await r.File("1.txt", "一\n改了");
            Check(r.Asked[3].act.Title == "覆盖文件" && LolisChat.Kernel.TextDiff.Count(r.Asked[3].act.Lines!()) == (0, 0) && r.C.Allowed, "点「这一轮不再问」");
            r.Answer = WorkAnswer.No; await r.File("4.txt", "x"); string built = await r.Cmd("echo 好了");
            Check(r.Asked.Count == 4 && File.Exists(At("4.txt")) && built.Contains("[退出码 0]"), "同一轮里再写文件、跑平常的命令都不问");
            string del = await r.Cmd("powershell -NoProfile -Command Remove-Item 1.txt -Recurse"), odd = await r.Cmd("python -c \"print(1)\"");
            Check(r.Asked.Count == 6 && !r.Asked[4].q.CanAllowAll && r.Asked[4].q.Why == "危险：递归删除" && del.Contains("没同意执行这条命令（危险：递归删除）") && File.Exists(At("1.txt")), "危险的照样问，没有「不再问」，不同意就没跑");
            Check(!r.Asked[5].q.CanAllowAll && r.Asked[5].q.Why.StartsWith("无法判断") && odd.Contains("没同意"), "看不懂的也照样问");
            r.C.Finish(); r.C.Send(); await r.File("5.txt", "x");
            Check(r.Asked.Count == 7 && !File.Exists(At("5.txt")) && !r.C.Allowed, "接着说一句还是这件活：允许不带到下一轮，重新问");

            Console.WriteLine("[工作台] 他自己交代的：照平常");
            var own = new ConsentRig(dir) { Answer = WorkAnswer.No }; own.C.Send();
            await own.File("6.txt", "x"); await own.Cmd("echo 1"); await own.Change("6.txt", "x", "y");
            Check(own.Asked.Count == 0 && File.ReadAllText(At("6.txt")) == "y", "写文件、改文件、平常的命令不问");
            await own.Cmd("rmdir /s /q " + dir);
            Check(own.Asked.Count == 1 && Directory.Exists(dir) && own.Asked[0].act.Purpose == "试一下" && own.Asked[0].act.Detail.StartsWith("rmdir") && own.Asked[0].act.Target == dir, "危险的问：命令原文、目录、目的都给他看");
            own.Confirm.Enabled = false; await own.Cmd("echo 2");
            Check(own.Asked.Count == 2 && own.Asked[1].q == new WorkQuestion(ConfirmConfig.AskEvery, false), "关了「普通命令直接执行」：每条都问");

            Console.WriteLine("[工作台] 「从聊天带来」跟着这件活走");
            var c = new WorkConsent(); int changed = 0; c.Changed += () => changed++;
            var act = new WorkAct { Kind = WorkActKind.Write, Target = At("a") };
            c.Bring("她带来的一件"); c.Typed("改了几个字"); Check(c.FromChat && c.Need(act) == null && changed == 1, "带来的草稿：改几个字还算；没按发送之前没有在做的活");
            c.Typed(""); c.Typed("自己写的一件"); c.Send(); Check(!c.FromChat && c.Need(act) == null, "全删掉、自己另写：照平常");
            c.Finish(); c.Bring("她带来的一件"); c.Send(); c.Typed(""); c.AllowRest(); Check(c.Need(act) == null, "发送后输入框清空不影响这一轮，允许了就不问");
            c.Bring("她带来的一件"); Check(c.Allowed && c.FromChat, "干着这件又带来一件：正在做的这轮不受影响");
            c.AskAgain(); Check(c.Need(act) != null, "「改回逐项问」马上生效");
            c.Finish(); c.End(); Check(c.FromChat, "切项目：上一件结束，草稿还在，草稿仍是带来的");
            c.Normal(); c.Send(); Check(!c.FromChat && c.Need(act) == null, "「以后照平常」：连草稿一起照平常");
            c.Finish(); c.Bring("她带来的一件"); c.Send(); c.Normal(); Check(c.Need(act) == null, "干到一半点「以后照平常」：这一轮也照平常");
            var run = new WorkConsent(); run.Send(); run.Bring("她带来的一件"); Check(run.Need(act) == null, "自己的活干到一半她又带来一件：这一轮身份不变");
            run.AllowRest(); Check(!run.Allowed, "没在问的时候「不再问」不生效");
            var set = new WorkAct { Kind = WorkActKind.Outside, MustAsk = "这个工具设了每次都要确认" };
            c.Finish(); c.Bring("她带来的一件"); c.Send(); c.AllowRest(); Check(c.Need(set) is { CanAllowAll: false } && c.Need(act) == null, "外来工具设了每次确认：允许了这一轮也照问");

            Console.WriteLine("[工作台] 问着的时候叫停、文件变了、窗口出错");
            var s = new ConsentRig(dir); s.FromChat();
            using (var stop = new CancellationTokenSource())
            {
                s.Wait = ct => Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => WorkAnswer.Once, TaskScheduler.Default);
                var doing = s.File("stop.txt", "x", stop.Token); stop.CancelAfter(50);
                bool stopped = false; try { await doing; } catch (OperationCanceledException) { stopped = true; }
                Check(stopped && !File.Exists(At("stop.txt")), "问着的时候叫停：不写，按叫停收尾");
            }
            using (var late = new CancellationTokenSource())
            {
                s.Wait = _ => { late.Cancel(); return Task.FromResult(WorkAnswer.Once); };
                bool stopped = false; try { await s.File("late.txt", "x", late.Token); } catch (OperationCanceledException) { stopped = true; }
                Check(stopped && !File.Exists(At("late.txt")), "刚点允许就叫停：听叫停的");
            }
            s.Wait = _ => throw new InvalidOperationException("窗口打不开");
            Check((await s.File("err.txt", "x")).Contains("没同意") && !File.Exists(At("err.txt")), "窗口出错按不允许");
            s.Wait = null; File.WriteAllText(At("busy.txt"), "原来的");
            s.WhileAsking = () => File.WriteAllText(At("busy.txt"), "别的程序写的");
            Check((await s.File("busy.txt", "新的")).StartsWith("没写") && (await s.Change("busy.txt", "别的程序写的", "改")).StartsWith("已改"), "问着的时候文件变了：不写，叫她重新读；没变的照写");
            File.WriteAllText(At("busy.txt"), "甲乙"); s.WhileAsking = () => File.WriteAllText(At("busy.txt"), "甲乙丙");
            Check((await s.Change("busy.txt", "甲", "丁")).StartsWith("没写") && File.ReadAllText(At("busy.txt")) == "甲乙丙", "改文件也一样");
            s.WhileAsking = () => File.WriteAllText(At("born.txt"), "突然冒出来的");
            Check((await s.File("born.txt", "x")).StartsWith("没写") && File.ReadAllText(At("born.txt")) == "突然冒出来的", "说好是新建，点允许时已经有了这个文件：不盖");
            s.WhileAsking = null; File.WriteAllBytes(At("bin"), new byte[] { 1, 0, 2 }); await s.File("bin", "文字");
            Check(s.Asked[^1].act.Lines != null && File.ReadAllText(At("bin")) == "文字", "盖掉不是文本的文件：照样能问能写");

            Console.WriteLine("[工作台] 项目外面的文件标出来；改长期记忆也问");
            Check(new WorkAct { Kind = WorkActKind.Write, Target = Path.Combine(Path.GetTempPath(), "x.txt") }.Outside(dir) && !act.Outside(dir) && new WorkAct { Kind = WorkActKind.Write, Target = dir + "2\\x.txt" }.Outside(dir) && !new WorkAct { Kind = WorkActKind.Command, Target = "C:\\" }.Outside(dir), "只看写和改；名字像的隔壁文件夹也算外面");
            var mem = new LolisChat.Features.Memory.MemoryStore(null); mem.Add("archive", "fact", "他喜欢喝热可可");
            var inner = new LolisChat.Features.Memory.RememberTool(mem);
            var keep = new AskFirstTool(inner, s.Gate.Ask, a => new WorkAct { Kind = WorkActKind.Memory, Target = "长期记忆", Detail = inner.Describe(a) });
            s.Answer = WorkAnswer.No;
            string no = await keep.ExecuteAsync(Args("{\"action\":\"forget\",\"id\":1}"), default);
            Check(no.Contains("没同意") && mem.Live.Count() == 1 && s.Asked[^1].act.Detail == "删掉 #1：他喜欢喝热可可", "没同意就不删，给他看的是哪一条");
            Check(keep.Name == inner.Name && keep.Description == inner.Description && keep.ParametersSchema == inner.ParametersSchema && keep.AlwaysInChat, "包一层以后名字、说明一字不变");
            s.C.Finish(); s.C.Normal(); s.C.Send(); int before = s.Asked.Count;
            await keep.ExecuteAsync(Args("{\"content\":\"他今天修好了书架\",\"summary\":\"修好书架\",\"tier\":\"archive\"}"), default);
            Check(s.Asked.Count == before && mem.Live.Count() == 2, "他自己交代的活：记东西不问");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
