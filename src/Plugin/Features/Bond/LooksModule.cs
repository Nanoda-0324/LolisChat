#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>「装扮」里的一格：是哪件、是他的了没有、选着没有、还差几枚贴纸。</summary>
    internal sealed record LookRow(LookItem Look, bool Unlocked, bool Worn, int Left)
    {
        /// <summary>不是他的，借来试穿的（<see cref="LooksModule"/> 的「全开」）。</summary>
        public bool Lent { get; init; }
    }

    /// <summary>
    /// 装扮：气泡、摸头特效、贴纸样式、对话框、主面板皮肤各选着哪一件（目录在 <see cref="Looks"/>，长什么样在 <see cref="Wardrobe"/>）。
    /// 是他的有三条路：攒贴纸（这里数）、用星糖换和过节送（<see cref="StarModule"/> 记着）。
    /// 每 30 秒数一遍贴纸，新到的等他看得见、她手上没话要说时报：先记下报过了，再记进事件簿（冒一团小图案）、右下角弹一张卡，她说一句。
    /// 不自动换：点了才换。状态 state\looks.json。
    /// </summary>
    internal sealed partial class LooksModule : ILolisModule
    {
        private readonly object _sync = new object();
        private readonly BubbleSkin _skin = new BubbleSkin();   // 只在 UI 线程用
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private StateFile<LookState> _state = null!;
        private SettingsSection<LooksConfig> _cfg = null!;
        private int _owed;   // 他不在的时候得的贴纸（起来走走、早点睡正好是这样），回来再飘
        private int _trying;   // 试穿的编号：到点只还原自己这一次

        /// <summary>试穿多久。</summary>
        private static readonly TimeSpan TryFor = TimeSpan.FromSeconds(10);

        public string Name => "装扮";

        /// <summary>换了、多了一件：聊天、回忆册、小铺跟着重画。哪个线程都可能。</summary>
        public event Action? Changed;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，装扮不启动");
            _cfg = _k.Settings.Section<LooksConfig>();
            _cfg.Changed += _ => Refresh();
            _state = new StateFile<LookState>(_k.Layout.State("looks.json"), JsonOptions.Data, m => Log.Write("装扮：" + m), LookState.Fix, keepBackup: true);
            host.Looks = this;
            if (host.Packs is { } packs) packs.Changed += Refresh;
            Ui(() => { PetTheme.Watch(PetPlace.Pet(host)); PetTheme.Chosen += Picked; });
            Apply();
            _k.Journal.Added += Gained;
            _k.Heartbeat.Every("装扮", TimeSpan.FromSeconds(30), _ => Tick(_k.World.Current), TimeSpan.FromSeconds(50));
            _k.Console.Register("装扮", "装扮 [试 <名字> | 还原 | 全开 | 收回]：攒到第几枚、解锁了哪些；试 = 临时换上，全开 = 小铺「已拥有」里什么都能换来试，都不算解锁、不存", Command);
            Log.Write($"装扮就绪：{Stickers} 枚贴纸，解锁过 {_state.Value.Told.Count} 件");
        }

        public int Stickers => _host.Quests?.State.Stickers?.Count ?? 0;

        private HashSet<string>? Got => _host.Stars?.Owned;

        // ---------------- 界面用 ----------------

        /// <summary>攒贴纸的都列，换来的、过节送的到手了才列（还没到手的只在小铺里看得到）。</summary>
        public IReadOnlyList<LookRow> Rows()
        {
            int n = Stickers;
            var got = Got;
            var lent = Looks.All.Where(Lends).Select(l => l.Id).ToHashSet();
            lock (_sync)
            {
                var now = Now();
                return Looks.All.Select(l => (l, mine: Looks.Unlocked(l, n, _state.Value, got)))
                    .Select(x => new LookRow(x.l, x.mine || lent.Contains(x.l.Id), Looks.Worn(x.l, now), Math.Max(0, x.l.At - n)) { Lent = !x.mine && lent.Contains(x.l.Id) })
                    .Where(r => r.Unlocked || r.Look.At > 0).ToList();
            }
        }

        /// <summary>他选着的那件；原来的是 null。</summary>
        public string? Worn(LookKind kind) { lock (_sync) return Now().Of(kind); }

        /// <summary>下一件、还差几枚；都解锁了是 null。</summary>
        public (LookItem look, int left)? Next()
        {
            int n = Stickers;
            lock (_sync) return Looks.Next(n, _state.Value) is { } l ? (l, l.At - n) : null;
        }

        /// <summary>他点了换上（id 是 null：换回原来的）。返回换了没有。</summary>
        /// <param name="keep">刚到手的那件：正在全开试穿也照常存。</param>
        public bool Wear(LookKind kind, string? id, bool keep = false)
        {
            if (_lent && !keep) { if (!Borrow(kind, id)) return false; }
            else if (!Own(kind, id)) return false;
            Refresh();
            if (kind == LookKind.Pat) _host.Celebrate?.Invoke(6);   // 当场看一眼
            return true;
        }

        /// <summary>他自己的：换上，存着。</summary>
        private bool Own(LookKind kind, string? id)
        {
            var got = Got;
            lock (_sync)
            {
                if (!_state.TryReload() || !Looks.Wear(_state.Value, kind, id, Stickers, got)) return false;   // 存着的那身这会儿读不到：换了也会被它盖回去
                _loan.Remove(kind);
                if (!_state.Save()) Log.Write("装扮：换了，但没存上，重启会变回去");
            }
            Log.Write($"装扮：{Looks.Label(kind)}换成「{Looks.Find(id)?.Name ?? "原来的"}」");
            return true;
        }

        /// <summary>试一试：穿十秒再变回来。UI 线程。</summary>
        public void Try(LookItem look)
        {
            int mine = ++_trying;
            Put(With(look));
            if (look.Kind == LookKind.Pat) _host.Celebrate?.Invoke(12);
            else if (look.Kind == LookKind.Bubble && !_k.World.Current.Speaking) _host.Speech.Notice($"（试用「{look.Name}」）");
            var timer = new DispatcherTimer { Interval = TryFor };
            timer.Tick += (_, _) => { timer.Stop(); if (mine == _trying) Apply(); };
            timer.Start();
        }

        // ---------------- 穿上 ----------------

        /// <summary>到手的多了、包重读过了：照存着的重新穿，告诉界面。任意线程。</summary>
        public void Refresh()
        {
            Apply();
            Changed?.Invoke();
        }

        /// <summary>照存着的换上。任意线程。</summary>
        private void Apply()
        {
            LookState now;
            lock (_sync) now = Now();
            Put(now);
        }

        /// <summary>他选着的那一身，其中一样换成 look。</summary>
        private LookState With(LookItem look)
        {
            LookState s;
            lock (_sync) s = Now();
            s.Put(look.Kind, look.Id);
            return s;
        }

        private void Put(LookState s)
        {
            _host.PatLook = s.Pat;
            Ui(() =>
            {
                var panel = Wardrobe.Panel(s.Panel);
                PetTheme.Wear(_cfg.Value.SyncVPet ? panel : null);
                _host.TalkBox?.Wear(Wardrobe.Chat(s.Chat));
                Outfit.Put(panel, Wardrobe.Paper(s.Paper));
                MenuSkin.Wear(_host.MW.Main.ToolBar, panel);
                if (!_skin.Wear(s.Bubble, _host.MW.Main.MsgBar)) Log.Write("装扮：VPet 的气泡认不出来（可能被别的 mod 换掉了），没换样子");
            });
        }

        /// <summary>他在 VPet 设置里换了主题：选我们那份就是跟着皮肤，选别的就不跟了。</summary>
        private void Picked(bool ours)
        {
            if (_cfg.Value.SyncVPet == ours || !ours && !PetTheme.On) { Refresh(); return; }   // 没穿皮肤时换主题，两边不冲突
            Log.Write("装扮：他在 VPet 里选了" + (ours ? " LolisChat 主题，VPet 界面跟着皮肤" : "别的主题，VPet 界面不跟着皮肤了"));
            _cfg.Update(c => c.SyncVPet = ours);   // 存好会通知，跟着重新穿一遍
        }

        private void Ui(Action a) => _host.MW.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { a(); }
            catch (Exception ex) { Log.Write("装扮出错：" + ex.Message); }
        }));

        // ---------------- 攒到了 ----------------

        /// <summary>得了一枚贴纸：他看得见就马上飘一行，离下一件还有多远；看不见先记着。</summary>
        private void Gained(JournalEntry e)
        {
            if (e.Kind != JournalKinds.QuestDone) return;
            Interlocked.Increment(ref _owed);
            if (_k.World.Current.CanSee) FloatOwed();
        }

        private void FloatOwed()
        {
            int got = Interlocked.Exchange(ref _owed, 0);
            if (got > 0) _host.Float?.Invoke($"贴纸 +{got}" + (Next() is { } n ? $" · 再 {n.left} 枚得{Looks.Label(n.look.Kind)}「{n.look.Name}」" : ""), true);
        }

        private void Tick(WorldSnapshot w)
        {
            try
            {
                // 启动时读不到、现在读到了；VPet 的气泡被别的 mod 换了一个：重新穿上
                bool was = _state.Ready;
                lock (_sync) if (!_state.TryReload()) return;
                if (!was) Apply(); else Ui(() => { if (BubbleSkin.Replaced(_host.MW.Main.MsgBar)) Apply(); });
                if (w.CanSee) FloatOwed();
                if (!MayTell(w) || _host.Quests is not { } book) return;
                IReadOnlyList<LookItem> news;
                int n = Stickers;
                lock (_sync)
                {
                    news = Looks.News(n, _state.Value);
                    if (news.Count == 0) return;
                    _state.Value.Told.AddRange(news.Select(l => l.Id));
                    if (!_state.Save()) { foreach (var l in news) _state.Value.Told.Remove(l.Id); return; }   // 记不下来就先不报，免得每半分钟报一遍
                }
                Apply();
                // 10、30、60 枚同时有个小约定，那边会说：这边只弹卡，别连着报两回
                bool told = book.PeekUnlock() != null || book.UnlockList().Any(u => Later.Within(u.When, _k.Clock.Now, TimeSpan.FromMinutes(10)));
                Announce(news, n, !told && !w.OnlyAsked && w.InCharge && _host.ModelReady && _k.Muse.RestingFor(Matter.Quest) == null);
            }
            catch (Exception ex) { Log.Write("装扮出错：" + ex.Message); }
        }

        /// <summary>这会儿弹卡合适：他看得见、没让她安静（卡片只排在内存里，重启就没了）、她手上没别的话——报喜那句、贴贴、过节的祝贺都让先。别拿着锁问。</summary>
        internal bool MayTell(WorldSnapshot w) =>
            w.CanSee && w.HushUntil == null && !w.Speaking && w.Activity != PetActivity.Sleeping && _host.Days?.CardsWait != true && _host.CuddleWait?.Invoke() != true
            && _host.Quests is { Ready: true } book && !(!w.OnlyAsked && w.InCharge && _host.ModelReady && book.Unreported(_k.Clock.Now).Count > 0);

        private void Announce(IReadOnlyList<LookItem> news, int stickers, bool canSpeak)
        {
            string names = string.Join("、", news.Select(Looks.Title));
            Log.Write($"装扮：{stickers} 枚贴纸，解锁{names}");
            _k.Journal.Add(JournalKinds.Unlock, "解锁" + names, new Reward { Hearts = 12 }.ToData());   // 表现订了去冒一团
            var card = new CornerCard
            {
                Key = "looks:" + string.Join(",", news.Select(l => l.Id)),
                Head = $"攒到 {stickers} 枚贴纸，解锁了",
                Body = () => LooksCard.News(news, this),
                LinkText = MainPanel.LooksLink(_host),
                Link = () => MainPanel.OpenLooks(_host),
            };
            Ui(() => CornerCards.Show(card));
            if (canSpeak && _host.Settings.Quests.Value.Unlocks) Tell(news, stickers);
        }

        /// <summary>她说一句。没说成就算了：卡片已经弹了。</summary>
        private void Tell(IReadOnlyList<LookItem> news, int stickers) => _k.Voice.Offer(new Utterance("解锁装扮", async ct =>
        {
            var r = await _k.Muse.AskAsync(new MuseRequest(QuestPrompts.TurnTag, QuestPrompts.LooksAsk(stickers, news)) { RecentChat = 6, MaxTokens = 300, Matter = Matter.Quest }, ct).ConfigureAwait(false);
            if (!r.Ok || r.Silent) { Log.Write("装扮：她没说出来 " + (r.Ok ? "没出声" : r.Error)); return null; }
            return new SpokenLine(r.Text) { Mood = r.Mood ?? "闪亮", HistoryStub = QuestPrompts.LooksStub(news), HistoryState = r.StateLine, Tag = QuestPrompts.TurnTag };
        })
        {
            Key = "looks",
            Priority = VoicePriority.Normal,
            Expires = _k.Clock.Now.AddMinutes(10),
            NeedsPresence = true,
            AllowInQuiet = true,
            StillValid = () => _host.Settings.Quests.Value.Unlocks,
        });

        // ---------------- 调试 ----------------

        private string Command(string[] args)
        {
            if (args.Length > 0 && args[0] == "还原") { _trying++; Apply(); return "已恢复为你之前的选择"; }
            if (args.Length > 0 && args[0] is "全开" or "收回") return Lend(args[0] == "全开");
            if (args.Length > 1 && args[0] == "试")
            {
                if (Looks.All.FirstOrDefault(l => (l.Name == args[1] || l.Id == args[1]) && !Hidden(l)) is not { } look) return "没有找到这一件：" + string.Join(" ", Looks.All.Where(l => !Hidden(l)).Select(l => l.Name));
                _trying++;   // 小铺里试到一半的那件不再来还原
                Put(With(look));
                if (look.Kind == LookKind.Pat) _host.Celebrate?.Invoke(12);
                return $"已临时换上{Looks.Title(look)}，输入「装扮 还原」恢复";
            }
            return $"{Stickers} 枚贴纸" + (Next() is { } n ? $"，再 {n.left} 枚是{Looks.Title(n.look)}" : "，都解锁了") + "\n"
                + string.Join("\n", Rows().Select(r => $"{(r.Worn ? "●" : r.Unlocked ? "✓" : "○")} {(r.Look.At > 0 ? r.Look.At + " 枚" : "到手")}　{Looks.Title(r.Look)}　{r.Look.About}"));
        }

        public void Dispose()
        {
            if (_k == null) return;
            _k.Journal.Added -= Gained;
            if (_host.Packs is { } packs) packs.Changed -= Refresh;
            try { _host.MW.Dispatcher.Invoke(DispatcherPriority.Send, new Action(() => { _skin.TakeOff(); PetTheme.Chosen -= Picked; PetTheme.Unwatch(PetPlace.Pet(_host)); PetTheme.Wear(null); _host.TalkBox?.Wear(null); Outfit.Put(null, null); MenuSkin.Wear(_host.MW.Main.ToolBar, null); })); } catch { }
        }
    }
}
