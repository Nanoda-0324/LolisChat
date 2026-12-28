#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LolisChat.Features.Abilities
{
    /// <summary>命令是给谁执行的：转义、引号、分隔符各不一样。Any = 说不准（外来工具的参数），两种都看一遍。</summary>
    public enum CommandShell { Cmd, PowerShell, Sh, Any }

    /// <summary>命令里的一个词。Quoted = 整个词都在引号里（一般只是给别的程序的字）。</summary>
    internal sealed record CommandWord(string Text, bool Quoted, int Start, int End)
    {
        public string Low { get; } = Text.ToLowerInvariant();
    }

    /// <summary>管道里的一段。Group 相同 = 同一条语句；Piped = 前面有东西送进来；Called = PowerShell 的 &amp; 或 . 调用。</summary>
    internal sealed class CommandSegment
    {
        public List<CommandWord> Words { get; } = new List<CommandWord>();
        public int Group { get; init; }
        public bool Piped { get; init; }
        public bool Called { get; set; }
        /// <summary>要执行的是括号里算出来的东西：&amp; (…)、sh 里的 $(…) 参数。</summary>
        public bool Computed { get; set; }
    }

    /// <summary>
    /// 把一条命令按它的 shell 拆开，换行、转义先还原（PowerShell 的反引号、cmd 的 ^、sh 的反斜杠）：
    /// Re`move-Item、r^d 这种写法拆出来就是原来那个词。只管拆，危不危险由 <see cref="CommandCheck"/> 判断。
    /// </summary>
    internal sealed class CommandText
    {
        public string Source { get; }
        public List<CommandSegment> Segments { get; } = new List<CommandSegment>();
        /// <summary>双引号里会被执行的那几段：$(…)、sh 的反引号。</summary>
        public List<string> Subs { get; } = new List<string>();
        /// <summary>引号没配上对。</summary>
        public bool Unbalanced { get; private set; }
        /// <summary>还原以后、去掉普通参数（引号里的字）的小写原文，给按片段找的规则用。</summary>
        public string Plain { get; private set; } = "";

        private readonly CommandShell _shell;
        private readonly StringBuilder _word = new StringBuilder(), _plain = new StringBuilder();
        private readonly Stack<(CommandSegment seg, int group)> _outer = new Stack<(CommandSegment, int)>();
        private CommandSegment _seg;
        private int _group, _groups, _wordStart = -1;
        private bool _bare, _quoted, _tick;

        private bool Ps => _shell == CommandShell.PowerShell;
        private bool Sh => _shell == CommandShell.Sh;
        private bool Cmd => _shell == CommandShell.Cmd;

        public static CommandText Read(string? command, CommandShell shell) => new CommandText(command ?? "", shell == CommandShell.Any ? CommandShell.PowerShell : shell);

        private CommandText(string s, CommandShell shell)
        {
            _shell = shell;
            Source = s = (shell == CommandShell.PowerShell ? SmartMarks(s) : s).Replace("\r\n", "\n");
            _seg = Open(false);
            for (int i = 0; i < s.Length; i++) i = Step(s, i);
            EndWord(s.Length);
            Segments.RemoveAll(x => x.Words.Count == 0 && !x.Computed);
            Plain = _plain.ToString().ToLowerInvariant();
        }

        /// <summary>PowerShell 把弯引号当引号、长短横线当减号。</summary>
        private static string SmartMarks(string s)
        {
            var sb = new StringBuilder(s);
            foreach (char c in "“”„") sb.Replace(c, '"');
            foreach (char c in "‘’‚‛") sb.Replace(c, '\'');
            foreach (char c in "–—―") sb.Replace(c, '-');
            return sb.ToString();
        }

        /// <summary>读第 i 个字符起的一个记号，返回它最后一个字符的位置。</summary>
        private int Step(string s, int i)
        {
            char c = s[i];
            char next = i + 1 < s.Length ? s[i + 1] : '\0';
            if ((Ps && c == '`') || (Cmd && c == '^') || (Sh && c == '\\'))
            {
                if (next == '\n') { if (Ps) EndWord(i); return i + 1; }   // 续行
                if (next != '\0') Put(next, i);
                return i + 1;
            }
            if (Ps && c == '@' && (next == '\'' || next == '"') && _wordStart < 0) return HereString(s, i, next);
            if (c == '"' || (c == '\'' && !Cmd)) return Quote(s, i, c);
            if (Sh && c == '`') { if (_tick) Pop(i); else Push(i, computed: true); _tick = !_tick; return i; }
            if (c == '$' && next == '{') { int end = s.IndexOf('}', i); if (end > 0) { for (int k = i; k <= end; k++) Put(s[k], i); return end; } }
            switch (c)
            {
                case ' ': case '\t': EndWord(i); return i;
                case ',': case ';' when Cmd: if (Cmd) { EndWord(i); return i; } break;   // cmd 里逗号、分号和空格一样
                case '\n':
                    EndWord(i);
                    if (_seg.Words.Count > 0 || !_seg.Piped) NewGroup();   // 行尾是 | 的，下一行接着算
                    return i;
                case ';': EndWord(i); NewGroup(); return i;
                case '|':
                    EndWord(i);
                    if (next == '|') { NewGroup(); return i + 1; }
                    _plain.Append(" | "); _seg = Open(true);
                    return i;
                case '&':
                    EndWord(i);
                    if (next == '&') { NewGroup(); return i + 1; }
                    if (Ps && _seg.Words.Count == 0) { _seg.Called = true; return i; }
                    NewGroup();
                    return i;
                case '>': case '<':
                    EndWord(i);
                    Word(c.ToString(), false, i, i + 1);
                    while (i + 1 < s.Length && s[i + 1] == c) i++;
                    if (i + 1 < s.Length && s[i + 1] == '&') { i++; while (i + 1 < s.Length && (char.IsDigit(s[i + 1]) || s[i + 1] == '-')) i++; }   // 2>&1 里的 & 不是分隔
                    return i;
                case '(': case '{': Push(i, computed: c == '('); return i;
                case ')': case '}': Pop(i); return i;
                case '=' when Ps && _wordStart >= 0 && _word.Length > 0 && _word[0] == '$':
                    EndWord(i); Word("=", false, i, i + 1); return i;
            }
            Put(c, i);
            return i;
        }

        private int Quote(string s, int i, char q)
        {
            if (_wordStart < 0) _wordStart = i;
            _quoted = true;
            int k = i + 1;
            var inner = new StringBuilder();
            for (; k < s.Length; k++)
            {
                char c = s[k];
                if (c == q)
                {
                    if (!Ps || k + 1 >= s.Length || s[k + 1] != q) break;
                    k++;   // PowerShell 里两个引号 = 一个引号字
                }
                else if (q == '"' && ((Ps && c == '`') || (Sh && c == '\\')) && k + 1 < s.Length) c = s[++k];
                inner.Append(c);
            }
            if (k >= s.Length) Unbalanced = true;
            _word.Append(inner);
            if (q == '"' && !Cmd) FindSubs(inner.ToString());
            return Math.Min(k, s.Length - 1);
        }

        /// <summary>@' … '@：一整段文字。</summary>
        private int HereString(string s, int i, char q)
        {
            int end = s.IndexOf("\n" + q + "@", i + 2, StringComparison.Ordinal);
            if (end < 0) { Unbalanced = true; end = s.Length; }
            string body = s.Substring(i + 2, end - i - 2);
            _wordStart = i; _quoted = true; _word.Append(body);
            if (q == '"') FindSubs(body);
            return Math.Min(end + 2, s.Length - 1);
        }

        private void FindSubs(string t)
        {
            for (int i = t.IndexOf("$(", StringComparison.Ordinal); i >= 0; i = t.IndexOf("$(", i, StringComparison.Ordinal))
            {
                int depth = 0, k = i + 1;
                for (; k < t.Length; k++) { if (t[k] == '(') depth++; else if (t[k] == ')' && --depth == 0) break; }
                Subs.Add(t.Substring(i + 2, Math.Max(0, Math.Min(k, t.Length) - i - 2)));
                i = Math.Min(k, t.Length - 1) + 1;
                if (i >= t.Length) break;
            }
            if (Sh && t.Split('`') is { Length: > 2 } parts) for (int k = 1; k < parts.Length; k += 2) Subs.Add(parts[k]);
        }

        private void Put(char c, int at) { if (_wordStart < 0) _wordStart = at; _bare = true; _word.Append(c); }

        private void EndWord(int at)
        {
            if (_wordStart >= 0) Word(_word.ToString(), _quoted && !_bare, _wordStart, at);
            _word.Clear(); _wordStart = -1; _bare = _quoted = false;
        }

        private void Word(string text, bool quoted, int start, int end)
        {
            // 排在最前面的引号是要运行的程序，不是普通参数
            _plain.Append(quoted && _seg.Words.Count > 0 ? "\"\"" : text).Append(' ');
            _seg.Words.Add(new CommandWord(text, quoted, start, end));
        }

        private CommandSegment Open(bool piped)
        {
            var seg = new CommandSegment { Group = _group, Piped = piped };
            Segments.Add(seg);
            return seg;
        }

        private void NewGroup() { _group = ++_groups; _plain.Append("& "); _seg = Open(false); }

        /// <summary>进括号：里面是另一条语句，出来以后接着外面那条。</summary>
        private void Push(int at, bool computed)
        {
            bool head = _seg.Words.Count == 0 && _wordStart < 0 && _seg.Called, sub = Sh && _seg.Words.Count == 0 && (_word.ToString() == "$" || Source[at] == '`');
            EndWord(at);
            if (_plain.Length > 0 && _plain[^1] == ' ' && at > 0 && !char.IsWhiteSpace(Source[at - 1])) _plain.Length--;
            _plain.Append(Source[at]);
            if (computed && (head || sub)) _seg.Computed = true;
            _outer.Push((_seg, _group));
            _seg = Open(false);
        }

        private void Pop(int at)
        {
            EndWord(at);
            _plain.Append(") ");
            if (_outer.Count > 0) (_seg, _group) = _outer.Pop();
        }
    }
}
