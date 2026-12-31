#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Calendar;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>读进来的一个包：Pack 是 null 就是整个没读成，Why 说为什么；Dir 是它的 lolischat 文件夹。</summary>
    internal sealed record PackSeen(string From, LookPack? Pack, List<string> Why, string Dir);

    /// <summary>
    /// 内容包：样子、日子、资料，全是数据（规矩在 <see cref="LookPacks"/>）。自带的那份在我们自己的 mod 文件夹里，写法一样；
    /// 别的 mod 在自己文件夹里放一个 lolischat\pack.json，VPet 里开着它就认。读好了交给目录（<see cref="Looks"/>、<see cref="Wardrobe"/>）、特殊日子和知识库。
    /// 哪一件写错了只跳过那一件，记进日志；调试命令「内容包」重新读一遍、把问题列出来，不用重启。
    /// </summary>
    internal sealed class PackModule : ILolisModule
    {
        /// <summary>放在 mod 文件夹里的哪儿。</summary>
        public const string Folder = "lolischat", FileName = "pack.json";
        private const string ShelfPrefix = "pack:";
        private const long MaxJsonBytes = 512 * 1024;
        private const int MaxPacks = 30;

        private readonly object _sync = new object();
        private LolisChatPlugin _host = null!;

        public string Name => "内容包";

        /// <summary>读到的几个包，自带的在最前。</summary>
        public IReadOnlyList<PackSeen> Seen { get; private set; } = Array.Empty<PackSeen>();

        /// <summary>自带的那份没读成是为什么；好好的是 null。</summary>
        public string? Trouble => Seen.FirstOrDefault() is { Pack: null } own ? own.Why.FirstOrDefault() : null;

        /// <summary>重新读过了。哪个线程都可能。</summary>
        public event Action? Changed;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.Packs = this;
            Read();
            host.Kernel?.Console.Register("内容包", "内容包：重新读一遍（自己做包时改完不用重启），列出每个包有几件、哪件没用上", _ => { Read(); Changed?.Invoke(); return Report(); });
        }

        /// <summary>给他看的几行：每个包几件、哪里不对。</summary>
        public string Report() => string.Join("\n", Seen.Select(p =>
            (p.Pack is { } k ? $"「{k.Name}」{(k.Author.Length > 0 ? " · " + k.Author : "")}：{Count(p)}" : $"{p.From}：无法读取") + string.Concat(p.Why.Select(w => "\n  " + w))));

        /// <summary>每个包放画的文件夹（<see cref="PaintStock"/>），没有的不列。</summary>
        public IReadOnlyList<(string id, string dir)> PaintingDirs() =>
            Seen.Where(p => p.Pack != null).Select(p => (p.Pack!.Id, Path.Combine(p.Dir, PaintStock.PackFolder))).Where(p => Directory.Exists(p.Item2)).ToList();

        public static string Count(PackSeen seen)
        {
            var parts = new List<string>();
            if (seen.Pack is not { } k) return "无法读取";
            if (k.Looks.Count > 0) parts.Add($"{k.Looks.Count} 件装扮");
            if (k.Days.Count > 0) parts.Add($"{k.Days.Count} 个日子（她那天会来祝贺）");
            if (k.Knowledge.Count > 0) parts.Add($"{k.Knowledge.Count} 份资料（聊到时她会查阅）");
            if (PaintLogic.ImageFiles(Path.Combine(seen.Dir, PaintStock.PackFolder)).Count is > 0 and int n) parts.Add($"{n} 张画（她的预设仓库）");
            return parts.Count == 0 ? "空的" : string.Join("、", parts);
        }

        // ---------------- 读 ----------------

        /// <summary>包放在哪儿：里面的文件多大、内容是什么。</summary>
        private sealed record Shelf(string From, string Dir, Func<string, long?> Size, Func<string, byte[]> Bytes);

        private void Read()
        {
            lock (_sync)
            {
                var seen = new List<PackSeen>();
                var looks = new List<LookItem>();
                var art = new Dictionary<(string pack, string file), Art>();
                var days = new List<SpecialDay>();
                var shelves = new HashSet<string>(StringComparer.Ordinal);
                foreach (var shelf in Others().Prepend(Own()).Take(MaxPacks))
                {
                    bool ours = seen.Count == 0;
                    var why = new List<string>();
                    LookPack? pack = null;
                    try
                    {
                        if (shelf.Size(FileName) > MaxJsonBytes) throw new FormatException($"{FileName} 太大，最多 {MaxJsonBytes / 1024} KB");
                        pack = LookPacks.Read(Words(shelf.Bytes(FileName)), new PackWorld(shelf.Size, Known), ours);
                        if (seen.Any(p => p.Pack?.Id == pack.Id)) throw new FormatException($"id「{pack.Id}」和前面的内容包重复，整个包没有加载");
                        why.AddRange(pack.Problems);
                        looks.AddRange(pack.Looks.Where(l => Draw(l, shelf, art, why)));
                        days.AddRange(pack.Days.Select(d => new SpecialDay(d.Id, d.Name!, d.On!, d.Hint) { From = pack.Name }));
                        foreach (string file in pack.Knowledge) Learn(pack.Id, file, shelf, shelves, why);
                    }
                    catch (Exception ex) { pack = null; why.Add(ex is FormatException ? ex.Message : "无法读取：" + ex.Message); }
                    seen.Add(new PackSeen(shelf.From, pack, why, shelf.Dir));
                }

                Wardrobe.Load(looks, (l, file) => art[(l.Pack, file)]);
                Looks.Load(looks);
                SpecialDays.Load(days);
                _host.Knowledge.Keep(ShelfPrefix, shelves);
                Seen = seen;
                Log.Write("内容包：" + Report().Replace("\n", "；"));
            }
        }

        private static string Words(byte[] bytes)
        {
            try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { throw new FormatException("请保存为 UTF-8 编码（用记事本「另存为」，编码选 UTF-8）"); }
        }

        private static bool Known(string day) => day == SpecialDays.Birthday || SpecialDays.Table.Any(d => d.Id == day);

        /// <summary>这一件的图都读出来；有一张读不成，这件就不要了。</summary>
        private static bool Draw(LookItem look, Shelf shelf, Dictionary<(string, string), Art> art, List<string> why)
        {
            foreach (string file in look.Files)
            {
                if (art.ContainsKey((look.Pack, file))) continue;
                try { art[(look.Pack, file)] = SvgArt.Read(file, shelf.Bytes(file)); }
                catch (Exception ex) { why.Add($"「{look.Name}」没有生效：{file} {(ex is FormatException ? ex.Message : "无法读取，" + ex.Message)}"); return false; }
            }
            return true;
        }

        private void Learn(string pack, string file, Shelf shelf, HashSet<string> shelves, List<string> why)
        {
            try
            {
                string source = ShelfPrefix + pack + "/" + file;
                _host.Knowledge.SetText(source, Path.GetFileNameWithoutExtension(file), Words(shelf.Bytes(file)));
                shelves.Add(source);
            }
            catch (Exception ex) { why.Add($"资料「{file}」没有生效：{ex.Message}"); }
        }

        // ---------------- 从哪儿读 ----------------

        /// <summary>
        /// 自带的那份在 LolisChat 自己的 mod 文件夹里，和别人的一样是普通文件。不编进 dll：VPet 的代码插件检测不认得 svg 这类资源，会让整个 mod 不加载。
        /// </summary>
        private static Shelf Own()
        {
            string? dir = Path.GetDirectoryName(LolisChatPlugin.PluginDir);
            return dir != null && File.Exists(Path.Combine(dir, Folder, FileName)) ? At("自带的", dir) : new Shelf("自带的", "", _ => null, _ => throw new FormatException($"模组文件夹里缺少 {Folder}\\{FileName}，自带的气泡、特效和皮肤都无法使用，请重新安装 LolisChat"));
        }

        /// <summary>VPet 里开着的 mod，文件夹里放了内容包的。按文件夹名排，每次先后都一样。</summary>
        private IEnumerable<Shelf> Others()
        {
            var dirs = new List<DirectoryInfo>();
            string? own = Path.GetDirectoryName(LolisChatPlugin.PluginDir);
            try
            {
                foreach (var m in _host.MW.OnModInfo ?? Enumerable.Empty<IModInfo>())
                    if (m?.Path is { } dir && File.Exists(Path.Combine(dir.FullName, Folder, FileName)) && !string.Equals(dir.FullName.TrimEnd('\\'), own, StringComparison.OrdinalIgnoreCase)) dirs.Add(dir);
            }
            catch (Exception ex) { Log.Write("内容包：读不到开着的 mod 清单 " + ex.Message); }
            return dirs.OrderBy(d => d.Name, StringComparer.Ordinal).Select(d => At($"模组「{d.Name}」", d.FullName)).ToList();
        }

        private static Shelf At(string from, string mod)
        {
            string root = Path.GetFullPath(Path.Combine(mod, Folder)) + Path.DirectorySeparatorChar;
            // LookPacks 已经只放行文件夹里面的相对路径，这里再对一遍
            string Full(string file) => Path.GetFullPath(Path.Combine(root, file)) is var full && full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : throw new FormatException($"「{file}」不在内容包的文件夹里");
            return new Shelf(from, root, file => new FileInfo(Full(file)) is { Exists: true } f ? f.Length : null, file => File.ReadAllBytes(Full(file)));
        }

        public void Dispose() { }
    }
}
