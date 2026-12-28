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
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixRevokedKnowledge()
    {
        using var temp = new PaintSandbox();
        string? prior = LolisChatPlugin.Root;
        var host = new LolisChatPlugin();
        var module = new KnowledgeModule();
        try
        {
            host.StartReview(temp.Next());
            module.Start(host);
            Api.Attach(host);
            var cfg = host.Settings.Knowledge;
            void Queue()
            {
                Api.SetKnowledge("测试库", "# 蓝鲸\n原始标记");
                host.UserSpoke("蓝鲸");
            }
            Queue();
            cfg.Update(c => c.Enabled = false);
            Check(host.One() == null, "关闭知识库后待发命中不进入实况");
            cfg.Update(c => c.Enabled = true);
            Queue();
            cfg.Update(c => c.Enabled = false);
            cfg.Update(c => c.Enabled = true);
            Check(host.One() == null, "重开知识库不补旧命中");
            Queue();
            Api.SetKnowledge("测试库", "");
            Check(host.One() == null, "撤回来源立即作废旧命中");
            Queue();
            Api.SetKnowledge("测试库", "# 蓝鲸\n新版标记");
            Check(host.One() == null, "同名替换后不再发送旧段");
            host.Knowledge.Set("pack:样本", Knowledge.Split("pack:样本", "水獭", "包内标记"));
            host.UserSpoke("水獭");
            host.UserSpoke("蓝鲸");
            host.Knowledge.Keep("pack:", new System.Collections.Generic.HashSet<string>());
            string? line = host.One();
            Check(line?.Contains("新版标记") == true && !line.Contains("包内标记") && host.One() == null, "重读包只丢失效段，其他来源仍可取用一次");
        }
        finally
        {
            Api.SetKnowledge("测试库", "");
            Api.Detach();
            module.Dispose();
            LolisChatPlugin.Root = prior;
        }
    }

    private static async Task FixPrivateReminder()
    {
        using var temp = new PaintSandbox();
        var prior = LolisChatPlugin.Root;
        var host = new LolisChatPlugin();
        try
        {
            host.StartReview(temp.Next());
            Api.Attach(host);
            var heard = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var focus = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Api.Listen("提醒观察", (kind, text) =>
            {
                if (kind == JournalKinds.Errand) heard.TrySetResult(text);
                if (kind == JournalKinds.Focus) focus.TrySetResult(text);
            });
            host.Kernel.Journal.Add(JournalKinds.Errand, "12:00 提醒了你：私有日程标记");
            host.Kernel.Journal.Add(JournalKinds.Focus, "完成一轮专心 · 私人标记");
            Check(Api.PublicSummary("life.unknown") == null && Api.PublicSummary("other.new") == null, "新事件默认不通知监听者");
            string line = await heard.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Check(line.Length > 0 && !line.Contains("私有日程标记"), "监听办事事件不接收日程原话");
            Check(await focus.Task.WaitAsync(TimeSpan.FromSeconds(3)) == "完成一轮专心" &&
                Api.PublicSummary(JournalKinds.UserSaid) == null && Api.PublicSummary(JournalKinds.Debug) == null, "专心只送固定摘要，聊天和系统仍不通知");
        }
        finally
        {
            Api.Listen("提醒观察", null);
            Api.Detach();
            LolisChatPlugin.Root = prior;
        }
    }

    private static async Task FixSlowStateLine()
    {
        using var temp = new PaintSandbox();
        var prior = LolisChatPlugin.Root;
        var host = new LolisChatPlugin();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int calls = 0;
        string Slow()
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(4));
            return "迟到内容";
        }
        try
        {
            host.StartReview(temp.Next());
            Api.Attach(host);
            Api.SetStateLine("慢", Slow);
            Api.SetStateLine("坏", () => throw new IOException("不可见"));
            Api.SetStateLine("快", () => "即时内容");
            var first = Task.Run(() => host.Fragment());
            Check(entered.Wait(TimeSpan.FromSeconds(2)), "实况回调已进入");
            var second = Task.Run(() => host.Fragment());
            var both = Task.WhenAll(first, second);
            bool ready = await Task.WhenAny(both, Task.Delay(1200)) == both;
            Api.SetStateLine("慢", null);
            release.Set();
            var lines = await both;
            Check(ready && lines.All(s => s == "即时内容"), "一个来源卡住或抛错，两轮实况仍都能取得快来源");
            Check(calls == 1, "同来源还未结束不并发重入");
            Api.SetStateLine("快", () => { Api.SetStateLine("快", () => "新登记"); return "已撤回"; });
            Check(host.Fragment() == null && host.Fragment() == "新登记", "取用时已替换的旧实况结果作废");
        }
        finally
        {
            release.Set();
            foreach (var owner in new[] { "慢", "坏", "快" }) Api.SetStateLine(owner, null);
            Api.Detach();
            LolisChatPlugin.Root = prior;
        }
    }

    private static void FixSeparateSign()
    {
        const string pack = """{"format":1,"id":"demo","looks":[{"id":"p","name":"测试","kind":"pat","art":[{"file":"art/a.svg"}],"sign":"art/b.svg"}]}""";
        var world = new PackWorld(_ => 100, _ => false);
        var look = LookPacks.Read(pack, world).Looks.Single();
        Check(look.Art.Length == 1 && look.Files.SequenceEqual(new[] { "art/a.svg", "art/b.svg" }), "摸头特效预读独立标图，标图不参与随机抽取");
        Check(LookPacks.Read(pack.Replace("b.svg", "a.svg"), world).Looks.Single().Files.Count() == 1,
            "共用标图只读一次");
    }

    private static void FixKnowledgeBudget()
    {
        using var temp = new PaintSandbox();
        var host = new LolisChatPlugin();
        var module = new KnowledgeModule();
        var prior = LolisChatPlugin.Root;
        try
        {
            host.StartReview(temp.Next());
            Directory.CreateDirectory(KnowledgeModule.Folder);
            var body = new string('甲', 240);
            File.WriteAllText(Path.Combine(KnowledgeModule.Folder, "水獭.txt"), body);
            module.Start(host);
            Api.Attach(host);
            Api.SetKnowledge("鲸", "# 蓝鲸" + new string('啊', 800) + "\n" + body);
            host.UserSpoke("蓝鲸");
            host.Settings.Knowledge.Update(c => { c.ChunkChars = 80; c.MaxHits = 1; });
            string? old = host.One();
            Check(old == null || old.Length - old.IndexOf('\n') <= 80, "降到八十字后排队中的旧资料也受限");
            host.UserSpoke("蓝鲸");
            string s = host.One() ?? "";
            Check(s.Contains("蓝鲸") && s.Contains("甲") && s.Length - s.IndexOf('\n') <= 80, "长标题和正文合计不超本段上限");
            Check(host.Knowledge.Sources().Count(x => x.chunks == 3) == 2, "文件和 API 资料都从一段重切为三段");
            host.Settings.Knowledge.Update(c => c.MaxHits = 8);
            host.UserSpoke("水獭");
            host.UserSpoke("蓝鲸");
            var many = host.One() ?? "";
            Check(many.Contains("水獭") && many.Split("蓝鲸").Length == 2 && many.Length - many.IndexOf('\n') <= 6 * 80,
                "多段去掉重复标题，累计发送字数受限");
            Api.SetKnowledge("鲸", "");
            host.Settings.Knowledge.Update(c => c.ChunkChars = 300);
            Check(host.Knowledge.Sources().Single().chunks == 1, "调回段长重新合段，不复活已撤回来源");
            for (int n = 1; n <= 8; n++)
            {
                var hits = Enumerable.Range(1, n).Select(i => (new KnowledgeChunk
                    { Source = "包" + i, Title = new string('甲', 24) + "🐋乙", Text = new string('乙', 80) }, 1.0)).ToArray();
                string msg = Knowledge.Fragment(hits, 80)!;
                Check(msg.Count(c => c == '\n') == n && msg.Split('\n').Skip(1).All(s => s.Length <= 79) &&
                    !msg.Any(char.IsSurrogate), "每段含标题和分隔符最多八十字，不拆表情字符", n.ToString());
            }
        }
        finally
        {
            Api.SetKnowledge("鲸", "");
            Api.Detach();
            module.Dispose();
            LolisChatPlugin.Root = prior;
        }
    }

    private static async Task FixModFailure()
    {
        using var doc = JsonDocument.Parse("{}");
        var bad = new ModTool("测试", "err", "", null, _ => throw new IOException("虚构密钥 ZK9876"));
        var reg = new ToolRegistry { Errands = true };
        reg.Add(bad);
        var call = new ToolCall { Name = bad.Name, Arguments = "{}" };
        string result = await reg.ExecuteAsync(call, CancellationToken.None);
        Check(result.Contains("错误") && !result.Contains("ZK9876"), "外部工具回显的密钥不进入工具结果");
        using var gate = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        int count = 0;
        var slow = new ModTool("测试", "busy", "", null, _ =>
        {
            Interlocked.Increment(ref count);
            entered.Set();
            gate.Wait(TimeSpan.FromSeconds(4));
            return "完成";
        }, TimeSpan.FromMilliseconds(250));
        reg.Add(slow);
        call.Name = slow.Name;
        var pending = reg.ExecuteAsync(call, CancellationToken.None);
        Check(entered.Wait(TimeSpan.FromSeconds(2)), "外部工具已收到一次请求");
        reg.Errands = false;
        var stopped = await pending;
        reg.Errands = true;
        string again = await slow.ExecuteAsync(doc.RootElement, CancellationToken.None);
        gate.Set();
        Check(stopped.Contains("结果不明") && again.Contains("别") && count == 1, "关小助手后结果不明，同一工具相同参数未结束不重发");
    }
}
