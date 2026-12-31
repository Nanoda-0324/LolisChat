using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 聊天和工作台之间的桥：
    ///   聊天工具 open_workbench(task)：她觉得这是件要动手的活，就带着任务打开工作台（任务填进输入框，他按发送才开始）；
    ///   工作台干完一件：聊天那边下一轮实况里告诉她一次「刚在工作台干完：……」。
    /// 入口另有 /4 和菜单栏「工作台」。
    /// </summary>
    internal sealed class WorkbenchModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private readonly object _sync = new object();
        private string _lastTask, _pending;
        private DateTime _lastWorkTurn = DateTime.MinValue;
        /// <summary>聊天里最后一句在这么多分钟内，工作台这一段的第一轮带上「刚才聊天里的几句」。</summary>
        private const double BriefWithinMinutes = 15;

        public string Name => "工作台";

        public void RegisterTools(ToolRegistry tools) => tools.Add(new OpenWorkbenchTool(() => _host));

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.WorkEvents.UserSpoke += text => { lock (_sync) _lastTask = text; };
            host.WorkEvents.TurnCompleted += t =>
            {
                lock (_sync) _lastWorkTurn = t.At;
                string task; lock (_sync) task = _lastTask;
                string cut = t.Failed ? "出了错，没做完" : t.End switch { TurnEnd.Stopped => "做到一半他叫停了", TurnEnd.OutOfSteps => "步数用完了，还没做完", TurnEnd.Unfinished => "回答到了输出上限，没写完", _ => null };
                string result = cut == null ? RecentOpenings.Opening(t.Reply) ?? "" : "";
                lock (_sync) _pending = cut != null ? $"工作台那件「{Txt.Brief(task, 30)}」{cut}"
                    : $"刚在工作台干完：「{Txt.Brief(task, 30)}」" + (result.Length > 0 ? "——" + Txt.Brief(result, 40) : "");
                Log.Write("工作台：一轮结束（" + Txt.Brief(task, 30) + "）");
            };
            host.State.AddOneShot(() => { lock (_sync) { var s = _pending; _pending = null; return s; } });
            host.WorkFragments.Add(ChatBrief);
            Log.Write($"工作台就绪：工具 {host.WorkToolCount} 个，记录 {host.WorkHistory.Messages.Count} 条；/4 或菜单栏打开");
        }

        /// <summary>
        /// 聊天 → 工作台：刚在聊天里说过话（15 分钟内），而工作台这一段还没开工（上一轮工作台也在 15 分钟前），
        /// 就把最近几句聊天（≤400 字）当背景带给工作台这一轮。之后的轮不再带。
        /// </summary>
        private string ChatBrief()
        {
            try
            {
                var msgs = _host.History.Messages;
                if (msgs.Count == 0) return null;
                var now = _host.Now;
                if ((now - msgs[msgs.Count - 1].At).TotalMinutes > BriefWithinMinutes) return null;
                lock (_sync) if (Later.Within(_lastWorkTurn, now, TimeSpan.FromMinutes(BriefWithinMinutes))) return null;
                string brief = ChatLog.Brief(msgs);
                return brief == null ? null : "刚才聊天里的几句（背景，不用复述）：" + brief;
            }
            catch { return null; }
        }

        public void Dispose() { }
    }

    internal sealed class OpenWorkbenchTool : ITool
    {
        private readonly Func<LolisChatPlugin> _host;
        public OpenWorkbenchTool(Func<LolisChatPlugin> host) { _host = host; }

        public string Name => "open_workbench";
        public string Description => "打开工作台并把任务填好（改文件、跑命令、多步骤的活在那里干，他能看到每一步）。他按发送才开始，所以你这边说一句就行，别假装已经在做。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""task"":{""type"":""string"",""description"":""交代给工作台的任务，写清楚要做什么""}},""required"":[""task""]}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string task = ToolRegistry.Str(args, "task", "");
            var host = _host();
            bool filled = host.MW.Dispatcher.Invoke(() => WorkbenchView.Open(host, task));
            Log.Write("工作台：她从聊天打开了工作台（" + Txt.Brief(task, 40) + (filled ? "）" : "），输入框里有草稿，等他选"));
            if (!filled) return Task.FromResult("工作台打开了，可输入框里有他没发的草稿，没有动它。你带的任务写在草稿上面，等他点「换成新任务」。");
            return Task.FromResult("工作台已经打开，任务填在输入框里了，等他按发送。");
        }
    }
}
