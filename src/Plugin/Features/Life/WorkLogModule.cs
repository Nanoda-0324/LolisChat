using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 工作日志：她每件活的开工、收工（用时、收获、原因、收工时的数值快照），跟着音乐应援的每一场，都记进事件簿
    /// （life.start / life.end / life.music；「她的一天」里看得到）。每秒（心跳）看一眼游戏自带的音乐应援（MusicCatch）；
    /// 应援进行中时实况里带一句；工具 get_work_log 给她自己翻；调试命令「工作日志」看最近的、「工作日志 导出」排成一份文字。纯记录，不动游戏逻辑。
    /// 1.x 写在 VPet 的 ModData\LolisWorkLog\worklog.txt：启动时导入事件簿（导两次也不会重），旧文件夹收进 backups\legacy-v1。
    /// </summary>
    internal sealed class WorkLogModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private readonly MusicWatch _music = new MusicWatch();
        private readonly TravelLog _travel = new TravelLog();
        private PropertyInfo _musicKindProp;
        private DateTime? _startedAt;
        private string _startName = "", _startType;

        public string Name => "工作日志";

        public void RegisterTools(ToolRegistry tools) => tools.Add(new WorkLogTool(Recent));

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            var k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，工作日志不启动");
            ImportLegacy(k.Journal);

            host.Pet.WorkStarted += OnWorkStart;
            host.Pet.WorkEnded += OnWorkEnd;
            host.DriveRates.Add(c => _music.On ? c.MusicRate : 1);
            host.State.AddFragment(() => _music.On ? $"正在跟着音乐应援（{_music.Kind}，{_music.Minutes(_host.Now):0} 分钟了）" : null);
            k.Heartbeat.EveryAsync("音乐应援", TimeSpan.FromSeconds(1), _ => MusicTickAsync(), TimeSpan.FromSeconds(1));
            // 旅行（VPet 的旅行玩法）：出门、回来各记一条；旅行中重启过的接着算，不重记出门
            _travel.Resume(k.Journal.Recent(1, LolisChat.Kernel.Journal.JournalKinds.TravelStarted, LolisChat.Kernel.Journal.JournalKinds.TravelEnded).FirstOrDefault(), k.Clock.Now);
            k.Heartbeat.Every("旅行记事", TimeSpan.FromSeconds(5), _ =>
            {
                var w = k.World.Current;
                var e = _travel.Step(w.Activity == LolisChat.Kernel.World.PetActivity.Traveling, w.ActivityName, w.Now, w.Trip,
                    id => _host.MW.Dispatcher.Invoke(() => VPetTravel.Done(_host.MW, id)));
                if (e == null) return;
                k.Journal.Add(e.Value.kind, e.Value.text, e.Value.data);
                Log.Write("旅行：" + e.Value.text);
            }, TimeSpan.FromSeconds(10));
            k.Console.Register("工作日志", "工作日志 [条数 | 导出 [天数]]：看最近的开工、收工、应援（默认 20 条）；导出 = 把最近几天（默认 30）排成一份文字放进 logs\\", args =>
            {
                if (args.Length > 0 && args[0] == "导出") return Export(args.Length > 1 && int.TryParse(args[1], out var d) ? Math.Clamp(d, 1, 3650) : 30);
                int n = args.Length > 0 && int.TryParse(args[0], out var c) ? Math.Clamp(c, 1, 300) : 20;
                var lines = Recent(n).Select(WorkLog.Line).ToList();
                return lines.Count == 0 ? "工作日志还是空的" : string.Join("\n", lines);
            });
            Log.Write("工作日志就绪：记进事件簿");
        }

        /// <summary>事件簿里最近 n 条工作日志（老的在前；往前翻 45 天）。</summary>
        private IReadOnlyList<JournalEntry> Recent(int n)
        {
            var journal = _host?.Kernel?.Journal;
            if (journal == null) return Array.Empty<JournalEntry>();
            var now = _host.Now;
            return journal.Read(now.AddDays(-45), now.AddMinutes(1), WorkLog.Is).TakeLast(n).ToList();
        }

        private string Export(int days)
        {
            var now = _host.Now;
            var entries = _host.Kernel.Journal.Read(now.Date.AddDays(1 - days), now.AddMinutes(1), WorkLog.Is);
            string path = Path.Combine(LolisChatPlugin.Layout.LogsDir, "worklog-导出-" + now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, WorkLog.Export(entries, now), new UTF8Encoding(false));
            return $"导出了最近 {days} 天的 {entries.Count} 条：{path}";
        }

        private void Add(JournalEntry e)
        {
            try { _host?.Kernel?.Journal.Add(e.Kind, e.Text, e.Data, e.At); }
            catch (Exception ex) { Log.Write("工作日志：记不进事件簿：" + ex.Message); }
        }

        private void OnWorkStart(GraphHelper.Work w)
        {
            if (w == null) return;
            _startedAt = _host.Now;
            _startName = SelfCareModule.DisplayName(w);
            _startType = w.Type.ToString();
            Add(WorkLog.Started(_startedAt.Value, _startType, _startName, w.Name, w.Time, w.LevelLimit, w.MoneyBase, w.FinishBonus));
        }

        private void OnWorkEnd(WorkTimer.FinishWorkInfo info)
        {
            string name = info.work != null ? SelfCareModule.DisplayName(info.work) : _startName;
            string type = info.work != null ? info.work.Type.ToString() : _startType;
            Add(WorkLog.Ended(_host.Now, type, name, info.spendtime, Gained(info), info.Reason.ToString(), _startedAt, Snapshot(), info.work?.Name));
            _startedAt = null;
        }

        /// <summary>这一趟真进账多少：半路收工的，累计数里那份完成奖励没给，要除掉。</summary>
        internal static double Gained(WorkTimer.FinishWorkInfo info) =>
            WorkGain.Real(info.count, info.work?.FinishBonus ?? 0, info.Reason == WorkTimer.FinishWorkInfo.StopReason.TimeFinish);

        /// <summary>每秒（心跳）看一眼游戏自带的音乐应援：要在 UI 线程上读，读完回到后台记。</summary>
        private async System.Threading.Tasks.Task MusicTickAsync()
        {
            try
            {
                bool on = false; string kind = null; double vol = -1;
                await _host.MW.Dispatcher.InvokeAsync(() =>
                {
                    try { vol = _host.MW.AudioPlayingVolume(); } catch { vol = -1; }
                    _musicKindProp ??= _host.MW.GetType().GetProperty("CurrMusicType", BindingFlags.Public | BindingFlags.Instance);
                    bool? mt = null;
                    try { if (_musicKindProp?.GetValue(_host.MW) is bool b) mt = b; } catch { }
                    if (mt.HasValue) kind = mt.Value ? "跟唱" : "循环摇摆";
                    var dt = _host.MW.Main.DisplayType;
                    bool byGraph = dt != null && string.Equals(dt.Name, "music", StringComparison.OrdinalIgnoreCase) && dt.Animat != GraphInfo.AnimatType.C_End;
                    on = byGraph || mt.HasValue;
                }).Task.ConfigureAwait(false);
                if (_music.Feed(_host.Now, on, kind, vol) is MusicSession s) Add(WorkLog.Music(s));
            }
            catch { }
        }

        private string Snapshot()
        {
            try
            {
                var s = _host.MW.Core.Save;
                return $"状态 等级{s.Level} 金钱{s.Money:0.##} 经验{s.Exp:0.##} 体力{s.Strength:0.#}/{s.StrengthMax:0.#} 饱腹{s.StrengthFood:0.#} 口渴{s.StrengthDrink:0.#} 心情{s.Feeling:0.#}/{s.FeelingMax:0.#} 模式{s.Mode} 好感{s.Likability:0.#}";
            }
            catch { return "状态 读取失败"; }
        }

        /// <summary>1.x 的 worklog.txt 导入事件簿（导两次也不会重），旧文件夹收进 backups\legacy-v1。</summary>
        private static void ImportLegacy(JournalBook journal)
        {
            string dir = Path.Combine(LolisChatPlugin.VPetRoot(), "ModData", "LolisWorkLog");
            string file = Path.Combine(dir, "worklog.txt");
            if (!File.Exists(file)) return;
            // 用 data-dir.txt 换到测试用的数据目录时，不去搬正式的旧日志（搬进测试目录，清理测试目录时就跟着没了）
            if (LolisChatPlugin.DataDirRedirected) { Log.Write("工作日志：测试用的数据目录，不导入、不搬 VPet 里 1.x 的旧日志"); return; }
            try
            {
                var entries = WorkLog.ParseLegacy(File.ReadLines(file, Encoding.UTF8));
                int n = journal.Import(entries);
                string found = $"开工 {entries.Count(e => e.Kind == JournalKinds.ActivityStarted)}、收工 {entries.Count(e => e.Kind == JournalKinds.ActivityEnded)}、应援 {entries.Count(e => e.Kind == JournalKinds.Music)} 场";
                string legacy = Path.Combine(LolisChatPlugin.Layout.BackupsDir, "legacy-v1");
                string to = Path.Combine(legacy, "LolisWorkLog");
                for (int i = 2; Directory.Exists(to); i++) to = Path.Combine(legacy, "LolisWorkLog-" + i);
                Directory.CreateDirectory(legacy);
                MoveDirectory(dir, to);
                Log.Write($"工作日志：1.x 的 worklog.txt 导入事件簿 {n} 条（认出{found}），旧文件夹收进 backups\\legacy-v1\\{Path.GetFileName(to)}");
            }
            catch (Exception ex) { Log.Write("工作日志：导入 1.x 的日志没做完（下次启动再试，导过的不会重）：" + ex.Message); }
        }

        /// <summary>挪文件夹；跨盘挪不了就拷过去再删。</summary>
        private static void MoveDirectory(string from, string to)
        {
            if (string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(from, to);
                return;
            }
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string t = Path.Combine(to, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(t));
                File.Copy(f, t);
            }
            Directory.Delete(from, true);
        }

        public void Dispose()
        {
            foreach (var s in _music.Flush(_host.Now)) Add(WorkLog.Music(s));
        }
    }
}
