#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using WorldSnapshot = LolisChat.Kernel.World.WorldSnapshot;
using PetActivity = LolisChat.Kernel.World.PetActivity;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 吃喝和心情（规矩在 <see cref="Needs"/>，设置是「她的生活 · 吃喝和心情」）：饿了、渴了、闷了先来找他，他一直没管才让 VPet 自己花钱。
    ///   · 不让 VPet 一缺就买：<see cref="ShopGate"/>
    ///   · 来找他：每分钟看一次，走开口仲裁，一句话走灵感服务；聊天时实况里也带一句「你有点饿了，想让他喂」
    /// 他喂她算不算理她、心气涨多少在身体记事那边。
    /// </summary>
    internal sealed class NeedsModule : ILolisModule
    {
        private const string AskTag = "moments-ask";   // 用量账里的名字，沿用原来的
        private static string Stub(string want) => want == Needs.Lonely ? "［系统·找他陪｜你闷了，来找他要陪］" : "［系统·讨吃的｜你饿了或渴了，跟他讨了一句］";

        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private readonly Needs _needs = new Needs();
        /// <summary>刚说过话（他说的、她说的）这么久以内不来：回他的那句可能还在往外打字。正聊着的时候，实况里本来就写着她缺什么。</summary>
        private const double JustTalkedMinutes = 2;

        public string Name => "吃喝和心情";

        private NeedsConfig Cfg => _host.Settings.Needs.Value.During(_k?.Hours.Here);

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，吃喝和心情不启动");
            bool gate = ShopGate.Open(host);
            host.State.AddFragment(() => Needs.Fragment(ShopGate.Levels(host), Cfg));
            host.Pet.TookItemFrom += OnItem;
            host.Pet.Touched += OnTouched;
            host.Events.UserSpoke += OnSpoke;
            _k.Heartbeat.Every("吃喝和心情", TimeSpan.FromMinutes(1), _ => Tick(), TimeSpan.FromMinutes(1));
            _k.Console.Register("吃喝", "吃喝：她这会儿的饱腹、口渴、心情，低到哪里来找你、低到哪里才自己买", _ => Describe());
            _k.Console.RegisterAsync("讨吃的", "讨吃的 [试说] [饿|渴|闷] [之前找过几次]：马上让她按现在的样子来找你说一句（花一个后台小请求；不管缺不缺，不算今天的次数）；试说 = 只看她会怎么说，不说出口", args =>
            {
                bool rehearse = args.Length > 0 && args[0] == "试说";
                if (rehearse) args = args[1..];
                string want = args.Length > 0 && args[0] is Needs.Hungry or Needs.Thirsty or Needs.Lonely ? args[0] : Needs.Want(ShopGate.Levels(host), Cfg) ?? Needs.Hungry;
                var ask = new NeedAsk(want, args.Length > 1 && int.TryParse(args[1], out int before) ? Math.Max(0, before) : 0);
                if (rehearse) return host.Rehearse("讨吃的 " + want, Request(ask, ShopGate.Levels(host), byUser: true));
                Offer(ask, ShopGate.Levels(host), _k.Clock.Now, real: false);
                return Task.FromResult("交给开口仲裁了，几秒后看气泡");
            });
            Log.Write("吃喝和心情就绪：" + Lines() + (gate ? "" : "；VPet 的自动购买拦不住，它还是一缺就买"));
        }

        private void OnItem(FoodInfo f) { if (_host.FedByHim(f)) _needs.Cared(_k.Clock.Now); }
        private void OnTouched(string kind) => _needs.Company(_k.Clock.Now);
        private void OnSpoke(string text) => _needs.Company(_k.Clock.Now);

        private bool Talking => _host.Codemate?.JustTalked(TimeSpan.FromMinutes(JustTalkedMinutes)) == true;

        private void Tick()
        {
            try
            {
                var w = _k.World.Current;
                if (!w.InCharge || !_host.ModelReady || _k.Muse.RestingFor(Matter.Needs) != null) return;   // 线路歇着、时段内停用：先不占今天的次数，过后再说
                var v = ShopGate.Levels(_host);
                if (!Talking && _needs.ShouldAsk(Moment(w), v, Cfg) is { } ask) Offer(ask, v, w.Now, real: true);
            }
            catch (Exception ex) { Log.Write("吃喝和心情出错：" + ex.Message); }
        }

        /// <summary>她这会儿来不来得了。他正写着代码、正玩着小游戏：和安静时段一样，不来。</summary>
        private NeedMoment Moment(WorldSnapshot w)
        {
            bool home = w.Activity != PetActivity.Sleeping && w.Activity != PetActivity.Traveling;   // 路上只吃得到背包里的，来讨也喂不了
            bool busy = _host.Codemate?.Now(w.Now) is { } coding && Codemate.WhyNot(coding) != null || _host.Play?.Playing == true;
            return new NeedMoment(w.Now, home, w.CanSee, !w.MayStart || busy);
        }

        private MuseRequest Request(NeedAsk ask, NeedLevels v, bool byUser = false) =>
            new MuseRequest(AskTag, Needs.AskInstruction(ask, v, ask.Want == Needs.Lonely ? null : _host.Rapport?.Usual(drink: ask.Want == Needs.Thirsty))) { Shape = MuseShape.Line, RecentChat = 4, MaxTokens = 300, Matter = Matter.Needs, ByUser = byUser };

        /// <summary>来找他：对他说的一句，留在对话历史里（他回「给你买」时她知道在说什么）。</summary>
        /// <param name="real">真的缺了才来的；false = 调试命令叫的，不记次数，说之前也不再看缺不缺。</param>
        private void Offer(NeedAsk ask, NeedLevels v, DateTime now, bool real)
        {
            bool silent = false;   // 她自己选了不出声、模型没写完：这一次算来过，不还次数
            SpeakLog.Write($"来找他：她{ask.Want}了（饱腹 {v.Food:P0}、口渴 {v.Drink:P0}、心情 {v.Feeling:P0}）" + (ask.Before > 0 ? $"，之前找过 {ask.Before} 次" : ""));
            _k.Voice.Offer(new Utterance("来找他", async ct =>
            {
                var r = await _k.Muse.AskAsync(Request(ask, v), ct).ConfigureAwait(false);
                if (!r.Ok) { silent = r.Unfinished; SpeakLog.Write("来找他：没说成 " + r.Error); return null; }
                if (r.Silent) { silent = true; SpeakLog.Write("来找他：她没出声"); return null; }
                SpeakLog.Write($"来找他：「{Txt.Brief(r.Text, 40)}」");
                // 她没挑动作就配一个（形象里有的话）
                return new SpokenLine(r.Text)
                {
                    Mood = r.Mood ?? (ask.Want == Needs.Lonely ? "无聊" : ask.Want == Needs.Thirsty ? "渴了" : "饿了"), Tag = AskTag, HistoryStub = Stub(ask.Want), HistoryState = r.StateLine,
                    Settle = said =>
                    {
                        if (!said) return;
                        if (real) _needs.Said(ask);
                        _k.Journal.Add(JournalKinds.HerInitiative, Txt.Brief(r.Text, 80), new Dictionary<string, string> { ["why"] = ask.Want });
                    },
                };
            })
            {
                Key = real ? "needs:ask" : "needs:try",
                Priority = VoicePriority.Normal,
                Expires = now.AddMinutes(Math.Clamp(Cfg.AskGapMinutes, 1, 10)),   // 下一次来之前先作废：同一个键后来的会顶掉它，那样就没人还次数了
                NeedsPresence = true,
                NeedsAwake = true,
                DropWhenUserSpeaks = true,   // 他先开口了：不说了，不然会盖掉她正回他的那句；还缺的话过十分钟再来
                StillValid = () => !real || !Talking && _needs.Still(ask, Moment(_k.World.Current), ShopGate.Levels(_host), Cfg),
                Dropped = why =>
                {
                    if (real && !silent) _needs.Missed(_k.Clock.Now);
                    SpeakLog.Write("来找他：这次作罢（" + why + "）");
                },
            });
        }

        // ---------------- 看一眼 ----------------

        private string Lines()
        {
            var c = Cfg;
            return $"饱腹、口渴低于 {c.AskBelow:P0} 来找他、低于 {c.ShopBelow:P0} 才自己买；心情低于 {c.LonelyBelow:P0} 来找他、低于 {c.PlayBelow:P0} 自己去玩、低于 {c.GiftBelow:P0} 才自己买礼物"
                + (c.Ask ? $"（至少隔 {c.AskGapMinutes:0} 分钟，一天最多 {c.AskDailyCap} 次）" : "（来找他：关）");
        }

        private string Describe()
        {
            var v = ShopGate.Levels(_host);
            var set = _host.MW.Set;
            string auto = set == null ? "" : $"\nVPet 设置里：自动购买 {(set.AutoBuy ? "开" : "关（她从不自己买）")}，自动买礼物 {(set.AutoGift ? "开" : "关")}，自动吃背包里的 {(set.AutoEatInventory ? "开" : "关")}";
            if (v == ShopGate.Unknown) return "VPet 关着数据计算，饱腹、口渴、心情都不动，不用管\n" + Lines() + auto;
            return $"饱腹 {v.Food:P0}、口渴 {v.Drink:P0}、心情 {(v.Feeling < 0 ? "先不看（她低落着，压在低处）" : v.Feeling.ToString("P0"))}\n{Lines()}\n"
                + $"这会儿：{(Needs.Want(v, Cfg) is string want ? want + "，想找他" : "不缺什么")}；今天找过 {_needs.Today(_k.Clock.Now)} 次；要不要自己买：{(Needs.MayShop(v, Cfg) ? "随 VPet" : "先等他")}" + auto;
        }

        public void Dispose()
        {
            if (_host == null) return;
            _host.Pet.TookItemFrom -= OnItem;
            _host.Pet.Touched -= OnTouched;
            _host.Events.UserSpoke -= OnSpoke;
            ShopGate.Close(_host);
        }
    }
}
