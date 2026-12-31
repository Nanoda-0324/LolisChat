using System;
using System.Globalization;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Features.Abilities;
using VPet_Simulator.Windows.Interface;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>文件放哪、启动时对数据做的事（记忆补丁、清空历史、归档）、账本。</summary>
    public partial class LolisChatPlugin
    {
        /// <summary>dll 所在的文件夹：VPet\mod\LolisChat\plugin，或者工坊目录下的 plugin。拿不到是 null。</summary>
        internal static string PluginDir
        {
            get
            {
                try { return Path.GetDirectoryName(typeof(LolisChatPlugin).Assembly.Location) is { Length: > 0 } dir ? dir : null; }
                catch { return null; }
            }
        }

        /// <summary>mod 文件夹（info.lps 所在的那个；dll 在它的 plugin\ 下面）里的 data-dir.txt 指的数据目录。</summary>
        private static string RedirectedDataDir()
        {
            try
            {
                string mod = Path.GetDirectoryName(PluginDir);
                return string.IsNullOrEmpty(mod) ? null : LolisChat.Kernel.Storage.DataLayout.ReadRedirect(Path.Combine(mod, LolisChat.Kernel.Storage.DataLayout.RedirectFile));
            }
            catch { return null; }
        }

        /// <summary>2.0 才有的密钥文件（看图 vision.key、搜索 search.key）：connections\keys 里，Windows 数据保护加密。早先那几个（paint.key、tavily.key）走 DataFile。</summary>
        internal static string KeyFile(string name) => Path.Combine(Layout.KeysDir, name);

        /// <summary>「看图接口」单独填的密钥，要发给 address 时能用的；没填、是给别家的都返回空（用对话那份）。</summary>
        internal static string VisionKey(string address) => VisionKey(address, out _);
        /// <param name="other">存着的是给哪家的（不是 address 这家时才有）。</param>
        internal static string VisionKey(string address, out string other) => OwnKeys.For(KeyFile("vision.key"), address, out other);

        /// <summary>早先的版本单独存的三把密钥，记下是给哪家的（<see cref="OwnKeys.Settle"/>）。启动时、设置页能打开之前做，只做一次。</summary>
        private void SettleKeys()
        {
            // 设置、档案读不全时，读到的地址是默认的、旧的，不能拿来认
            try
            {
                var models = Models();
                OwnKeys.Settle(Layout.State("keys_settled.txt"),
                    (KeyFile("vision.key"), VisionConfig.BaseUrl(Settings.Vision.Value.Endpoint), Settings.Sure("vision")),
                    (KeyFile("search.key"), SearchProviders.UrlOf(Settings.Search.Value), Settings.Sure("search")),
                    (DataFile("paint.key"), PaintLogic.Endpoint(Settings.Paint.Value, PaintLogic.FollowedBefore(Config, models.Items).ApiBaseUrl), Settings.Sure("paint") && models.Sure));
            }
            catch (Exception ex) { Log.Write("密钥：没认成早先存的是给哪家的（" + ex.Message + "）"); }
        }

        /// <summary>
        /// 早先的历史里窗口标题没有记号，切到中转站时去不掉（<see cref="ForegroundNote"/>）：装上能带记号的这一版以前说的，每次读进来都去一遍。
        /// 不能只在升级那次改文件：那次可能读不到，以后也可能从更早的备份恢复。装上的时间记在 state\titles_settled.txt。
        /// </summary>
        private static Func<Msg, bool> OldTitles()
        {
            string note = Layout.State("titles_settled.txt");
            DateTime since = DateTime.Now;
            try
            {
                if (DateTime.TryParse(AtomicFile.Read(note)?.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) since = at;
                else AtomicFile.Write(note, since.ToString("s", CultureInfo.InvariantCulture));
            }
            catch (Exception ex) { Log.Write("早先的窗口标题：没记下这一版几时装上的，这次把已有的都当早先的（" + ex.Message + "）"); }
            return m =>
            {
                // 没写时间的也是早先的：读进来会变成刚刚
                if (m.Role != "user" || m.At >= since && DateTime.Now - m.At > TimeSpan.FromSeconds(2) || ForegroundNote.CutOld(m.Content) is not string text || text == m.Content) return false;
                m.Content = text;
                return true;
            };
        }

        /// <summary>这一次联网搜索去哪：设置「连接与花费 · 搜索服务」+ search.key；选 Tavily 时也认早先的 tavily.key。</summary>
        internal SearchTarget SearchTarget()
        {
            SearchWebTool.LoadKey(new[] { DataFile("tavily.key") }, out var legacyKey, out var legacyEndpoint);
            var cfg = Settings.Search.Value;
            string key = OwnKeys.For(KeyFile("search.key"), SearchProviders.UrlOf(cfg), out string other);
            return SearchProviders.Target(cfg, key, legacyKey, legacyEndpoint, other);
        }

        /// <summary>替他搜一次，返回和 search_web 一样的文字（<see cref="ErrandModule"/> 查没听过的网站用）。free：不管选了哪家，都用免费的网页搜索。</summary>
        internal System.Threading.Tasks.Task<string> SearchWebAsync(string query, System.Threading.CancellationToken ct, bool free = false) =>
            new SearchWebTool(_web, free ? () => new SearchTarget() : SearchTarget).ExecuteAsync(System.Text.Json.JsonSerializer.SerializeToElement(new { query }), ct);

        /// <summary>打开一个外网网页，返回和 read_webpage 一样的文字（局域网的照样不开）。</summary>
        internal System.Threading.Tasks.Task<string> ReadPageAsync(string url, System.Threading.CancellationToken ct) =>
            new ReadWebpageTool(_page).ExecuteAsync(System.Text.Json.JsonSerializer.SerializeToElement(new { url }), ct);

        internal static string VPetRoot()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule?.FileName;
                if (exe != null) return Path.GetDirectoryName(exe);
            }
            catch { }
            return AppContext.BaseDirectory;
        }

        /// <summary>
        /// 工作区：要他自己往里放、或者自己去翻的文件——书架、画画的参考图和仓库、截图、发言蒸馏本、存档保护的快照。
        /// 放在数据目录的 workspace\（更新、重装 mod 时 mod 文件夹会被整个换掉，放那里会丢；从创意工坊装的 mod 也不在 VPet\mod 下面）。
        /// 早先的版本放在 VPet\mod\LolisChat\workspace：东西只在那里的接着用，不搬他的东西；两边都有就用数据目录的。
        /// </summary>
        internal static string WorkspaceDir()
        {
            string old = Path.Combine(VPetRoot(), "mod", "LolisChat", "workspace");
            string d = DataDirRedirected ? Layout.WorkspaceDir : LolisChat.Kernel.Storage.DataLayout.PickWorkspace(old, Layout.WorkspaceDir);   // 测试用的数据目录：工作区也用新的
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }

        /// <summary>她的画放哪：设置「学画画 · 画作保存位置」，空 = 数据目录的 作品\画。画画、回忆册、晨间小报、熟练度、设置页都走这里。
        /// 12-26 以前默认放桌面的「萝莉斯的画」，那里还有的话一起读，不替他搬（设置里有个按钮）。</summary>
        internal static OutputFolders Paintings(PaintConfig c) => OutputFolders.Of(c?.OutputDir, DataDir, OutputFolders.Paintings, OnDesktop("萝莉斯的画"));

        /// <summary>研究笔记放哪：设置「研究 · 笔记保存位置」，空 = 数据目录的 作品\笔记（以前在桌面的「萝莉斯的笔记」）。</summary>
        internal static OutputFolders Notes(OutputsConfig c) => OutputFolders.Of(c?.OutputDir, DataDir, OutputFolders.Notes, OnDesktop("萝莉斯的笔记"));

        /// <summary>游记放哪：研究笔记文件夹里的「游记」（研究笔记只认文件夹里直接放着的，不会把游记算进去）。</summary>
        internal static OutputFolders TravelNotes(OutputsConfig c) => Notes(c).Sub(OutputFolders.Travel);
        internal static OutputFolders Recaps(OutputsConfig c) => Notes(c).Sub(OutputFolders.Recaps);

        /// <summary>记录里写着的画、笔记现在在哪（挪过地方也找得到）；没有了是 null。</summary>
        internal string FindOutput(string file) => Paintings(Settings?.Paint?.Value).Find(file) ?? Notes(Settings?.Outputs?.Value).Find(file);

        /// <summary>「打开作品文件夹」开哪：两样都在默认的地方就开外面那层，不然开画的。</summary>
        internal string WorksFolder()
        {
            string both = Path.Combine(DataDir, LolisChat.Kernel.Storage.DataLayout.Works), paint = Paintings(Settings?.Paint?.Value).Home, notes = Notes(Settings?.Outputs?.Value).Home;
            return Path.GetDirectoryName(paint) == both && Path.GetDirectoryName(notes) == both ? both : paint;
        }

        /// <summary>聊天模式下 read_file / list_directory / see_image 允许读的目录：工作目录、她的画与参考图、仓库、笔记（含游记、回顾）、书架、截图。不放开数据目录根和整个 workspace 根。</summary>
        internal IEnumerable<string> ChatReadRoots()
        {
            yield return WorkDir();
            var paint = Settings?.Paint?.Value;
            foreach (string dir in Paintings(paint).All) yield return dir;
            if (paint != null)
            {
                yield return PaintModule.RefDir(paint);
                yield return PaintModule.StockDir(paint);
            }
            foreach (string dir in Notes(Settings?.Outputs?.Value).All) yield return dir;
            string shelf = Settings?.Bookshelf?.Value?.Dir;
            yield return string.IsNullOrWhiteSpace(shelf) ? Path.Combine(WorkspaceDir(), "书架") : Environment.ExpandEnvironmentVariables(shelf.Trim());
            string shot = Settings?.Slash?.Value?.ScreenshotDir;
            yield return string.IsNullOrWhiteSpace(shot) ? Path.Combine(WorkspaceDir(), "screenshots") : Environment.ExpandEnvironmentVariables(shot.Trim());
        }

        /// <summary>以前的默认位置。测试用的数据目录不去碰桌面。</summary>
        private static string OnDesktop(string name) => DataDirRedirected ? null : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name);

        /// <summary>发言蒸馏本的位置：设置「feedback」节的 notebookPath，空就用 workspace\发言蒸馏本.md。</summary>
        internal string NotebookPath()
        {
            string p = Settings.Feedback.Value.NotebookPath;
            return string.IsNullOrWhiteSpace(p) ? Path.Combine(WorkspaceDir(), "发言蒸馏本.md") : Environment.ExpandEnvironmentVariables(p.Trim());
        }

        /// <summary>
        /// memory_patch.json：VPet 关着时没法安全改 memory.json（运行中的实例会拿内存里的版本覆盖），
        /// 所以把要改的写成补丁，启动加载完记忆后应用一次，然后改名 .applied。格式：[{"id":30,"tier":"archive","topic":"说话方式"}]
        /// </summary>
        private void ApplyMemoryPatch()
        {
            string p = Path.Combine(DataDir, "memory_patch.json");
            if (!File.Exists(p)) return;
            try
            {
                var (up, del) = Memory.ApplyPatch(File.ReadAllText(p, System.Text.Encoding.UTF8));
                File.Move(p, p + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".applied");
                Log.Write($"记忆补丁：改 {up} 条、删 {del} 条");
            }
            catch (Exception ex) { Log.Write("记忆失败：补丁没应用（文件留着，修好再重启）" + ex.Message); }
        }

        /// <summary>聊天归档目录：%APPDATA%\LolisChat\chat_archive（chat_yyyy-MM.* 聊天、work_yyyy-MM.* 工作台）。</summary>
        internal static string ArchiveDir => DataFile("chat_archive");
        internal ChatArchive ChatArchive { get; private set; }

        /// <summary>一段时间的聊天，裁进归档的也在里面（<see cref="Features.Dialogue.ChatArchive.Between"/>）。whole = 都读到了；这会儿有读不出来的是 false，会偏少。</summary>
        internal System.Collections.Generic.List<Msg> Chats(DateTime from, DateTime to, out bool whole)
        {
            bool read = History?.Unread == false;
            var list = (ChatArchive ?? new ChatArchive(ArchiveDir)).Between(History?.Messages ?? Array.Empty<Msg>(), from, to, out whole);
            whole &= read;
            return list;
        }

        /// <summary>他从 from 到 to（不含）说了几句。</summary>
        internal int Said(DateTime from, DateTime to) => ChatLog.Said(Chats(from, to, out _), from, to);

        private static bool ArchiveSafe(ChatArchive arc, System.Collections.Generic.IReadOnlyList<Msg> ms, string why)
        {
            try
            {
                int n = arc?.Append(ms) ?? 0;
                if (n > 0) Log.Write($"聊天归档（{why}）：{n} 条");
                return true;
            }
            catch (Exception ex) { Log.Write($"聊天归档（{why}）失败：" + ex.Message); return false; }
        }

        /// <summary>以前清空时留下的 history.before-reset-*.json：没归档过的导进归档一次，打 .archived 记号。备份文件本身不动。</summary>
        private void ImportResetBackups()
        {
            try
            {
                foreach (var f in System.Linq.Enumerable.OrderBy(Directory.GetFiles(DataDir, "history.before-reset-*.json"), x => x))
                {
                    if (File.Exists(f + ".archived")) continue;
                    var hs = new HistoryStore(f);
                    if (hs.LoadOrEmpty() is not (LolisChat.Kernel.ReadState.Ok or LolisChat.Kernel.ReadState.FromBackup)) continue;   // 没读到真内容不打「已归档」记号
                    if (ArchiveSafe(ChatArchive, hs.Messages, "导入 " + Path.GetFileName(f)))
                        File.WriteAllText(f + ".archived", DateTime.Now.ToString("s"));
                }
            }
            catch (Exception ex) { Log.Write("导入旧历史到归档失败：" + ex.Message); }
        }

        /// <summary>
        /// history_reset.flag（调试台「清空历史 确认」写的）：启动时清空聊天历史（先备份、先归档），连带挪走旧口吻的主动搭话开头 recent_openings.json。用完改名 .applied。
        /// </summary>
        private void ApplyHistoryReset()
        {
            string flag = Path.Combine(DataDir, "history_reset.flag");
            if (!File.Exists(flag)) return;
            if (History.Unread) { Log.Write("清空聊天历史：历史文件暂时读不到，这次先不清（标记留着，下次启动再清）"); return; }
            try
            {
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string src = DataFile("history.json");
                string bak = Path.Combine(DataDir, "history.before-reset-" + stamp + ".json");
                if (File.Exists(src)) File.Copy(src, bak, false);
                int n = History.Messages.Count;
                // 清空前先归档；备份文件打上"已归档"记号，免得 ImportResetBackups 再导一遍
                if (ArchiveSafe(ChatArchive, History.Messages, "清空") && File.Exists(bak)) File.WriteAllText(bak + ".archived", DateTime.Now.ToString("s"));
                History.Clear();
                History.Save();
                // 清空存上了就马上用掉标记：后面的收尾出错也不会让下次启动再清一遍（那时清掉的就是新聊的了）
                File.Move(flag, flag + "." + stamp + ".applied");
                Log.Write($"聊天历史已清空：{n} 条，备份 {Path.GetFileName(bak)}");
            }
            catch (Exception ex) { Log.Write("清空聊天历史失败（标记留着）：" + ex.Message); return; }
            try
            {
                string op = DataFile("recent_openings.json");
                if (File.Exists(op)) File.Move(op, op + ".before-reset-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
            }
            catch (Exception ex) { Log.Write("清空聊天历史：旧的搭话开头没挪走（不影响）：" + ex.Message); }
        }

        /// <summary>
        /// 账本：数据目录里的 usage\（按天一个 jsonl）。
        /// holidays.txt / cny_rate.txt 在数据目录（没有就用默认）；每次查询重读。
        /// </summary>
        internal LolisChat.Features.Abilities.UsageBook UsageBook()
        {
            var dates = new List<DateTime>();
            double rate = LolisChat.Features.Abilities.Pricing.DefaultCnyRate;
            try
            {
                string hp = DataFile("holidays.txt"), rp = DataFile("cny_rate.txt");
                if (File.Exists(hp)) dates = LolisChat.Features.Abilities.Pricing.ParseHolidays(File.ReadAllText(hp));
                if (File.Exists(rp)) rate = LolisChat.Features.Abilities.Pricing.ParseRate(File.ReadAllText(rp));
            }
            catch (Exception ex) { Log.Write("读节假日/汇率失败，用默认：" + ex.Message); }
            var models = Models();
            return new LolisChat.Features.Abilities.UsageBook(new[] { DataFile("usage") },
                new LolisChat.Features.Abilities.Pricing(dates, rate) { ProfileLookup = n => models.Find(n) });
        }
    }
}
