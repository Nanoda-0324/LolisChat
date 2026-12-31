#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Kernel.Budget;

namespace LolisChat.Kernel.Muse
{
    /// <summary>旁路请求要她交回什么样子。</summary>
    public enum MuseShape
    {
        /// <summary>对他说的一到三句话。</summary>
        Line,
        /// <summary>按指令里写的格式（比如「第一行……，后面……」），不加解释。</summary>
        Formatted,
        /// <summary>一段正文（纸条、笔记），不加引号、不解释。</summary>
        Text,
        /// <summary>自己嘀咕的一句（不是对他说话）。</summary>
        Mutter,
    }

    /// <summary>
    /// 一次旁路请求：为了什么（Purpose，也是记账标签）、要她做什么（Instruction）、交回什么样子（Shape），
    /// 以及带哪些上下文。上下文默认只带人设和实况；<b>最近的聊天默认不带</b>——创作类请求带上它就会被刚聊的东西带偏（画画老画吃的）。
    /// </summary>
    public sealed class MuseRequest
    {
        public MuseRequest(string purpose, string instruction)
        {
            Purpose = purpose;
            Instruction = instruction;
        }

        public string Purpose { get; }
        public string Instruction { get; }
        public MuseShape Shape { get; init; } = MuseShape.Line;
        /// <summary>带人设（默认带；挑活这种纯决定可以不带，省钱）。</summary>
        public bool WithPersona { get; init; } = true;
        /// <summary>带实况那一行（时间、她在干嘛、心气……）。</summary>
        public bool WithState { get; init; } = true;
        /// <summary>带最近几句聊天（0 = 不带）。</summary>
        public int RecentChat { get; init; }
        /// <summary>允许她用表情标签开头（说给他听的话才要）。</summary>
        public bool AllowMood { get; init; } = true;
        /// <summary>输出上限；0 = 跟聊天的设置一样（要想一想的请求用：思考也占输出）。</summary>
        public int MaxTokens { get; init; } = 400;
        public CostKind Cost { get; init; } = CostKind.Side;
        /// <summary>让她想一想（跟聊天的思考档位走）。默认不想；只有少数要动脑的（比如一天一次的日记）才开。</summary>
        public bool Thinking { get; init; }
        /// <summary>他点了、正等着结果的（设置页「她帮你写」这类）：线路歇着时也照发一次。默认是她自己发起的，歇着就不发。</summary>
        public bool ByUser { get; init; }

        /// <summary>这是哪一类事：分时段设置按类停用（见 <see cref="SpendHours"/>）。没写就当成找他说话。</summary>
        public Matter Matter { get; init; } = Matter.Talk;

        /// <summary>
        /// 办事用：自己写好的整段规矩（system）。设了它就不加「交回什么样子」和表情的规矩，指令原样放、回复原样给
        /// （不拆表情、不去引号、不认「不出声」）。WithPersona 时接在人设后面。见 <see cref="Errand"/>。
        /// </summary>
        public string? System { get; init; }

        /// <summary>
        /// 她替自己办一件事（挑活、构思、给研究做功课）：这类请求的提示词各有写法，交给模型的样子由调用方定。
        /// 照样走灵感服务（记账、过预算、不开思考），默认不带人设、实况、聊天。
        /// </summary>
        public static MuseRequest Errand(string purpose, string system, string instruction, int maxTokens, bool withPersona = false, bool byUser = false, Matter matter = Matter.Talk) =>
            new MuseRequest(purpose, instruction) { System = system, WithPersona = withPersona, WithState = false, AllowMood = false, MaxTokens = maxTokens, ByUser = byUser, Matter = matter };
    }

    /// <summary>旁路请求的结果。</summary>
    public sealed class MuseReply
    {
        public bool Ok { get; init; }
        /// <summary>她交回的正文（去掉了表情标签、首尾引号）。</summary>
        public string Text { get; init; } = "";
        /// <summary>开头的表情标签（没有为 null）。</summary>
        public string? Mood { get; init; }
        /// <summary>她选择不说（回了「嗯」「……」或空的）。没写完的不算，见 <see cref="Unfinished"/>。</summary>
        public bool Silent { get; init; }
        /// <summary>没成的原因（预算到了、接口出错）。</summary>
        public string? Error { get; init; }
        public bool OverBudget { get; init; }
        /// <summary>没成，因为到了输出上限还没写完。马上再问多半还是这样，又花得多：别隔几分钟就追着重来。</summary>
        public bool Unfinished { get; init; }
        /// <summary>没真的试成，不算失败：线路在歇、时段内停用、没连上、被取消。数失败次数的地方别把它算进去，过一会儿再来。</summary>
        public bool Skipped { get; init; }
        // 退出仍退本地预算，但已经发走的请求不能据此认定可以重发。
        internal bool CancelledAfterSend { get; init; }
        /// <summary>真的问过一次了。没成、又要数「试了几次」的地方看它：没发出去的、预算用完的不算。</summary>
        public bool Tried => !Skipped && !OverBudget;
        /// <summary>这次请求里带的实况行（要把这一轮补进对话历史时，用同一行，别再拍一次）。</summary>
        public string? StateLine { get; init; }
    }

