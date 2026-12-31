using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 晨间小报：早上（过了 fromHour 点、还没到 toHour 点）他第一次回到电脑前，右下角弹一张角落卡片——
    /// 昨天她做了什么、画了什么、心情怎么走的、今天打算干嘛（事件簿、画和笔记的文件夹、小计划，本地拼），
    /// 头条底下可选加一句她写的早安（灵感服务，每天一次旁路，受预算管着）。「看昨天一整天」打开那天的时间线。
    /// 一天只弹一次（记在 state\morning.json）；昨天什么都没有就不弹。
    /// </summary>
    internal sealed class MorningModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private KernelHost _k;
        private StateFile<Shown> _shown;

        /// <summary>morning.json：哪天弹过（或者那天不弹了）、怎么结的。</summary>
        private sealed class Shown
        {
            public string Day { get; set; }
            public string How { get; set; }
            public string At { get; set; }
        }
        private DateTime _eligibleSince = DateTime.MinValue;
        private int _running;

        public string Name => "晨间小报";

        private MorningConfig Cfg => _host.Settings.Morning.Value;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，晨间小报不启动");
            _shown = new StateFile<Shown>(_k.Layout.State("morning.json"), KernelJson.State, m => Log.Write("晨间小报：" + m));
            _k.Heartbeat.EveryAsync("晨间小报", TimeSpan.FromSeconds(30), _ => TickAsync(), TimeSpan.FromSeconds(40));
            _k.Console.RegisterAsync("小报", "小报：马上弹一张昨天的晨间小报看样子（不记「今天弹过了」；要她那句的话会花一个后台小请求）", async _ =>
                await ShowAsync(_k.Clock.Now, remember: false).ConfigureAwait(false));
            Log.Write($"晨间小报就绪：早上 {Cfg.FromHour} 点到 {Cfg.ToHour} 点之间他第一次回到电脑前弹，她的一句={(Cfg.HerLine ? "要" : "不要")}，enabled={Cfg.Enabled}");
        }

        private static string DayKey(DateTime t) => DayTimeline.DayOf(t).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>今天弹过没有。记录暂时读不到也算弹过：宁可少弹一次，不弹两次。</summary>
        private bool ShownToday(string day) => !_shown.TryReload() || _shown.Value.Day == day;

        private void Remember(string day, string how)
        {
            _shown.Replace(new Shown { Day = day, How = how, At = _k.Clock.Now.ToString("s", CultureInfo.InvariantCulture) });
            _shown.Save();
        }

        private async Task TickAsync()
        {
            var cfg = Cfg;
            if (!cfg.Enabled) return;
            var now = _k.Clock.Now;
            string day = DayKey(now);
            if (ShownToday(day)) return;
            if (now.Hour >= cfg.ToHour) { Remember(day, "一上午没见着，算了"); Log.Write("晨间小报：过了 " + cfg.ToHour + " 点还没见着他，今天不弹了"); return; }
            if (now.Hour < cfg.FromHour || DayTimeline.DayOf(now) != now.Date) return;
            var w = _k.World.Current;
            if (!w.CanSee) { _eligibleSince = DateTime.MinValue; return; }
            // 小计划开着又还没定（她刚醒）：等一会儿，让小报里有「今天打算」；最多等 10 分钟
            if (_eligibleSince == DateTime.MinValue) _eligibleSince = now;
            if (_host.Days?.CardsWait == true) return;   // 今天过节：先让她把祝贺说了
            if (_host.Settings.Plan.Value.Enabled && (_host.PlanToday?.Invoke()?.Count ?? 0) == 0 && now - _eligibleSince < TimeSpan.FromMinutes(10)) return;
            await ShowAsync(now, remember: true).ConfigureAwait(false);
        }

        /// <summary>拼昨天的小报并弹出来；返回一句结果（调试命令用）。</summary>
        private async Task<string> ShowAsync(DateTime now, bool remember)
        {
            if (System.Threading.Interlocked.Exchange(ref _running, 1) == 1) return "正在弹";
            try
            {
                string day = DayKey(now);
                var input = BuildInput(_host, now);
                if (!MorningReport.Worth(input))
                {
                    if (remember) Remember(day, "昨天没什么可说的");
                    Log.Write("晨间小报：昨天没什么可说的，不弹");
                    return "昨天没什么可说的，没弹";
                }
                if (remember) Remember(day, "弹了");
                string line = null;
                bool CanWrite() => Cfg.HerLine && _k.Hush.Until == null && _k.MayLead && _host.ModelReady;
                if (CanWrite())
                {
                    var r = await _k.Muse.AskAsync(new MuseRequest("morning", MorningReport.Instruction(input)) { Shape = MuseShape.Text, AllowMood = false, RecentChat = 0, MaxTokens = 300, Matter = Matter.Write }).ConfigureAwait(false);
                    if (r.Ok && !r.Silent && !string.IsNullOrWhiteSpace(r.Text)) line = r.Text.Trim();
                    else Log.Write("晨间小报：她那句没写成（" + (r.Error ?? "没出声") + "），只弹本地拼的");
                }
                string latest = LatestPainting(_host, input.Yesterday);
                await _host.MW.Dispatcher.InvokeAsync(() =>
                {
                    if (!CanWrite()) line = null;
                    CornerCards.Show(Card(input, line, latest, now));
                }).Task.ConfigureAwait(false);
                Log.Write("晨间小报：弹了（" + MorningReport.Lay(input).Headline + (line == null ? "" : "；她说「" + Txt.Brief(line, 30) + "」") + "）");
                return "弹了";
            }
            catch (Exception ex) { Log.Write("晨间小报出错：" + ex); return "出错了：" + ex.Message; }
            finally { System.Threading.Interlocked.Exchange(ref _running, 0); }
        }

        /// <summary>昨天的材料：事件簿的小结、聊了几句、画和笔记、小计划。</summary>
        internal static MorningInput BuildInput(LolisChatPlugin host, DateTime now)
        {
            var yesterday = DayTimeline.DayOf(now).AddDays(-1);
            var (from, to) = DayTimeline.Bounds(yesterday);
            var entries = host.Kernel.Journal.Read(from, to);
            var items = DayTimeline.Build(entries);
            var review = entries.LastOrDefault(e => (e.Text ?? "").StartsWith("对小计划 · ", StringComparison.Ordinal))?.Text;
            return new MorningInput
            {
                Yesterday = yesterday,
                Summary = DayTimeline.Summarize(items),
                Chats = host.Said(from, to),
                Paintings = Album.Paintings(LolisChatPlugin.Paintings(host.Settings.Paint.Value)).Where(p => DayTimeline.DayOf(p.At) == yesterday).OrderBy(p => p.At).Select(p => p.Title).ToList(),
                Research = Album.ResearchNotes(LolisChatPlugin.Notes(host.Settings.Outputs.Value)).Where(n => DayTimeline.DayOf(n.At) == yesterday).OrderBy(n => n.At).Select(n => n.Title).ToList(),
                PlanReview = review == null ? null : "小计划" + review.Substring("对小计划 · ".Length),
                PlanToday = host.PlanToday?.Invoke() ?? (IReadOnlyList<string>)Array.Empty<string>(),
                Dream = host.DreamOf?.Invoke(yesterday),
                Weather = host.WeatherToday?.Invoke(),
            };
        }

        /// <summary>昨天最后画的那张（小报卡片上放个小图）；没画是 null。</summary>
        internal static string LatestPainting(LolisChatPlugin host, DateTime yesterday) =>
            Album.Paintings(LolisChatPlugin.Paintings(host.Settings.Paint.Value)).Where(p => DayTimeline.DayOf(p.At) == yesterday).OrderByDescending(p => p.At).FirstOrDefault()?.File;

        /// <summary>小报卡片（预览也用它），版面见 <see cref="MorningPaper"/>。</summary>
        internal CornerCard Card(MorningInput input, string herLine, string painting, DateTime now)
        {
            var host = _host;
            return MorningCard(input, herLine, painting, now, () => MainPanel.OpenDay(host, input.Yesterday));
        }

        internal static CornerCard MorningCard(MorningInput input, string herLine, string painting, DateTime now, Action openDay) => new CornerCard
        {
            Key = "morning:" + DayKey(now),
            Head = now.Hour < 11 ? "早上好" : "今天第一次见",
            Body = () => MorningPaper.Build(input, herLine, painting, now),
            LinkText = "看昨天一整天",
            Link = openDay,
        };

        public void Dispose() { }
    }
}
