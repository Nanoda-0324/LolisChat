using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 小助手：没听过的名字上网查一次，认出是哪个网站就记进他的收藏（<see cref="AddFavoriteTool"/>）；只是搜来的先问他。
    /// 记不记得成由 <see cref="FavoriteBook"/> 定；记好了出一张小卡片，写明是哪个域名，能「不要了」，也能这次就打开。
    /// </summary>
    internal sealed partial class ErrandModule
    {
        /// <summary>查一次最多等多久。</summary>
        private const double LookUpSeconds = 20;

        /// <summary>刚记的一条：记之前、之后的收藏各是什么样，卡片上「不要了」和他说记错了时用。</summary>
        private sealed record KeptSite(OpenEntry Entry, List<string> Before, List<string> After, DateTime At, object Turn);

        private KeptSite _kept;

        private void StartSites()
        {
            _host.ChatTools.Add(new AddFavoriteTool(this));
            _host.Agent?.ToolGate?.SetKeywords(AddFavoriteTool.ToolName, new[] { "打开", "启动", "开一下", "开下", "收藏" });
            // 平常搜索搜到的也认得：他接着说「把这个记到收藏」时，网址有据可查
            if (_host.Agent != null) _host.Agent.ToolCallFinished += (call, output, _) =>
            {
                if (On && call.Name is "search_web" or "read_webpage" or "see_image" or LookScreenTool.ToolName) _memo.Saw(_memo.Batch, output);
                if (call.Name != "search_web" || !On || _host.Agent.Turn is not { FromUser: true } turn) return;
                var hits = SiteFinds.Parse(output);
                if (hits.Count > 0) _memo.SetFound(_memo.Batch, SiteFound.More(_memo.Found(_k.Clock.Now), hits, _k.Clock.Now, turn));
            };
        }

        /// <summary>
        /// 哪都没有他要的这样：拿他的叫法搜一次，返回给她看的结果。一轮只查一次。
        /// 俗称（「小破站」）常常搜不到官网，所以她想到的域名（guess）也去连一下，连得上就排第一；这一轮已经看过网页的话不收，免得是网页教她填的。
        /// 他选了别的搜索服务时，免费的网页搜索也一起查：那边找官网更准。
        /// </summary>
        private async Task<string> LookUpAsync(TurnContext turn, string asked, string guess, CancellationToken ct)
        {
            var now = _k.Clock.Now;
            if (_memo.Found(now) is { Asked: not null } before && ReferenceEquals(before.Turn, turn)) return "没有打开：这一轮已经上网查过了，照刚才查到的说。";
            int batch = _memo.Batch;
            var mine = turn.ReadOutside ? null : SiteAddress.Parse(guess);
            if (mine != null && SiteAddress.WhyNotKeep(mine) != null) mine = null;
            var target = _host.SearchTarget();
            if (target.MissingAddress is string problem) return "没有打开：" + problem;
            turn.Calling("search_web");   // 接下来她看到的有网页上的字：这一轮再要打开东西只出卡片
            string q = SiteFinds.Query(asked);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, _memo.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(LookUpSeconds));
            async Task<string> Try(Task<string> get)
            {
                try { return await get.ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return ""; }
            }
            bool other = target.Provider != SearchProviders.Web;
            var page = mine == null ? Task.FromResult("") : Try(_host.ReadPageAsync(SiteAddress.Home(mine).AbsoluteUri, limit.Token));
            var web = Try(_host.SearchWebAsync(q, limit.Token, free: true));
            var chosen = other ? Try(_host.SearchWebAsync(q, limit.Token)) : Task.FromResult("");
            await Task.WhenAll(page, web, chosen).ConfigureAwait(false);
            if (!_memo.Current(batch)) return "没有打开：" + JustOff + "。";
            var known = mine == null ? null : SiteFinds.Checked(mine, page.Result);
            // 以前搜索、网页里见过的，这次再填就不算她自己想到的：可能是网页教的
            if (known != null && _memo.HasSeen(known.Home)) known = known with { Vouched = false };
            _memo.Saw(batch, web.Result + "\n" + chosen.Result);
            var hits = SiteFinds.Merge(known == null ? new List<SiteHit>() : new List<SiteHit> { known }, SiteFinds.Parse(web.Result), SiteFinds.Parse(chosen.Result)).Take(SiteFinds.MaxHits).ToList();
            Log.Write($"小助手：没有「{Txt.Brief(asked, 30)}」，上网查到 {hits.Count} 个网站（{string.Join("、", hits.Select(h => SiteAddress.Show(h.Home)))}）");
            _memo.SetFound(batch, new SiteFound(asked, hits, now, turn));
            _memo.SetUnkept(turn, true);
            _host.Agent.ToolGate?.Pin(AddFavoriteTool.ToolName);   // 认不准时她会先问，他下一句答了才记
            return SiteFinds.ForHer(asked, hits, SiteFinds.Installed(hits, Catalog()));
        }

        /// <summary>add_favorite：记一条、或者撤掉刚记的。返回给她看的结果。</summary>
        internal string Keep(string names, string site, bool undo)
        {
            var turn = _host.Agent.Turn;
            if (!On || turn == null || !turn.FromUser) return "没有记：只有他自己开口的时候才能记。";
            int batch = _memo.Batch;
            var now = _k.Clock.Now;
            var last = _kept is { } k && (now - k.At).TotalMinutes is >= 0 and <= CardMinutes ? k : null;
            if (undo)
            {
                if (!turn.Own.Any(l => ErrandIntent.WantsUndo(l) || ErrandIntent.SaysWrong(l))) return "没有撤：他这次没说要撤掉，先问他一句。";
                if (last == null || ReferenceEquals(last.Turn, turn)) return "没有刚记的可以撤。别的收藏在设置 → 能力与安全 → 小助手里改。";
                bool gone = false;
                if (!_memo.Act(batch, () => gone = Forget(last))) return "没有撤：" + JustOff + "。";
                return gone ? $"撤掉了，收藏里没有「{last.Entry.Name}」了。" : "没撤成：那一行他自己改过了，在设置 → 能力与安全 → 小助手里看看。";
            }

            _memo.SetUnkept(turn, true);
            // 刚记的那条他说不对，换一个网址：改那一条，不多出一行
            bool correcting = last != null && !ReferenceEquals(last.Turn, turn) && FavoriteBook.SharesName(last.Entry, names);
            var before = Cfg.Favorites.ToList();
            var lines = correcting ? FavoriteBook.Undo(before, last.Before, last.After) : before;
            var (entry, why) = FavoriteBook.Decide(turn, names, site, _memo.Found(now), Catalog(lines), correcting);
            if (entry == null)
            {
                Log.Write("小助手：没记进收藏，" + why);
                // 他直接说「把 xx 加到收藏」，没经过查：也等她问一句、他点头
                if (_memo.Found(now) == null && FavoriteBook.Wanted(turn)) _memo.SetFound(batch, new SiteFound(null, Array.Empty<SiteHit>(), now, turn));
                _host.Agent.ToolGate?.Pin(AddFavoriteTool.ToolName);
                return "没有记：" + why + "。";
            }

            var after = FavoriteBook.Add(lines, entry);
            if (!after.SequenceEqual(before) && !_memo.Act(batch, () => WriteFavorites(after))) return "没有记：" + JustOff + "。";
            _memo.SetUnkept(turn, false);
            _memo.SetDid(turn);
            _memo.Settled();
            if (after.SequenceEqual(before)) return $"「{entry.Name}」本来就在收藏里，下次他一说就能打开。";
            _kept = new KeptSite(entry, lines, after, now, turn);
            Log.Write($"小助手：记进收藏「{string.Join("、", entry.Names)}」（{entry.KindText}）");
            ShowKept(batch, _kept);
            return $"记进收藏了：{string.Join("、", entry.Names)} → {SiteAddress.Show(new Uri(entry.Target))}。下次他说这几个名字就能直接打开；这次没有打开，要现在看可以点右下角的卡片。";
        }

        private void WriteFavorites(List<string> lines) =>
            _host.Settings.Errand.Section.Write(new Dictionary<string, JsonNode> { ["favorites"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()) });

        /// <summary>撤掉刚记的那条。那一行他自己改过就不动，返回 false。</summary>
        private bool Forget(KeptSite kept)
        {
            var now = Cfg.Favorites.ToList();
            var left = FavoriteBook.Undo(now, kept.Before, kept.After);
            if (left.SequenceEqual(now)) { CloseKept(); return false; }
            WriteFavorites(left);
            CloseKept();
            Log.Write($"小助手：撤掉了刚记的「{kept.Entry.Name}」");
            return true;
        }

        private void ShowKept(int batch, KeptSite kept) => _host.MW.Dispatcher.BeginInvoke(new Action(() => _memo.Act(batch, () => CornerCards.Show(ErrandCards.Kept(kept.Entry,
            open: () =>
            {
                bool ours = ReferenceEquals(_kept, kept);
                CornerCards.Close(ErrandCards.KeptKey);
                if (ours) Opened(batch, kept.Entry, Launch(batch, kept.Entry));
            },
            undo: () =>
            {
                if (!ReferenceEquals(_kept, kept)) return;
                try { if (!Forget(kept)) return; }
                catch (Exception ex)
                {
                    Log.Write("小助手：撤销收藏失败 " + ex.GetType().Name);
                    _host.Say("（没能撤销收藏，请过一会儿再点一次）");
                    return;
                }
                _memo.Tell(batch, $"他把刚记的「{kept.Entry.Name}」从收藏里去掉了，可能是记错了网站");
            })))));

        private void CloseKept()
        {
            _kept = null;
            _host.MW.Dispatcher.BeginInvoke(new Action(() => CornerCards.Close(ErrandCards.KeptKey)));
        }

        /// <summary>卡片放够了时间就收起来；记下的还在。</summary>
        private void ExpireKept() { if (_kept is { } k && (_k.Clock.Now - k.At).TotalMinutes > CardMinutes) CloseKept(); }
    }
}