    /// <summary>上下文从哪来（宿主提供：人设文件、实况行、最近聊天）。</summary>
    public sealed class MuseContext
    {
        public string? Persona { get; init; }
        /// <summary>不带人设、或者人设是空的时顶上的一句身份（宿主按她现在的名字给）；没给用 <see cref="MuseService.DefaultPersona"/>。</summary>
        public string? Identity { get; init; }
        public string? StateLine { get; init; }
        public IReadOnlyList<string> RecentChat { get; init; } = Array.Empty<string>();
    }

    /// <summary>表情标签和「不出声」怎么认，由表达层定（内核不认识具体的表情）。</summary>
    public sealed class MuseVoiceRules
    {
        /// <summary>给模型看的表情标签规则（按这次交什么样子给：对他说话的和自言自语的可以不一样）；null = 不让用。</summary>
        public Func<MuseShape, string?>? MoodRule { get; init; }
        /// <summary>拆开头的表情标签：返回（表情，正文）。</summary>
        public Func<string, (string? mood, string text)>? ParseMood { get; init; }
        /// <summary>这算不算「不出声」。</summary>
        public Func<string, bool>? IsSilent { get; init; }
        /// <summary>我们自己写的那部分字（人设、交什么样子、指令）发出去前过一遍（插件层接上「称呼」的替换）；最近聊天的原话不过。</summary>
        public Func<string, string>? OwnText { get; init; }
        /// <summary>模型把几份草稿一起交回来时挑出一份。按格式写的（<see cref="MuseShape.Formatted"/>）、办事的不过。</summary>
        public Func<string, string>? OneDraft { get; init; }
    }

    /// <summary>
    /// 灵感服务：所有旁路请求（不进对话历史、不带工具的那种小请求）都走这里。
    /// 统一做：拼上下文、不开思考（个别请求可以要）、先问账房、调模型、记账、拆表情标签、认「不出声」。
    ///
    /// 以前十处各建一个模型客户端，各自拼提示、各自判断「她没出声」，改一处漏一处。
    /// </summary>
    public sealed class MuseService
    {
        /// <summary>宿主没给身份时用的（测试里）。她叫什么由宿主定，内核不写名字。</summary>
        public const string DefaultPersona = "你是他桌面上的桌宠。";

        private readonly IChatModel _model;
        private readonly BudgetBook _budget;
        private readonly Func<MuseRequest, MuseContext> _context;
        private readonly MuseVoiceRules _voice;
        private readonly ILog _log;
        private readonly SpendHours? _hours;

        public MuseService(IChatModel model, BudgetBook budget, Func<MuseRequest, MuseContext> context, MuseVoiceRules? voice = null, ILog? log = null, SpendHours? hours = null)
        {
            _hours = hours;
            _model = model;
            _budget = budget;
            _context = context;
            _voice = voice ?? new MuseVoiceRules();
            _log = log ?? NullLog.Instance;
        }

        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        /// <summary>线路都不通、正在歇着：一句「几点再试」；能问是 null。一天只做一次的事（做梦、写日记）先看它，别把今天那次白用了。</summary>
        public string? Resting => _model.Resting;

        /// <summary>这一类事现在能不能问：线路在歇、或者分时段设置里停用着，是一句为什么；能问是 null。占名额、记「今天做过了」之前先看它。</summary>
        public string? RestingFor(Matter matter) => _model.Resting ?? _hours?.Wait(matter);

        /// <summary>收尾：正在等的请求马上取消（不扣预算），之后再问一律不发。</summary>
        public void Stop()
        {
            try { _stop.Cancel(); } catch (ObjectDisposedException) { }
        }

