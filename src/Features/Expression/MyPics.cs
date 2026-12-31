#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Core;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 他自己加的表情：工作区「表情」文件夹里的图，和图库里解锁的一起给她挑、给他点。放进哪个小文件夹就是哪种心情，直接放在外面的算平时；
    /// 文件名就是图的名字。每次用时现看一遍文件夹，加了、删了不用重启。只读，不改他的图。
    /// </summary>
    public static class MyPics
    {
        /// <summary>工作区里那个文件夹的名字。</summary>
        public const string Folder = "表情";
        /// <summary>记图在哪（<see cref="ChatPic.Photo"/>）时写在前面，和图库里的分开。</summary>
        public const string Prefix = "我的表情/";
        /// <summary>最多认这么多张；一张最大多少字节。</summary>
        public const int Most = 500;
        public const long Heaviest = 20 * 1024 * 1024;

        /// <summary>第一次打开时替他建好的几个。</summary>
        public static readonly string[] Starters = { "平时", "开心", "害羞", "难过", "生气" };

        private static readonly string[] Kinds = { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff" };

        /// <summary>小文件夹 → 心情。后四个是工坊「萝莉斯学会发送表情包」的叫法：那边攒的整个拷过来就认得。</summary>
        private static readonly Dictionary<string, string> Moods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["平时"] = ChatPics.Plain, ["开心"] = "happy", ["害羞"] = "shy", ["难过"] = "sad", ["生气"] = "sulk",
            ["亲近"] = "love", ["得意"] = "proud", ["逗你"] = "tease", ["疑惑"] = "ask", ["惊讶"] = "wow", ["嫌弃"] = "no", ["没劲"] = "tired", ["睡觉"] = ChatPics.Sleep,
            ["HappyImage"] = "happy", ["NomalImage"] = ChatPics.Plain, ["PoorConditionImage"] = "sad", ["IllImage"] = "tired",
        };

        /// <summary>给她看的那句说明。</summary>
        private static readonly Dictionary<string, string> Uses = new Dictionary<string, string>
        {
            ["happy"] = "开心", ["shy"] = "害羞", ["sad"] = "难过", ["sulk"] = "生气", ["love"] = "亲近", ["proud"] = "得意", ["tease"] = "逗人", ["ask"] = "疑惑",
            ["wow"] = "惊讶", ["no"] = "嫌弃", ["tired"] = "没劲", [ChatPics.Sleep] = "睡觉",
        };

        /// <summary>这个小文件夹是哪种心情；不认得的名字算平时。</summary>
        public static string MoodOf(string folder) => Moods.TryGetValue(folder.Trim(), out var mood) ? mood : ChatPics.Plain;

        /// <summary>文件夹里的图：「开心/比耶.png」。只看外面一层和小文件夹里一层；读不了的当没有。</summary>
        public static List<string> Scan(string root)
        {
            var found = new List<string>();
            try
            {
                if (!Directory.Exists(root)) return found;
                void Look(string dir, string under) => found.AddRange(new DirectoryInfo(dir).EnumerateFiles()
                    .Where(f => Kinds.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) && !f.Name.StartsWith('.') && f.Length is > 0 and <= Heaviest).Select(f => under + f.Name));
                Look(root, "");
                foreach (var d in new DirectoryInfo(root).EnumerateDirectories()) Look(d.FullName, d.Name + "/");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("表情图：自己加的那个文件夹没读全 " + ex.Message); }
            return found.OrderBy(f => f, StringComparer.Ordinal).Take(Most).ToList();
        }

        /// <param name="files"><see cref="Scan"/> 出来的。</param>
        /// <param name="taken">别的图已经用了的名字：重了的在后面加个数。</param>
        public static List<ChatPic> Read(IEnumerable<string> files, IEnumerable<string> taken)
        {
            var names = new HashSet<string>(taken);
            var list = new List<ChatPic>();
            foreach (string file in files)
            {
                int cut = file.LastIndexOf('/');
                string mood = cut < 0 ? ChatPics.Plain : MoodOf(file.Substring(0, cut));
                string? feel = Uses.GetValueOrDefault(mood);
                string plain = Clean(Path.GetFileNameWithoutExtension(file.Substring(cut + 1))) is { Length: > 0 } clean ? clean : feel ?? "表情", name = plain;
                for (int n = 2; !names.Add(name); n++) name = Short(plain, NameMost - n.ToString(Num.Culture).Length) + n.ToString(Num.Culture);
                list.Add(new ChatPic(name, "自己加的图" + (feel == null ? "" : "，" + feel + "时用"), mood, Array.Empty<string>(), null, null, Prefix + file) { Mine = true });
            }
            return list;
        }

        /// <summary>是他自己加的那种就给文件夹里的相对路径；图库里的是 null。</summary>
        public static string? FileOf(string photo) => photo.StartsWith(Prefix, StringComparison.Ordinal) ? photo.Substring(Prefix.Length) : null;

        private const int NameMost = 12;

        /// <summary>文件名里认不回来的字去掉（见 <see cref="ChatPics.GoodName"/>），看不见的、只剩半个的也去掉。</summary>
        private static string Clean(string name) => Short(Txt.OneLine(string.Concat(name.EnumerateRunes().Where(r => r != Rune.ReplacementChar && Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format)
            && !(r.IsBmp && ChatPics.BadInName.Contains((char)r.Value))))), NameMost);

        private static string Short(string text, int most)
        {
            if (text.Length <= most) return text;
            return text.Substring(0, char.IsHighSurrogate(text[most - 1]) ? most - 1 : most).Trim();   // 别把一个表情符号劈成两半
        }
    }
}
