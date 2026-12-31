#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Features.Memory;
using Api = LolisChat.LolisChatApi;
using LolisChat.Kernel.Muse;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixWindowRelease()
    {
        // CoreTest 不加载 WPF。检查宿主窗口的长寿命订阅能逐一解开，行为另用隔离 WPF 验证。
        string folder = Path.Combine(RepoRoot(), "src", "Plugin", "Features", "Expression");
        foreach (string name in new[] { "PetBubble", "StatusStrip", "CompanionLayer" })
        {
            string code = File.ReadAllText(Path.Combine(folder, name + ".cs"));
            foreach (string evt in name == "PetBubble" ? new[] { "LocationChanged" } : new[] { "LocationChanged", "SizeChanged" })
            {
                string prefix = "_pet." + evt;
                var add = System.Text.RegularExpressions.Regex.Match(code, System.Text.RegularExpressions.Regex.Escape(prefix) + @"\s*\+=\s*(\w+);");
                Check(add.Success && code.Contains(prefix + " -= " + add.Groups[1].Value + ";"),
                    "宿主窗口移动缩放回调在关闭时成对解除", name + "." + evt);
            }
        }
    }

    private static async Task FixChatEcho()
    {
        const string marker = "TestSecretZX";
        const string stamp = "[2026-12-26 10:00:00] ";
        var old = DeepSeekClient.Line;
        try
        {
            foreach (var status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.ServiceUnavailable })
            {
                var line = new LineGuard { Wait = (_, _) => Task.CompletedTask };
                DeepSeekClient.Line = line;
                using var client = new DeepSeekClient(() => new LolisConfig { ApiKey = marker },
                    new LambdaHandler(_ => new HttpResponseMessage(status) { Content = new StringContent("invalid " + marker) }));
                HttpRequestException? failed = null;
                try { await client.SendAsync(Array.Empty<Msg>(), null, CancellationToken.None); }
                catch (HttpRequestException ex) { failed = ex; }
                Check(failed != null && Diagnosis.TurnFailure(failed) == "接口请求 HTTP " + (int)status, "聊天错误气泡只给阶段和状态码");
                string entry = stamp + "这一轮失败：" + Log.Redact(failed!.ToString()).Split('\n')[0];
                Check(Diagnosis.IsProblemEntry(entry) && !Diagnosis.Scrub(entry).Contains(marker), "聊天旧日志导出时不带接口回显", status.ToString());
                Check(line.Text()?.Contains(marker) != true && !LineGuard.Reason(failed).Contains(marker),
                    "短回显不进线路提示和开口失败原因", status.ToString());
            }
            string prior = stamp + "线路：「聊天」10:00 起连不上（API 503：invalid " + marker + "），没设备用线路";
            Check(!Diagnosis.Scrub(prior).Contains(marker), "旧版换线日志不带短回显");
            string later = stamp + "线路：「聊天」10:00 起无法连接（API 503：invalid " + marker + "），没有设置备用线路";
            Check(!Diagnosis.Scrub(later).Contains(marker), "换过说法的换线日志也不带短回显");
        }
        finally { DeepSeekClient.Line = old; }
    }

    private static async Task FixDreamCharge()
    {
        var now = new DateTime(2026, 6, 5, 3, 5, 0);
        var cfg = new DreamConfig();
        var s = new DreamState { Tried = "2026-06-04" };
        bool Due() => Dream.Due(cfg, s, now.AddDays(-1), true);
        Check(!Due(), "做梦：回拨一天不再收费，也不覆盖最近试过的日期");
        s.Tried = "";
        s.Day = "2026-06-04";
        Check(!Due(), "做梦：已经做过的梦不被回拨那天的覆盖");
        var clock = new ManualClock(now);
        var budget = new BudgetBook(null, clock, () => new BudgetSettings { SidePerDay = 50 });
        var model = new KModel();
        var muse = new MuseService(model, budget, _ => new MuseContext());
        model.Next = () => { muse.Stop(); throw new OperationCanceledException(); };
        var result = await muse.AskAsync(new MuseRequest("dream", "测试"));
        Check(result.Skipped && budget.Used(CostKind.Side) == 0, "做梦：不改变退出退回预算的规矩");
        Check(result.CancelledAfterSend, "做梦：发出后才取消，不把今天的梦重发");
        using var temp = new PaintSandbox();
        string file = Path.Combine(temp.Next(), "dream.json");
        File.WriteAllText(file, "{}");
        var state = new StateFile<DreamState>(file, JsonOptions.Data);
        const string day = "2026-06-04";
        bool Reserve() => Dream.TryReserve(state.Value, day, state.Save);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!Reserve() && state.Value.Tried == "", "做梦：日期存不进去先不发，内存也没有占用");
        Check(Reserve() && new StateFile<DreamState>(file, JsonOptions.Data).Value.Tried == day, "做梦：解锁后先存再发，重启也记得");
        Check(!Reserve(), "做梦：已记下的同一晚不再发");
    }

    private static void FixReadOnlyBoard()
    {
        using var temp = new PaintSandbox();
        string dir = temp.Next(), file = Path.Combine(dir, ShowBoard.FileName);
        const string good = """{"left":0.35,"top":0.5,"width":0.3,"height":0.2}""";
        File.WriteAllText(file, "{");
        File.WriteAllText(file + ".bak", good);
        Check(ShowBoard.Read(file) == null, "牌面：坏表不拿动作包的备份顶上");
        Check(File.ReadAllText(file) == "{" && File.ReadAllText(file + ".bak") == good &&
            Directory.GetFiles(dir).Length == 2, "牌面：不替别的包改文件或留坏档");
        File.WriteAllText(file, good);
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Check(ShowBoard.Read(file) == null, "牌面：更新时打不开就让过这个包");
        Check(ShowBoard.Read(file)?.Valid == true, "牌面：更新完成的配置照常能读");
    }
}
