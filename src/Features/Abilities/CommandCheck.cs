#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Abilities
{
    public enum CommandKind { Plain, Unclear, Danger }

    /// <summary>看完一条命令的结论。What：危险的是哪一种、看不懂的是哪一处；Decoded：编过码的内容解开以后是什么。</summary>
    public readonly record struct CommandLook(CommandKind Kind, string What = "", string? Decoded = null)
    {
        public static readonly CommandLook Plain = new CommandLook(CommandKind.Plain);
        public override string ToString() => Kind switch { CommandKind.Danger => "危险：" + What.Trim(), CommandKind.Unclear => "无法判断会做什么：" + What, _ => "平常" };
    }

    /// <summary>
    /// 看一条命令是平常的、危险的，还是看不懂（猜不出它会做什么）。
    /// 按「动作 + 参数」看，不管先后；引号里的字当普通参数，除非前面是会执行它的（cmd /c、powershell -Command、bash -c……），那就进去再看一遍。
    /// 只是提醒，不是沙箱：拦不住所有写法。只删单个文件、普通 git 操作算平常。
    /// </summary>
    public static class CommandCheck
    {
        private const int MaxDepth = 5;

        /// <param name="rule">按片段找的规则（设置里的「需要确认的命令片段」）：给它还原过、去掉普通参数的小写命令，命中返回那一条。</param>
        public static CommandLook Look(string? command, CommandShell shell, Func<string, string?>? rule = null)
        {
            if (shell != CommandShell.Any) return new Walk(rule, strict: true).Read(command, shell, 0, false);
            var walk = new Walk(rule, strict: false);
            return Worse(walk.Read(command, CommandShell.PowerShell, 0, false), walk.Read(command, CommandShell.Cmd, 0, false));
        }

        private static CommandLook Worse(CommandLook a, CommandLook b) => b.Kind > a.Kind ? b : a;
        private static CommandLook Danger(string what) => new CommandLook(CommandKind.Danger, what);
        private static CommandLook Unclear(string what) => new CommandLook(CommandKind.Unclear, what);

        // ---------------- 名单 ----------------

        private static HashSet<string> Set(string words) => new HashSet<string>(words.Split(' '));
        private static readonly HashSet<string>
            Deleters = Set("remove-item ri rm rmdir rd del erase unlink"),
            Listers = Set("get-childitem gci dir ls find fd get-content gc type cat"),
            Loops = Set("for foreach foreach-object % while forfiles xargs"),
            Wipers = Set("format-volume clear-disk initialize-disk remove-partition rimraf shred sdelete sdelete64"),
            /// 这些程序自己的 rm 子命令（git rm、docker rm）不是删文件夹
            OwnRm = Set("git docker podman kubectl npm pnpm yarn"),
            Downloaders = Set("curl wget irm iwr invoke-restmethod invoke-webrequest start-bitstransfer"),
            Shells = Set("bash sh zsh dash ksh"),
            Coders = Set("python python3 py node ruby perl php deno bun"),
            Runners = Set("iex invoke-expression"),
            Aliasers = Set("set-alias new-alias sal nal doskey"),
            Wrappers = Set("sudo doas call env nohup time command exec xargs npx bunx do then else . start"),
            GitArg = Set("-c --git-dir --work-tree --namespace --super-prefix --config-env");

        /// <summary>改系统的命令：名字 → 参数里要出现什么（空 = 见到名字就算）→ 怎么跟他说。</summary>
        private static readonly (string name, Regex? args, string what)[] System =
        {
            ("reg", Rx(@"^(delete|add|import|restore|load|unload)$"), "修改注册表"),
            ("regedit", Rx(@"^/s$|\.reg$"), "修改注册表"),
            ("remove-itemproperty", null, "修改注册表"), ("rp", null, "修改注册表"),
            ("set-itemproperty", Rx(RegPath), "修改注册表"), ("sp", Rx(RegPath), "修改注册表"), ("new-itemproperty", Rx(RegPath), "修改注册表"),
            ("remove-item", Rx(RegPath), "修改注册表"), ("ri", Rx(RegPath), "修改注册表"),
            ("sc", Rx(@"^delete$"), "删除系统服务"), ("remove-service", null, "删除系统服务"),
            ("schtasks", Rx(@"^/(delete|create|change)$"), "修改计划任务"), ("unregister-scheduledtask", null, "修改计划任务"), ("register-scheduledtask", null, "修改计划任务"),
            ("takeown", null, "修改文件权限"), ("icacls", Rx(@"^/(grant|deny|reset|setowner|remove|inheritance)"), "修改文件权限"),
            ("net", Rx(@"^/(add|delete)$"), "修改系统账号"), ("netsh", Rx(@"^(set|add|delete|reset)$"), "修改网络或防火墙"),
            ("set-mppreference", null, "修改安全设置"), ("add-mppreference", null, "修改安全设置"),
            ("mshta", Rx("^https?:"), Download), ("regsvr32", Rx("https?:"), Download),
        };

        private const string RegPath = @"^(hk(lm|cu|cr|u|cc):|registry::)", Download = "下载下来直接执行", Batch = "成批删除", Tree = "递归删除", Wipe = "清空磁盘或文件夹";
        private static Regex Rx(string p) => new Regex(p, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex
            BatchDelete = Rx(@"directory\]?(::|\.)delete\(|\$_\.delete\(|\.delete\(\s*\$true|\brmtree\(|\bfind\b[^|;&]*\s-delete\b|\brobocopy\b[^|;&]*\s/(mir|purge)\b"),
            Roundabout = Rx(@"\[scriptblock\]::create|\.invoke(script)?\(|process\]::start\(|win32_process|wscript\.shell"),
            CodeDanger = Rx(@"rmtree|unlink|\.remove\(|removedirs|rmdir|rm(dir)?sync|fs\.(rm|promises)|truncate\(|os\.system|subprocess|popen|child_process|exec(file|sync)?\(|spawn(sync)?\(|shell_exec|\bsystem\(|file\.delete|shutil\.move"),
            CmdVar = Rx(@"%[^%\s]+%|![^!\s]+!|^%%?(~\w*)?[a-z]$"),
            ExtTail = Rx(@"\.(exe|com|cmd|bat)$");

        // ---------------- 走一遍 ----------------

        private sealed class Walk
        {
            private readonly Func<string, string?>? _rule;
            private readonly bool _strict;
            public Walk(Func<string, string?>? rule, bool strict) { _rule = rule; _strict = strict; }

            public CommandLook Read(string? command, CommandShell shell, int depth, bool looped)
            {
                if (string.IsNullOrWhiteSpace(command)) return CommandLook.Plain;
                if (depth > MaxDepth) return Unclear("命令里又套了命令，层数太多");
                var t = CommandText.Read(command, shell);
                if (_rule?.Invoke(t.Plain) is string hit) return Danger(hit);
                if (BatchDelete.IsMatch(t.Plain)) return Danger(Batch);
                var worst = Roundabout.IsMatch(t.Plain) ? Unclear("命令是间接执行的") : t.Unbalanced && _strict ? Unclear("引号没有成对") : CommandLook.Plain;
                foreach (string sub in t.Subs) worst = Worse(worst, Read(sub, shell, depth + 1, looped));
                foreach (var line in t.Segments.GroupBy(x => x.Group))
                {
                    var names = line.SelectMany(x => x.Words.Select((w, i) => (w, i))).Where(x => !x.w.Quoted || x.i == 0).Select(x => Name(x.w, x.i == 0).name).ToHashSet();
                    bool listed = names.Overlaps(Listers), fetched = names.Overlaps(Downloaders) || line.Any(x => x.Words.Any(w => w.Low.Contains("downloadstring")));
                    foreach (var seg in line)
                    {
                        // 循环里的删除算成批删；循环写在前面，后面几段也还在循环里
                        looped |= seg.Words.Take(HeadOf(seg, shell) + 1).Any(w => Loops.Contains(Name(w, true).name)) || seg.Words.Any(w => w.Low is "-exec" or "-execdir");
                        worst = Worse(worst, Segment(t, seg, new Scope(shell, depth, listed, fetched, looped)));
                        if (worst.Kind == CommandKind.Danger) return worst;
                    }
                }
                return worst;
            }

            private readonly record struct Scope(CommandShell Shell, int Depth, bool Listed, bool Fetched, bool Looped);

            private CommandLook Segment(CommandText t, CommandSegment seg, Scope at)
            {
                var words = seg.Words;
                int head = HeadOf(seg, at.Shell);
                var worst = seg.Computed ? (at.Fetched ? Danger(Download) : Unclear("要运行的命令要到运行时才知道")) : CommandLook.Plain;
                if (head >= words.Count) return worst;
                if (IsVariable(seg, words[head], at.Shell)) worst = Worse(worst, Unclear($"要运行的命令藏在变量里（{Core.Txt.Brief(words[head].Text, 20)}）"));
                bool own = OwnRm.Contains(Name(words[head], true).name);
                // 命令名不一定在最前面（if exist x rd /s x），所以没加引号的词都当命令名看一遍；带引号的只有排在最前面才是
                for (int i = 0; i < words.Count && worst.Kind != CommandKind.Danger; i++)
                {
                    if (words[i].Quoted && i != head) continue;
                    var (name, glued) = Name(words[i], i <= head);
                    if (own && Deleters.Contains(name)) continue;
                    worst = Worse(worst, One(t, seg, i, i == head, name, glued, at));
                }
                return worst;
            }

            /// <summary>把第 i 个词当命令名看。</summary>
            private CommandLook One(CommandText t, CommandSegment seg, int i, bool isHead, string name, string? glued, Scope at)
            {
                var rest = seg.Words.Skip(i + 1).ToList();
                CommandLook Inside(string text, CommandShell shell, bool looped = false) => Read(text, shell, at.Depth + 1, looped || at.Looped);
                string From(int k) => k >= rest.Count ? "" : k == rest.Count - 1 && rest[k].Quoted ? rest[k].Text : t.Source.Substring(rest[k].Start, rest[^1].End - rest[k].Start);
                CommandLook Fed(string who) => at.Fetched ? Danger(Download) : Unclear("把前面的内容送进 " + who + " 执行");

                if (Wipers.Contains(name)) return Danger(Wipe);
                if (name == "format" && isHead && (rest.Any(w => Regex.IsMatch(w.Low, @"^[a-z]:|^\\\\\?\\volume")) || (glued != null && Regex.IsMatch(glued, "^/[a-z]")))) return Danger(Wipe);
                if (Deleters.Contains(name))
                {
                    if ((glued != null && IsRecursive(glued)) || rest.Any(w => IsRecursive(w.Text))) return Danger(Tree);
                    if (at.Listed || at.Looped || rest.Any(w => w.Low != "/?" && w.Text.IndexOfAny(new[] { '*', '?' }) >= 0)) return Danger(Batch);
                }
                foreach (var (sys, args, what) in System)
                    if (sys == name && (name.Length > 2 || isHead) && (args == null || rest.Any(w => args.IsMatch(w.Text)))) return Danger(what);
                if (name == "git" && Git(rest.Select(w => w.Text).ToList()) is string git) return Danger(git);
                if (Runners.Contains(name)) return at.Fetched ? Danger(Download) : rest.Count > 0 && rest.All(w => w.Quoted) && !t.Subs.Any() ? Worse(Unclear(name + " 执行一段拼出来的命令"), Inside(string.Join(" ", rest.Select(w => w.Text)), CommandShell.PowerShell)) : Unclear(name + " 执行一段拼出来的命令");
                if (name == "eval" && isHead && at.Shell == CommandShell.Sh) return Worse(Unclear("eval 执行一段拼出来的命令"), Inside(string.Join(" ", rest.Select(w => w.Text)), CommandShell.Sh));
                if (isHead && (Aliasers.Contains(name) || (name == "alias" && rest.Count > 0))) return Unclear("给命令起了别名");
                if (name is "start-process" or "saps" or "start" && isHead) return Inside(string.Join(" ", rest.Where((w, k) => !(name == "start" && k == 0 && w.Quoted && rest.Count > 1) && !IsStartSwitch(w.Low)).Select(w => w.Text.Replace(',', ' '))), CommandShell.Cmd);
                if (name == "cmd") return CmdRun(rest, glued, isHead && seg.Piped, From, Inside, Fed);
                if (name is "powershell" or "pwsh") return PowerShellRun(rest, isHead && seg.Piped, From, Inside, Fed);
                if (Shells.Contains(name))
                {
                    int c = rest.FindIndex(w => Regex.IsMatch(w.Text, "^-[a-z]*c$"));
                    if (c >= 0) return c + 1 < rest.Count ? Inside(rest[c + 1].Text, CommandShell.Sh) : CommandLook.Plain;
                    if (isHead && at.Fetched) return Danger(Download);
                    return isHead && seg.Piped && rest.All(w => w.Text.StartsWith('-')) ? Fed(name) : CommandLook.Plain;
                }
                if (name == "wsl" && isHead)
                {
                    int k = 0;
                    while (k < rest.Count && rest[k].Text.StartsWith('-')) k += rest[k].Low is "-d" or "-u" or "--distribution" or "--user" or "--cd" ? 2 : 1;
                    return Inside(From(k), CommandShell.Sh);
                }
                if (name == "forfiles") { int c = rest.FindIndex(w => w.Low == "/c"); return c >= 0 && c + 1 < rest.Count ? Inside(rest[c + 1].Text, CommandShell.Cmd, looped: true) : CommandLook.Plain; }
                if (Coders.Contains(name)) return Code(name, rest, isHead && seg.Piped, Fed);
                return CommandLook.Plain;
            }

            private static CommandLook CmdRun(List<CommandWord> rest, string? glued, bool piped, Func<int, string> from, Func<string, CommandShell, bool, CommandLook> inside, Func<string, CommandLook> fed)
            {
                if (glued != null && glued.Split('/').Any(x => x.ToLowerInvariant() is "c" or "k")) return inside(from(0), CommandShell.Cmd, false);
                for (int k = 0; k < rest.Count; k++)
                {
                    if (!rest[k].Text.StartsWith('/')) break;
                    if (Regex.Match(rest[k].Text, @"^(?:/[a-z](?::\w+)?)*/[ck](.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } m)
                        return inside(m.Groups[1].Value + " " + from(k + 1), CommandShell.Cmd, false);
                }
                return piped ? fed("cmd") : CommandLook.Plain;
            }

            private static CommandLook PowerShellRun(List<CommandWord> rest, bool piped, Func<int, string> from, Func<string, CommandShell, bool, CommandLook> inside, Func<string, CommandLook> fed)
            {
                for (int k = 0; k < rest.Count; k++)
                {
                    string w = rest[k].Low;
                    if (w is "-" ) return fed("PowerShell");
                    if (w[0] != '-' && w[0] != '/') return inside(from(k), CommandShell.PowerShell, false);
                    w = "-" + w[1..];
                    bool Is(string full, int min) => w.Length >= min && full.StartsWith(w, StringComparison.Ordinal);
                    if (Is("-command", 2)) return from(k + 1).Trim() == "-" ? fed("PowerShell") : inside(from(k + 1), CommandShell.PowerShell, false);
                    if (Is("-encodedcommand", 2) || w == "-ec") return new CommandLook(CommandKind.Unclear, "命令经过编码", Decode(k + 1 < rest.Count ? rest[k + 1].Text : ""));
                    if (Is("-file", 2)) return CommandLook.Plain;
                    if (Is("-executionpolicy", 3) || w == "-ep" || Is("-inputformat", 2) || Is("-outputformat", 2) || Is("-windowstyle", 2) || Is("-version", 2) || Is("-workingdirectory", 3) || w == "-wd") k++;   // 带一个值的
                }
                return piped ? fed("PowerShell") : CommandLook.Plain;
            }

            /// <summary>-EncodedCommand 解开给他看；解不开是 null。</summary>
            private static string? Decode(string b64)
            {
                try { return Encoding.Unicode.GetString(Convert.FromBase64String(b64)).Trim(); }
                catch (FormatException) { return null; }
            }

            /// <summary>python -c、node -e：认得出删文件、起进程就是危险，别的一律看不懂。</summary>
            private static CommandLook Code(string name, List<CommandWord> rest, bool piped, Func<string, CommandLook> fed)
            {
                string flag = name.StartsWith("py", StringComparison.Ordinal) ? "^-[a-z]*c" : name == "php" ? "^-r" : name is "node" or "bun" or "deno" ? "^(-e|-p|-pe|--eval|--print|eval)" : "^-[a-z]*e";
                for (int k = 0; k < rest.Count; k++)
                {
                    if (Regex.Match(rest[k].Text, flag + "(.*)$", RegexOptions.Singleline) is { Success: true } m)
                    {
                        string code = m.Groups[^1].Value + " " + string.Join(" ", rest.Skip(k + 1).Select(w => w.Text));
                        return CodeDanger.IsMatch(code) ? Danger("代码里会删除文件，或者启动别的程序") : Unclear($"一段 {name} 代码");
                    }
                    if (rest[k].Text == "-" && piped) return fed(name);
                    if (!rest[k].Text.StartsWith('-')) return CommandLook.Plain;   // 跑的是文件
                }
                return piped ? fed(name) : CommandLook.Plain;
            }
        }

        // ---------------- 认词 ----------------

        /// <summary>真正的命令名从第几个词开始：跳过 sudo、start /b、do、$x = 这类。</summary>
        private static int HeadOf(CommandSegment seg, CommandShell shell)
        {
            var w = seg.Words;
            int i = 0;
            if (shell == CommandShell.PowerShell && w.Count > 1 && w[0].Text.StartsWith('$') && w[1].Text == "=") i = 2;
            while (i < w.Count - 1)
            {
                if (shell == CommandShell.Sh && Regex.IsMatch(w[i].Text, @"^\w+=")) { i++; continue; }
                string name = Name(w[i], true).name.TrimStart('@');
                if (!Wrappers.Contains(name) || w[i].Quoted) break;
                if (name == "start") { i += w[i + 1].Quoted && i + 2 < w.Count ? 2 : 1; while (i < w.Count - 1 && w[i].Text.StartsWith('/')) i++; continue; }
                i++;
                while (i < w.Count - 1 && (w[i].Text.StartsWith('-') || (name == "env" && w[i].Text.Contains('=')))) i++;
            }
            return i;
        }

        private static bool IsVariable(CommandSegment seg, CommandWord head, CommandShell shell) => shell switch
        {
            CommandShell.PowerShell => (seg.Called || seg.Words[0].Text == ".") && head.Text.StartsWith('$'),
            CommandShell.Cmd => CmdVar.IsMatch(head.Text[(head.Text.LastIndexOfAny(new[] { '\\', '/' }) + 1)..]),
            _ => head.Text.Length > 1 && head.Text[(head.Text.LastIndexOf('/') + 1)..].Contains('$'),
        };

        private static bool IsStartSwitch(string w) => w.StartsWith('/') ? Regex.IsMatch(w, "^/(b|i|min|max|wait|low|normal|high|realtime|d.*)$")
            : w.Length > 1 && new[] { "-filepath", "-argumentlist", "-args", "-wait", "-nonewwindow", "-passthru", "-verb", "-windowstyle", "-workingdirectory" }.Any(x => x.StartsWith(w, StringComparison.Ordinal));

        /// <summary>
        /// 命令名（去掉路径和 .exe/.com/.cmd/.bat）和粘在后面的 /开关：rd/s/q、C:/Windows/System32/format.com/q。
        /// 不在命令位置、又是 / 开头的是开关，原样返回。
        /// </summary>
        private static (string name, string? glued) Name(CommandWord word, bool head)
        {
            string s = word.Low;
            if (s.Length == 0 || s[0] == '-' || (s[0] == '/' && !head)) return (s, null);
            int cut = s.Length;
            for (int k; cut > 1 && (k = s.LastIndexOf('/', cut - 1)) > 0 && IsSwitch(s[(k + 1)..cut]);) cut = k;
            string? glued = cut < s.Length ? s[cut..] : null;
            string path = s[..cut];
            if (head || path.Contains('\\') || ExtTail.IsMatch(path) || (path.Length > 2 && path[1] == ':')) path = path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
            return (ExtTail.Replace(path, ""), glued);
        }

        private static bool IsDeleteSwitch(string seg) => seg is "s" or "q" or "f" or "p" or "a" || Regex.IsMatch(seg, @"^a:[a-z\-]+$");
        private static bool IsSwitch(string seg) => IsDeleteSwitch(seg) || seg is "y" or "x" or "c" or "k" or "d" or "b" or "autotest" || Regex.IsMatch(seg, @"^(fs|v|t|n|s|a):[a-z0-9_\-]*$");

        /// <summary>递归参数：/s（含 /s/q 连写、x/s 粘在路径后）、-r…-recurse（PowerShell 可以缩写）、-rf 这种连写、--recursive。-Force 不算。</summary>
        internal static bool IsRecursive(string word)
        {
            string w = word.ToLowerInvariant();
            if (w.Length < 2) return false;
            if (w == "--recursive") return true;
            if (w.Contains('/'))
            {
                // 从后往前都得是开关才算（/tmp/s/foo.txt 是路径）
                var parts = w.Split('/');
                bool hasS = false;
                for (int j = parts.Length - 1; j >= 1; j--)
                {
                    if (parts[j].Length == 0) continue;
                    if (!IsDeleteSwitch(parts[j])) return false;
                    hasS |= parts[j] == "s";
                }
                return hasS;
            }
            if (w[0] != '-' || w.EndsWith(":$false", StringComparison.Ordinal)) return false;
            return "-recurse".StartsWith(w.Split(':')[0], StringComparison.Ordinal) || Regex.IsMatch(w, "^-[dfirvpwx]*r[dfirvpwx]*$");
        }

        /// <summary>像文件而不是分支名：点、反斜杠、./ 开头、/ 结尾、带扩展名（src/a.cs；v1.2 不算）。</summary>
        private static bool LooksLikePath(string x) => !x.StartsWith('-') && (x is "." or ":/" or "*" || x.Contains('\\') || x.Contains('*') || x.EndsWith('/')
            || x.StartsWith("./", StringComparison.Ordinal) || x.StartsWith("../", StringComparison.Ordinal) || Regex.IsMatch(x, @"\.[A-Za-z][A-Za-z0-9]{0,7}$"));

        /// <summary>各个 git 子命令里，后面要跟一个值的短选项：-e 后面的是排除的名字，不是选项（git clean -fd -enotes 里的 n 不是「只演一遍」）。</summary>
        private static string GitValued(string cmd) => cmd switch
        {
            "clean" => "e", "push" => "o", "checkout" => "bB", "switch" => "cC", "branch" => "u", "restore" => "s", "update-ref" => "m", _ => "",
        };

        /// <summary>同上，长选项。值也能写在等号后面，那就不占下一个；没在这里的（--recurse-submodules）后面不跟值。</summary>
        private static string[] GitValuedLong(string cmd) => cmd switch
        {
            "clean" => new[] { "exclude" }, "push" => new[] { "repo", "push-option", "receive-pack", "exec" },
            "checkout" => new[] { "conflict", "orphan", "pathspec-from-file" }, "switch" => new[] { "create", "force-create", "conflict", "orphan" },
            "branch" => new[] { "set-upstream-to", "sort", "points-at", "format" }, "restore" => new[] { "source", "conflict", "pathspec-from-file" },
            "reset" => new[] { "pathspec-from-file" }, _ => Array.Empty<string>(),
        };

        /// <summary>x 是不是长选项 name，或者它的缩写（--har 就是 --hard；和别的选项分不清的缩写 git 自己会报错，不用管）。</summary>
        private static bool IsLong(string x, string name) => x.Length > 2 && x.StartsWith("--", StringComparison.Ordinal) && ("--" + name).StartsWith(x.Split('=')[0], StringComparison.Ordinal);

        /// <summary>
        /// 照 git 的规矩拆选项：短选项连写（-fd）、值粘在后面（-enotes）或者写在下一个（-e notes、--exclude notes）。
        /// 单独的 -- 后面都是文件（paths）；可它要是前一个选项的值，就只是个值（git clean -e -- -fd 里的 -fd 还是选项）。
        /// </summary>
        private static (HashSet<char> shorts, List<string> longs, List<string> plain, List<string> opts, List<string> paths) GitOptions(string cmd, List<string> args)
        {
            var (shorts, longs, plain) = (new HashSet<char>(), new List<string>(), new List<string>());
            string valued = GitValued(cmd);
            int stop = args.Count;
            for (int i = 0; i < args.Count; i++)
            {
                string x = args[i];
                if (x == "--") { stop = i; break; }
                if (x.StartsWith("--", StringComparison.Ordinal))
                {
                    longs.Add(x);
                    if (!x.Contains('=') && GitValuedLong(cmd).Any(o => IsLong(x, o))) i++;
                }
                else if (x.Length > 1 && x[0] == '-')
                    for (int k = 1; k < x.Length; k++)
                    {
                        shorts.Add(x[k]);
                        if (!valued.Contains(x[k])) continue;
                        if (k == x.Length - 1) i++;
                        break;
                    }
                else plain.Add(x);
            }
            return (shorts, longs, plain, args.Take(stop).ToList(), args.Skip(stop + 1).ToList());
        }

        private static string? Git(List<string> rest)
        {
            int i = 0;
            while (i < rest.Count && rest[i].StartsWith('-')) i += GitArg.Contains(rest[i].ToLowerInvariant()) ? 2 : 1;
            if (i >= rest.Count) return null;
            var args = rest.Skip(i + 1).ToList();
            string cmd = rest[i].ToLowerInvariant();
            var (shorts, longs, plain, opts, paths) = GitOptions(cmd, args);
            // 长选项能缩写，也能带后半截（--force-with-lease、--force=…）
            bool Long(string name) => longs.Any(x => x.StartsWith("--" + name, StringComparison.Ordinal) || IsLong(x, name));
            bool Short(char c) => shorts.Contains(c);
            bool Sure(char c, string name) => (Short(c) || Long(name)) && !longs.Any(x => IsLong(x, "no-" + name));   // 有它就不用问的那几个：后面又写了 --no-… 就不算
            bool Makes() => Short('b') || Short('B') || Sure('t', "track") || Long("orphan");   // 建分支：后面跟的是起点，不是文件
            bool preview = Sure('n', "dry-run");   // 只演一遍（clean、push 的 -n）
            switch (cmd)
            {
                case "push" when preview: case "clean" when preview: return null;
                case "push": return Long("force") || Short('f') || Long("mirror") || args.Any(x => x.Length > 1 && x[0] == '+') ? "git 强制推送"
                    : Long("delete") || Short('d') || args.Any(x => x.Length > 1 && x[0] == ':') ? "git 删除远端的分支" : null;
                case "clean": return Long("force") || Short('f') ? "git 清理未提交的文件" : null;
                case "reset": return Long("hard") ? "git 丢弃没有提交的改动" : null;
                case "checkout": return paths.Count > 0 || Short('f') || Long("force") || Long("ours") || Long("theirs") || Long("conflict") || Long("pathspec-from-file") || opts.Any(LooksLikePath) || (!Makes() && plain.Count > 1) ? "git 丢弃没有提交的改动" : null;
                case "switch": return Short('f') || Long("force") || Long("discard-changes") ? "git 丢弃没有提交的改动" : null;
                case "restore": return Sure('S', "staged") && !Long("worktree") && !Short('W') ? null : "git 丢弃没有提交的改动";
                case "branch": return Short('D') || ((Short('d') || Long("delete")) && (Short('f') || Long("force"))) ? "git 强制删除分支" : null;
                case "stash": return opts.FirstOrDefault() is "drop" or "clear" ? "git 丢弃暂存的改动" : null;
                case "filter-branch": case "filter-repo": return "git 改写历史";
                case "update-ref": return Short('d') ? "git 强制删除分支" : null;
                case "reflog": return opts.FirstOrDefault() is "expire" or "delete" ? "git 改写历史" : null;
                default: return null;
            }
        }
    }
}
