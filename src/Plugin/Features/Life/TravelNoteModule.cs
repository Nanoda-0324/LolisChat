using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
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
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 游记：事件簿里一出现「旅行回来」（工作日志那边的旅行记事记的），就请灵感服务按这一趟写一小段游记（每趟一次旁路，受预算管），
    /// 存进研究笔记文件夹的「游记」子文件夹，事件簿记一条（带「记一条记忆」的奖励，记忆那边订着），右下角弹一张卡片；
    /// 之后三个小时里实况提她一句。状态 state\travel.json。设置「她的生活 · 旅行」。
    /// </summary>
    internal sealed class TravelNoteModule : ILolisModule
    {
        private readonly object _sync = new object();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _path;
        private StateFile<TravelNoteState> _state;
        private int _running;
        private TravelTrip _waiting;   // 回来时线路不通：先记着这趟，通了再写（只记最近一趟，过三小时就算了）

        public string Name => "游记";

        private TravelConfig Cfg => _host.Settings.Travel.Value;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，游记不启动");
            _path = _k.Layout.State("travel.json");
            _state = new StateFile<TravelNoteState>(_path, JsonOptions.Data, m => Log.Write("游记：" + m));
            _k.Journal.Added += OnJournal;
            _k.Heartbeat.EveryAsync("游记", TimeSpan.FromMinutes(5), _ => WriteWaitingAsync(), TimeSpan.FromMinutes(5));
            host.State.AddOneShot(() =>
            {
                lock (_sync)
                {
                    string f = TravelNote.Fragment(_state.Value, _k.Clock.Now);
                    if (f != null) Save();
                    return f;
                }
            });
            _k.Console.RegisterAsync("游记", "游记 [试写 [去哪] [几分钟]]：列出最近的游记；试写 = 假装她刚旅行回来写一篇看看（花一个后台小请求；不存、不弹卡片、不记记忆）", async args =>
            {
                if (args.Length > 0 && args[0] == "试写")
                {
                    var trip = new TravelTrip
                    {
                        Destination = args.Length > 1 ? args[1] : "海边",
                        End = _k.Clock.Now,
                        Minutes = args.Length > 2 && double.TryParse(args[2], out var m) ? Math.Clamp(m, 1, 1440) : 95,
                    };
                    var (ok, title, text, why, _) = await WriteAsync(trip, byUser: true).ConfigureAwait(false);
                    return ok ? $"《{title}》\n{TravelNote.Meta(trip)}\n{text}" : "没写成：" + why;
                }
                var notes = Album.TravelNotes(LolisChatPlugin.TravelNotes(_host.Settings.Outputs.Value));
                if (notes.Count == 0) return "还没有游记（她还没旅行过，或者游记关着）";
                var lines = new List<string>();
                foreach (var n in notes.GetRange(0, Math.Min(10, notes.Count))) lines.Add($"{n.At:MM-dd HH:mm} 《{n.Title}》 {n.Meta}");
                return string.Join("\n", lines);
            });
            Log.Write($"游记就绪：旅行回来、出门满 {Cfg.MinMinutes} 分钟就写一篇，每天最多 {Cfg.DailyMax} 篇，enabled={Cfg.Notes}");
        }

        /// <summary>事件簿里来了一条：只认「旅行回来」，写游记的活放到后台，别卡住记事的那个线程。</summary>
        private void OnJournal(JournalEntry e)
        {
            if (e?.Kind != JournalKinds.TravelEnded) return;
            var trip = TravelTrip.From(e);
            if (trip == null) return;
            _ = Task.Run(() => NoteAsync(trip));
        }

        private async Task WriteWaitingAsync()
        {
            var trip = _waiting;
            if (trip == null || _k.Muse.RestingFor(Matter.Write) != null) return;
            _waiting = null;
            if (_k.Clock.Now - trip.End > TimeSpan.FromHours(8)) { Log.Write($"游记：{TravelNote.Where(trip)}那趟等太久了，不写了"); return; }
            await NoteAsync(trip).ConfigureAwait(false);
        }

        private async Task NoteAsync(TravelTrip trip)
        {
            if (Interlocked.Exchange(ref _running, 1) == 1) { Log.Write("游记：上一篇还在写，这趟不写了"); return; }
            try
            {
                string skip;
                lock (_sync) skip = _state.TryReload() ? TravelNote.WhyNot(Cfg, trip, _state.Value, _k.Clock.Now) : "上次的游记记录暂时读不到";
                if (skip != null) { Log.Write($"游记：{TravelNote.Where(trip)}回来了，不写（{skip}）"); return; }
                var (ok, title, text, why, later) = await WriteAsync(trip).ConfigureAwait(false);
                if (later) { _waiting = trip; Log.Write($"游记：{TravelNote.Where(trip)}那趟先记着（{why}），过会儿再写"); return; }
                if (!ok) { Log.Write($"游记：{TravelNote.Where(trip)}那趟没写成（{why}）"); return; }
                var cfg = Cfg;
                string dir = LolisChatPlugin.TravelNotes(_host.Settings.Outputs.Value).Home;
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, TravelNote.FileName(trip, title));
                string stem = Path.ChangeExtension(file, null);
                for (int i = 2; File.Exists(file); i++) file = $"{stem}_{i}.md";
                // 选好名字后如果又有人放进同名文件，也不能覆盖。
                AtomicFile.Swap(file, Encoding.UTF8.GetBytes(TravelNote.Markdown(trip, title, text)), tmp => File.Move(tmp, file));

                var data = new Dictionary<string, string> { ["file"] = file };
                if (trip.Destination != null) data["destination"] = trip.Destination;
                if (cfg.Remember)
                {
                    var (content, summary, topic) = TravelNote.Memory(trip, title, text);
                    new Reward { Remember = content, RememberSummary = summary, RememberTopic = topic }.ToData(data);
                }
                _k.Journal.Add(JournalKinds.TravelNote, "游记 · " + title, data);

                lock (_sync)
                {
                    var now = _k.Clock.Now;
                    string day = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    _state.Replace(new TravelNoteState { Day = day, Today = (_state.Value.Day == day ? _state.Value.Today : 0) + 1, Title = title, Text = text, At = now });
                    Save();
                }
                if (cfg.Card)
                {
                    var host = _host;
                    await host.MW.Dispatcher.InvokeAsync(() => CornerCards.Show(Card(trip, title, text, () => MainPanel.Open(host, MainPanel.Album)))).Task.ConfigureAwait(false);
                }
                Log.Write($"游记：《{title}》（{TravelNote.Meta(trip)}）" + (cfg.Remember ? "，记进记忆" : ""));
            }
            catch (Exception ex) { Log.Write("游记出错：" + ex.Message); }
            finally { Interlocked.Exchange(ref _running, 0); }
        }

        /// <summary>请灵感服务写一篇：成没成、标题、正文、没成的原因、是不是没发出去（等会儿可以再来）。</summary>
        private async Task<(bool ok, string title, string text, string why, bool later)> WriteAsync(TravelTrip trip, bool byUser = false)
        {
            var r = await _k.Muse.AskAsync(new MuseRequest("travel", TravelNote.Instruction(trip)) { Shape = MuseShape.Formatted, AllowMood = false, RecentChat = 0, MaxTokens = 500, Matter = Matter.Write, ByUser = byUser }).ConfigureAwait(false);
            if (!r.Ok || r.Silent || string.IsNullOrWhiteSpace(r.Text)) return (false, null, null, r.OverBudget ? "今天的预算用完了" : r.Error ?? "没出声", r.Skipped);
            var (title, text) = TravelNote.Parse(r.Text, trip);
            return string.IsNullOrWhiteSpace(text) ? (false, null, null, "只写了个标题", false) : (true, title, text, null, false);
        }

        /// <summary>游记卡片（渲染预览也用它）：几点回来、去哪、走了多久，标题和正文。</summary>
        internal static CornerCard Card(TravelTrip trip, string title, string text, Action openAlbum) => new CornerCard
        {
            Key = "travel:" + trip.End.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture),
            Head = "旅行回来 · 游记",
            Body = () =>
            {
                var panel = new StackPanel();
                panel.Children.Add(PaperCard.Small(TravelNote.Meta(trip), 12));
                var words = PaperCard.Written(title, text);
                words.Margin = new Thickness(0, 8, 0, 0);
                panel.Children.Add(words);
                return panel;
            },
            LinkText = "打开回忆册",
            Link = openAlbum,
        };

        private void Save() => _state.Save();

        public void Dispose() { if (_k != null) _k.Journal.Added -= OnJournal; }
    }
}
