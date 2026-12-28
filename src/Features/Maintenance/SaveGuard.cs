using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Maintenance
{
    /// <summary>一份候选存档：路径、等级、修改时间。</summary>
    public sealed class SaveCandidate
    {
        public string Path;
        public int Level;
        public DateTime Time;
    }

    /// <summary>自检的结论。</summary>
    public sealed class GuardVerdict
    {
        /// <summary>存档看起来是别人的（等级或编号低于水位），需要换回。</summary>
        public bool Foreign;
        /// <summary>不换时要写回的新水位（比旧的高才写）。</summary>
        public int NewBaseId, NewBaseLevel;
        public bool BaseChanged;
        public string Describe;
    }

    /// <summary>
    /// 存档自检和换档的纯逻辑（文件和 VPet 调用由插件层做）。
    ///
    /// 起因：切 Steam 账号时云同步会把别的账号的存档还原过来（那边 1 级、自己 147 级）。
    /// 判定看"水位"：见过的最高编号 / 最高等级，记在 vpet_save_guard 的 state.json（与 PowerShell 版共用）。
    /// 最新存档的等级或编号低于水位 → 判为别人的档，从自己的快照和 Saves_BKP 里挑等级最高的一份换回；
    /// 最好的那份也比水位低就不动（备份也被污染了，别乱写）。
    /// </summary>
    public static class SaveGuard
    {
        private static readonly Regex LevelRx = new Regex(@"Level#(\d+)", RegexOptions.Compiled);
        private static readonly Regex BaseIdRx = new Regex("\"baselineId\"\\s*:\\s*(-?\\d+)", RegexOptions.Compiled);
        private static readonly Regex BaseLevelRx = new Regex("\"baselineLevel\"\\s*:\\s*(-?\\d+)", RegexOptions.Compiled);

        /// <summary>Save_103.lps → 103。Saves_BKP 里的十六进制名字、认不出的都返回 0。</summary>
        public static int ParseId(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return 0;
            int us = fileName.LastIndexOf('_'), dot = fileName.LastIndexOf('.');
            if (us < 0 || dot <= us + 1) return 0;
            return int.TryParse(fileName.Substring(us + 1, dot - us - 1), out int id) ? id : 0;
        }

        /// <summary>存档文本里的等级（Level#147:），没有返回 -1。</summary>
        public static int ParseLevel(string saveText)
        {
            if (saveText == null) return -1;
            var m = LevelRx.Match(saveText);
            return m.Success && int.TryParse(m.Groups[1].Value, out int v) ? v : -1;
        }

        /// <summary>像不像一份存档：不太短，且有 birthday# 或 money#。</summary>
        public static bool LooksLikeSave(string text, long length)
        {
            if (length < 512 || string.IsNullOrWhiteSpace(text)) return false;
            return text.Contains("birthday#", StringComparison.Ordinal) || text.Contains("money#", StringComparison.Ordinal);
        }

        /// <summary>读存档文本：UTF-8 不行再试 GBK；不像存档返回 null。</summary>
        public static string ReadSaveText(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return null;
                string text;
                // 严格的 UTF-8：遇到不合法的字节直接抛（默认的会用替代字符糊过去，英文标记还在、中文已经坏了），再按 GBK 读
                try { text = File.ReadAllText(path, new UTF8Encoding(false, true)); }
                catch (DecoderFallbackException) { text = File.ReadAllText(path, CodePagesGbk()); }
                return LooksLikeSave(text, fi.Length) ? text : null;
            }
            catch { return null; }
        }

        private static Encoding CodePagesGbk()
        {
            try { return Encoding.GetEncoding(936); } catch { return Encoding.UTF8; }
        }

        public static void ParseState(string json, out int baseId, out int baseLevel)
        {
            baseId = -1; baseLevel = -1;
            if (string.IsNullOrEmpty(json)) return;
            var a = BaseIdRx.Match(json);
            if (a.Success) int.TryParse(a.Groups[1].Value, out baseId);
            var b = BaseLevelRx.Match(json);
            if (b.Success) int.TryParse(b.Groups[1].Value, out baseLevel);
        }

        /// <summary>state.json 的内容，字段与 PowerShell 版一致。</summary>
        public static string FormatState(int baseId, int baseLevel, int swappedFor, int pid, DateTime now)
        {
            return "{\n"
                + $"  \"baselineId\": {baseId},\n"
                + $"  \"baselineLevel\": {baseLevel},\n"
                + "  \"updatedAt\": \"" + now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\",\n"
                + "  \"note\": \"live-swap(auto)\",\n"
                + $"  \"liveSwapFor\": {swappedFor},\n"
                + $"  \"liveSwapForPid\": {pid}\n"
                + "}\n";
        }

        /// <summary>比较最新存档和水位。</summary>
        public static GuardVerdict Judge(int maxId, int curLevel, int baseId, int baseLevel)
        {
            bool levelDrop = curLevel >= 0 && baseLevel > 0 && curLevel < baseLevel;
            bool idDrop = baseId > 0 && maxId < baseId;
            if (levelDrop || idDrop)
                return new GuardVerdict
                {
                    Foreign = true,
                    Describe = "发现不是自己的档" + (levelDrop ? $"，等级 {curLevel} 低于 {baseLevel}" : "") + (idDrop ? $"，编号 {maxId} 低于 {baseId}" : ""),
                };
            int nid = Math.Max(baseId, maxId), nlv = Math.Max(baseLevel, curLevel);
            return new GuardVerdict
            {
                NewBaseId = nid, NewBaseLevel = nlv, BaseChanged = nid != baseId || nlv != baseLevel,
                Describe = $"正常（编号 {maxId}，等级 {curLevel}，水位 {baseId}/{baseLevel}）",
            };
        }

        /// <summary>挑恢复源：等级最高，同级取最新；最好的也低于水位就返回 null 并给原因。</summary>
        public static SaveCandidate PickBest(IEnumerable<SaveCandidate> cands, int baseLevel, out string why)
        {
            why = null;
            var best = (cands ?? Enumerable.Empty<SaveCandidate>()).Where(c => c != null && c.Level >= 0)
                .OrderByDescending(c => c.Level).ThenByDescending(c => c.Time).FirstOrDefault();
            if (best == null) { why = "找不到能用的恢复源"; return null; }
            if (baseLevel > 0 && best.Level < baseLevel)
            {
                why = $"最好的恢复源只有 {best.Level} 级（水位 {baseLevel}），不敢用它覆盖";
                return null;
            }
            return best;
        }

        /// <summary>
        /// 换档命令里的目标 → 存档路径。认：绝对路径、Saves\ 或 Saves_BKP\ 下的文件名、纯编号（Saves\Save_N.lps）。
        /// </summary>
        public static string ResolveSavePath(string gameRoot, string name)
        {
            try
            {
                name = FirstLine(name);
                if (string.IsNullOrEmpty(name)) return null;
                if (Path.IsPathRooted(name)) return File.Exists(name) ? name : null;
                foreach (string dir in new[] { "Saves", "Saves_BKP" })
                {
                    string p = Path.Combine(gameRoot, dir, name);
                    if (File.Exists(p)) return p;
                }
                if (name.All(char.IsDigit))
                {
                    string p = Path.Combine(gameRoot, "Saves", "Save_" + name + ".lps");
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return null;
        }

        /// <summary>Saves 和 Saves_BKP 里见过的最大编号。</summary>
        public static int MaxIdOnDisk(string gameRoot)
        {
            int max = 0;
            foreach (string dir in new[] { "Saves", "Saves_BKP" })
            {
                try
                {
                    string full = Path.Combine(gameRoot, dir);
                    if (!Directory.Exists(full)) continue;
                    foreach (string f in Directory.GetFiles(full, "Save_*.lps")) max = Math.Max(max, ParseId(Path.GetFileName(f)));
                }
                catch { }
            }
            return max;
        }

        public static string FirstLine(string s)
        {
            if (s == null) return null;
            s = s.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (s.Length == 0) return null;
            int i = s.IndexOf('\n');
            return (i < 0 ? s : s.Substring(0, i)).Trim();
        }
    }
}
