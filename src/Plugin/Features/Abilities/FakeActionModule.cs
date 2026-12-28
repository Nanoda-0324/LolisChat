using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 「括号假动作」检查：一轮里一个工具都没调，回复却写了动作已经发生（如「（把命令递进去了）」「已经帮你改好了」）。
    /// 记一笔日志，下一轮实况里提醒她一次（聊天和工作台各管各的）。
    /// </summary>
    internal sealed class FakeActionModule : ILolisModule
    {
        private readonly object _sync = new object();
        private string _chatNote, _workNote, _habitNote;
        private LolisChatPlugin _host;

        public string Name => "假动作检查";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.Events.TurnCompleted += t => Check(t, "聊天", n => _chatNote = n);
            // 套路嗅探：她对他说的话（聊天、主动搭话）连着两句犯同一个毛病，下一轮提醒一次
            host.Events.TurnCompleted += t =>
            {
                if (t.Failed || t.Tag == LolisChat.Features.Companion.Monologue.TurnTag || t.Tag == SelfCareModule.TurnTag) return;
                try
                {
                    var recent = LolisChat.Features.Abilities.PatternSniffer.Recent(_host.History.Messages);
                    string hint = LolisChat.Features.Abilities.PatternSniffer.Check(recent);
                    if (hint == null) return;
                    Log.Write("套路嗅探：" + hint);
                    lock (_sync) _habitNote = hint;
                }
                catch { }
            };
            host.State.AddOneShot(() => { lock (_sync) { var s = _habitNote; _habitNote = null; return s; } });
            host.WorkEvents.TurnCompleted += t => Check(t, "工作台", n => _workNote = n);
            host.State.AddOneShot(() => { lock (_sync) { var s = _chatNote; _chatNote = null; return s; } });
            host.WorkFragments.Add(() => { lock (_sync) { var s = _workNote; _workNote = null; return s; } });
        }

        private void Check(TurnInfo t, string where, System.Action<string> set)
        {
            if (t.Failed) return;
            string q = FakeAction.Detect(t.Reply, t.ToolCalls);
            if (q == null) return;
            Log.Write($"假动作检查（{where}）：没调工具却写了「{q}」，下一轮提醒她");
            lock (_sync) set(FakeAction.Note(q));
        }

        public void Dispose() { }
    }
}
