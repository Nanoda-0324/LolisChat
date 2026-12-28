using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LolisChat.ActionTester
{
    /// <summary>「哪里不顺」的记录：小程序旁边的 动作测试记录.txt，一行一个「动作：哪里不顺」，可以直接打开看和改。</summary>
    internal static class Notes
    {
        public static readonly string PathName = Path.Combine(AppContext.BaseDirectory, "动作测试记录.txt");

        public static Dictionary<string, string> Load()
        {
            var notes = new Dictionary<string, string>();
            if (!File.Exists(PathName)) return notes;
            foreach (string line in File.ReadAllLines(PathName, Encoding.UTF8))
            {
                int at = line.IndexOf('：');
                if (at > 0) notes[line[..at].Trim()] = line[(at + 1)..].Trim();
            }
            return notes;
        }

        public static void Save(IReadOnlyDictionary<string, string> notes) =>
            File.WriteAllLines(PathName, notes.Where(n => n.Value.Length > 0).Select(n => $"{n.Key}：{n.Value.ReplaceLineEndings(" ")}"), new UTF8Encoding(true));
    }
}
