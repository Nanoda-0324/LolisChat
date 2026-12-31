using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel.Voice;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 线路提示：换到备用线路、或者都不通时，交给开口仲裁冒一句气泡告诉他（等他看得见、没在跟她说话、离她上一句够久）；
    /// 一次断线里每种情况只说一次，轮到说时线路已经好了、或者聊天那边已经告诉他了就不说。
    /// 状态另外一直挂在聊天记录窗口顶上那行。换回主线路不打扰他，只写日志。调试台「线路」看现在的状态。
    /// 线路通着、模型却一天里连着三次没写完回答（<see cref="AnswerWatch"/>）：同样冒一句原因和办法，一天一回，设置页也写着。
    /// </summary>
    internal sealed class LineModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private KernelHost _k;
        private readonly object _sync = new object();
        private LineGuard.Line _now = LineGuard.Line.Ok;
        private readonly HashSet<LineGuard.Line> _told = new HashSet<LineGuard.Line>();   // 这次断线里说过的（或者聊天那边已经告诉他了）

        public string Name => "线路看护";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，线路看护不启动");
            host.Line.Changed += OnChanged;
            host.Line.Cleared += OnCleared;
            host.Answers.Struck += OnUnfinished;
            host.LineTold = () => { lock (_sync) _told.Add(_now); };
            _k.Console.Register("线路", "线路：现在走哪条线路、通不通", _ => (_host.Line.Text() ?? "主线路正常") + (_host.Answers.Text() is string cut ? "\n" + cut : ""));
            string b = host.Config.BackupProfile;
            Log.Write("线路看护就绪：备用线路 " + (string.IsNullOrWhiteSpace(b) ? "没设" : "「" + b + "」"));
        }

        private void OnChanged(LineGuard.Line s)
        {
            lock (_sync)
            {
                _now = s;
                if (s == LineGuard.Line.Ok) { _told.Clear(); return; }
                if (_told.Contains(s)) return;
            }
            _k.Voice.Offer(new Utterance("线路提示", _ =>
            {
                lock (_sync) if (_now != s || _told.Contains(s)) return Task.FromResult<SpokenLine>(null);   // 线路又变了，或者已经告诉过他
                string text = _host.Line.Text();
                return Task.FromResult(text == null ? null : new SpokenLine("（线路：" + text + "）") { Tag = "line" });
            })
            {
                Key = "line:" + s,
                Priority = VoicePriority.High,
                NeedsPresence = true,
                Asked = true,   // 他得知道
                AllowInQuiet = true,
                Spoken = _ => { lock (_sync) _told.Add(s); },
            });
        }

        private void OnUnfinished() => _k.Voice.Offer(new Utterance("没写完提示", _ =>
        {
            string text = _host.Answers.Text();   // 轮到说时他可能已经换了模型
            return Task.FromResult(text == null ? null : new SpokenLine("（" + text + "）") { Tag = "line" });
        })
        {
            Key = "line:unfinished",
            Priority = VoicePriority.High,
            NeedsPresence = true,
            Asked = true,   // 他得知道
            AllowInQuiet = true,
            Spoken = _ => _host.Answers.Told(),
        });

        /// <summary>换了档案、测通了：重新算，新的线路出事照样提醒。</summary>
        private void OnCleared() { lock (_sync) { _now = LineGuard.Line.Ok; _told.Clear(); } }

        public void Dispose() { try { _host.Line.Changed -= OnChanged; _host.Line.Cleared -= OnCleared; _host.Answers.Struck -= OnUnfinished; } catch { } }
    }
}
