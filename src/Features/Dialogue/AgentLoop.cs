using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Dialogue
{
    /// <summary>正有一轮在跑，这一轮没开始。</summary>
    public sealed class AgentBusyException : InvalidOperationException
    {
        public AgentBusyException() : base("上一轮回复还没有结束。") { }
    }

    /// <summary>他的话还没说完，这一轮收回了：当没发生过，历史里不留，也不发 TurnCompleted（见 <see cref="TalkQueue"/>）。</summary>
    public sealed class TurnTakenBackException : OperationCanceledException
    {
        public TurnTakenBackException() : base("这一轮收回了。") { }
    }

    /// <summary>
    /// 系统发起、要等说出口才算数的一轮（主动搭话）：跑完先从共享历史里拿出来放在这里（不进下一轮请求、不落盘、不发 TurnCompleted），
    /// 由 <see cref="AgentLoop.Settle"/> 定结局——说出口了接到历史最后、照常发 TurnCompleted；没说出口就扔掉（历史里不会多一句她没说过的话）。
    /// </summary>
    public sealed class TurnReceipt
    {
        internal List<Msg> Messages;
        internal TurnInfo Info;
        internal int Settled;
        /// <summary>这一轮有没有真的发出过请求（没填密钥、没连上就没有）：没发出去才退「主动开口」的次数。</summary>
        public bool Sent { get; internal set; }
        /// <summary>她选择不开口：这一轮带的表情图没人看见，别记成发过。</summary>
        public void DropPic() { foreach (var m in Messages ?? new List<Msg>()) m.Pic = null; }
        /// <summary>这一轮跑成了、留在历史里等结局。</summary>
        public bool Pending => Messages != null && Volatile.Read(ref Settled) == 0;
    }

    /// <summary>一轮对话：追加 user → 请求 → 有工具调用就执行再请求 → 直到给出纯文本回复。</summary>
    public sealed class AgentLoop
    {
        private readonly DeepSeekClient _client;
        private readonly ToolRegistry _tools;
        private readonly HistoryStore _history;
        private readonly PromptAssembler _prompt;
        private readonly UsageLedger _ledger;
        private readonly Func<LolisConfig> _cfg;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        /// <summary>开始执行某个工具时触发（参数：工具名），给 UI 显示"在查…"用。</summary>
        public event Action<string> ToolStarted;

        private readonly LolisEvents _events;

        public AgentLoop(DeepSeekClient client, ToolRegistry tools, HistoryStore history, PromptAssembler prompt,
                         UsageLedger ledger, Func<LolisConfig> cfg, LolisEvents events = null)
        {
            _client = client; _tools = tools; _history = history; _prompt = prompt; _ledger = ledger; _cfg = cfg; _events = events;
        }

        public bool Busy => Held || _gate.CurrentCount == 0;
        /// <summary>他的话收到了，正等他说完（<see cref="TalkQueue"/>）：还没开始跑，别处也当她在忙。他那一轮一开始就放下。</summary>
        internal bool Held { get => _held; set => _held = value; }
        private volatile bool _held;
        /// <summary>正在跑的那一轮的标签（null = 他打字发起的，或者没在跑）。聊天记录「她在想…」用来跳过自理那种后台轮。</summary>
        public string CurrentTag { get; private set; }
        /// <summary>她现在手上在做什么（表现模块挂，读缓存、不切线程）：记在她每句话上，给聊天记录看。</summary>
        public Func<string> DoingProvider { get; set; }

        /// <summary>
        /// 调工具之前问一声：（这一轮，工具名）→ 不让用时返回给她看的一句话，让用返回 null。
        /// 她自己开口的回合（主动搭话）里看图、搜索要先过花费账房，宿主在这里接上；他找她聊的回合不拦。
        /// </summary>
        public Func<TurnContext, string, ToolPass> ToolGuard { get; set; }
        /// <summary>刚结束的那一轮是怎么停下来的。</summary>
        public TurnEnd LastEnd { get; private set; }
        private string _halfway;   // 叫停时已经动了手的那次调用

        /// <summary>正在跑的这一轮（谁发起的、他的原话）；没在跑是 null。要看「是不是他让做的」的工具从这里拿。</summary>
        public TurnContext Turn { get; private set; }

        private string Doing()
        {
            try { return DoingProvider?.Invoke(); } catch { return null; }
        }

        /// <summary>等正在跑的那一轮结束（没在跑就马上返回）。</summary>
        public async Task IdleAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            _gate.Release();
        }

        /// <summary>工具按需挂载（聊天用；null = 每轮全挂）。config.LeanTools 开着才生效。</summary>
        public ToolGate ToolGate { get; set; }
        /// <summary>这一路挂着的工具（调试台看用）。</summary>
        public IReadOnlyList<ITool> Tools => _tools.Tools;
        /// <summary>上一轮她回复开头的表情标签（已从正文里拆掉）；没有为 null。</summary>
        public string LastMood { get; private set; }
        /// <summary>上一轮她话后面带的表情图的名字；没带为 null。</summary>
        public string LastPic { get; private set; }
        /// <summary>她能不能在话后面带表情图（<see cref="PicTag"/>，聊天用）。关着时不去认那个记号。</summary>
        public bool Pics { get; set; }
        private int _turnToolCalls;
        private string _tone;   // 这一轮她听出来他是什么口气

        /// <summary>
        /// 把一轮在别处（旁路请求）生成好的话补进历史：user 短版 + 她说的那句，然后照常发 TurnCompleted。
        /// 正好有一轮在跑（他在说话）就不插进历史（免得插在他那轮中间），事件照发。返回是否写进了历史。
        /// </summary>
        public bool AppendTurn(string userText, string stateLine, string reply, string tag, string mood = null)
        {
            userText = Who.T(userText);   // 这里的 userText 是我们写的占位句（「她给你写了张纸条」这类），称呼按设置换
            bool kept = _gate.Wait(0);
            try
            {
                if (kept)
                {
                    TakeShown();
                    foreach (var m in Pair(userText, stateLine, reply, mood)) _history.Add(m);
                    try { _history.Save(); } catch (Exception ex) { Log.Write("保存历史失败：" + ex.Message); }
                }
            }
            finally { if (kept) _gate.Release(); }
            _events?.RaiseTurnCompleted(new TurnInfo { Tag = tag, Reply = reply, Failed = false, At = DateTime.Now, ToolCalls = 0 });
            return kept;
        }

        private Msg[] Pair(string userText, string stateLine, string reply, string mood)
        {
            var a = Msg.Assistant(reply);
            a.Mood = mood;
            a.Doing = Doing();
            return new[] { Msg.User(PromptAssembler.ComposeUser(stateLine, userText)), a };
        }

        /// <summary>气泡已经画出来、还没接进历史的。</summary>
        private readonly List<Msg> _shown = new List<Msg>();

        /// <summary>
        /// 同 <see cref="AppendTurn"/>，给气泡已经画出来的话用：一定进历史。正有一轮在跑就先排着，它一结束、下一轮开始之前接上——
        /// 他看见气泡马上回话，那一轮里也有她刚说的这句。不阻塞（UI 线程上调）。
        /// </summary>
        public void AppendShown(string userText, string stateLine, string reply, string tag, string mood = null)
        {
            var pair = Pair(Who.T(userText), stateLine, reply, mood);
            lock (_shown) _shown.AddRange(pair);
            Task.Run(async () =>
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                try { if (TakeShown()) _history.Save(); }
                catch (Exception ex) { Log.Write("保存历史失败：" + ex.Message); }
                finally { _gate.Release(); }
                _events?.RaiseTurnCompleted(new TurnInfo { Tag = tag, Reply = reply, Failed = false, At = DateTime.Now, ToolCalls = 0 });
            });
        }

        /// <summary>把排着的接到历史最后（持锁时调）。</summary>
        private bool TakeShown()
        {
            lock (_shown)
            {
                foreach (var m in _shown) _history.Add(m);
                bool any = _shown.Count > 0;
                _shown.Clear();
                return any;
            }
        }

        // ---- 进度事件（工作台实时显示用；都在后台线程上触发，订阅者自己切 UI 线程） ----
        /// <summary>要发请求了（她开始想）。参数：第几步（从 1 起）。</summary>
        public event Action<int> StepStarted;
        /// <summary>一次请求回来了（可算花费）。</summary>
        public event Action<ChatResult> RequestCompleted;
        /// <summary>她这一步说的话（可能同时带工具调用）。</summary>
        public event Action<Msg> AssistantMessage;
        public event Action<ToolCall> ToolCallStarted;
        /// <summary>工具跑完：调用、结果（未截断）、耗时。</summary>
        public event Action<ToolCall, string, TimeSpan> ToolCallFinished;

        /// <summary>
        /// 叫停（取消）时保留已经做完的步骤（工作台用：文件可能已经改了，她得记得做过什么）。
        /// 关着时取消 = 出错，整轮半截内容丢掉（聊天用）。
        /// </summary>
        public bool KeepPartialOnCancel { get; set; }

        /// <summary>流式请求：边生成边触发 ContentDelta / ReasoningDelta（工作台用）。</summary>
        public bool Stream { get; set; }
        public event Action<string> ContentDelta;
        public event Action<string> ReasoningDelta;
        public const string StoppedText = "（他叫停了，停在这。）";
        /// <summary>叫停时已经动了手的那一步：别当成没做，也别当成做好了。</summary>
        public const string HalfwayText = "（被叫停时已经动手了，做没做成不知道：接着做之前先看一眼现在是什么样）";

        /// <param name="historyText">
        /// 不为空时：这一轮结束后，历史里那条 user 换成这段短文（系统发起的轮用：长提示只给这一次请求看，
        /// 不原样留在历史里让她反复看到同一套句式）。只影响本轮之后的缓存，前面的前缀不变。
        /// 这一轮没成的话，整条都不留（留着就是一条没有回答的空消息）。
        /// </param>
        /// <param name="wait">正有一轮在跑时：true = 排着等它结束；false = 抛 AgentBusyException。</param>
        /// <param name="lines">他发来的那几条（原话和附注分开）；系统发起的不用给。给了的，取消就是整轮收回，抛 <see cref="TurnTakenBackException"/>。</param>
        /// <param name="receipt">不为空：跑成了先不算数，等 <see cref="Settle"/>（见 <see cref="TurnReceipt"/>）。</param>
        public async Task<string> RunTurnAsync(string userText, string stateLine, CancellationToken ct, string tag = null, string historyText = null, bool wait = false, TurnReceipt receipt = null, IReadOnlyList<UserLine> lines = null)
        {
            if (historyText != null) historyText = Who.T(historyText);   // 系统发起的那轮在历史里的占位句：称呼按设置换
            bool his = lines != null && !KeepPartialOnCancel, back = false;
            if (!wait && Held) throw new AgentBusyException();
            try { if (!await _gate.WaitAsync(wait ? Timeout.Infinite : 0, ct).ConfigureAwait(false)) throw new AgentBusyException(); }
            catch (OperationCanceledException) when (his) { throw new TurnTakenBackException(); }
            if (his) Held = false;
            // 先有 Turn 再换标签：别处看见标签是「主动搭话」时，Turn 已经是这一轮的了
            Turn = new TurnContext(tag, lines) { PresentedState = stateLine };
            CurrentTag = tag;
            int userIndex = -1;
            bool done = false;
            string reply = null;
            LastEnd = TurnEnd.Done;
            _halfway = null;
            TakeShown();
            try
            {
                Action onSent = receipt == null ? null : () => receipt.Sent = true;
                reply = await RunLockedAsync(userText, stateLine, ct, tag, i => userIndex = i, onSent).ConfigureAwait(false);
                done = true;
                return reply;
            }
            catch (OperationCanceledException) when (KeepPartialOnCancel && ct.IsCancellationRequested && userIndex >= 0)
            {
                CloseOpenToolCalls(userIndex);
                _history.Add(Msg.Assistant(StoppedText));
                reply = StoppedText;
                LastEnd = TurnEnd.Stopped;
                done = true;
                return reply;
            }
            catch (Exception) when (his && ct.IsCancellationRequested)
            {
                back = Held = true;   // 马上要合起来重发：中间别让她自己开口插进来
                throw new TurnTakenBackException();
            }
            finally
            {
                // 出错/取消：丢掉本轮半截的 assistant/tool，免得下次请求带着没配对的 tool_calls。
                // 他说的那句留着；系统发起的（historyText 不为空）、收回的连那条也不留
                if (!done && userIndex >= 0) _history.TruncateAfter(historyText != null || back ? userIndex - 1 : userIndex);
                if (done && historyText != null && userIndex >= 0 && userIndex < _history.Messages.Count)
                    _history.Replace(userIndex, Msg.User(PromptAssembler.ComposeUser(stateLine, historyText)));
                _history.StripReasoning();
                int calls = _turnToolCalls;
                var info = new TurnInfo { Tag = tag, Reply = reply, Failed = !done, End = LastEnd, At = DateTime.Now, ToolCalls = calls, Said = Turn.Own, Tone = _tone };
                bool deferred = done && receipt != null && userIndex >= 0 && userIndex < _history.Messages.Count;
                if (deferred)
                {
                    // 等说出口才算数：先拿出共享历史（存盘前拿，文件和 .bak 里都不会有它）
                    receipt.Messages = _history.TakeFrom(userIndex);
                    receipt.Info = info;
                }
                try { _history.Save(); } catch (Exception ex) { Log.Write("保存历史失败：" + ex.Message); }
                Turn = null;
                _gate.Release();
                // 放在释放之后：订阅者里要是想马上再跑一轮，不会撞上自己
                if (!deferred && !back) _events?.RaiseTurnCompleted(info);
            }
        }

        /// <summary>
        /// 给等结局的那一轮定结局（只认第一次）。said = true：接到历史最后、存盘、发 TurnCompleted（时间按说出口的时刻）；
        /// false：扔掉，发一个失败的 TurnCompleted（不算她说过话）。接历史要等正在跑的那轮结束，不阻塞调用方。
        /// </summary>
        public void Settle(TurnReceipt receipt, bool said)
        {
            if (receipt?.Messages == null || Interlocked.Exchange(ref receipt.Settled, 1) == 1) return;
            var info = receipt.Info;
            if (!said)
            {
                Log.Write($"没说出口的那一轮（{info.Tag}）不进历史");
                _events?.RaiseTurnCompleted(new TurnInfo { Tag = info.Tag, Reply = info.Reply, Failed = true, At = DateTime.Now, ToolCalls = info.ToolCalls });
                return;
            }
            _ = CommitAsync(receipt.Messages, info);
        }

        private async Task CommitAsync(List<Msg> msgs, TurnInfo info)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                TakeShown();
                foreach (var m in msgs) _history.Add(m);
                try { _history.Save(); } catch (Exception ex) { Log.Write("保存历史失败：" + ex.Message); }
            }
            finally { _gate.Release(); }
            _events?.RaiseTurnCompleted(new TurnInfo { Tag = info.Tag, Reply = info.Reply, Failed = false, At = DateTime.Now, ToolCalls = info.ToolCalls });
        }

        /// <summary>持锁状态下的一轮：追加 user → 请求 → 工具循环。异常由外层收尾。</summary>
        private async Task<string> RunLockedAsync(string userText, string stateLine, CancellationToken ct, string tag, Action<int> setUserIndex, Action onSent)
        {
            var cfg = _cfg();
            var route = new LineGuard.Turn(DeepSeekClient.Line, cfg);
            // 裁剪和重建 system 放在一起：反正这次缓存要失效，一次失效到位
            if (_history.TrimIfNeeded(cfg.HistoryBudgetChars, cfg.HistoryKeepRatio))
            {
                _prompt.Invalidate();
                Log.Write("历史超预算，已裁剪，剩 " + _history.Messages.Count + " 条。");
            }

            _turnToolCalls = 0;
            _tone = null;
            var asked = Msg.User(PromptAssembler.ComposeUser(stateLine, userText));
            if (Turn.Lines.Count > 1) asked.Cuts = Turn.Lines.Select(l => l.ForModel.Length).ToList();
            _history.Add(asked);
            setUserIndex(_history.Messages.Count - 1);

            HashSet<string> active = cfg.LeanTools && ToolGate != null ? ToolGate.Begin(userText) : null;
            System.Text.Json.Nodes.JsonObject meta = active != null ? ToolGate.MetaDefinition(_tools.Tools) : null;
            for (int step = 0; step < Math.Max(1, cfg.MaxSteps); step++)
            {
                Fire(() => StepStarted?.Invoke(step + 1));
                var defs = active != null ? _tools.DefinitionsFor(active, meta) : _tools.Definitions;
                var msgs = _prompt.Build(_history.Messages, cfg.LeanContext, cfg.LeanToolChars);
                string shape = Composition(msgs, defs);
                var res = await _client.SendStepAsync(route, msgs, defs, ct, Stream,
                    d => Fire(() => ContentDelta?.Invoke(d)), r => Fire(() => ReasoningDelta?.Invoke(r)), onSent, tag).ConfigureAwait(false);
                _ledger?.Record(res, tag);
                Log.Write($"请求组成（{tag ?? "聊天"}{(step > 0 ? " 第" + (step + 1) + "步" : "")}{(res.Profile != null && res.Profile != cfg.Profile ? "，走备用「" + res.Profile + "」" : "")}）：{shape}｜实际输入 {res.Usage?.Prompt} token");
                _history.Add(res.Message);
                Fire(() => RequestCompleted?.Invoke(res));
                Fire(() => AssistantMessage?.Invoke(res.Message));

                if (!res.Message.HasToolCalls)
                {
                    if (res.Shortfall is string cut) { LastEnd = TurnEnd.Unfinished; Log.Write($"这一轮没写完（{tag ?? "聊天"}）：{cut}"); }
                    if (Pics)
                    {
                        // 没说能发的、名字对不上的：记号照样去掉，图不发
                        var (pic, bare) = PicTag.Cut(res.Message.Content);
                        if (bare != res.Message.Content) (res.Message.Content, res.Message.Pic) = (bare.Length > 0 ? bare : "……", pic != null && PicTag.Offered(stateLine, pic) ? pic : null);
                    }
                    // 开头的口气记号、表情标签拆出来（换成 VPet 动画），历史里只留正文
                    var (tone, mood, text) = ToneTag.Split(res.Message.Content ?? "");
                    if (string.IsNullOrWhiteSpace(text) && res.Message.Pic != null) text = "……";   // 只发了张图：留个正文，不然聊天记录里整条不显示
                    res.Message.Content = text;
                    res.Message.Tone = tone;
                    _tone = tone ?? _tone;
                    res.Message.Mood = mood;
                    res.Message.Doing = Doing();
                    LastMood = mood;
                    LastPic = res.Message.Pic;
                    return text ?? "";
                }

                // 边调工具边说的那句也可能带着口气记号：聊天记录里会显示，一样拆掉
                if (ToneTag.Parse(res.Message.Content) is (string heard, var said)) (_tone, res.Message.Content) = (heard, said);
                if (Pics) res.Message.Content = PicTag.Cut(res.Message.Content).text;
                _turnToolCalls += res.Message.ToolCalls.Count;
                foreach (var call in res.Message.ToolCalls)
                {
                    ct.ThrowIfCancellationRequested();
                    Fire(() => ToolStarted?.Invoke(call.Name));
                    ct.ThrowIfCancellationRequested();   // 正好在这当口收回的：还没动手，来得及（往后就不收回了，见 TalkQueue）
                    Fire(() => ToolCallStarted?.Invoke(call));
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    string output;
                    if (active != null && call.Name == ToolGate.MetaName)
                    {
                        try
                        {
                            using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(call.Arguments) ? "{}" : call.Arguments);
                            output = ToolGate.Expand(doc.RootElement, active, System.Linq.Enumerable.Select(_tools.Tools, t => t.Name));
                        }
                        catch (System.Text.Json.JsonException ex) { output = "错误：参数不是合法 JSON（" + ex.Message + "）。names 填工具名，空格分隔。"; }
                    }
                    else
                    {
                        ToolPass pass = default;
                        try { pass = ToolGuard?.Invoke(Turn, call.Name) ?? default; }
                        catch (Exception ex) { Log.Write("调工具前的检查出错（照常调）：" + ex.Message); }
                        if (pass.Refused == null) Turn.Calling(call.Name);
                        var run = ToolRun.Begin();
                        try { output = pass.Refused ?? await _tools.ExecuteAsync(call, ct).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (!run.Waiting) { _halfway = call.Id; throw; }
                        finally
                        {
                            ToolRun.End();
                            if (!run.Sent) pass.Refund?.Invoke();
                        }
                    }
                    _history.Add(Msg.Tool(call.Id, Truncate(output, cfg.ToolResultLimit)));
                    Fire(() => ToolCallFinished?.Invoke(call, output, sw.Elapsed));
                }
            }

            string giveUp = "（步数用完了，先停在这。）";
            LastEnd = TurnEnd.OutOfSteps;
            LastMood = LastPic = null;   // 那是上一轮的
            _history.Add(Msg.Assistant(giveUp));
            return giveUp;
        }

        /// <summary>
        /// 这次请求各部分多少字（看钱花在哪）：system（人设 + 记忆 + 规则）、历史（条数和字数，含工具调用参数）、
        /// 本轮 user（含实况行）、工具说明。字数不是 token，但比例可信。
        /// </summary>
        public static string Composition(System.Collections.Generic.IReadOnlyList<Msg> msgs, System.Text.Json.Nodes.JsonArray defs)
        {
            int sys = 0, hist = 0, histN = 0, last = 0, lastUser = -1;
            for (int i = msgs.Count - 1; i >= 0; i--) if (msgs[i].Role == "user") { lastUser = i; break; }
            for (int i = 0; i < msgs.Count; i++)
            {
                var m = msgs[i];
                int n = (m.Content?.Length ?? 0);
                if (m.ToolCalls != null) foreach (var c in m.ToolCalls) n += (c.Name?.Length ?? 0) + (c.Arguments?.Length ?? 0);
                if (m.Role == "system") sys += n;
                else if (i >= lastUser && lastUser >= 0) last += n;
                else { hist += n; histN++; }
            }
            // 按原字符数算（默认序列化会把中文转义成六个字符一个，字数虚高好几倍）
            int tools = defs?.ToJsonString(JsonOptions.Compact).Length ?? 0;
            return $"system {sys} 字｜历史 {histN} 条 {hist} 字｜本轮 {last} 字｜工具 {defs?.Count ?? 0} 个 {tools} 字";
        }

        /// <summary>进度事件的订阅者出错不能连累这一轮。</summary>
        private static void Fire(Action a)
        {
            try { a(); } catch (Exception ex) { Log.Write("进度事件订阅者出错：" + ex.Message); }
        }

        /// <summary>叫停时：最后一条带 tool_calls 的 assistant 里没跑完的调用，补一条结果（没执行，或者不知道做没做成），保证配对完整。</summary>
        private void CloseOpenToolCalls(int userIndex)
        {
            var msgs = _history.Messages;
            for (int i = msgs.Count - 1; i > userIndex; i--)
            {
                if (msgs[i].Role != "assistant" || !msgs[i].HasToolCalls) continue;
                var answered = new System.Collections.Generic.HashSet<string>();
                for (int j = i + 1; j < msgs.Count; j++) if (msgs[j].Role == "tool") answered.Add(msgs[j].ToolCallId);
                foreach (var c in msgs[i].ToolCalls)
                    if (!answered.Contains(c.Id)) _history.Add(Msg.Tool(c.Id, c.Id == _halfway ? HalfwayText : "（被叫停，没执行）"));
                break;
            }
        }

        public static string Truncate(string s, int limit)
        {
            if (s == null) return "";
            if (limit <= 0 || s.Length <= limit) return s;
            // 报错、退出码、「用 offset 接着读」都在结尾，头尾都得留
            int tail = limit / 3;
            return s.Substring(0, limit - tail) + "\n…（截断：原文 " + s.Length + " 字，中间省略 " + (s.Length - limit) + " 字）…\n" + s.Substring(s.Length - tail);
        }
    }
}
