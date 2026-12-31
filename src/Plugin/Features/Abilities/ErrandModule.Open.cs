using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.Journal;

namespace LolisChat.Plugin
{
    /// <summary>小助手：打开东西。直接开还是出卡片由 <see cref="OpenRequest"/> 定；她说的话要和真实结果对得上。</summary>
    internal sealed partial class ErrandModule
    {
        /// <summary>卡片放多久没点就作废。</summary>
        private const double CardMinutes = 10;
        /// <summary>开始菜单多久重读一次（新装的程序）。</summary>
        private const double RescanMinutes = 10;

        private List<OpenEntry> _programs = new List<OpenEntry>();
        private DateTime _scanned = DateTime.MinValue;

        private DateTime? _cardUntil;     // 卡片到几点作废；没有卡片（或者已经点过）是 null
        private int _card;                // 第几张卡片：换了新的一张，旧那张点了不算

        /// <summary>能打开的东西：收藏和项目现取，开始菜单十分钟读一次。后台线程上调。favorites：换一份收藏来看（不写就是现在的）。</summary>
        internal OpenCatalog Catalog(IEnumerable<string> favorites = null)
        {
            var c = Cfg;
            if (c.StartMenu && (_k.Clock.Now - _scanned).TotalMinutes >= RescanMinutes)
            {
                _programs = StartMenu.Scan();
                _scanned = _k.Clock.Now;
            }
            // 项目会在工作台里增减改名：每次重排，便宜
            var list = (favorites ?? c.Favorites).Select(l => OpenCatalog.ParseFavorite(l).entry).Where(e => e != null).ToList();
            list.AddRange((_host.Projects?.Items ?? new List<WorkProject>()).Where(p => !string.IsNullOrWhiteSpace(p.Dir)).Select(p => new OpenEntry(OpenKind.Project, p.Name, p.Dir)));
            if (c.StartMenu) list.AddRange(_programs);
            return new OpenCatalog(list);
        }

        private bool Trusted(OpenEntry e) => Cfg.DirectGames.Any(g => OpenCatalog.Key(g) == OpenCatalog.Key(e.Name));

        /// <summary>open_thing：返回给她看的结果。</summary>
        /// <param name="guess">她想到的域名：只在哪都没有、上网查的时候拿去核对。</param>
        internal async Task<string> OpenAsync(string name, string guess, CancellationToken ct)
        {
            var turn = _host.Agent.Turn;
            if (!On || turn == null) return "没有打开：小助手没开着。";
            int batch = _memo.Batch;
            const string done = "没有打开：一次只办一样，这一轮已经办过了。别的等他下一句再说。";
            if (_memo.Did(turn)) return done;
            var catalog = Catalog();
            var d = OpenRequest.Decide(turn, name, catalog, Trusted);
            _memo.SetUnopened(turn, true);
            if (d.Unknown != null && Cfg.LookUp) return await LookUpAsync(turn, d.Unknown, SiteAddress.Parse(guess) != null ? guess : name, ct).ConfigureAwait(false);
            if (d.Why != null) { Log.Write("小助手：没打开，" + d.Why); return "没有打开：" + d.Why + "。"; }
            if (!_memo.TryClaim(batch, turn)) return _memo.Current(batch) ? done : "没有打开：" + JustOff + "。";
            if (d.Direct == null)
            {
                bool offered = Offer(batch, d.Choices, d.Choices is [{ Kind: OpenKind.Game } game] ? OpenRequest.Nick(turn, _memo.Found(_k.Clock.Now), game, catalog) : null);
                if (!offered) return "没有打开：" + JustOff + "。";
                return "还没有打开：给他弹了一张卡片（" + string.Join("、", d.Choices.Select(c => $"{c.Name}，{c.KindText}")) + "），等他自己点。请他点一下右下角的卡片，别说已经打开。";
            }
            var (error, told) = Launch(batch, d.Direct);
            if (error != null) return "没有打开：" + error + "。";
            _memo.SetUnopened(turn, false);
            if (told != null) return told + "。";
            return $"已经交给系统去打开「{d.Direct.Name}」了{(d.Direct.Kind == OpenKind.Site ? "，就是他给的那个完整网址" : "")}。";
        }

        private const string JustOff = "小助手刚刚关闭，没有执行";

        /// <summary>
        /// 交给系统打开；不成返回原因（不带路径）。batch：这件事是哪一批的，中间拨过开关就不打开。
        /// 「陪写代码」开着时，打开项目不只是开文件夹：工作台也切过去，told 说清楚打开了什么。
        /// </summary>
        private (string error, string told) Launch(int batch, OpenEntry e)
        {
            if (e.Kind == OpenKind.Project && _host.Settings.Codemate.Value.Enabled) return LaunchProject(batch, e);
            string error = null;
            if (!_memo.Act(batch, () => error = Start(e))) { Log.Write($"小助手：「{e.Name}」没打开，{JustOff}"); return (JustOff, null); }
            Log.Write(error == null ? $"小助手：打开了「{e.Name}」（{e.KindText}）" : "小助手：" + error);
            if (error == null) _k.Journal.Add(JournalKinds.Errand, "帮你打开了 " + e.Name);
            return (error, null);
        }

