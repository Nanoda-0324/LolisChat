using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Features.Bond;
using LolisChat.Features.Memory;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 日记：启动一分钟后、之后每半小时（心跳）看一眼——最近 3 天里有对话却还没日记的那天，
    /// 用灵感服务的办事请求（不进对话历史）让她写两三行，记成常用记忆（最近 3 篇常驻摘要，更早的自动进档案）；顺带提取「小惦记」。
    /// 照旧让她想一想（跟聊天的思考档位、输出上限走）：一天就一次，写得好比省那一点重要。
    /// 新日记在下次重建 system 时进常用层（不打断当前缓存）。记账来源「日记」。调试台「日记」马上看一次。
    /// </summary>
    internal sealed class DiaryModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private int _running;
        /// <summary>没写完过几回（到了输出上限）：第二回起不让她先想，三回还不成这次开着就不再试，不然半小时一次地白花。</summary>
        private readonly Dictionary<DateTime, int> _cut = new Dictionary<DateTime, int>();
        private const int MaxCuts = 3;
        private OpenLoops _loops;
        private KernelHost _k;

        public string Name => "日记";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，日记不启动");
            _loops = new OpenLoops(LolisChatPlugin.DataFile("open_loops.json"));
            host.State.AddOneShot(() => _loops.Fragment(_k.Clock.Now));
            host.Events.TurnCompleted += OnTurn;
            _k.Heartbeat.EveryAsync("日记", TimeSpan.FromMinutes(30), _ => WriteDueAsync(), TimeSpan.FromMinutes(1));
            _k.Journal.Added += OnReward;
            _k.Console.RegisterAsync("日记", "日记：马上看一眼最近 3 天有没有该补的日记（有就真的写）", async _ => await WriteDueAsync().ConfigureAwait(false));
            Log.Write("日记就绪：每天补写前一天的日记（启动 1 分钟后先看一次）");
        }

        /// <summary>该补的日记都补上；返回写了几篇（调试台用）。同一时间只跑一次。</summary>
        private async Task<string> WriteDueAsync()
        {
            if (_k.Hours.Wait(Matter.Write) is string wait) return wait;   // 时段内停用：过后再补
            if (Interlocked.Exchange(ref _running, 1) == 1) return "正在写";
            int written = 0;
            try
            {
                var history = _host.Chats(_k.Clock.Now.Date.AddDays(-4), _k.Clock.Now.AddDays(1), out _);
                foreach (var day in Diary.PendingDays(history, _host.Memory.HasDiary, _k.Clock.Now))
                {
                    int cuts = _cut.GetValueOrDefault(day);
                    if (cuts >= MaxCuts) continue;
                    var lines = Diary.Transcript(history, day);
                    var r = await _k.Muse.AskAsync(new MuseRequest("diary", Diary.Material(day, lines, _loops.Known(_k.Clock.Now)))
                    {
                        System = Diary.Instruction(_host.Rapport?.On == true), WithState = false, AllowMood = false, Thinking = cuts == 0, MaxTokens = 0, Matter = Matter.Write,
                    }).ConfigureAwait(false);
                    if (!r.Ok)
                    {
                        if (r.Unfinished) _cut[day] = cuts + 1;
                        Log.Write("日记失败：" + r.Error + (!r.Unfinished ? "" : cuts + 1 < MaxCuts ? "，半小时后再写" : "，三次都没写完，下次启动再试"));
                        if (r.Skipped) break;   // 线路不通、进了停用的时段：后面几天也一样，下次再补
                        continue;
                    }
                    var (diary, summary) = Diary.Parse(r.Text, day);
                    if (diary == null) { Log.Write("日记失败：没解析出日记"); continue; }
                    var e = _host.Memory.AddDiary(day, diary, summary);
                    written++;
                    Log.Write(FormattableString.Invariant($"日记：写好 {day:MM-dd}（#{e.Id}，{lines.Count} 句对话）——{summary}"));
                    var loops = OpenLoops.Parse(r.Text, day);
                    int added = _loops.Add(loops, _k.Clock.Now);
                    if (Diary.Ours(r.Text) is { } ours) _host.Rapport?.Learn(ours, day, lines, SaidOn(_k.Clock.Now.Date.AddDays(-30)));
                    if (added > 0) Log.Write($"小惦记：记下 {added} 条");
                }
            }
            catch (Exception ex) { Log.Write("日记失败：" + ex.Message); return "出错了：" + ex.Message; }
            finally { Interlocked.Exchange(ref _running, 0); }
            return written == 0 ? "最近 3 天没有要补的日记" : $"补了 {written} 篇，看日志";
        }

        /// <summary>某几个字从那天起出现在几天的对话里：几乎天天说的是平常话，不算只有他们俩懂的。</summary>
        private Func<string, int> SaidOn(DateTime since)
        {
            var days = _host.Chats(since, _k.Clock.Now.AddDays(1), out _).Where(m => m.Role is "user" or "assistant" && m.Content != null)
                .GroupBy(m => m.At.Date).Select(g => Rapport.Key(string.Join("\n", g.Select(m => HisPic.Words(ChatLog.StripState(m.Content)))))).ToList();
            return key => days.Count(d => d.Contains(key, StringComparison.Ordinal));
        }

        /// <summary>说完一轮：聊到了记着的事就划掉，不再问第二遍。没说出口的那轮（Failed）不算。</summary>
        private void OnTurn(TurnInfo t)
        {
            // 提醒、纸条和自言自语也发结束事件，有的甚至没显示。只看他发起的对话和说出口的主动搭话。
            if (t.Failed || (!t.IsUser && (!t.Tag.StartsWith("proactive-", StringComparison.Ordinal) || Speech.IsSilent(t.Reply)))) return;
            int n = _loops.Heard(t.Reply, t.Said, _k.Clock.Now);
            if (n > 0) Log.Write($"小惦记：聊到了 {n} 条，{OpenLoops.TalkedDays} 天内不再问");
        }

        /// <summary>别的领域在事件簿里记的奖励要她记住一件事（心愿成真……，见 <see cref="LolisChat.Kernel.Journal.Reward"/>）：记忆归记忆领域管。</summary>
        private void OnReward(LolisChat.Kernel.Journal.JournalEntry e)
        {
            try
            {
                var r = LolisChat.Kernel.Journal.Reward.From(e);
                if (r?.Remember == null) return;
                _host.Memory.Add(MemoryTier.Common, "event", r.Remember, r.RememberSummary, r.RememberTopic);
            }
            catch (Exception ex) { Log.Write("记忆失败：奖励要记的那条记忆没记上 " + ex.Message); }
        }

        public void Dispose()
        {
            if (_host?.Events != null) _host.Events.TurnCompleted -= OnTurn;
            if (_k != null) _k.Journal.Added -= OnReward;
        }
    }
}
