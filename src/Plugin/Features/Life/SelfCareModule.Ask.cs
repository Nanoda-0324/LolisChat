#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using VPet_Simulator.Core;
using PetActivity = LolisChat.Kernel.World.PetActivity;
using WorldSnapshot = LolisChat.Kernel.World.WorldSnapshot;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她想去工作、学习，可是没有套餐：来问他一句（一个后台小请求），身边开一张「去吧 / 先不去」的卡片，等他几分钟。
    /// 他点了、打字答了「去吧」、或者聊天里让她去，才去；没理就算了，她自己去玩。次数、间隔、问到哪一步在 <see cref="WorkAsk"/>。
    /// </summary>
    internal sealed partial class SelfCareModule
    {
        private const string AskTag = "selfcare-ask";

        private readonly WorkAsk _ask = new WorkAsk();
        private WorkAskCard? _askCard;

        /// <summary>这一轮是他自己开的口（工具用：他让去的，不算她自作主张）。</summary>
        internal bool HeSpoke => _host.Agent.Turn is { FromUser: true };

        private void StartAsking()
        {
            _askCard = MW.Dispatcher.Invoke(() => new WorkAskCard(_host) { Yes = () => Answered(true, "点了去吧"), Quit = () => Answered(false, "点了先不去"), Replaced = () => ForgetAsking("他开了别的卡片") });
            _host.State.AddFragment(() => _ask.Fragment(_k.Clock.Now));
            _host.InputInterceptors.Add(HeardAnswer);
            _host.WorkPassStatus = DescribePass;
            _k.Console.Register("套餐", "套餐：VPet 日程表里签的工作、学习套餐，她自己能去哪些；没签时今天来问过你几次", _ => MW.Dispatcher.Invoke(DescribePass));
            _k.Console.RegisterAsync("想去", "想去 <活名>：让她马上来问你能不能去（花一个后台小请求，不管次数和时候）", async args =>
            {
                var o = await MW.Dispatcher.InvokeAsync(() => SelfCareLogic.Find(Options(), string.Join(" ", args))).Task.ConfigureAwait(false);
                if (o == null) return "没找到这件活";
                return Ask(o, _k.Clock.Now) ? "交给开口仲裁了，几秒后看气泡" : "已经在问别的了";
            });
        }

        private void StopAsking()
        {
            if (_host == null) return;
            try { MW.Dispatcher.Invoke(() => { _askCard?.Dispose(); SchedulePass.Charge(MW, false); }); } catch { }
        }

        private string DescribePass()
        {
            var p = SchedulePass.Read(MW);
            return "VPet 日程表里的套餐：" + p.Describe() + (p.ScheduleOn ? "。VPet 的日程表已开启，她按日程行动" : "")
                + $"\n没有签套餐的：{(_cfg.AskToWork ? $"想去时会先问你（今天问过 {_ask.Today(_k.Clock.Now)} 次，最多 {_cfg.AskToWorkDailyCap} 次）" : "不会去，她只会自己去玩")}。套餐在 VPet 的日程表里签"
                + (_ask.Asking is { } o ? $"\n正在问：{o.Name}" : "");
        }

        /// <summary>这会儿能不能来问他：开着、次数和间隔够、他看得见也腾得出空、她身边没有别的卡片。</summary>
        private bool MayAsk(DateTime now) => _cfg.AskToWork && _ask.CanAsk(now, _cfg.AskToWorkDailyCap) && _k.Hours.Wait(Matter.Work) == null && Askable();

        /// <summary>他看得见、腾得出空，她也说得出话。</summary>
        private bool Askable()
        {
            var w = _k.World.Current;
            return w.InCharge && _host.ModelReady && _k.Muse.Resting == null && w.IdleSeconds < _host.Settings.Bubble.Value.AwaySeconds && GoodTime(w);
        }

        /// <summary>他看得见、没让她安静、没在专心或写代码，也没正跟她说着话、玩着游戏；她身边没有别的卡片（问出口了却没地方点）。</summary>
        private bool GoodTime(WorldSnapshot w) =>
            w.CanSee && w.MayStart && !SideCard.AnyOpen && _host.Focus?.Running != true && _host.Play?.Playing != true && !_host.Agent.Busy
            && !(_host.Codemate?.Now(w.Now) is { } coding && Codemate.WhyNot(coding) != null);

        /// <summary>挑中的这件要不要先问他：要就去问（或者这会儿问不了，先算了），返回发生了什么；不用问返回 null。</summary>
        private async Task<string?> AskFirstAsync(ActOption o, DateTime now)
        {
            string? no = await MW.Dispatcher.InvokeAsync(() => SchedulePass.Read(MW).WhyNot(o.Kind, o.LevelLimit)).Task.ConfigureAwait(false);
            if (no == null) return null;
            bool asked = MayAsk(now) && Ask(o, now);
            if (!asked) _logic.NotePicked(now, false);
            string line = $"想去{SelfCareLogic.KindName(o.Kind)}「{o.Name}」（{no}）" + (asked ? "，来问他" : "，这会儿不好问他，先算了");
            Log.Write("自理：" + line);
            return line;
        }

        /// <summary>来问他：对他说的一句，留在对话历史里（他回「去吧」时她知道在说什么）。说出口了才开卡片。</summary>
        private bool Ask(ActOption o, DateTime now, bool planned = false)
        {
            if (!_ask.Open(o, now)) return false;
            _k.Voice.Offer(new Utterance("想去干活", async ct =>
            {
                var r = await _k.Muse.AskAsync(new MuseRequest(AskTag, WorkAsk.Instruction(o, planned)) { Shape = MuseShape.Line, RecentChat = 4, MaxTokens = 300, Matter = planned ? Matter.Always : Matter.Work }, ct).ConfigureAwait(false);
                if (!r.Ok || r.Silent) { SpeakLog.Write("想去干活：" + (r.Ok ? "她没出声" : "没说成 " + r.Error)); return null; }
                SpeakLog.Write($"想去干活：「{Txt.Brief(r.Text, 40)}」");
                return new SpokenLine(r.Text)
                {
                    Mood = r.Mood ?? "眼巴巴", Tag = AskTag, HistoryState = r.StateLine,
                    HistoryStub = $"［系统·想去干活｜{(planned ? "日程到点了" : "你闲着")}，想去{SelfCareLogic.KindName(o.Kind)}「{o.Name}」，先问他行不行］",
                    Settle = said => { if (said) Asked(o, r.Text); },
                };
            })
            {
                Key = "work:ask",
                Priority = VoicePriority.Normal,
                Expires = now.AddMinutes(WorkAsk.SayMinutes),
                NeedsPresence = true,
                NeedsAwake = true,
                StillValid = () => ReferenceEquals(_ask.Asking, o) && _k.World.Current is { Activity: PetActivity.Idle } w && GoodTime(w),
                Dropped = why => Unasked(o, why),
            });
            return true;
        }

        private void Asked(ActOption o, string text)
        {
            if (!_ask.Said(o, _k.Clock.Now)) return;
            _k.Journal.Add(JournalKinds.HerInitiative, Txt.Brief(text, 80), new Dictionary<string, string> { ["why"] = "想去" + o.Name });
            MW.Dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(_ask.Asking, o) && !SideCard.AnyOpen) _askCard?.Ask(o); }));
        }

        /// <summary>没说成：次数还回来，过一会儿再挑（那时多半去玩了）。</summary>
        private void Unasked(ActOption o, string why)
        {
            if (!ReferenceEquals(_ask.Asking, o)) return;
            var now = _k.Clock.Now;
            _ask.Drop(o, now);
            _logic.NotePicked(now, false);
            Settle(o, Going.Wait, "没能来问你");
            SpeakLog.Write("想去干活：这次作罢（" + why + "）");
        }

        /// <summary>他答了，或者等了几分钟没理（yes 是 null）。界面线程上调。</summary>
        private void Answered(bool? yes, string how)
        {
            var now = _k.Clock.Now;
            var o = _ask.Answer(yes, now);
            _askCard?.Close();
            if (o == null) return;
            if (_planned is { } p && ReferenceEquals(p.o, o) && !p.still())
            {
                Settle(o, Going.Wait, "日程里已经没有这一条");
                return;
            }
            string times = "";
            string? busy = yes == true ? Busy() : null;
            bool went = yes == true && busy == null && StartOption(o, ActSource.Agreed, out times);
            _logic.NotePicked(now, went);
            if (went) _logic.ResetRests();
            Settle(o, went ? Going.Went : yes == true ? Going.Wait : Going.No, yes == null ? "问过你，你没有回应" : yes == false ? "你说先不去" : busy ?? "VPet 没有让她开始", agreed: yes == true);
            Log.Write($"自理：想去「{o.Name}」，他{how}" + (went ? "，去了" + times : yes == true ? $"，可是没开起来（{busy ?? "VPet 没让"}）" : ""));
        }

        /// <summary>他打的这句就是在答她：照办。话照样发给她，她好接着说。</summary>
        private bool HeardAnswer(string text)
        {
            if (_ask.Waiting && WorkAsk.Read(text) is bool yes)
                try { MW.Dispatcher.Invoke(() => Answered(yes, yes ? "答应了" : "说先不去")); }
                catch (Exception ex) { Log.Write("自理：他答了，没办成 " + ex.Message); }
            return false;
        }

        /// <summary>用不着问了（她已经在忙别的、睡了、出门了）。界面线程上调。</summary>
        private void ForgetAsking(string why)
        {
            if (_ask.Asking is not { } o) return;
            _ask.Drop(o, _k.Clock.Now);
            _askCard?.Close();
            Settle(o, Going.Wait, "没能来问你");
            SpeakLog.Write("想去干活：不用问了（" + why + "）");
        }

        /// <summary>每 5 秒：等久了就收；她睡了、出门了也收。</summary>
        private void WatchAsking(DateTime now, WorldSnapshot w)
        {
            if (_ask.Asking is not { } o) return;
            bool gone = w.Activity is PetActivity.Sleeping or PetActivity.Traveling;
            bool off = _planned is { } p && ReferenceEquals(p.o, o) && !p.still();
            if (!gone && !off && !_ask.Late(now)) return;
            MW.Dispatcher.Invoke(() =>
            {
                if (gone) ForgetAsking("她睡了，或者出门了");
                else if (off) ForgetAsking("日程里已经没有这一条");
                else if (!_ask.Waiting) Unasked(o, "一直没说出来");
                else if (_askCard is { Open: true, Showing: false }) ForgetAsking("卡片他没看见");
                else Answered(null, "没理");
            });
        }
    }

    /// <summary>「她想去学画画」：去吧 / 先不去。</summary>
    internal sealed class WorkAskCard : SideCard
    {
        public WorkAskCard(LolisChatPlugin host) : base(host, "LolisChat 想去工作") { }

        public Action Yes { get; init; } = () => { };

        public void Ask(ActOption o)
        {
            var text = SettingsTheme.Body($"{Who.Name} 想去「{o.Name}」");
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 4, 0, 10);
            Paint(o.Kind == ActKind.Work ? "想去工作" : "想去学习", o.Minutes > 0 ? $"{o.Minutes} 分钟" : "", text, Buttons(("去吧", Yes, true), ("先不去", Quit, false)));
        }
    }
}