        /// <summary>工作台切到这个项目、开编辑器。卡片放着的时候他可能改了项目：名字、文件夹对不上就不动，免得切了新的、开了旧的。</summary>
        private (string error, string told) LaunchProject(int batch, OpenEntry e)
        {
            var p = _host.Projects?.Find(e.Name);
            if (p == null || !string.Equals(p.Dir, e.Target, StringComparison.OrdinalIgnoreCase)) return ($"项目「{e.Name}」刚改了名字或者换了文件夹，请重新说一次要打开哪个", null);
            if (!_memo.Current(batch)) return (JustOff, null);
            var r = _host.OpenProject(p, act => _memo.Act(batch, act));
            Log.Write("小助手：" + r.Text);
            if (!r.Done) return (r.Text, null);
            _k.Journal.Add(JournalKinds.Errand, "帮你打开了 " + e.Name);
            return (null, r.Text);
        }

        private static string Start(OpenEntry e)
        {
            try
            {
                bool file = !e.IsSite && !e.IsSteam;
                if (file && !File.Exists(e.Target) && !Directory.Exists(e.Target)) return $"「{e.Name}」的{(e.Kind == OpenKind.Project ? "文件夹" : "文件")}已经不存在";
                if (file && e.Kind == OpenKind.Favorite && StartMenu.StartsVPet(e.Target)) return $"「{e.Name}」指向的是 VPet 本身，不能让她打开";
                // 经资源管理器开（网址交给默认浏览器，Steam 游戏交给 Steam）：由它来启动，不会带着 VPet 的 Steam 环境变量（不然从这里开的游戏会以为自己是 VPet）
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + e.Target + "\"") { UseShellExecute = false })?.Dispose();
                return null;
            }
            catch (Exception ex) { return $"「{e.Name}」打开失败（{ex.Message}）"; }
        }

        // ---------------- 卡片 ----------------

        /// <param name="nick">只有一个游戏、他用的又是简称：卡片上能勾着记住。</param>
        /// <returns>出了没有；小助手刚关上就不出。</returns>
        private bool Offer(int batch, IReadOnlyList<OpenEntry> choices, string nick = null)
        {
            int card = 0;
            if (!_memo.Act(batch, () => { lock (_sync) { _cardUntil = _k.Clock.Now.AddMinutes(CardMinutes); card = ++_card; } })) return false;
            Log.Write("小助手：出卡片等他点（" + string.Join("、", choices.Select(c => c.Name)) + "）");
            _host.MW.Dispatcher.BeginInvoke(new Action(() => _memo.Act(batch, () =>
                CornerCards.Show(ErrandCards.Open(choices, (e, always) => Pick(batch, card, e, always ? nick : null, always), dismissed: () => VoidCard("他收起来了"), nick)))));
            return true;
        }

        /// <summary>他点了卡片上的一样。只认一次；作废了的、已经换成新的一张的，点了没反应。nick：勾了就记住的简称，跟着那张卡片走。</summary>
        private void Pick(int batch, int card, OpenEntry e, string nick, bool always)
        {
            lock (_sync)
            {
                if (card != _card) { Log.Write("小助手：点的是旧卡片，没有打开"); return; }
                if (!On || _cardUntil == null || _k.Clock.Now > _cardUntil) { Log.Write("小助手：卡片已经作废，没有打开"); CornerCards.Close(ErrandCards.OpenKey); return; }
                _cardUntil = null;
            }
            CornerCards.Close(ErrandCards.OpenKey);
            if (!Opened(batch, e, Launch(batch, e))) return;
            if (!always || e.Kind != OpenKind.Game) return;
            if (!Trusted(e))
            {
                var games = new JsonArray(Cfg.DirectGames.Append(e.Name).Select(g => (JsonNode)g).ToArray());
                _host.Settings.Errand.Section.Write(new Dictionary<string, JsonNode> { ["directGames"] = games });
            }
            if (nick != null)
            {
                WriteFavorites(Cfg.Favorites.Append(OpenRequest.NickLine(nick, e)).ToList());
                Log.Write($"小助手：记住了「{nick}」就是「{e.Name}」");
            }
        }

        /// <summary>点了卡片以后：下一轮告诉她开没开成；没开成马上告诉他。</summary>
        private bool Opened(int batch, OpenEntry e, (string error, string told) result)
        {
            string error = result.error;
            _memo.Tell(batch, error != null ? $"他点了卡片，可是{error}" : "他点了卡片，" + (result.told ?? $"「{e.Name}」已经交给系统打开了"));
            if (error != null) _host.Say("（没有打开：" + error + "）");
            return error == null;
        }

        /// <summary>他自己收起来的、等太久的、说不用了的：都不再算数。</summary>
        private void VoidCard(string why)
        {
            lock (_sync)
            {
                if (_cardUntil == null) return;
                _cardUntil = null;
            }
            Log.Write("小助手：卡片作废（" + why + "）");
            _host.MW.Dispatcher.BeginInvoke(new Action(() => CornerCards.Close(ErrandCards.OpenKey)));
        }

        private void ExpireCard()
        {
            bool old;
            lock (_sync) old = _cardUntil is DateTime t && _k.Clock.Now > t;
            if (old) VoidCard("放了 10 分钟没点");
        }

        /// <summary>东西没打开（等他点、失败了）、没记进收藏，她却说办好了：下一轮提醒她一次。</summary>
        private void CheckClaim(TurnInfo t)
        {
            bool heard = !t.Failed && t.IsUser;
            if (heard) _memo.Heard(t.Reply);
            string opened = heard ? FakeAction.ClaimsOpened(t.Reply) : null, kept = heard ? FakeAction.ClaimsKept(t.Reply) : null;
            if (_memo.TurnEnded(opened, kept)) Log.Write($"小助手：其实没办成，她却说了「{opened ?? kept}」，下一轮提醒她");
        }
    }
}
