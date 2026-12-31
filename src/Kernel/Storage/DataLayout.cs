#nullable enable
using System;
using System.IO;
using System.Text.Json;

namespace LolisChat.Kernel.Storage
{
    /// <summary>
    /// 数据目录（%APPDATA%\LolisChat）的 2.0 布局。各功能要存东西，从这里拿路径，不要自己拼。
    ///
    /// <code>
    /// settings.json   所有功能设置（一个文件分几节）
    /// layout.json     布局版本号、什么时候从旧布局搬过来的
    /// persona\        人设、手写核心记忆、各种提示词
    /// connections\    模型档案、绘画接口、MCP、密钥（keys\，Windows 数据保护加密）
    /// state\          运行状态（心气、委托、作画进度、展台队列、预算计数……）
    /// journal\        事件簿，一个月一个 yyyy-MM.jsonl
    /// chats\          聊天历史、工作台历史、归档
    /// memory\         记忆、日记
    /// logs\           运行日志、开口日志、账本（usage\）
    /// backups\        迁移和大改前的自动备份
    /// workspace\      他自己往里放、自己去翻的文件（书架、画画的参考图和仓库、截图……）；不进自动备份
    /// </code>
    /// </summary>
    public sealed class DataLayout
    {
        public const int CurrentVersion = 2;

        public DataLayout(string root) { Root = root; }

        public string Root { get; }
        public string SettingsFile => Path.Combine(Root, "settings.json");
        public string VersionFile => Path.Combine(Root, "layout.json");
        public string PersonaDir => Path.Combine(Root, "persona");
        public string PromptsDir => Path.Combine(PersonaDir, "prompts");
        public string ConnectionsDir => Path.Combine(Root, "connections");
        public string KeysDir => Path.Combine(ConnectionsDir, "keys");
        public string StateDir => Path.Combine(Root, "state");
        public string JournalDir => Path.Combine(Root, "journal");
        public string ChatsDir => Path.Combine(Root, "chats");
        public string MemoryDir => Path.Combine(Root, "memory");
        public string LogsDir => Path.Combine(Root, "logs");
        public string BackupsDir => Path.Combine(Root, "backups");
        /// <summary>工作区（用到时才建）。早先的版本放在 VPet\mod\LolisChat\workspace，见 <see cref="PickWorkspace"/>。</summary>
        public string WorkspaceDir => Path.Combine(Root, "workspace");

        /// <summary>
        /// 新旧两个工作区用哪个：数据目录里的有东西就用它，只有旧的里面有东西才接着用旧的。
        /// 搬走以后旧文件夹又冒出来（搬的时候 VPet 还开着、别的工具建的），不能再跟过去：传创意工坊会把里面的存档快照一起传上去。
        /// </summary>
        public static string PickWorkspace(string old, string fresh) => HasAny(old) && !HasAny(fresh) ? old : fresh;

        private static bool HasAny(string dir)
        {
            try { return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).GetEnumerator().MoveNext(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }   // 暂时读不了，不等于没有
        }

        /// <summary>她的作品（画、笔记）默认放这里，见 Features/Life/OutputFolders。</summary>
        public const string Works = "作品";

        /// <summary>state 目录下的一个文件。</summary>
        public string State(string name) => Path.Combine(StateDir, name);

        private int? _version;

        /// <summary>
        /// 1.x 时代的文件名（persona.txt、history.json……）→ 现在该用的路径：布局还是 1.x 就在根目录；
        /// 已经搬到 2.0 就按 <see cref="LegacyLayout.Moves"/> 找新位置。表里没有的照旧在根目录。
        /// 各功能读写这些老文件都走这里，搬家时只改这一处。
        /// </summary>
        public string FileOf(string legacyName)
        {
            _version ??= DetectVersion();
            if (_version >= CurrentVersion && LegacyLayout.Moves.TryGetValue(legacyName, out var rel)) return Path.Combine(Root, rel);
            return Path.Combine(Root, legacyName);
        }

        /// <summary>搬家、回退以后：下次 <see cref="FileOf"/> 重新看一眼布局版本。</summary>
        public void ForgetVersion() => _version = null;

        public void EnsureDirectories()
        {
            foreach (var d in new[] { Root, PersonaDir, PromptsDir, ConnectionsDir, KeysDir, StateDir, JournalDir, ChatsDir, MemoryDir, LogsDir, BackupsDir })
                Directory.CreateDirectory(d);
        }

        /// <summary>
        /// 现在是哪一版布局：layout.json 写了就按它；没写但根目录有 1.x 的文件（config.json、history.json）就是 1；空目录是 0。
        /// </summary>
        public int DetectVersion()
        {
            try
            {
                string? text = AtomicFile.Read(VersionFile);
                if (text != null)
                {
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.TryGetProperty("version", out var v) && v.TryGetInt32(out int n)) return n;
                }
            }
            // 有 layout.json 就一定是 2.0 起的布局（只有 2.0 会写它）：暂时读不到、读不懂都按当前版本算，
            // 不能退回去猜成 1.x（那样会去根目录找文件，读成空的）
            catch (Exception) when (File.Exists(VersionFile)) { return CurrentVersion; }
            if (File.Exists(VersionFile)) return CurrentVersion;   // 有但没写版本号：同上
            if (File.Exists(Path.Combine(Root, "config.json")) || File.Exists(Path.Combine(Root, "history.json"))) return 1;
            return Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).GetEnumerator().MoveNext() ? 1 : 0;
        }

        /// <summary>写版本号（迁移完成时调）。</summary>
        public void MarkVersion(int version, DateTime at, string? note = null) =>
            AtomicFile.Write(VersionFile, JsonSerializer.Serialize(new { version, at, note }, KernelJson.State));

        /// <summary>测试用的数据目录：放在 mod 文件夹里（info.lps 旁边）的文件名。</summary>
        public const string RedirectFile = "data-dir.txt";

        /// <summary>
        /// 读 data-dir.txt：第一行有效内容是一个文件夹的完整路径（可以带 %环境变量%、两边的引号），# 开头是注释。
        /// 拿一份干净的数据试新装的流程（新手引导、默认设置），又不想动自己的数据时用；没有这个文件、写的不是完整路径，返回 null。
        /// </summary>
        public static string? ReadRedirect(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                foreach (var raw in File.ReadAllLines(file))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    string path = Environment.ExpandEnvironmentVariables(line.Trim('"'));
                    return Path.IsPathRooted(path) ? Path.GetFullPath(path) : null;
                }
            }
            catch { /* 读不了就当没有 */ }
            return null;
        }

        /// <summary>全新安装时 layout.json 里记的说明：一开始就是 2.0，没有 1.x 可退回。</summary>
        public const string FreshNote = "新装";

        /// <summary>
        /// 全新安装（数据目录还是空的）就直接用 2.0 布局：建好各个子目录、记下版本号。返回是不是新装。
        /// 启动时最先调，在任何东西往数据目录里写之前。
        /// </summary>
        public bool InitFresh(DateTime at)
        {
            if (DetectVersion() != 0) return false;
            EnsureDirectories();
            MarkVersion(CurrentVersion, at, FreshNote);
            ForgetVersion();
            return true;
        }

        /// <summary>layout.json 里记的说明（新装的是 <see cref="FreshNote"/>，迁移来的是空的）；没有这个文件是 null。</summary>
        public string? VersionNote()
        {
            try
            {
                string? text = AtomicFile.Read(VersionFile);
                if (text == null) return null;
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            }
            catch { return null; }
        }
    }
}
