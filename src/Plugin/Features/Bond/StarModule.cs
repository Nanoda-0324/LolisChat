#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Calendar;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>小铺里的一格：哪件、几颗、换不换得了、还差几颗。</summary>
    internal sealed record ShopRow(LookItem Look, BuyResult Can, int Short, bool Festive);

    /// <summary>
    /// 星糖（规矩在 <see cref="Stars"/>）：从事件簿里认做完的委托、实现的心愿、到了的里程碑，记账；在小铺里换；过节那一周把专属的几件留给他。
    /// 新来的事件当场记，启动时再回头把最近两周的事件簿对一遍：中途退出、没存上、存档退回上一版的都补得回来，记过的不会再记。
    /// 开关在设置「我们之间 · 小委托」；关着什么都不做，换到过的照用。星糖有几颗、换了什么不进请求；过节送到手的装扮，她会跟他提一句。状态 state\stars.json。
    /// </summary>
    internal sealed class StarModule : ILolisModule
    {
        private readonly object _sync = new object();
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private StateFile<StarState> _state = null!;
        private readonly ConcurrentQueue<JournalEntry> _news = new ConcurrentQueue<JournalEntry>();   // 刚发生、还没记账的
        private bool _checked;                 // 启动后对过一遍事件簿了
        private bool _late;                    // 启动时没读到、后来才读到：样子要重新穿一遍
        private int _owed;                     // 他看不见的时候得的，看得见了再飘
        private volatile HashSet<string> _owned = new HashSet<string>();

        public string Name => "星糖";

        /// <summary>小铺开着：那一栏在，记账、过节送。</summary>
        public bool On => _host.Settings.Quests.Value.Shop;

        /// <summary>换来的、过节送的（关着小铺也算他的）。</summary>
        public HashSet<string> Owned => _owned;

        /// <summary>余额变了、换了一件、开关动了。哪个线程都可能。</summary>
        public event Action? Changed;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，星糖不启动");
            _state = new StateFile<StarState>(_k.Layout.State("stars.json"), JsonOptions.Data, m => Log.Write("星糖：" + m), StarState.Fix, keepBackup: true);
            _owned = Stars.Owned(_state.Value);
            host.Stars = this;
            host.Looks?.Refresh();
            host.Settings.Quests.Changed += Switched;
            _k.Journal.Added += Noted;
            _k.Heartbeat.Every("星糖", TimeSpan.FromSeconds(30), _ => Tick(), TimeSpan.FromSeconds(40));
            _k.Console.Register("星糖", "星糖 [提]：有几颗、怎么来的、换过什么、节日专属到哪一步；提 = 让她把已经到手的节日专属说一遍（用一次对话模型）", a => a.Length > 0 && a[0] == "提" ? SayAgain() : Describe());
            Log.Write($"星糖就绪：小铺{(On ? "开着" : "关着")}，{Stars.Balance(_state.Value)} 颗，到手 {_owned.Count} 件");
        }

        private void Switched(QuestConfig was, QuestConfig now)
        {
            if (was.Shop == now.Shop) return;
            // 关之前刚做完、还没来得及记的先记上
            if (was.Shop && !_news.IsEmpty) Settle();
            // 关着的时候做的不补：从打开这一刻起再算。事件簿里也记一条，照它重算时才知道哪一段不算
            bool open;
            lock (_sync)
            {
                open = Loaded() && _state.Value.Opened != null;
                // 结算没存成时队列里还有关店前的收入。重开后先连开关记录一起核对。
                if (now.Shop) _checked = false;
                if (open && now.Shop) { _state.Value.From = _k.Clock.Now; _state.Save(); }
            }
            if (open) _k.Journal.Add(JournalKinds.Shop, now.Shop ? "小铺已开启" : "小铺已关闭", new Dictionary<string, string> { [Stars.SwitchKey] = now.Shop ? "on" : "off" });
            Changed?.Invoke();
        }

        /// <summary>事件簿新记了一条：排上，缓一缓在后台记账（这里是写它的那个线程，可能是界面线程，也可能拿着别的锁）。</summary>
        private void Noted(JournalEntry e)
        {
            if (!On || !Stars.Counts(e.Kind)) return;
            _news.Enqueue(e);
            Task.Delay(1500).ContinueWith(_ => Tick());
        }

        // ---------------- 对账 ----------------

        private void Tick()
        {
            try
            {
                if (!On) return;
                var w = _k.World.Current;
                if (!Settle()) return;
                if (w.CanSee && Interlocked.Exchange(ref _owed, 0) is > 0 and int n) _host.Float?.Invoke($"星糖 +{n}", true);
                Festive(w);
            }
            catch (Exception ex) { Log.Write("星糖出错：" + ex.Message); }
        }

        /// <summary>把没算过的算上；还没开张就开张。这会儿读不全返回 false，下回再来。</summary>
        private bool Settle()
        {
            int stickers = _host.Quests is { Ready: true } book ? book.State.Stickers?.Count ?? 0 : -1;
            IReadOnlyList<StarGain> got = Array.Empty<StarGain>();
            int? welcome = null;
            bool more = false;
            IReadOnlyList<StarBuy> unlogged = Array.Empty<StarBuy>();
            try { return Settle(stickers, ref got, ref welcome, ref more, ref unlogged); }
            finally
            {
                foreach (var b in unlogged) _k.Journal.Add(JournalKinds.Shop, Stars.Line(b), Stars.Data(b), b.At);
                // 记事件、告诉界面都放在锁外面
                Interlocked.Add(ref _owed, welcome ?? 0);
                if (welcome is int w) _k.Journal.Add(JournalKinds.Shop, "小铺开张", new Dictionary<string, string> { [Stars.OpenKey] = Num.Format($"{w}") });
                if (more) _host.Looks?.Refresh();
                if (got.Count > 0)
                {
                    Interlocked.Add(ref _owed, got.Sum(g => g.Stars));
                    Log.Write("星糖：" + string.Join("、", got.Select(g => $"{g.What} +{g.Stars}")) + $"，现在 {Balance} 颗");
                }
                if (more || got.Count > 0) Changed?.Invoke();
            }
        }

        /// <summary>账读到了没有。启动时没读到、这会儿才读到的：到手的那些跟着换上来。拿着锁调。</summary>
        private bool Loaded()
        {
            if (_state.Ready) return true;
            if (!_state.TryReload()) return false;
            _owned = Stars.Owned(_state.Value);
            _late = true;
            return true;
        }

        private bool Settle(int stickers, ref IReadOnlyList<StarGain> fresh, ref int? welcome, ref bool more, ref IReadOnlyList<StarBuy> unlogged)
        {
            lock (_sync)
            {
                if (!Loaded()) return false;
                more |= _late;
                _late = false;
                var now = _k.Clock.Now;
                if (_state.Value.Opened == null)
                {
                    if (!Open(stickers, now, ref welcome)) return false;
                    more = true;
                }
                var news = _news.ToArray();
                IReadOnlyList<JournalEntry> all = news;
                if (!_checked)
                {
                    var from = Stars.ReadFrom(_state.Value, now);
                    if (!_k.Journal.TryRead(from, now.AddDays(1), Mine, out var old)) return false;
                    all = old.Concat(news).ToList();   // 两边都有的：同一件事的键一样，只算一次
                    unlogged = Stars.Unlogged(_state.Value, all, from);
                }
                if (all.Count == 0) { _checked = true; return true; }
                var (got, back) = Stars.Settle(_state.Value, all, now);
                if (got.Count + back.Count > 0 && !_state.Save())
                {
                    _state.Value.Got.RemoveAll(got.Contains);
                    _state.Value.Bought.RemoveAll(back.Contains);
                    return true;
                }
                _checked = true;
                foreach (var _ in news) _news.TryDequeue(out var _);
                if (back.Count > 0)
                {
                    _owned = Stars.Owned(_state.Value);
                    more = true;
                    Log.Write("星糖：存档里少了，照事件簿补回 " + string.Join("、", back.Select(b => b.Name)));
                }
                fresh = got;
                return true;
            }
        }

        private static bool Mine(JournalEntry e) => e.Kind == JournalKinds.Shop || Stars.Counts(e.Kind);

        /// <summary>第一次开张；存档没了（两份都坏、被删了）就照事件簿重算。拿着锁调。</summary>
        private bool Open(int stickers, DateTime now, ref int? gift)
        {
            if (stickers < 0 || !_k.Journal.TryRead(Milestones.Earliest, now.AddDays(1), Mine, out var all)) return false;
            var again = Stars.Rebuild(all, now);
            bool first = again == null;
            int welcome = Stars.Welcome(stickers);
            if (again == null) Stars.Open(_state.Value, welcome, now);
            else _state.Replace(again);
            if (!_state.Save()) { _state.Replace(new StarState()); return false; }
            if (first) gift = welcome;
            _owned = Stars.Owned(_state.Value);
            Log.Write(first ? $"星糖：小铺开张，{stickers} 枚贴纸折成见面礼 {welcome} 颗" : $"星糖：存档没了，照事件簿重算出 {Stars.Balance(_state.Value)} 颗、{_owned.Count} 件");
            return true;
        }

        // ---------------- 过节 ----------------

        /// <summary>某个日子那一年是公历哪天；不认识是 null。生日要问界面线程：别拿着锁调。</summary>
        private Func<string, int, DateTime?> Calendar()
        {
            var all = SpecialDays.All(_host.Days?.Born).ToList();
            return (id, year) => all.FirstOrDefault(d => d.Id == id)?.On(year);
        }

        /// <summary>还没到日子、到了还没送到手的节日专属：是什么、叫什么都不说。UI 线程和后台都行，别拿着锁调。</summary>
        public bool Secret(LookItem look) => look.Days.Length > 0 && !_owned.Contains(look.Id) && Stars.Stage(look, _k.Clock.Now, Calendar()) != FestiveStage.Past;

        /// <summary>正当时的专属：先记到他名下，等他看得见再弹卡，她高兴一下。话并在当天的祝贺里说（<see cref="SpecialDaysModule"/>），不会再祝贺了的才在这里单说一句。</summary>
        private void Festive(WorldSnapshot w)
        {
            if (_host.Looks is not { } looks) return;
            Arrive(looks);
            lock (_sync) if (_state.Value is { Untold.Count: 0, Unsaid.Count: 0 }) return;
            if (_k.Clock.Now.Hour < DayBook.FromHour || !looks.MayTell(w)) return;
            ShowCard(looks);
            Mention(w);
        }

        /// <summary>该送的记到他名下：VPet 开着就送，他在全屏、不在也不会漏。</summary>
        private void Arrive(LooksModule looks)
        {
            var now = _k.Clock.Now;
            var on = Calendar();
            var taken = new List<StarBuy>();
            lock (_sync)
            {
                if (Stars.Gifts(_state.Value, Looks.All, now, on) is { Count: > 0 } gifts)
                {
                    taken = gifts.Select(l => Stars.Take(_state.Value, l, 0, now)).ToList();
                    _state.Value.Untold.AddRange(taken.Select(b => b.Id));
                    _state.Value.Unsaid.AddRange(taken.Select(b => b.Id));
                    if (!_state.Save())
                    {
                        _state.Value.Bought.RemoveAll(taken.Contains);
                        foreach (var ids in new[] { _state.Value.Untold, _state.Value.Unsaid }) ids.RemoveAll(id => taken.Any(b => b.Id == id));
                        return;
                    }
                    _owned = Stars.Owned(_state.Value);
                }
            }
            if (taken.Count == 0) return;
            foreach (var b in taken) _k.Journal.Add(JournalKinds.Shop, Stars.Line(b), Stars.Data(b));
            Log.Write("星糖：过节到手 " + string.Join("、", taken.Select(b => b.Name)));
            looks.Refresh();
            Changed?.Invoke();
        }

        /// <summary>到手的弹一张卡，一回只弹一次。</summary>
        private void ShowCard(LooksModule looks)
        {
            List<LookItem> untold;
            lock (_sync)
            {
                untold = Looks.All.Where(l => _state.Value.Untold.Contains(l.Id)).ToList();
                if (untold.Count == 0) return;
                _state.Value.Untold.Clear();
                if (!_state.Save()) { _state.Value.Untold.AddRange(untold.Select(l => l.Id)); return; }   // 记不下来就先不弹，免得每半分钟弹一遍
            }
            var card = new CornerCard
            {
                Key = "gift:" + string.Join(",", untold.Select(l => l.Id)),
                Head = $"{DaysOf(untold)}的专属，给你留着了",
                Body = () => LooksCard.News(untold, looks),
                LinkText = "去小铺看看",
                Link = () => MainPanel.OpenLooks(_host),
            };
            _host.MW.Dispatcher.BeginInvoke(new Action(() => CornerCards.Show(card)));
            Cheer();
        }

        /// <summary>这几件是哪几个节日的：「平安夜、圣诞节」。forHer：写在给她的话里，「你的生日」要说成「他的生日」。别拿着锁调。</summary>
        public string DaysOf(IReadOnlyList<LookItem> news, bool forHer = false)
        {
            // 同一件可能对应多个日子。只写已经到过且仍在送的日期，不能顺带预告下一次。
            var today = _k.Clock.Now.Date;
            bool Here(SpecialDay d) => news.Any(l => l.Days.Contains(d.Id)
                && Stars.Stage(l, today, (id, y) => id == d.Id ? d.On(y) : null) == FestiveStage.Here);
            var names = SpecialDays.All(_host.Days?.Born).Where(Here)
                .Select(d => forHer && d.Id == SpecialDays.Birthday ? "他的生日" : d.Name).Distinct();
            return string.Join("、", names.DefaultIfEmpty("节日"));
        }

        // ---------------- 她提一句 ----------------

        /// <summary>过节送到手、她还没提过的；这会儿该送的先送到。写祝贺时来要，任意线程，别拿着锁调。</summary>
        public IReadOnlyList<LookItem> Unsaid()
        {
            try
            {
                if (!On || _host.Looks is not { } looks || !Settle()) return Array.Empty<LookItem>();
                Arrive(looks);
                lock (_sync) return Stars.Unsaid(_state.Value, Looks.All, _k.Clock.Now);
            }
            catch (Exception ex) { Log.Write("星糖出错：" + ex.Message); return Array.Empty<LookItem>(); }
        }

        /// <summary>她提过这几件了。</summary>
        public void Mentioned(IReadOnlyList<LookItem> news)
        {
            lock (_sync)
                if (Loaded() && _state.Value.Unsaid.RemoveAll(id => news.Any(l => l.Id == id)) > 0 && !_state.Save()) Log.Write("星糖：装扮她提过了，但没存上，重启后可能再提一遍");
        }

        /// <summary>今天不会再有祝贺了（说过了、过了那天才开的、写了三回没写成）：单独说一句。先划掉再说，没说成就算了：卡片已经弹了。</summary>
        private void Mention(WorldSnapshot w)
        {
            if (_host.Days is not { } days || days.GreetComing) return;
            IReadOnlyList<LookItem> news;
            lock (_sync)
            {
                if (_state.Value.Unsaid.Count == 0) return;
                news = Stars.Unsaid(_state.Value, Looks.All, _k.Clock.Now);
                var was = _state.Value.Unsaid.ToList();
                var today = _k.Clock.Now.Date;
                _state.Value.Unsaid.RemoveAll(id => !_state.Value.Bought.Any(b => b.Id == id && b.At.Date > today));
                if (_state.Value.Unsaid.Count == was.Count) return;
                if (!_state.Save()) { _state.Value.Unsaid.Clear(); _state.Value.Unsaid.AddRange(was); return; }   // 记不下来就先不说，免得每半分钟说一遍
            }
            if (news.Count > 0 && days.Greets && w.InCharge && _host.ModelReady && _k.Muse.Resting == null) Tell(news, () => On && days.Greets && _k.World.Current is { InCharge: true, CanSee: true, HushUntil: null } current
                && current.Activity != PetActivity.Sleeping);
        }

        private void Tell(IReadOnlyList<LookItem> news, Func<bool> still)
        {
            string of = DaysOf(news, forHer: true);
            _k.Voice.Offer(new Utterance("节日装扮", async ct =>
            {
                var r = await _k.Muse.AskAsync(new MuseRequest(SpecialDaysModule.Tag, QuestPrompts.GiftsAsk(of, news)) { RecentChat = 2, MaxTokens = 300, Matter = Matter.Always }, ct).ConfigureAwait(false);
                if (!r.Ok || r.Silent) { Log.Write("星糖：过节的装扮她没说出来 " + (r.Ok ? "没出声" : r.Error)); return null; }
                return new SpokenLine(r.Text) { Mood = r.Mood ?? "闪亮", HistoryStub = QuestPrompts.GiftsStub(of, news), HistoryState = r.StateLine, Tag = SpecialDaysModule.Tag };
            })
            {
                Key = "gifts",
                NeedsAwake = true,
                Priority = VoicePriority.Normal,
                Expires = _k.Clock.Now.AddMinutes(10),
                NeedsPresence = true,
                AllowInQuiet = true,
                StillValid = still,
            });
        }

        /// <summary>调试：把已经到手的节日专属再说一遍，不动账。</summary>
        private string SayAgain()
        {
            var mine = Looks.All.Where(l => l.Days.Length > 0 && _owned.Contains(l.Id)).ToList();
            if (mine.Count == 0) return "还没有到手的节日专属";
            if (!_host.ModelReady) return "还没有接入模型，她无法回复";
            Tell(mine, () => true);
            return "她想好后就会说，可以在主面板的「聊天」里查看";
        }

        private void Cheer() => _host.PlayMood(MoodTag.Can("欢呼") ? "欢呼" : "乐");

        // ---------------- 小铺 ----------------

        public int Balance { get { lock (_sync) return Stars.Balance(_state.Value); } }

        public (int stars, string from) Today { get { lock (_sync) return Stars.Today(_state.Value, _k.Clock.Now); } }

        /// <summary>还没到手的：平时能换的、过去了的节日的；还没到的节日只给个数，是什么不说。正当时还没送到的不列，这就去送。UI 线程。</summary>
        public (IReadOnlyList<ShopRow> rows, int ahead) Goods()
        {
            var on = Calendar();
            var now = _k.Clock.Now;
            lock (_sync)
            {
                var s = _state.Value;
                int have = Stars.Balance(s);
                var left = Looks.All.Where(l => l.At == 0 && l.Price > 0 && !_owned.Contains(l.Id)).ToList();
                var rows = left.Where(l => l.Days.Length == 0 || Stars.Stage(l, now, on) == FestiveStage.Past)
                    .Select(l => new ShopRow(l, Stars.CanBuy(s, l, now, on), Math.Max(0, l.Price - have), l.Days.Length > 0)).ToList();
                if (left.Any(l => l.Days.Length > 0 && Stars.Stage(l, now, on) == FestiveStage.Here)) Task.Run(Tick);   // 送到了会再画一遍
                return (rows, left.Where(l => l.Days.Length > 0 && Stars.Stage(l, now, on) == FestiveStage.NotYet).Select(l => l.Days[0]).Distinct().Count());
            }
        }

        /// <summary>图鉴：全部样子，有了的写怎么来的，没有的写怎么得。UI 线程。</summary>
        public IReadOnlyList<GuideRow> Guide()
        {
            if (_host.Looks is not { } looks) return Array.Empty<GuideRow>();
            var have = looks.Rows().Where(r => r.Unlocked && !r.Lent).Select(r => r.Look.Id).ToHashSet();
            int stickers = looks.Stickers;
            var on = Calendar();
            var names = SpecialDays.All(_host.Days?.Born).ToLookup(d => d.Id, d => d.Name);
            lock (_sync) return LookGuide.Rows(Looks.All, have, _state.Value.Bought, stickers, _k.Clock.Now, on, id => names[id].FirstOrDefault());
        }

        /// <summary>换一件，换到就穿上，她高兴一下。没换成返回为什么。UI 线程。</summary>
        public BuyResult Buy(string id)
        {
            if (!On || Looks.Find(id) is not { } look || _host.Looks is not { } looks) return BuyResult.NotNow;
            if (!_checked) Settle();
            if (!_checked) return BuyResult.NotNow;   // 刚启动、还没和事件簿对清楚：存档可能是退回来的，别花了又补回一笔
            var on = Calendar();
            StarBuy b;
            lock (_sync)
            {
                if (!Loaded()) return BuyResult.NotNow;
                var can = Stars.CanBuy(_state.Value, look, _k.Clock.Now, on);
                if (can != BuyResult.Ok) return can;
                b = Stars.Take(_state.Value, look, look.Price, _k.Clock.Now);
                if (!_state.Save()) { _state.Value.Bought.Remove(b); return BuyResult.NotNow; }   // 记不下来就不换，免得重启后糖和东西对不上
                _owned = Stars.Owned(_state.Value);
            }
            _k.Journal.Add(JournalKinds.Shop, Stars.Line(b), Stars.Data(b));
            Log.Write($"星糖：{look.Price} 颗换了{Looks.Title(look)}，还剩 {Balance} 颗");
            looks.Wear(look.Kind, look.Id, keep: true);
            Cheer();
            Changed?.Invoke();
            return BuyResult.Ok;
        }

        private string Describe()
        {
            var on = Calendar();
            var now = _k.Clock.Now;
            lock (_sync)
            {
                var s = _state.Value;
                var (n, from) = Stars.Today(s, now);
                return $"小铺{(On ? "开着" : "关着")}，{Stars.Balance(s)} 颗；今天 {n} 颗{(n > 0 ? "（" + from + "）" : "")}"
                    + string.Concat(s.Got.TakeLast(10).Select(g => $"\n+{g.Stars}　{g.At:MM-dd HH:mm}　{g.What}"))
                    + string.Concat(s.Bought.Select(b => $"\n{(b.Price == 0 ? "送" : "-" + b.Price)}　{b.At:MM-dd HH:mm}　{b.Name}"))
                    + string.Concat(Looks.All.Where(l => l.Days.Length > 0 && Stars.Stage(l, now, on) != FestiveStage.NotYet).GroupBy(l => (string.Join("+", l.Days), Stars.Stage(l, now, on)))
                        .Select(g => $"\n{(g.Key.Item2 == FestiveStage.Here ? "正当时" : "过去了")}：{g.Count()} 件"));
            }
        }

        public void Dispose()
        {
            if (_k == null) return;
            _k.Journal.Added -= Noted;
            _host.Settings.Quests.Changed -= Switched;
        }
    }
}
