using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

/// <summary>逐字节比两次抓到的请求体；不一样时说出第一处在哪个字段、前后各是什么。</summary>
internal static class Diff
{
    /// <summary>got\基线 和 got\其余每个比。名字前面有 ! 的应该不一样。返回 0 = 该一样的都一样、该不一样的都不一样。</summary>
    public static int Run(string root, string baseline, string[] others)
    {
        int bad = 0;
        foreach (string arg in others)
        {
            bool control = arg.StartsWith('!');
            string name = arg.TrimStart('!');
            int same = 0, differ = 0;
            var files = Files(root, baseline).Union(Files(root, name)).OrderBy(f => f, StringComparer.Ordinal).ToList();
            var notes = new StringBuilder();
            foreach (string f in files)
            {
                string a = Read(root, baseline, f), b = Read(root, name, f);
                if (a != null && a == b) { same++; continue; }
                differ++;
                notes.AppendLine("    " + f + "：" + (a == null || b == null ? "只有一边有" : First(a, b)));
            }
            bool ok = files.Count > 0 && (control ? differ > 0 : differ == 0);
            if (!ok) bad++;
            Console.WriteLine($"{(ok ? "通过" : "不对")}  {name}：{same} 个一字不差，{differ} 个不一样" + (control ? "（本来就该不一样）" : ""));
            Console.Write(notes);
        }
        return bad == 0 ? 0 : 1;
    }

    /// <summary>
    /// 只聊天的那几个请求（聊天、旁路；工作台的不算）里，收起来的工具连名字都不该出现。
    /// 收起来的 = 开着时有、关着时没有的，一个不多一个不少（按需挂载时请求里本来就不全，只查名字）。
    /// </summary>
    public static int Pure(string root, string off, string on)
    {
        var away = File.ReadAllLines(Path.Combine(root, "got", off, "收起来的.txt"));
        var chats = Files(root, off).Where(f => !f.Contains("工作台")).ToList();
        var leaks = chats.SelectMany(f => away.Where(n => Read(root, off, f).Contains(n)).Select(n => f + " 里有 " + n)).ToList();
        string[] offTools = Tools(root, off), onTools = Tools(root, on);
        bool lean = onTools.Contains("more_tools"), whole = lean || onTools.Except(offTools).ToHashSet().SetEquals(away) && !offTools.Except(onTools).Any();
        bool ok = away.Length > 0 && chats.Count > 0 && leaks.Count == 0 && whole;
        Console.WriteLine($"{(ok ? "通过" : "不对")}  {off}：{chats.Count} 个聊天和旁路请求里没有收起来的 {away.Length} 个工具");
        Console.WriteLine($"    关着给她的（{offTools.Length}）：{string.Join("、", offTools)}\n    收起来的（{away.Length}）：{string.Join("、", away)}");
        foreach (string l in leaks) Console.WriteLine("    " + l);
        if (!whole) Console.WriteLine("    对不上：开着多出来的是 " + string.Join("、", onTools.Except(offTools)));
        return ok ? 0 : 1;
    }

    private static string[] Tools(string root, string run)
    {
        using var doc = JsonDocument.Parse(Read(root, run, Files(root, run).First(f => f.Contains("聊天"))));
        return doc.RootElement.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString()).ToArray();
    }

    private static string[] Files(string root, string run)
    {
        string dir = Path.Combine(root, "got", run);
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Path.GetFileName).ToArray() : Array.Empty<string>();
    }

    /// <summary>每次跑用自己的工作文件夹，工具说明里会写到它的路径：换成同一个记号再比，别的一个字都不动。</summary>
    private static string Read(string root, string run, string file)
    {
        string p = Path.Combine(root, "got", run, file);
        if (!File.Exists(p)) return null;
        string dir = Path.GetFullPath(Path.Combine(root, "run", run));
        return File.ReadAllText(p).Replace(JsonSerializer.Serialize(dir).Trim('"'), "<工作文件夹>");
    }

    /// <summary>第一处不一样：第几个字、在哪个字段里、两边各是什么。</summary>
    private static string First(string a, string b)
    {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        int esc = a.LastIndexOf("\\u", i, Math.Min(6, i), StringComparison.Ordinal);
        int from = esc >= 0 ? esc : i;   // 别从 \uXXXX 中间切开
        string Around(string s) { string before = Unescape(s.Substring(0, from)), after = Unescape(s.Substring(from, Math.Min(240, s.Length - from))); return before.Substring(Math.Max(0, before.Length - 14)) + after.Substring(0, Math.Min(26, after.Length)); }
        return $"第 {i} 个字起，字段 {Field(b, i)}\n      旧：…{Around(a)}…\n      新：…{Around(b)}…";
    }

    /// <summary>读到第 at 个字时，JSON 走到了哪个字段。</summary>
    private static string Field(string json, int at)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        long stop = Encoding.UTF8.GetByteCount(json.AsSpan(0, Math.Min(at, json.Length)));
        var r = new Utf8JsonReader(bytes);
        var path = new System.Collections.Generic.List<(string name, int index)>();
        string prop = null, where = "";
        while (r.Read() && r.TokenStartIndex <= stop)
        {
            switch (r.TokenType)
            {
                case JsonTokenType.PropertyName: prop = r.GetString(); break;
                case JsonTokenType.StartArray: path.Add((prop, -1)); prop = null; break;
                case JsonTokenType.StartObject:
                    if (path.Count > 0 && path[^1].index >= -1 && prop == null) path[^1] = (path[^1].name, path[^1].index + 1);
                    path.Add((prop, int.MinValue)); prop = null; break;
                case JsonTokenType.EndArray: case JsonTokenType.EndObject: path.RemoveAt(path.Count - 1); prop = null; break;
            }
            where = string.Concat(path.Select(p => (p.name == null ? "" : "." + p.name) + (p.index >= 0 ? $"[{p.index}]" : ""))) + (prop == null ? "" : "." + prop);
        }
        return where.TrimStart('.');
    }

    private static string Unescape(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\\u([0-9a-fA-F]{4})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
}
