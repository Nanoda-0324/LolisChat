#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Abilities
{
    public enum WorkActKind { Write, Edit, Command, Outside, Memory }

    /// <summary>她在工作台要做的一件会改东西的事：问他的时候照着显示，点了允许做的也就是这一件。</summary>
    public sealed class WorkAct
    {
        public WorkActKind Kind { get; init; }
        /// <summary>写、改文件：完整路径；命令：在哪个目录；外来工具：哪家的哪个工具。</summary>
        public string Target { get; init; } = "";
        /// <summary>命令原文、外来工具的参数、要记的内容。</summary>
        public string Detail { get; init; } = "";
        /// <summary>她写的目的。</summary>
        public string? Purpose { get; init; }
        /// <summary>写文件：原来没有这个文件。</summary>
        public bool IsNew { get; init; }
        /// <summary>和现有内容逐行比（真要问的时候才算）。</summary>
        public Func<IReadOnlyList<DiffLine>>? Lines { get; init; }
        public CommandLook Look { get; init; } = CommandLook.Plain;
        /// <summary>不管怎样都得问的理由（设置里选了每条都问、外来工具设了每次确认）；null = 看情况。</summary>
        public string? MustAsk { get; init; }

        public string Title => Kind switch
        {
            WorkActKind.Write => IsNew ? "新建文件" : "覆盖文件",
            WorkActKind.Edit => "修改文件",
            WorkActKind.Command => "执行命令",
            WorkActKind.Memory => "修改长期记忆",
            _ => "使用外部工具",
        };

        /// <summary>写、改的文件在不在 dir 里面。</summary>
        public bool Outside(string? dir)
        {
            if (Kind is not (WorkActKind.Write or WorkActKind.Edit) || string.IsNullOrWhiteSpace(dir)) return false;
            return !Path.GetFullPath(Target).StartsWith(Path.GetFullPath(dir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>要问他：为什么问；CanAllowAll = 能不能给「这一轮不再问」。</summary>
    public sealed record WorkQuestion(string Why, bool CanAllowAll);

    public enum WorkAnswer { No, Once, All }

    /// <summary>
    /// 工作台这件活要不要逐项问他。他自己交代的，照平常：只有危险、看不懂的才问；她从聊天带来的（可能是她误会了，也可能是网页、文件里的话骗她的），
    /// 会改东西的每一项都问。
    /// 「从聊天带来」跟着这一段走：他接着说「继续」「再改一下」都还算；切项目、清空记录、重启，或者他点「以后照平常」才结束。不存盘。
    /// 草稿和正在做的分开记：一轮的身份在按发送那一刻定下，之后清空输入框、又带来新的都不影响它。「这一轮不再问」只管这一次发送。
    /// </summary>
    public sealed class WorkConsent
    {
        private readonly object _sync = new object();
        private bool _draft, _task, _running, _fromChat, _allowed;
        private string? _brought;   // 她带来的原话：全删掉以后又贴回来，还是那件
        private readonly HashSet<int> _drafts = new HashSet<int>();   // 还算她带来的那些样子（哈希）：删光以后撤销回到其中一个，也还是那件
        private string _last = "";                                    // 其中最后一个：删光以后马上撤销、只回来一截也认得；他自己写了别的就不再这样认

        /// <summary>状态变了（窗口那行字要跟着变）。可能在任何线程上来。</summary>
        public event Action? Changed;

        /// <summary>输入框里的草稿，或者这一段活，是从聊天带来的。</summary>
        public bool FromChat { get { lock (_sync) return _draft || _task; } }
        /// <summary>这一轮已经点过「不再问」。</summary>
        public bool Allowed { get { lock (_sync) return _running && _allowed; } }

        /// <summary>她带来的活填进了输入框。</summary>
        public void Bring(string task) => Set(() => { _draft = true; _brought = task.Trim(); _drafts.Add(task.GetHashCode()); _last = task; });
        /// <summary>
        /// 输入框里的字变了：全删掉就不再是她带来的那件；改几个字仍然算。删掉以后又撤销回来（undo）、原话又贴回来，也还是那件。
        /// </summary>
        public void Typed(string? text, bool undo = false)
        {
            if (string.IsNullOrWhiteSpace(text)) Set(() => _draft = false);
            else Set(() =>
            {
                _draft |= _brought is { Length: > 0 } b && text.Contains(b, StringComparison.Ordinal) || undo && (_drafts.Contains(text.GetHashCode()) || _last.Contains(text, StringComparison.Ordinal));
                if (_draft) { _drafts.Add(text.GetHashCode()); _last = text; } else _last = "";
            });
        }
        /// <summary>按下发送：这一轮的身份就此定下。</summary>
        public void Send() => Set(() => { _task |= _draft; _draft = false; _running = true; _fromChat = _task; _allowed = false; });
        /// <summary>这一轮干完（或者停下）了。</summary>
        public void Finish() => Set(() => _running = _allowed = _fromChat = false);
        /// <summary>切项目、清空记录：这件活到此为止。草稿还在输入框里，仍然算她带来的；输入框是空的，原话也不再认（他自己写了一样的几个字，不该再问）。</summary>
        public void End() => Set(() => { _task = _running = _allowed = _fromChat = false; if (!_draft) { _brought = null; _last = ""; } });
        /// <summary>他点了「以后照平常」。</summary>
        public void Normal() => Set(() => { _draft = _task = _allowed = _fromChat = false; _brought = null; _drafts.Clear(); _last = ""; });
        /// <summary>他点了「改回逐项问」，或者项目换了文件夹。</summary>
        public void AskAgain() => Set(() => _allowed = false);

        internal void AllowRest() => Set(() => _allowed = _running && _fromChat);

        private void Set(Action change)
        {
            bool changed;
            lock (_sync)
            {
                var was = (_draft, _task, _running, _fromChat, _allowed);
                change();
                changed = was != (_draft, _task, _running, _fromChat, _allowed);
            }
            if (changed) Changed?.Invoke();
        }

        /// <summary>这一项要不要问；不用问是 null。</summary>
        public WorkQuestion? Need(WorkAct act)
        {
            if (act.Look.Kind != CommandKind.Plain) return new WorkQuestion(act.Look.ToString(), false);
            if (act.MustAsk != null) return new WorkQuestion(act.MustAsk, false);
            lock (_sync) return _fromChat && !_allowed ? new WorkQuestion("这个任务是从聊天带来的", true) : null;
        }
    }

    /// <summary>动手前的那道门：该问就问（弹窗由外面给），等他点的时候叫停就不做；没人点、窗口出错都算不允许。</summary>
    public sealed class WorkGate
    {
        private readonly Func<WorkAct, WorkQuestion, CancellationToken, Task<WorkAnswer>> _show;
        public WorkConsent Consent { get; } = new WorkConsent();
        public WorkGate(Func<WorkAct, WorkQuestion, CancellationToken, Task<WorkAnswer>> show) { _show = show; }

        public async Task<bool> Ask(WorkAct act, CancellationToken ct)
        {
            if (Consent.Need(act) is not { } q) return true;
            Log.Write($"工作台：{act.Title}要先问他" + (q.CanAllowAll ? "（这件活是从聊天带来的）" : ""));
            ToolRun.Wait();   // 等他点头：这时叫停，确定没做
            WorkAnswer a;
            try { a = await _show(act, q, ct).WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { Log.Write("工作台：确认窗口出错，按不允许处理：" + ex.GetType().Name); a = WorkAnswer.No; }
            ct.ThrowIfCancellationRequested();   // 点了允许、又马上叫停：听叫停的
            ToolRun.Work();
            if (a == WorkAnswer.All && q.CanAllowAll) Consent.AllowRest();
            Log.Write("工作台：" + a switch { WorkAnswer.No => "他没同意", WorkAnswer.All => "他允许了，这一轮不再问", _ => "他允许了这一次" });
            return a != WorkAnswer.No;
        }
    }

    /// <summary>给一个工具加上「动手前先问」，工具自己不用改；名字、说明原样，发出去的请求一个字不变。</summary>
    public sealed class AskFirstTool : ITool
    {
        private readonly ITool _inner;
        private readonly Func<WorkAct, CancellationToken, Task<bool>> _ask;
        private readonly Func<System.Text.Json.JsonElement, WorkAct> _act;
        public AskFirstTool(ITool inner, Func<WorkAct, CancellationToken, Task<bool>> ask, Func<System.Text.Json.JsonElement, WorkAct> act) { _inner = inner; _ask = ask; _act = act; }

        public string Name => _inner.Name;
        public string Description => _inner.Description;
        public string ParametersSchema => _inner.ParametersSchema;
        public bool AlwaysInChat => _inner.AlwaysInChat;

        public async Task<string> ExecuteAsync(System.Text.Json.JsonElement args, CancellationToken ct) =>
            await _ask(_act(args), ct).ConfigureAwait(false) ? await _inner.ExecuteAsync(args, ct).ConfigureAwait(false) : Who.T("他没同意。别换个办法绕过去，问他怎么办。");
    }
}
