using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Maintenance;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 存档自检 + 在线换档。两样都在设置「能力与安全 · 存档保护」里，默认关（<see cref="SaveGuardConfig"/>）：
    /// 是为切 Steam 账号时云同步盖掉存档这种情况做的；别人想回到旧档、或者这台电脑上有人用别的账号养桌宠，开着反而会被它换掉。
    ///
    /// 自检：启动 15 秒后、或本次启动后他第一次开口时，后台查一遍最新存档是不是她的（见 SaveGuard），
    ///       不是就从快照 / Saves_BKP 挑一份在线换回，再经开口仲裁告诉他一声。整个进程只查一次。
    /// 快照：每 10 分钟（心跳）给「确实是她的」存档拍一份，放在 Steam 云同步管不到的地方（workspace\vpet_save_guard\snapshots）。
    /// 换档通道：外部脚本 vpet_save_guard.ps1 往数据目录的 save_swap.txt 写存档文件名，这里每秒（心跳）看一眼，
    ///       调 MainWindow.SavesLoad 在线换，结果写 save_swap_result.txt；活着时写 save_swap_ready.txt（进程号）。
    /// 调试台「快照」马上拍一份。
    /// </summary>
    internal sealed class SaveSwapModule : ILolisModule
    {
        private const string CmdFile = "save_swap.txt", ResultFile = "save_swap_result.txt", ReadyFile = "save_swap_ready.txt";

        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _dir;
        private int _busy, _checked;

        public string Name => "存档自检";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，存档自检不启动");
            _dir = LolisChatPlugin.DataDir;
            try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }

            host.Events.UserSpoke += _ => RequestAutoCheck();
            // 启动后马上查（VPet 这时已经把存档读进内存了；切过 Steam 账号时云同步换来的档在这一步就换回去）
            _k.Heartbeat.After("存档自检", TimeSpan.FromSeconds(15), _ => RequestAutoCheck());
            // 每 10 分钟给"确实是她的"存档拍一份快照，放在 Steam 云同步管不到的地方（拷文件，丢后台线程做）
            _k.Heartbeat.EveryAsync("存档快照", TimeSpan.FromMinutes(10), _ => Cfg.Enabled ? Task.Run(Snapshot) : Task.CompletedTask, TimeSpan.FromMinutes(2));
            _k.Console.RegisterAsync("快照", "快照：立即给现在的存档保存一份快照（确认是她的存档才会保存；存档自检关闭时也能用）", async _ => await Task.Run(Snapshot).ConfigureAwait(false));

            Directory.CreateDirectory(_dir);
            TryDelete(Path.Combine(_dir, CmdFile));   // 上次留下的命令不执行，免得一启动就换档
            // 每秒看一眼有没有换档命令；有就丢后台线程去换（Tick 自己防重入）
            _k.Heartbeat.Every("换档通道", TimeSpan.FromSeconds(1), _ => ChannelTick());
            var c = Cfg;
            Log.Write(c.Enabled
                ? "存档自检就绪：启动 15 秒后查一次、每 10 分钟拍快照" + (Account != null ? "（当前 Steam 账号 " + Account + "）" : "")
                : "存档自检：关着（设置 → 能力与安全 → 存档保护）");
            if (c.SwapChannel) Log.Write("换档通道开着：" + Path.Combine(_dir, CmdFile));
        }

        private SaveGuardConfig Cfg => _k.Settings.Section<SaveGuardConfig>().Value;

        private string _account;
        /// <summary>当前登录的 Steam 账号；用到时才读（存档自检关着就不碰注册表）。</summary>
        private string Account => _account ??= SteamAccount();
        private bool _ready;
        private const int SnapshotKeep = 30;

        /// <summary>当前登录的 Steam 账号（32 位 accountid，和存档目录里 steam_autocloud.vdf 写的是同一种）。读不到返回 null。</summary>
        private static string SteamAccount()
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
                var v = k?.GetValue("ActiveUser");
                return v == null || Convert.ToInt64(v) == 0 ? null : v.ToString();
            }
            catch { return null; }
        }

        private string OwnerPath => LolisChatPlugin.DataFile("save_owner.txt");

        /// <summary>
        /// 快照：最新的存档等级不低于水位（确实是她的档）就拷一份到 vpet_save_guard\snapshots（不在 Steam 云同步的目录里），
        /// 同名已有就跳过，只留最新 30 份。顺手把当前账号记成"她的账号"。
        /// </summary>
        /// <returns>拍了什么 / 为什么没拍（调试台用）。</returns>
        private string Snapshot()
        {
            try
            {
                string saves = Path.Combine(GameRoot, "Saves");
                if (!Directory.Exists(saves)) return "找不到存档目录";
                var newest = Directory.GetFiles(saves, "Save_*.lps").OrderByDescending(f => SaveGuard.ParseId(Path.GetFileName(f))).FirstOrDefault();
                if (newest == null) return "存档目录是空的";
                int level = SaveGuard.ParseLevel(SaveGuard.ReadSaveText(newest));
                string statePath = GuardStatePath();
                SaveGuard.ParseState(ReadOrNull(statePath), out _, out int baseLevel);
                if (level < 0 || (baseLevel > 0 && level < baseLevel)) return $"最新的 {Path.GetFileName(newest)} 是 {level} 级，低于记录过的最高等级 {baseLevel}，不像是她的存档，没有保存快照";
                string snapDir = Path.Combine(Path.GetDirectoryName(statePath) ?? "", "snapshots");
                Directory.CreateDirectory(snapDir);
                string dst = Path.Combine(snapDir, Path.GetFileName(newest));
                bool fresh = !File.Exists(dst);
                if (fresh) File.Copy(newest, dst);
                // 拍下来的是验过的她的档：水位跟着抬（不然这一局里升了级，下次启动等级回退到旧水位以上也认不出来）
                SaveGuard.ParseState(ReadOrNull(statePath), out int baseId, out _);
                int id = SaveGuard.ParseId(Path.GetFileName(newest));
                if (level > baseLevel || id > baseId) WriteState(statePath, Math.Max(baseId, id), Math.Max(baseLevel, level), 0);
                foreach (var old in Directory.GetFiles(snapDir, "Save_*.lps").OrderByDescending(File.GetLastWriteTime).Skip(SnapshotKeep))
                    TryDelete(old);
                if (Account != null && ReadOrNull(OwnerPath)?.Trim() != Account) { File.WriteAllText(OwnerPath, Account); Log.Write("存档自检：记下她的 Steam 账号 " + Account); }
                return fresh ? $"已保存快照：{Path.GetFileName(newest)}（{level} 级）→ {snapDir}" : $"{Path.GetFileName(newest)}（{level} 级）已经保存过快照";
            }
            catch (Exception ex) { Log.Write("存档快照失败：" + ex.Message); return "失败了：" + ex.Message; }
        }

        // ---------------- 换档通道 ----------------

        /// <summary>
        /// 设置里开着才认 save_swap.txt。开着时写 save_swap_ready.txt（进程号）告诉外部脚本「在」；关了就删掉它，命令文件也不碰。
        /// </summary>
        private void ChannelTick()
        {
            string ready = Path.Combine(_dir, ReadyFile);
            if (!Cfg.SwapChannel)
            {
                if (_ready) { TryDelete(ready); _ready = false; }
                return;
            }
            if (!_ready)
            {
                try { File.WriteAllText(ready, Environment.ProcessId.ToString(), new UTF8Encoding(false)); _ready = true; }
                catch { }
            }
            if (File.Exists(Path.Combine(_dir, CmdFile))) Task.Run(Tick);
        }

        private void Tick()
        {
            string cmd = Path.Combine(_dir, CmdFile);
            if (!File.Exists(cmd) || Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                string target;
                try { target = File.ReadAllText(cmd, Encoding.UTF8); }
                catch (Exception ex) { Result("FAIL", "(读不到命令) " + ex.Message); return; }
                finally { TryDelete(cmd); }

                string first = SaveGuard.FirstLine(target);
                if (string.IsNullOrEmpty(first)) { Result("FAIL", "命令文件是空的"); return; }
                string path = SaveGuard.ResolveSavePath(GameRoot, first);
                if (path == null) { Result("FAIL", "找不到存档文件：" + first); return; }
                string text = SaveGuard.ReadSaveText(path);
                if (text == null) { Result("FAIL", "存档读不出来或不像存档：" + Path.GetFileName(path)); return; }

                int id = SaveGuard.ParseId(Path.GetFileName(path));
                if (!Load(text, out string err))
                {
                    Result("FAIL", "SavesLoad 返回失败" + (string.IsNullOrEmpty(err) ? "" : "：" + err));
                    Log.Write("换档失败：" + err);
                    return;
                }
                BumpSaveTimes(id, out int before, out int after);
                Result("OK", $"{Path.GetFileName(path)}|id={id}|savetimes {before}->{after}");
                Log.Write($"已在线换档：{Path.GetFileName(path)}（savetimes {before} -> {after}）");
            }
            catch (Exception ex) { Result("FAIL", ex.GetType().Name + ": " + ex.Message); Log.Write("换档异常：" + ex); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private void Result(string status, string detail)
        {
            try { File.WriteAllText(Path.Combine(_dir, ResultFile), $"{status}|{_k.Clock.Now:yyyy-MM-dd HH:mm:ss}|{detail}{Environment.NewLine}", new UTF8Encoding(false)); }
            catch { }
        }

        // ---------------- 启动自检 ----------------

        private void RequestAutoCheck()
        {
            if (!Cfg.Enabled) return;   // 关着就不查；以后打开了，他下次开口时查一次
            if (Interlocked.Exchange(ref _checked, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { AutoCheck(); }
                catch (Exception ex) { Log.Write("存档自检异常：" + ex.Message); }
            });
        }

        private void AutoCheck()
        {
            string saves = Path.Combine(GameRoot, "Saves");
            string maxPath = null; int maxId = 0;
            if (Directory.Exists(saves))
                foreach (string f in Directory.GetFiles(saves, "Save_*.lps"))
                {
                    int id = SaveGuard.ParseId(Path.GetFileName(f));
                    if (id > maxId) { maxId = id; maxPath = f; }
                }
            int curLevel = maxPath == null ? -1 : SaveGuard.ParseLevel(SaveGuard.ReadSaveText(maxPath));

            string statePath = GuardStatePath();
            SaveGuard.ParseState(ReadOrNull(statePath), out int baseId, out int baseLevel);
            var v = SaveGuard.Judge(maxId, curLevel, baseId, baseLevel);
            Log.Write("存档自检：" + v.Describe);
            if (!v.Foreign)
            {
                if (v.BaseChanged) WriteState(statePath, v.NewBaseId, v.NewBaseLevel, 0);
                return;
            }

            var cands = new List<SaveCandidate>();
            foreach (string dir in new[] { Path.Combine(Path.GetDirectoryName(statePath) ?? "", "snapshots"), Path.Combine(GameRoot, "Saves_BKP") })
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (string f in Directory.GetFiles(dir, "Save_*.lps"))
                        cands.Add(new SaveCandidate { Path = f, Level = SaveGuard.ParseLevel(SaveGuard.ReadSaveText(f)), Time = File.GetLastWriteTime(f) });
                }
                catch { }
            }
            var best = SaveGuard.PickBest(cands, baseLevel, out string why);
            if (best == null) { Log.Write("存档自检：" + why + "，放弃"); return; }

            string text = SaveGuard.ReadSaveText(best.Path);
            if (text == null) { Log.Write("存档自检：恢复源读不出来 " + Path.GetFileName(best.Path)); return; }
            if (!Load(text, out string err)) { Log.Write("存档自检：换档失败 " + err); return; }
            BumpSaveTimes(SaveGuard.ParseId(Path.GetFileName(best.Path)), out int before, out int after);
            WriteState(statePath, Math.Max(baseId, maxId), Math.Max(baseLevel, best.Level), maxId);
            Log.Write($"存档自检：已在线换回 {Path.GetFileName(best.Path)}（等级 {best.Level}，savetimes {before} -> {after}）");
            string owner = ReadOrNull(OwnerPath)?.Trim();
            bool other = Account != null && !string.IsNullOrEmpty(owner) && owner != Account;
            Log.Write(other ? $"存档自检：现在登录的 Steam 账号 {Account} 不是她的账号 {owner}——多半是切号时云同步把那个号的存档拉下来了" : "存档自检：换档前的存档等级偏低，已恢复");
            string notice = $"（存档被换成了 {curLevel} 级的，已经换回 {best.Level} 级的那份{(other ? "——现在登录的不是原来的 Steam 账号" : "")}）";
            _k.Voice.Offer(new LolisChat.Kernel.Voice.Utterance("存档自检", _ => Task.FromResult(new LolisChat.Kernel.Voice.SpokenLine(notice) { Tag = "save-guard" }))
            {
                Key = "save:restored", Priority = LolisChat.Kernel.Voice.VoicePriority.Urgent, Expires = _k.Clock.Now.AddHours(2),
                NeedsPresence = true, Asked = true, AllowInQuiet = true, AllowWhileBusy = true,
            });
        }

        /// <summary>水位记录（见过的最高编号 / 等级）；数据目录里的 save_guard_state.txt 可以指到别的位置（比如和 PowerShell 版共用一份）。</summary>
        private string GuardStatePath()
        {
            string custom = ReadOrNull(Path.Combine(_dir, "save_guard_state.txt"))?.Trim();
            if (!string.IsNullOrEmpty(custom)) return custom;
            return DefaultStatePath;
        }

        private static string DefaultStatePath => Path.Combine(LolisChatPlugin.WorkspaceDir(), "vpet_save_guard", "state.json");

        private static void WriteState(string path, int baseId, int baseLevel, int swappedFor)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir)) return;
                if (!Directory.Exists(dir))
                {
                    // 默认位置是我们自己的：第一次用就建上（不然第一次自检记不下水位，之后等级回退认不出来）；另指的外部目录不在就不替人建，说一声
                    if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(DefaultStatePath), StringComparison.OrdinalIgnoreCase))
                    { Log.Write($"存档自检：水位文件的目录 {dir} 不在，水位没记下（自检不生效）"); return; }
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(path, SaveGuard.FormatState(baseId, baseLevel, swappedFor, Environment.ProcessId, DateTime.Now), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Write("存档自检：写水位失败 " + ex.Message); }
        }

        // ---------------- VPet 调用（反射，免得硬绑 LinePutScript 版本） ----------------

        /// <summary>调 MainWindow.SavesLoad(ILPS)，跟存档管理窗口点"加载"同一条路，必须在 UI 线程。</summary>
        private bool Load(string saveText, out string err)
        {
            err = null;
            object mw = _host.MW;
            var savesLoad = mw.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "SavesLoad" && m.GetParameters().Length == 1);
            if (savesLoad == null) { err = "MainWindow 上没有 SavesLoad(ILPS)"; return false; }
            object doc = BuildLps(savesLoad.GetParameters()[0].ParameterType, saveText);
            if (doc == null) { err = "构造不出 ILPS 文档（LinePutScript 版本对不上？）"; return false; }

            object result = null; Exception inner = null;
            _host.MW.Dispatcher.Invoke(() =>
            {
                try { result = savesLoad.Invoke(mw, new[] { doc }); }
                catch (TargetInvocationException tie) { inner = tie.InnerException ?? tie; }
                catch (Exception ex) { inner = ex; }
            });
            if (inner != null) { err = inner.GetType().Name + ": " + inner.Message; return false; }
            return result is bool b && b;
        }

        private static object BuildLps(Type ilps, string text)
        {
            IEnumerable<Type> types;
            try { types = ilps.Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null); }
            foreach (var t in types.Where(t => t.IsClass && !t.IsAbstract && ilps.IsAssignableFrom(t))
                                   .OrderByDescending(t => t.Name == "LPS" || t.Name == "LpsDocument"))
            {
                var ctor = t.GetConstructor(new[] { typeof(string) });
                if (ctor == null) continue;
                try { return ctor.Invoke(new object[] { text }); } catch { }
            }
            return null;
        }

        /// <summary>
        /// Setting.SaveTimes 抬到 max(当前, 刚加载的编号, 磁盘上最大编号)。
        /// 不抬的话下次自动保存会用旧计数器写个低编号文件：重启时被忽略，或撞号覆盖别的存档。
        /// </summary>
        private void BumpSaveTimes(int loadedId, out int before, out int after)
        {
            before = after = -1;
            int b0 = -1, a0 = -1;
            try
            {
                int onDisk = SaveGuard.MaxIdOnDisk(GameRoot);   // 读盘在后台算好；碰 VPet 的 Set 回 UI 线程（VPet 自己保存也在那边，别和它抢）
                _host.MW.Dispatcher.Invoke(() =>
                {
                    object set = _host.MW.GetType().GetProperty("Set", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(_host.MW);
                    var p = set?.GetType().GetProperty("SaveTimes", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (p == null || !p.CanRead || !p.CanWrite) return;
                    b0 = (int)p.GetValue(set);
                    a0 = Math.Max(Math.Max(b0, loadedId), onDisk);
                    if (a0 != b0) p.SetValue(set, a0);
                });
            }
            catch (Exception ex) { Log.Write("调整 savetimes 失败：" + ex.Message); }
            before = b0; after = a0;
        }

        private static string GameRoot => LolisChatPlugin.VPetRoot();

        private static string ReadOrNull(string p)
        {
            try { return File.Exists(p) ? File.ReadAllText(p) : null; } catch { return null; }
        }

        private static void TryDelete(string p)
        {
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        }

        public void Dispose() => TryDelete(Path.Combine(_dir, ReadyFile));
    }
}
