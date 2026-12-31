using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Memory;
using LolisChat.Features.Dialogue;

/// <summary>他连着发的几条当一次说：等他说完、她还没开口就收回重想、动过手的不收回。</summary>
internal static partial class Program
{
    /// <summary>第几次请求怎么回，由测试写；能一直拖着，被取消就断。</summary>
    private sealed class TalkApi : HttpMessageHandler
    {
        public readonly List<JsonArray> Asked = new();
        public Func<int, CancellationToken, Task<Func<HttpResponseMessage>>> On = (n, _) => Task.FromResult(FakeApi.Text("回" + n));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!["messages"]!.AsArray());
            return (await On(Asked.Count, ct))();
        }
        public string Last(int n) => Asked[n - 1].Last()!["content"]!.GetValue<string>();
    }

    /// <summary>一套假的：钟由等待推着走，时间表上到点的事当场做。</summary>
    private sealed class TalkStage
    {
        public readonly TalkApi Api = new();
        public readonly Env Env = new();
        public readonly AgentLoop Agent;
        public readonly TalkQueue Talk;
        public TalkConfig Cfg = new() { Enabled = true };
        public readonly List<string> Said = new(), Heard = new(), States = new();
        public readonly List<TurnInfo> Ended = new();
        public readonly SortedList<long, Action> Plan = new();
        public long Now;
        public int Done, Tools;
        private readonly List<Func<string>> _once = new();
        private string _pending = "只说一次的";

        public TalkStage()
        {
            var tools = new ToolRegistry().Add(new RememberTool(Env.Memory));
            Agent = new AgentLoop(new DeepSeekClient(() => Env.Cfg, Api), tools, Env.History, new PromptAssembler(() => "你是她。"), new UsageLedger(System.IO.Path.Combine(Env.Dir, "talk")), () => Env.Cfg, Env.Events);
            Agent.ToolStarted += _ => Tools++;
            Env.Events.TurnCompleted += Ended.Add;
            _once.Add(() => { var s = _pending; _pending = null; return s; });
            Talk = new TalkQueue(Agent, Env.History, () => Cfg, l => Heard.Add(UserLine.Join(l)), async t =>
            {
                string state = "［实况｜" + string.Join("｜", _once.Select(f => t.Once.TryGetValue(f, out var s) && s != null ? s : t.Once[f] = f())) + "］";
                States.Add(state);
                try { Said.Add(await Agent.RunTurnAsync(t.Text, state, t.Stop, wait: true, lines: t.Lines)); }
                catch (Exception ex) when (ex is not TurnTakenBackException) { Said.Add("失败"); }
            }, () => Done++)
            {
                Clock = () => Now,
                Wait = ms => { Tick(ms); return Task.CompletedTask; },
            };
        }

        public void Tick(long ms)
        {
            for (long end = Now + ms; Now < end;)
            {
                Now++;
                if (Plan.Remove(Now, out var act)) act();
            }
        }

        public UserLine Line(string text, LineSource source = LineSource.Typed) => new(text, new DateTime(2026, 12, 31, 20, 0, 0).AddMilliseconds(Now), null, source);
        public void Say(string text) => Talk.Add(Line(text));
        public async Task Quiet(int done = 1) => await Within(() => Done >= done && !Agent.Busy);
        public static async Task Within(Func<bool> ok) { for (int i = 0; i < 500 && !ok(); i++) await Task.Delay(10); if (!ok()) throw new TimeoutException("等不到"); }
        /// <summary>他的话在历史里是几条。</summary>
        public List<Msg> His => Env.History.Messages.Where(m => m.Role == "user").ToList();
    }

    private static async Task TalkQueueTests()
    {
        Console.WriteLine("[连着发的几条] 等他说完当一次问；她还没开口又来一条就合起来重想");
        TalkStage s;

        s = new TalkStage();
        long at = -1; s.Api.On = (n, _) => { at = s.Now; return Task.FromResult(FakeApi.Text("嗯")); };
        s.Say("在吗"); await s.Quiet();
        Check(at == 2000 && s.Said.SequenceEqual(new[] { "嗯" }) && s.Heard.Single() == "在吗" && s.Done == 1, "只发一条：等 2 秒就问，她一收到就先有反应");
        Check(s.His.Single().Cuts == null, "只有一条：历史里不记拆法");

        s = new TalkStage();
        s.Api.On = (n, _) => { at = s.Now; return Task.FromResult(FakeApi.Text("嗯")); };
        s.Plan[1500] = () => s.Say("今天好累"); s.Plan[3200] = () => s.Say("想睡觉");
        s.Say("我回来了"); await s.Quiet();
        Check(s.Api.Asked.Count == 1 && at == 5200 && s.Api.Last(1).EndsWith("］\n我回来了\n今天好累\n想睡觉"), "连发三条：每来一条重新等，只问一次，三条都在", s.Api.Last(1));
        Check(s.Said.Count == 1 && s.Ended.Count == 1 && s.Ended[0].Said.SequenceEqual(new[] { "我回来了", "今天好累", "想睡觉" }) && s.Heard.Count == 1, "她只回一次；谁说了哪几句分得清");
        var shown = ChatLog.Visible(s.Env.History.Messages);
        Check(shown.Select(l => l.Text).SequenceEqual(new[] { "我回来了", "今天好累", "想睡觉", "嗯" }) && s.Talk.Waiting.Count == 0, "聊天记录里还是一条一条的", string.Join("｜", shown.Select(l => l.Text)));
        var again = new HistoryStore(System.IO.Path.Combine(s.Env.Dir, "history.json"));
        again.LoadOrEmpty();
        Check(ChatLog.Visible(again.Messages).Count(l => l.IsUser) == 3, "重启以后也是一条一条的");
        Check(!s.Api.Asked[0].ToJsonString().Contains("Cuts"), "拆法不发给模型");

        // 打字
        async Task<long> Typing(params (long at, bool text)[] keys)
        {
            s = new TalkStage(); long sent = -1;
            s.Api.On = (n, _) => { sent = s.Now; return Task.FromResult(FakeApi.Text("嗯")); };
            foreach (var (t, has) in keys) s.Plan[t] = () => s.Talk.Typed(has);
            s.Say("我跟你说"); await s.Quiet();
            return sent;
        }
        Check(await Typing((1000, true), (3000, true)) == 9000, "他接着在打字：等到停手 6 秒");
        Check(await Typing((1000, true), (3000, false)) == 3000, "打了又删光：不再等");
        Check(await Typing(Enumerable.Range(1, 40).Select(i => (i * 1000L, true)).ToArray()) == 15000, "一直在打：最多等 15 秒");
        s = new TalkStage(); s.Api.On = (n, _) => { at = s.Now; return Task.FromResult(FakeApi.Text("嗯")); };
        s.Talk.Typed(true); s.Now = 60000; s.Say("（发图时框里还留着半句）"); await s.Quiet();
        Check(at == 62000, "框里早先留着的半句：不算在打字");
        s = new TalkStage(); s.Plan[1000] = () => s.Talk.Typed(true); s.Plan[5000] = () => { s.Talk.Typed(false); s.Say("有只猫"); };
        s.Say("你猜我看见什么"); await s.Quiet();
        Check(s.Api.Asked.Count == 1 && s.Api.Last(1).EndsWith("你猜我看见什么\n有只猫"), "打完发出来：和前一条一起问");

        // 等的时候她不自己开口
        s = new TalkStage(); bool busy = false, refused = false;
        s.Plan[500] = () => { busy = s.Agent.Busy; try { s.Agent.RunTurnAsync("（主动搭话）", null, default, "proactive-idle").GetAwaiter().GetResult(); } catch (AgentBusyException) { refused = true; } };
        s.Say("等一下"); await s.Quiet();
        Check(busy && refused && s.Api.Asked.Count == 1 && !s.Agent.Busy, "等他说完的时候：别处看着她在忙，主动搭话插不进来；回完放开");

        // 收回重想
        s = new TalkStage(); int waiting = 0;
        s.Api.On = async (n, ct) =>
        {
            if (n > 1) return FakeApi.Text("知道啦");
            s.Tick(8000); s.Say("还有一件事"); waiting = s.Talk.Waiting.Count; await Task.Delay(-1, ct); return null!;
        };
        s.Say("帮我想个名字"); await s.Quiet();
        Check(s.Api.Asked.Count == 2 && s.Api.Last(2).EndsWith("帮我想个名字\n还有一件事") && s.Said.SequenceEqual(new[] { "知道啦" }), "她还在想时又来一条：收回，合起来重新问，只回一次");
        Check(s.Api.Asked[1].Count(m => m!["role"]!.GetValue<string>() == "user") == 1 && s.His.Count == 1 && s.Env.History.Messages.Count == 2, "收回的那次历史里不留");
        Check(s.Ended.Count == 1 && !s.Ended[0].Failed && s.Heard.Count == 1 && s.Done == 1, "收回的不算一轮，也不当成出错，思考动作不断");
        Check(s.States.Count == 2 && s.States.All(x => x.Contains("只说一次的")), "只说一次的实况，重新问时还在", string.Join(" / ", s.States));
        Check(waiting == 1, "等着的只有新来的那条（前一条已经在历史里）", waiting.ToString());

        s = new TalkStage();
        s.Api.On = async (n, ct) => { if (n == 1) { s.Say("乙"); await Task.Delay(-1, ct); } if (n == 2) s.Say("丙"); return FakeApi.Text("回" + n); };
        s.Say("甲"); await s.Quiet(2);
        Check(s.Api.Asked.Count == 3 && s.Api.Last(2).EndsWith("甲\n乙") && s.Api.Last(3).EndsWith("］\n丙") && s.Said.SequenceEqual(new[] { "回2", "回3" }), "一轮只收回一次：再来的下一轮说");

        s = new TalkStage();
        s.Api.On = (n, ct) => { if (n == 1) { s.Tick(15001); s.Say("人呢"); } return Task.FromResult(FakeApi.Text("回" + n)); };
        s.Say("在吗"); await s.Quiet(2);
        Check(s.Said.SequenceEqual(new[] { "回1", "回2" }) && s.Api.Last(2).EndsWith("］\n人呢"), "她已经想了超过 15 秒：不收回，免得越催越慢");

        s = new TalkStage();
        s.Api.On = (n, ct) =>
        {
            if (n == 1) return Task.FromResult(FakeApi.Call("c1", "remember", "{\"tier\":\"common\",\"content\":\"他养了一只叫团子的虚构猫\"}"));
            if (n == 2) s.Say("它三岁了");
            return Task.FromResult(FakeApi.Text("回" + n));
        };
        int before = s.Env.Memory.Live.Count();
        s.Say("记一下，我养了只猫"); await s.Quiet(2);
        Check(s.Tools == 1 && s.Env.Memory.Live.Count() == before + 1 && s.Said.SequenceEqual(new[] { "回2", "回3" }), "已经动手记东西了：不收回，不会记两遍", $"{s.Tools} {string.Join("、", s.Said)}");

        // 正要动手的当口来一条：要么没动手就收回，要么动了手不收回
        s = new TalkStage(); before = s.Env.Memory.Live.Count(); bool first = true;
        s.Api.On = (n, ct) =>
        {
            if (first) { first = false; s.Say("算了别记"); return Task.FromResult(FakeApi.Call("c1", "remember", "{\"tier\":\"common\",\"content\":\"虚构的一件事\"}")); }
            return Task.FromResult(FakeApi.Text("好"));
        };
        s.Say("记一下"); await s.Quiet();
        Check(s.Env.Memory.Live.Count() == before && s.Api.Last(2).EndsWith("记一下\n算了别记") && s.Said.Count == 1, "她正要动手时收回：那件事没做");

        // 关着（默认）：和以前一样，来一条回一条
        Check(!new TalkConfig().Enabled, "连发合并默认关");
        s = new TalkStage { Cfg = new TalkConfig() }; var sentAt = new List<long>();
        s.Api.On = (n, _) => { sentAt.Add(s.Now); if (n == 1) { s.Tick(3000); s.Say("今天好累"); s.Say("想睡觉"); } return Task.FromResult(FakeApi.Text("回" + n)); };
        s.Talk.Typed(true); s.Say("我回来了"); await s.Quiet(2);
        Check(sentAt.SequenceEqual(new long[] { 0, 3000 }) && s.Said.SequenceEqual(new[] { "回1", "回2" }) && s.Api.Last(2).EndsWith("］\n今天好累\n想睡觉"), "关着：马上问，不等打字，不收回；她在回的时候又来的几条留到下一轮", string.Join("、", sentAt));
        s = new TalkStage(); s.Api.On = (n, _) => { at = s.Now; return Task.FromResult(FakeApi.Text("嗯")); };
        s.Plan[500] = () => s.Cfg = new TalkConfig(); s.Say("在吗"); await s.Quiet();
        Check(at < 1000, "等到一半关掉了：不再等", at.ToString());
        s = new TalkStage { Cfg = new TalkConfig { Enabled = true, WhileThinking = false } };
        s.Api.On = (n, _) => { if (n == 1) s.Say("乙"); return Task.FromResult(FakeApi.Text("回" + n)); };
        s.Say("甲"); await s.Quiet(2);
        Check(s.Said.SequenceEqual(new[] { "回1", "回2" }), "关了「思考中继续合并」：不收回，不多花钱");
        s = new TalkStage { Cfg = new TalkConfig { Enabled = true, RestSeconds = 5, TypingSeconds = 1, MostSeconds = 6 } };
        s.Api.On = (n, _) => { at = s.Now; return Task.FromResult(FakeApi.Text("嗯")); };
        s.Plan[4000] = () => s.Say("乙"); s.Say("甲"); await s.Quiet();
        Check(at == 6000 && s.Api.Asked.Count == 1, "三个时长照设置来", at.ToString());

        // 出错、排队
        s = new TalkStage(); s.Api.On = (n, _) => Task.FromResult(n == 1 ? FakeApi.Error500() : FakeApi.Text("好了"));
        s.Env.Cfg.HistoryBudgetChars = 40000;
        s.Say("一"); await s.Quiet(); s.Say("二"); await s.Quiet(2);
        Check(s.Said.SequenceEqual(new[] { "失败", "好了" }) && s.His.Count == 2 && s.Ended[0].Failed, "真出错的照旧：那句留着，下一句照常回");

        // 交出去以后历史正好裁短：正在回的那句不重复显示
        s = new TalkStage(); s.Env.Cfg.HistoryBudgetChars = 200; waiting = -1;
        for (int i = 0; i < 6; i++) { s.Env.History.Add(Msg.User("在吗" + new string('长', 60))); s.Env.History.Add(Msg.Assistant("在")); }
        s.Api.On = (n, _) => { waiting = s.Talk.Waiting.Count; return Task.FromResult(FakeApi.Text("嗯")); };
        s.Say("在吗"); await s.Quiet();
        Check(waiting == 0 && s.Env.History.Messages.Count < 12, "历史正好裁短时：正在回的那句不当成还没进历史的", $"{waiting}，{s.Env.History.Messages.Count} 条");

        // 拆法对不上就整段一条；图和看屏幕的附注照样认得
        var m = Msg.User("［实况］\n甲\n乙"); m.Cuts = new List<int> { 1, 5 };
        Check(ChatLog.Visible(new[] { m }).Single().Text == "甲\n乙", "拆法对不上：整段一条");
        m.Cuts = new List<int> { int.MaxValue, int.MaxValue, 5 };
        Check(ChatLog.Visible(new[] { m }).Single().Text == "甲\n乙", "拆法是乱的：也不出错");
        string pic = HisPic.Mark("开心", "很高兴的时候"), two = "两行的\n一条";
        m = Msg.User("［实况］\n" + two + "\n" + pic + "\n后一条"); m.Cuts = new List<int> { two.Length, pic.Length, 3 };
        Check(ChatLog.Visible(new[] { m }).Select(l => l.Pic ?? l.Text).SequenceEqual(new[] { two, "开心", "后一条" }), "自己换行的一条不拆开，图单独一条");
        Check(ChatLog.Said(new[] { m }, DateTime.MinValue, DateTime.MaxValue) == 2, "数他说了几句：一条算一句，图不算");
    }
}
