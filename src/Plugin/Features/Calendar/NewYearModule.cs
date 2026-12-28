#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Calendar;
using LolisChat.Kernel;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
// 旧插件里有个同名的 Presence 类，用别名区分
using UserPresence = LolisChat.Kernel.World.Presence;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 元旦跨年（规矩在 <see cref="NewYear"/>）：12-31 晚上她先不睡（夜间睡眠问 <see cref="StaysUp"/>），跟他说一声；零点那句提前写好；
    /// 23:55 身边出倒数的小卡片；零点说新年快乐、冒一团爱心、记下来、写张小纸条。零点没说成的（他不在、她睡着了、他让她安静），
    /// 白天由 <see cref="SpecialDaysModule"/> 补一句。走到哪一步记在它那份 state\days.json 里。
    /// </summary>
    internal sealed class NewYearModule : ILolisModule
    {
        private const string Tag = "newyear", Cheer = "欢呼";
        private const int Hearts = 24;
        private const double CardStaySeconds = 60, TryStaySeconds = 8, InviteAgainMinutes = 20, WriteAgainMinutes = 20, BlessAgainMinutes = 1, LateAgainMinutes = 5;

        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private SpecialDaysModule _days = null!;
        private NewYearCard? _card, _try;
        private int _writing;
        private bool _inviting, _blessing, _holding;
        private DateTime _inviteAgain, _writeAgain, _blessAgain;

        public string Name => "跨年";

        private bool On => _host.Settings.Days.Value.NewYear && !_host.ProactiveConfig.OnlyAsked;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，跨年不启动");
            _days = host.Days ?? throw new InvalidOperationException("特殊日子没启动，跨年不启动");
            host.NewYear = this;
            host.State.AddFragment(() => On && NewYear.NightOf(_k.Clock.Now) != null ? NewYear.Fragment(Night(), _k.Clock.Now) : null);
            _k.Heartbeat.Every("跨年", TimeSpan.FromSeconds(1), _ => Tick(), TimeSpan.FromSeconds(8));
            _k.Console.Register("跨年", "跨年 [试]：跨年夜走到哪一步了；试 = 马上倒数十秒看样子（不花钱、不记）", args => args.Length > 0 && args[0] == "试" ? Try() : Describe());
        }

        private NewYearNight? Night()
        {
            NewYearNight? n = null;
            _days.Read(s => n = s.Night);
            return n;
        }

        /// <summary>那一刻她是不是为了跨年先不睡。开关关着：照平常的夜里。状态暂时读不到：零点半之前都先不睡，睡下了就叫不起来了。</summary>
        public bool StaysUp(DateTime at)
        {
            if (!On || NewYear.NightOf(at) is not int year) return false;
            bool up = at < NewYear.BlessUntil(year);
            _days.Read(s => up = NewYear.StayUp(s.Night, at));
            return up;
        }

        private void Tick()
        {
            try
            {
                var now = _k.Clock.Now;
                if (!On || NewYear.NightOf(now) is not int year) { StandDown(); return; }
                var w = _k.World.Current;
                bool here = Here(w);
                NewYearNight? n = null;
                bool was = false;
                _days.Write(s =>
                {
                    var night = s.Night;
                    was = night is { Over: false } && night.Year == year;
                    bool changed = NewYear.Beat(ref night, now, here);
                    n = s.Night = night;
                    return changed;
                });
                if (n == null || n.Year != year) return;
                if (n.Over)
                {
                    if (was) { Release(); Log.Write("跨年：他走开半小时了，今晚到这，她可以去睡了"); }
                    return;
                }
                if (!w.InCharge || !here) return;
                bool awake = w.Activity != PetActivity.Sleeping, calm = WhyNot() == null;
                if (_host.ModelReady)
                {
                    if (NewYear.ShouldInvite(n, now) && !_inviting && Later.Due(_inviteAgain, now, InviteAgainMinutes)) Invite(now);
                    if (NewYear.ShouldWrite(n, now) && Later.Due(_writeAgain, now, WriteAgainMinutes) && Interlocked.Exchange(ref _writing, 1) == 0) _ = Task.Run(() => WriteAsync(year));
                    if (NewYear.ShouldCall(n, now) && calm && awake) Call(now);
                }
                if (NewYear.ShouldCount(n, now) && calm && awake && _card?.Open != true) _host.MW.Dispatcher.BeginInvoke(new Action(() => Count(year)));
                if (NewYear.ShouldBless(n, now) && calm && awake && !_blessing && Later.Due(_blessAgain, now, BlessAgainMinutes)) Bless(n, year);
            }
            catch (Exception ex) { Log.Write("跨年出错：" + ex.Message); }
        }

        /// <summary>他半路把开关关了，或者时钟拨到了别的日子：不再占着零点那个位置，倒数的小卡片也收起来。排着的别的话轮到时自己会作废。</summary>
        private void StandDown()
        {
            if (_holding)
            {
                _k.Voice.Withdraw(Tag + ":bless");
                Release();
                _blessing = false;
                Log.Write("跨年：不等零点那句了（开关关了，或者改了时间）");
            }
            if (_card?.Open == true) _host.MW.Dispatcher.BeginInvoke(new Action(() => _card.Close()));
        }

        private void Release()
        {
            _holding = false;
            _k.Voice.Hold(null);
        }

        /// <summary>他在：平常十分钟没碰键鼠就当他走开了，今晚多半是在看晚会。</summary>
        private static bool Here(WorldSnapshot w) => w.Presence != UserPresence.ScreenOff && !w.Fullscreen && w.IdleSeconds <= NewYear.WatchingMinutes * 60;

        /// <summary>这会儿为什么不该出声；没什么拦着是 null。</summary>
        private string? WhyNot()
        {
            var w = _k.World.Current;
            return !On ? "开关关了" : w.HushUntil != null ? "他让她安静" : w.Trip?.Watching == true ? "他在看旅行的故事" : !Here(w) ? "他看不见" : null;
        }

        private void Mark(Action<NewYearNight> set) => _days.Write(s =>
        {
            if (s.Night == null) return false;
            set(s.Night);
            return true;
        });

        // ---------------- 晚上那句、快到了那句 ----------------

        private void Invite(DateTime now)
        {
            _inviting = true;
            void Done(string? why)
            {
                _inviteAgain = _k.Clock.Now.AddMinutes(why == null ? 2 : InviteAgainMinutes);
                _inviting = false;
            }
            var until = now.Date.AddHours(23.5);
            _k.Voice.Offer(new Utterance(Name, ct => AskAsync(NewYear.InviteInstruction(now), NewYear.InviteStub, _ => Mark(n => n.Invited = true), ct))
            {
                Key = Tag + ":invite", Priority = VoicePriority.High, NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true, Expires = until,
                StillValid = () => WhyNot() == null && _k.Clock.Now < until, Spoken = _ => Done(null), Dropped = Done,
            });
        }

        private void Call(DateTime now)
        {
            Mark(n => n.Called = true);   // 只叫一次，没叫成就算了：卡片已经摆着
            var until = now.AddMinutes(2);
            _k.Voice.Offer(new Utterance(Name, ct => AskAsync(NewYear.CallInstruction, NewYear.CallStub, _ => { }, ct))
            {
                Key = Tag + ":call", Priority = VoicePriority.High, NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true, Yields = true, Expires = until,
                StillValid = () => WhyNot() == null && _k.Clock.Now < until,   // 想得太久、过了时候就不喊「还有五分钟」了
            });
        }

        /// <param name="whyNot">冒出来之前再看一眼还该不该说；不给就只看 <see cref="WhyNot"/>。</param>
        private async Task<SpokenLine?> AskAsync(string instruction, string stub, Action<string> shown, CancellationToken ct, Func<string?>? whyNot = null)
        {
            var r = await _k.Muse.AskAsync(new MuseRequest(Tag, instruction) { RecentChat = 2, MaxTokens = 300 }, ct).ConfigureAwait(false);
            if (!r.Ok || r.Silent || string.IsNullOrWhiteSpace(r.Text)) return null;
            string text = r.Text.Trim();
            return new SpokenLine(text) { Mood = r.Mood, Tag = Tag, HistoryStub = stub, HistoryState = r.StateLine, Receipt = new QuietReceipt(_host, Name, text, _ => (whyNot ?? WhyNot)(), () => shown(text)) };
        }

        // ---------------- 零点那句 ----------------

        private async Task WriteAsync(int year)
        {
            try
            {
                if (!On || !_k.MayLead || !_host.ModelReady) return;
                int? days = _host.FirstDay?.Invoke() is DateTime first ? (NewYear.Midnight(year) - first.Date).Days + 1 : null;
                var r = await _k.Muse.AskAsync(new MuseRequest(Tag, NewYear.BlessInstruction(year, days)) { WithState = false, MaxTokens = 300 }).ConfigureAwait(false);
                bool ok = r.Ok && !r.Silent && !string.IsNullOrWhiteSpace(r.Text);
                Mark(n =>
                {
                    if (ok) (n.Line, n.Mood) = (r.Text.Trim(), r.Mood);
                    else if (r.Tried) n.Tries++;
                });
                var now = _k.Clock.Now;
                if (!ok) _writeAgain = now.AddMinutes(now.Hour == 23 ? 3 : WriteAgainMinutes);
                Log.Write("跨年：零点那句" + (ok ? "写好了" : "没写成（" + (r.Error ?? "没出声") + "）"));
            }
            catch (Exception ex) { Log.Write("跨年：零点那句没写成 " + ex.Message); _writeAgain = _k.Clock.Now.AddMinutes(3); }
            finally { Interlocked.Exchange(ref _writing, 0); }
        }

        private void Bless(NewYearNight n, int year)
        {
            _blessing = true;
            void Done(string? why)
            {
                _blessAgain = _k.Clock.Now.AddMinutes(BlessAgainMinutes);
                _blessing = false;
                if (why != null) Release();
            }
            var now = _k.Clock.Now;
            var zero = NewYear.Midnight(year);
            bool late = now >= NewYear.OnTimeUntil(year);
            string? Off() => WhyNot() ?? (NewYear.CanDeliver(Night(), year, _k.Clock.Now, late) ? null : "时间变了");
            if (late)
            {
                // 零点那会儿没说成：提前写好的那句说的是「零点整」，这时候现写一句
                if (!_host.ModelReady) { _blessing = false; return; }
                _k.Voice.Offer(new Utterance(Name, ct => AskAsync(NewYear.LateInstruction(year, (int)(now - zero).TotalMinutes), NewYear.LateStub(year), said => Blessed(year, said, late: true), ct, Off))
                {
                    Key = Tag + ":bless", Priority = VoicePriority.High, Expires = NewYear.BlessUntil(year), NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true,
                    StillValid = () => Off() == null, Spoken = _ => Done(null), Dropped = why => { Done(why); _blessAgain = _k.Clock.Now.AddMinutes(LateAgainMinutes); },
                });
                return;
            }
            string text = n.Line!, mood = n.Mood ?? Cheer;
            _holding = true;
            _k.Voice.Hold(zero.AddMinutes(2), "等着零点那句");
            _k.Voice.Offer(new Utterance(Name, _ => Task.FromResult<SpokenLine?>(new SpokenLine(text)
            {
                Mood = mood, Tag = Tag, HistoryStub = NewYear.BlessStub(year), Receipt = new QuietReceipt(_host, Name, text, _ => Off(), () => Blessed(year, text, late: false)),
            }))
            {
                Key = Tag + ":bless", Priority = VoicePriority.Urgent, NotBefore = zero, Expires = NewYear.OnTimeUntil(year), NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true,
                StillValid = () => Off() == null, Spoken = _ => Done(null), Dropped = Done,
            });
        }

        private void Blessed(int year, string text, bool late)
        {
            Release();
            _host.Celebrate?.Invoke(Hearts);
            _days.Said(SpecialDays.Table[0], NewYear.Midnight(year), text, s => { if (s.Night?.Year == year) s.Night.Blessed = true; });
            if (_host.Settings.Quests.Value is { Enabled: true, Notes: true }) _host.Quests?.QueueNote(Num.Format($"你们一起跨进了 {year} 年：你那晚没睡，{(late ? "过了零点才等到他" : "陪他倒数到零点")}"));
        }

        // ---------------- 倒数的小卡片（界面线程） ----------------

        private void Count(int year)
        {
            if (_card?.Open == true || SideCard.AnyOpen || _host.Play?.Playing == true) return;
            _card ??= new NewYearCard(_host) { Quit = () => { _card!.Close(); Mark(n => n.CardClosed = true); }, Replaced = () => _card!.Close() };
            _card.Count(NewYear.Midnight(year), year, CardStaySeconds, () => { if (Night()?.Line == null && WhyNot() == null) Party(); });   // 那句没写成（没接模型、线路不通）：也热闹一下
            Log.Write("跨年：倒数的小卡片出来了");
        }

        private void Party() { _host.Celebrate?.Invoke(Hearts); _host.PlayMood(Cheer); }

        /// <summary>先看看倒数的样子：十秒，数完冒爱心、欢呼一下。不花钱、不记。</summary>
        public string Try() => _host.MW.Dispatcher.Invoke(() =>
        {
            if (SideCard.AnyOpen) return "她身边已经有一张小卡片开着，收起它再试";
            var now = _host.Now;
            _try ??= new NewYearCard(_host) { Quit = () => _try!.Close(), Replaced = () => _try!.Close() };
            _try.Count(now.AddSeconds(10), now.Year + 1, TryStaySeconds, Party);
            return "倒数十秒，看她旁边";
        });

        private string Describe()
        {
            if (!On) return "跨年夜陪你：关着";
            var now = _k.Clock.Now;
            if (NewYear.NightOf(now) is not int year) return Num.Format($"还没到：12 月 31 日 {NewYear.FromHour} 点起");
            var n = Night();
            if (n?.Year != year) return "今晚没赶上，照平常的夜里";
            return Num.Format($"跨进 {year} 年：") + (n.Over ? "结束了，她可以去睡" : StaysUp(now) ? "她先不睡" : "照平常的夜里")
                + $"；说今晚不睡：{(n.Invited ? "说了" : "还没")}；零点那句：{(n.Blessed ? "说了" : n.Line != null ? "写好了" : "还没写")}；倒数卡片：{(n.CardClosed ? "他收起了" : "还在")}";
        }

        public void Dispose()
        {
            try { _host?.MW.Dispatcher.Invoke(() => { _card?.Dispose(); _try?.Dispose(); }); }
            catch (Exception ex) { Log.Write("跨年：收尾没做完 " + ex.Message); }
        }
    }
}