        /// <summary>问一次。不抛异常：出错、超预算都放进返回值。没成的退不退次数只有一条规矩：请求发出去了就算用过，没发出去才退。</summary>
        public async Task<MuseReply> AskAsync(MuseRequest req, CancellationToken ct = default)
        {
            if (_stop.IsCancellationRequested) return new MuseReply { Ok = false, Skipped = true, Error = "在收尾，不问了" };
            // 放在占次数、拼实况前面：歇着就什么都别动
            if (!req.ByUser && RestingFor(req.Matter) is string rest) return new MuseReply { Ok = false, Skipped = true, Error = rest };
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
            ct = linked.Token;
            if (!_budget.TryUse(req.Cost, req.Purpose, out string? why, out string day))
                return new MuseReply { Ok = false, OverBudget = true, Error = why };
            ModelReply reply;
            MuseContext? ctx = null;
            bool sent = false;
            try
            {
                ctx = _context(req);
                var messages = Build(req, ctx);
                // 拼接实况也可能等到下一时段，发出前再看一次。手动请求和已开工的例外照旧。
                if (!req.ByUser && _hours?.Wait(req.Matter) is string paused)
                {
                    _budget.Refund(req.Cost, day);
                    return new MuseReply { Ok = false, Skipped = true, Error = paused };
                }
                Action? ReserveRetry()
                {
                    if (ct.IsCancellationRequested || _model.Resting != null || (!req.ByUser && _hours?.Wait(req.Matter) != null)) return null;
                    return _budget.TryUse(req.Cost, req.Purpose, out _, out string retryDay)
                        ? () => _budget.Refund(req.Cost, retryDay) : null;
                }
                reply = await _model.CompleteAsync(messages, new ModelOptions
                {
                    MaxTokens = req.MaxTokens, Thinking = req.Thinking, Tag = req.Purpose,
                    OnSent = () => sent = true, ReserveRetry = ReserveRetry
                }, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                if (!sent || _stop.IsCancellationRequested) _budget.Refund(req.Cost, day);
                return new MuseReply { Ok = false, Skipped = true, CancelledAfterSend = sent, Error = "取消了" };
            }
            catch (OperationCanceledException) { reply = ModelReply.Fail("接口超时没回"); }
            catch (Exception ex) { reply = ModelReply.Fail(ex.Message); }

            if (!reply.Ok)
            {
                if (!sent) _budget.Refund(req.Cost, day);
                _log.Write("灵感", $"「{req.Purpose}」没成：{reply.Error}");
                return new MuseReply { Ok = false, Skipped = !sent, Unfinished = reply.Unfinished, Error = reply.Error };
            }
            string raw = (reply.Text ?? "").Trim();
            if (req.System != null) return new MuseReply { Ok = true, Text = raw, StateLine = req.WithState ? ctx?.StateLine : null };   // 办事：原样给
            if (req.Shape != MuseShape.Formatted) raw = _voice.OneDraft?.Invoke(raw) ?? raw;
            string? mood = null;
            string text = raw;
            if (req.AllowMood && _voice.ParseMood != null) (mood, text) = _voice.ParseMood(raw);
            text = Unquote(text);
            bool silent = text.Length == 0 || (_voice.IsSilent?.Invoke(text) ?? false);
            return new MuseReply { Ok = true, Text = text, Mood = mood, Silent = silent, StateLine = req.WithState ? ctx?.StateLine : null };
        }

        /// <summary>拼消息：system = 人设 + 这次交什么样子（+ 表情规则）；user = 实况 + 最近聊天 + 指令。</summary>
        public List<ChatMessage> Build(MuseRequest req, MuseContext ctx)
        {
            var sys = new StringBuilder();
            if (req.System != null)
            {
                if (req.WithPersona) sys.Append(!string.IsNullOrWhiteSpace(ctx.Persona) ? ctx.Persona!.Trim() : ctx.Identity ?? DefaultPersona);
                sys.Append(req.System);
            }
            else
            {
                sys.Append(req.WithPersona && !string.IsNullOrWhiteSpace(ctx.Persona) ? ctx.Persona!.Trim() : ctx.Identity ?? DefaultPersona);
                sys.Append("\n\n").Append(ShapeRule(req.Shape));
                if (req.AllowMood && _voice.MoodRule?.Invoke(req.Shape) is string rule && rule.Length > 0) sys.Append(rule);
            }

            var user = new StringBuilder();
            if (req.WithState && !string.IsNullOrWhiteSpace(ctx.StateLine)) user.AppendLine(ctx.StateLine!.Trim());
            var recent = ctx.RecentChat.Where(x => !string.IsNullOrWhiteSpace(x)).TakeLast(Math.Max(0, req.RecentChat)).ToList();
            if (recent.Count > 0)
            {
                user.AppendLine("（最近几句，供你接上下文，不用复述）");
                foreach (var line in recent) user.AppendLine(line);
            }
            string Own(string s) => _voice.OwnText?.Invoke(s) ?? s;
            user.Append(Own(req.System != null ? req.Instruction : req.Instruction.Trim()));
            return new List<ChatMessage> { ChatMessage.System(Own(sys.ToString())), ChatMessage.User(user.ToString()) };
        }

        public static string ShapeRule(MuseShape shape) => shape switch
        {
            MuseShape.Line => "【这一句】你在对他说话。只输出你要说的话本身，不加引号、不解释。",
            MuseShape.Formatted => "【这一次】只按要求的格式输出，不加解释。",
            MuseShape.Mutter => "【这一句】你在自己嘀咕，不是对他说话。只输出那一句话本身，不加引号、不解释。",
            _ => "【这一次】只输出要求的正文本身，不加引号、不解释。",
        };

        /// <summary>去掉整段外面包着的引号（模型常把一句话整个用引号包起来）。</summary>
        public static string Unquote(string s)
        {
            string t = (s ?? "").Trim();
            foreach (var (open, close) in new[] { ("\"", "\""), ("“", "”"), ("「", "」") })
            {
                if (t.Length < 2 || !t.StartsWith(open, StringComparison.Ordinal) || !t.EndsWith(close, StringComparison.Ordinal)) continue;
                string middle = t.Substring(1, t.Length - 2);
                // 里面还有同样的引号（「A」和「B」）就不是整段包着的，不动
                if (!middle.Contains(open, StringComparison.Ordinal) && !middle.Contains(close, StringComparison.Ordinal)) return middle.Trim();
            }
            return t;
        }
    }
}
