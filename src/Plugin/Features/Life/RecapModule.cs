using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 回顾（规矩在 <see cref="Recap"/>，设置「记忆与记录 · 回顾」）：每 5 分钟看一次该不该写——每月 1~7 号写上个月、12-31 晚上写一整年，
    /// 他在电脑前才写。数事件簿、聊天记录（归档 + 现在的历史）、回忆册和日记，请灵感服务写几句（一次旁路，受预算管；没额度就只有数字），
    /// 存进笔记文件夹的「回顾」子文件夹，事件簿记一条，右下角弹卡片。状态 state\recap.json。
    /// </summary>
    internal sealed class RecapModule : ILolisModule
    {
        private readonly object _sync = new object();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _path;
        private StateFile<RecapState> _state;
        private const double LaterMinutes = 60;
        private int _running;
        private SaveRetry _save;
        private DateTime _notBefore = DateTime.MinValue;   // 这次没问成：过了这个点再看

        public string Name => "回顾";

        private RecapConfig Cfg => _host.Settings.Recap.Value;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，回顾不启动");
            _path = _k.Layout.State("recap.json");
            _state = new StateFile<RecapState>(_path, JsonOptions.Data, m => Log.Write("回顾：" + m), RecapState.Fix);
            _save = new SaveRetry(_state.Save, _k.Clock);
            _k.Heartbeat.Every("回顾", TimeSpan.FromMinutes(5), _ => Check(), TimeSpan.FromMinutes(3));
            _k.Console.RegisterAsync("回顾", "回顾 [2026-11|2026]：数一个月（或一年）的数，不花钱；回顾 试写 [段]：她写几句看看（花一个后台小请求，不存不弹）；回顾 补写 [段]：真写一份（存、进回忆册、弹卡片）", Debug);
            var c = Cfg;
            Log.Write($"回顾就绪：月度={c.Monthly}，年终={c.Yearly}（12-31 {c.YearEveHour}:00 起），她写几句={c.Letter}；写到 {(_state.Value.LastMonth.Length > 0 ? _state.Value.LastMonth : "（还没写过）")}");
        }

        private void Check()
        {
            lock (_sync) _save.Flush();
            RetryUnsaved();
            RecapPeriod due;
            lock (_sync) due = _state.TryReload() ? Recap.Due(_k.Clock.Now, Cfg, _state.Value) : null;   // 写到哪了暂时读不到：先不写
            if (due == null || !Later.Due(_notBefore, _k.Clock.Now, LaterMinutes) || !_k.World.Current.CanSee || _host.Days?.CardsWait == true) return;
            if (Written(due)) { Done(due); Log.Write($"回顾：{due.Name}早写好了，只是进度没存上，这次补记"); return; }
            if (Cfg.Letter && _k.Muse.RestingFor(Matter.Write) != null) return;   // 写过一次就不再请她：线路歇着、时段内停用时先不写，过后再来
            if (Interlocked.Exchange(ref _running, 1) == 1) return;
            _ = Task.Run(async () =>
            {
                try { await WriteAsync(due, save: true).ConfigureAwait(false); }
                catch (Exception ex) { Log.Write("回顾出错：" + ex.Message); }
                finally { Interlocked.Exchange(ref _running, 0); }
            });
        }

        private async Task<string> Debug(string[] args)
        {
            string verb = args.Length > 0 && (args[0] == "试写" || args[0] == "补写") ? args[0] : null;
            string key = args.Length > (verb == null ? 0 : 1) ? args[verb == null ? 0 : 1] : null;
            var last = _k.Clock.Now.AddMonths(-1);
            var p = key == null ? RecapPeriod.Month(last.Year, last.Month) : RecapPeriod.Parse(key);
            if (p == null) return "认不出是哪一段：写 2026-11 这样的月份，或者 2026 这样的年份";
            if (verb == null)
            {
                var s = await Task.Run(() => Count(p, out _)).ConfigureAwait(false);
                string st;
                lock (_sync) st = $"写到：月 {(_state.Value.LastMonth.Length > 0 ? _state.Value.LastMonth : "-")}，年 {(_state.Value.LastYear > 0 ? _state.Value.LastYear.ToString() : "-")}；现在该写：{Recap.Due(_k.Clock.Now, Cfg, _state.Value)?.Name ?? "没有"}";
                return s.IsEmpty ? $"{p.Name}什么都没有\n{st}" : $"{p.Name}：\n- " + string.Join("\n- ", Recap.Lines(s)) + "\n" + st;
            }
            if (Interlocked.Exchange(ref _running, 1) == 1) return "正在写另一份，等一会儿";
            try { return await WriteAsync(p, save: verb == "补写", byUser: true).ConfigureAwait(false); }
            finally { Interlocked.Exchange(ref _running, 0); }
        }

        /// <summary>写一份：数、请她写几句、（save 时）存文件、记事件簿、弹卡片、记下写到哪了。返回给调试台看的文字。</summary>
        private async Task<string> WriteAsync(RecapPeriod p, bool save, bool byUser = false)
        {
            var cfg = Cfg;
            var s = Count(p, out bool whole);
            if (save && !byUser && !whole)
            {
                // 有的记录这会儿读不到：现在写就会少算，还会当成写过了
                _notBefore = _k.Clock.Now.AddMinutes(LaterMinutes);
                Log.Write($"回顾：{p.Name}先不写（有的记录暂时读不到），过一小时再看");
                return $"{p.Name}先不写：有的记录暂时读不到";
            }
            if (s.IsEmpty)
            {
                if (save) Done(p);
                Log.Write($"回顾：{p.Name}什么都没有，不写");
                return $"{p.Name}什么都没有，不写";
            }
            var lines = Recap.Lines(s);
            string title = p.Name + "回顾", text = null, why = null;
            if (cfg.Letter)
            {
                var diaries = Recap.PickDiaries(Diaries(), p, p.IsYear ? 24 : 12);
                var monthLines = p.IsYear ? MonthLines(p) : null;
                var r = await _k.Muse.AskAsync(new MuseRequest("recap", Recap.Instruction(p, s, diaries, monthLines))
                { Shape = MuseShape.Formatted, AllowMood = false, RecentChat = 0, MaxTokens = p.IsYear ? 900 : 600, ByUser = byUser, Matter = Matter.Write }).ConfigureAwait(false);
                if (r.Ok && !r.Silent && !string.IsNullOrWhiteSpace(r.Text)) (title, text) = Recap.Parse(r.Text, p);
                else why = r.OverBudget ? "今天的预算用完了" : r.Error ?? "没出声";
                if (string.IsNullOrWhiteSpace(text)) text = null;
                if (save && !byUser && text == null && (r.Skipped || r.OverBudget || Again(p)))
                {
                    // 压根没问成（要退出了、线路歇着、预算用完），或者线路抖了一下、她没出声：这一期不算写过，别只留一份光有数字的
                    _notBefore = _k.Clock.Now.AddMinutes(LaterMinutes);
                    Log.Write($"回顾：{p.Name}先不写（{why}），过一小时再看");
                    return $"{p.Name}先不写：{why}";
                }
            }
            var now = _k.Clock.Now;
            string md = Recap.Markdown(p, now, title, lines, text);
            if (!save) return md + (why != null ? $"\n（她没写成：{why}）" : "");

            // 先记下这一段写过了（写成了就不再请她），整篇也留在状态里，再存文件：存不上、存到一半断了电，下次检查只重试存盘
            Done(p, md);
            string file;
            try { file = SaveFile(p, md); }
            catch (Exception ex)
            {
                Log.Write($"回顾：{p.Name}写好了但文件没存上（{ex.Message}），先留着，过一会儿再存");
                return md;
            }
            Kept(p);
            _k.Journal.Add(JournalKinds.Recap, $"回顾 · {title}", new Dictionary<string, string> { ["file"] = file, ["period"] = p.Key });
            if (cfg.Card)
            {
                var host = _host;
                await host.MW.Dispatcher.InvokeAsync(() => CornerCards.Show(Card(p, title, lines, text, () => MainPanel.Open(host, MainPanel.Album)))).Task.ConfigureAwait(false);
            }
            Log.Write($"回顾：{p.Name}《{title}》写好了（{lines.Count} 行数字" + (text != null ? "，她写了几句" : why != null ? $"，她没写成：{why}" : "") + "）");
            return md;
        }

        /// <summary>记进度：只记过完了的段（手动补写下个月、明年不会把后面几期的自动回顾跳过去）。</summary>
        /// <param name="md">写好的整篇，存成文件以前先留着（<see cref="Kept"/>）。</param>
        private void Done(RecapPeriod p, string md = null)
        {
            lock (_sync)
            {
                if (Recap.Over(p, _k.Clock.Now, Cfg)) Recap.MarkDone(_state.Value, p);
                _state.Value.Tries.Remove(p.Key);
                if (md != null) _state.Value.Unsaved[p.Key] = md;
                SaveState();
            }
        }

        /// <summary>这一段过完以后写过没有（进度没存上就退出的，事件簿里还记着）：别再请她写一遍、盖掉头一份。</summary>
        private bool Written(RecapPeriod p) =>
            _k.Journal.TryRead(p.To.AddDays(-1), _k.Clock.Now.AddDays(1), e => e.Kind == JournalKinds.Recap && e.Get("period") == p.Key, out var done) && done.Any(e => Recap.Over(p, e.At, Cfg));

        /// <summary>存成文件了，状态里那份不用留了。</summary>
        private void Kept(RecapPeriod p) { lock (_sync) if (_state.Value.Unsaved.Remove(p.Key)) SaveState(); }

        /// <summary>记一回没写成；还能再请是 true。</summary>
        private bool Again(RecapPeriod p)
        {
            lock (_sync)
            {
                int tries = _state.Value.Tries[p.Key] = _state.Value.Tries.GetValueOrDefault(p.Key) + 1;
                SaveState();
                return tries < Recap.MaxTries;
            }
        }

        /// <summary>存不上的不丢：内存里记着写过了，隔一会儿再存，不会再请她写一遍。</summary>
        private void SaveState() { _save.Mark(); _save.Flush(now: true); }

        private string SaveFile(RecapPeriod p, string md)
        {
            string dir = LolisChatPlugin.Recaps(_host.Settings.Outputs.Value).Home;
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, Recap.FileName(p));
            AtomicFile.Write(file, md);
            return file;
        }

        /// <summary>上次写好了没存上的：再存一次（不花钱）。</summary>
        private void RetryUnsaved()
        {
            List<KeyValuePair<string, string>> list;
            if (Volatile.Read(ref _running) == 1) return;   // 正在写的那篇自己会存
            lock (_sync) list = _state.Value.Unsaved.ToList();
            foreach (var kv in list)
            {
                var p = RecapPeriod.Parse(kv.Key);
                if (p == null) { lock (_sync) { _state.Value.Unsaved.Remove(kv.Key); SaveState(); } continue; }
                try
                {
                    string file = SaveFile(p, kv.Value);
                    Kept(p);
                    string first = kv.Value.Split('\n')[0].TrimStart('#', ' ').Trim();
                    _k.Journal.Add(JournalKinds.Recap, $"回顾 · {(first.Length > 0 ? first : p.Name + "回顾")}", new Dictionary<string, string> { ["file"] = file, ["period"] = p.Key });
                    Log.Write($"回顾：{p.Name}的回顾这次存上了");
                }
                catch (Exception ex) { Log.Write($"回顾：{p.Name}的回顾还是没存上：" + ex.Message); }
            }
        }

        /// <summary>数一段时间：事件簿、聊天（归档里的老消息 + 现在历史里的）、回忆册、日记。</summary>
        /// <param name="whole">都读到了；有的文件这会儿被占着就是 false，数会偏少。</param>
        private RecapStats Count(RecapPeriod p, out bool whole)
        {
            var chat = _host.Chats(p.From, p.To, out whole);
            var album = AlbumSources.Gather(_host, null, _host.Quests);
            whole &= _host.Quests?.Ready != false & _k.Journal.TryRead(p.From, p.To, null, out var journal);
            var s = Recap.Count(p, journal, Recap.Talk(chat), album, Diaries().Select(d => d.day));
            if (_host.Growth?.Invoke() is { } g) { s.Grown = Growth.Within(g.Practices, g.Hidden, p.Contains); whole &= !g.Partial; }
            return s;
        }

        private List<(DateTime day, string summary)> Diaries() =>
            _host.Memory == null ? new List<(DateTime, string)>()
                : _host.Memory.Live.Where(e => e.Type == "diary").Select(e => (e.Timestamp, e.Summary ?? e.Content ?? "")).ToList();

        /// <summary>年终回顾的素材：每个有动静的月份一行（取前三项数）。</summary>
        private List<string> MonthLines(RecapPeriod year)
        {
            var list = new List<string>();
            for (int m = 1; m <= 12; m++)
            {
                var mp = RecapPeriod.Month(year.From.Year, m);
                if (mp.From > _k.Clock.Now) break;
                var ms = Count(mp, out _);
                if (!ms.IsEmpty) list.Add($"{mp.Name}：" + string.Join("；", Recap.Lines(ms, "他").Take(3)));
            }
            return list;
        }

        /// <summary>回顾卡片：数字小字，标题，她写的话（年终的太长就截一截，全文在回忆册）。</summary>
        internal static CornerCard Card(RecapPeriod p, string title, IReadOnlyList<string> lines, string text, Action openAlbum) => new CornerCard
        {
            Key = "recap:" + p.Key,
            Head = p.IsYear ? $"{p.Name} · 年终回顾" : $"{p.Name}回顾",
            Body = () =>
            {
                var panel = new StackPanel();
                foreach (var l in lines)
                    panel.Children.Add(new TextBlock { Text = "· " + l, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) }.Gray());
                if (text != null)
                {
                    string shown = text.Length > 180 ? text.Substring(0, 180) + "…" : text;
                    var words = PaperCard.Written(title, shown);
                    words.Margin = new Thickness(0, 8, 0, 0);
                    panel.Children.Add(words);
                }
                return panel;
            },
            LinkText = "打开回忆册",
            Link = openAlbum,
        };

        public void Dispose() { if (_save != null) lock (_sync) _save.Flush(now: true); }
    }
}
