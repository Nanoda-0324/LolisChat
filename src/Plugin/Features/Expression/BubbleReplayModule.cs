using System;
using System.Threading;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Companion;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 气泡补看：她说话时他不在（或是她主动开口），记成未读；他回来/退出全屏时在右下角补给他看，能直接回话。
    /// 订阅：PetSaid → 记未读；TurnCompleted（主动搭话那轮）→ 开 180 秒"主动窗口"；UserSpoke → 作废主动那批未读。
    /// 挂实况片段：「你刚才自己念叨过：…」（VPet 原生台词）。没进对话历史的话还会记成聊天记录里的灰色小标签（<see cref="SaidBook"/>）。
    /// 只在当前聊天接口是 LolisChat 时工作。配置：bubble.json。
    /// </summary>
    internal sealed class BubbleReplayModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private BubbleConfig _cfg => _host.Settings.Bubble.Value;
        private readonly BubbleReplayLogic _logic = new BubbleReplayLogic();
        private KernelHost _k;
        private int _queued;   // 已经往 UI 线程丢了一拍还没执行：不再丢（UI 忙时不堆积）

        public string Name => "气泡补看";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，气泡补看不启动");
            host.Replay = this;
            host.Events.PetSaid += OnPetSaid;
            host.Events.TurnCompleted += t =>
            {
                if (t.Failed) return;
                _logic.NoteOwnReply(t.Reply);
                // 自己嘀咕的、写代码时在旁边说的不补；到点提醒的由它自己补（NudgeModule），这里再记就重了
                if (t.Tag == Monologue.TurnTag || t.Tag == Codemate.TurnTag || NudgeBox.IsNudge(t.Tag)) _logic.NoteMonologue(t.Reply);
                if (!t.IsUser && t.Tag != null && t.Tag.StartsWith("proactive")) _logic.NoteProactive(t.At);
            };
            host.Events.UserSpoke += _ =>
            {
                int n = _logic.NoteUserSpoke();
                if (n > 0) Log.Write("气泡补看：他开口了，作废 " + n + " 条主动搭话的未读");
                // 他跟她说上话了：角落里那张卡片他已经顺着对话看到了，收起
                try { host.MW.Dispatcher.BeginInvoke(new Action(() => { if (CornerCards.Has(ReplayCard.Key)) { ReplayCard.Close(); Log.Write("气泡补看：他开口了，收起卡片"); } })); } catch { }
            };
            host.Pet.Picked += _ => _said.Picked(_k.Clock.Now);
            host.State.AddOneShot(() => _cfg.NativeToHistory ? _logic.TakeNativeFragment() : null);

            // 角落卡片：他让她安静一会儿时先攒着；全屏时藏不藏跟「全屏时只记录，不弹出」走
            CornerCards.Held = () => _k.Hush.Active;
            CornerCards.HideOnFullscreen = () => _cfg.PauseOnFullscreen;
            _k.Console.Register("卡片", "卡片 [一句话]：右下角弹一张补看卡片看样子（回话只记日志，不发给她）；「卡片 排队」再排一张样例纸条，看「还有 1 张」", args =>
            {
                bool queue = args.Length > 0 && args[0] == "排队";
                string text = args.Length == 0 || queue ? "（调试）这是一张补看卡片。" : string.Join(" ", args);
                host.MW.Dispatcher.BeginInvoke(new Action(() =>
                {
                    ReplayCard.Show(new System.Collections.Generic.List<MissedLine> { new MissedLine { At = _k.Clock.Now, Text = text } },
                        reply => Log.Write("调试卡片：回了「" + Txt.Brief(reply, 30) + "」（没发给她）"));
                    if (queue) CornerCards.Show(QuestBookParts.NoteCard(new LolisChat.Features.Bond.QuestNote { At = _k.Clock.Now, Reason = "调试", Text = "（调试）这是一张排在后面的小纸条。\n——" + Who.Name }, () => MainPanel.Open(host, MainPanel.Album)));
                }));
                return queue ? "弹了一张，后面排了一张" : "弹了";
            });
            // 每秒（心跳）看一眼；弹窗要在 UI 线程建，所以丢到 VPet 的 Dispatcher 上做
            _k.Heartbeat.Every("补看卡片", TimeSpan.FromSeconds(1), _ =>
            {
                if (Interlocked.Exchange(ref _queued, 1) == 1) return;
                host.MW.Dispatcher.BeginInvoke(new Action(() => { Interlocked.Exchange(ref _queued, 0); Tick(); }), DispatcherPriority.Background);
            });
            Log.Write($"气泡补看就绪：空闲 {(int)_cfg.AwaySeconds} 秒以上、或主动开口后说的话记成未读；她主动说的人在就马上补，人不在就回来时一起补（其余的在电脑前每 {(int)_cfg.CooldownMinutes} 分钟最多弹一次）；卡片不自动关");
        }

        /// <summary>这句不用补给他看（冒气泡之前说一声）。</summary>
        internal void Skip(string text) => _logic.NoteMonologue(text);

        private bool InCharge() => _k.World.Current.InCharge;

        private readonly SaidBook _said = new SaidBook();

        private void OnPetSaid(string text)
        {
            if (!InCharge()) return;
            // 没进对话历史的话（VPet 的升级、结算、原版台词，别的 mod 的提示，她玩小游戏时说的、括号里的提示）：记成聊天记录里的灰色小标签，跟她的对话分开
            try
            {
                if (!BubbleHoldModule.IsOurs(text) && _said.Answers(_k.Clock.Now)) _host.Note(ChatNote.Hers, text.Trim());   // 选项对话里回他的：是一来一回的话，不是小字
                else if (_cfg.ChatSystemLines && Array.IndexOf(LolisTalkBox.Hints, text) < 0)
                {
                    if (BubbleHoldModule.IsOurs(text)) { if (!text.StartsWith("（调试：", StringComparison.Ordinal)) _said.Ours(text, _k.Clock.Now); }
                    else if (_said.Native(text, _k.Clock.Now) is string line) _host.Note("sys", line);
                }
            }
            catch (Exception ex) { Log.Write("记气泡里的话失败：" + ex.Message); }
            if (_logic.OnSay(text, _k.Clock.Now, _k.World.Current.IdleSeconds, _cfg, LolisTalkBox.Hints))
                Log.Write("气泡补看：记下一条未读（" + Txt.Brief(text, 30) + "）");
        }

        private void Tick()
        {
            try
            {
                CornerCards.Appear();
                foreach (var (line, at) in _said.Settle(_k.Clock.Now, _host.Agent?.Busy == true, () => _host.History.Messages, Who.Name)) _host.Note("sys", line, at: at);
                if (!InCharge()) return;
                var w = _k.World.Current;
                bool fsNow = _cfg.PauseOnFullscreen && w.Fullscreen;
                var list = _logic.Tick(_k.Clock.Now, w.IdleSeconds, fsNow, _cfg, out bool? fsChanged);
                if (fsChanged == true) Log.Write("气泡补看：检测到全屏，弹窗暂停（未读照常记）");
                if (fsChanged == false) Log.Write("气泡补看：全屏结束，憋着的可以补了");
                // 卡片全屏时藏、退出全屏稳住了才露出来：角落卡片自己管
                if (list == null) return;
                SpeakLog.Write("补看卡片：弹出 " + list.Count + " 句" + (list.Exists(m => m.Proactive) ? "（有她主动说的）" : ""));
                ReplayCard.Show(list, reply =>
                {
                    Log.Write("气泡补看：从气泡回了一句（" + Txt.Brief(reply, 30) + "）");
                    _host.TalkBox.Responded(reply);
                });
            }
            catch (Exception ex) { Log.Write("气泡补看检测异常：" + ex.Message); }
        }

        public void Dispose()
        {
            try { _host?.MW.Dispatcher.Invoke(CornerCards.CloseAll); } catch { }
        }
    }
}
