using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Features.Abilities
{
    /// <summary>指令里的一步：做什么（<see cref="SlashActions"/> 里的键）、跟着的参数。</summary>
    public sealed class SlashStep
    {
        public string Action { get; set; } = "";
        public string Arg { get; set; }

        public SlashStep() { }
        public SlashStep(string action, string arg = null) { Action = action; Arg = arg; }
    }

    /// <summary>
    /// 一条本地指令：名字（/2、/熄屏……）、按顺序做的几步、做完她说的一句。
    /// 老写法（action + run，只做一件事）照样认：没写 steps 时按 action 当一步。
    /// </summary>
    public sealed class SlashCommand
    {
        /// <summary>内置指令的身份（chatlog、monitoroff……）；自己加的是空。删掉的内置指令记在 <see cref="SlashConfig.Removed"/>，不再补回来。</summary>
        public string Id { get; set; }
        public List<string> Names { get; set; } = new List<string>();
        /// <summary>老写法：只做一件事时的动作。新写法用 <see cref="Steps"/>。</summary>
        public string Action { get; set; }
        /// <summary>老写法 action=run 时的命令行。</summary>
        public string Run { get; set; }
        /// <summary>按顺序做的几步；有它就不看 Action / Run。</summary>
        public List<SlashStep> Steps { get; set; }
        /// <summary>做完她说的那句（不过模型）；截图的 {path} 换成文件名。空就不说。</summary>
        public string Say { get; set; }
        /// <summary>一句说明（设置页显示）。</summary>
        public string Note { get; set; }

        /// <summary>要做的几步（老写法折成一步）。</summary>
        public IReadOnlyList<SlashStep> Plan()
        {
            if (Steps != null && Steps.Count > 0) return Steps.Where(s => s != null).ToList();
            if (string.IsNullOrWhiteSpace(Action)) return Array.Empty<SlashStep>();
            return new[] { new SlashStep(Action.Trim().ToLowerInvariant(), string.Equals(Action, "run", StringComparison.OrdinalIgnoreCase) ? Run : null) };
        }

        /// <summary>给人看的一行：「安静到明早 → 熄屏；她说「晚安」」。</summary>
        public string Describe()
        {
            var parts = Plan().Select(SlashActions.Describe).ToList();
            string s = parts.Count == 0 ? "（什么都不做）" : string.Join(" → ", parts);
            return string.IsNullOrWhiteSpace(Say) ? s : s + $"；她说「{Txt.Brief(Say.Trim(), 30)}」";
        }

        /// <summary>有没有在本机跑命令的步骤（设置页、她写的草稿上标出来）。</summary>
        public bool Risky => Plan().Any(s => SlashActions.Find(s.Action)?.Risky == true);

        public SlashCommand Clone() => new SlashCommand
        {
            Id = Id, Names = new List<string>(Names ?? new List<string>()), Action = Action, Run = Run, Say = Say, Note = Note,
            Steps = Steps?.Where(s => s != null).Select(s => new SlashStep(s.Action, s.Arg)).ToList(),
        };

        /// <summary>改成新写法（老写法折成 steps），编辑器里用。</summary>
        public SlashCommand Modern()
        {
            var c = Clone();
            c.Steps = Plan().Select(s => new SlashStep(s.Action, s.Arg)).ToList();
            c.Action = null; c.Run = null;
            return c;
        }
    }

    /// <summary>一种动作：键、给人看的名字、参数怎么写、是不是在本机跑东西。</summary>
    public sealed record SlashAction(string Key, string Label, string ArgHint, bool ArgRequired = false, bool Risky = false);

    /// <summary>斜杠指令能做的事。加一种：这里登记一行，再在 SlashModule 的执行里接上。</summary>
    public static class SlashActions
    {
        public const string Chatlog = "chatlog", Panel = "panel", Workbench = "workbench", Screenshot = "screenshot", Look = "look",
            MonitorOff = "monitoroff", Hush = "hush", Say = "say", Ask = "ask", Open = "open", Run = "run", Wait = "wait", Weather = "weather", Focus = "focus", Project = "project", Play = "play", Works = "works";

        /// <summary>主面板的栏名（和 MainPanel 的栏一样，RepoTests 看着）。</summary>
        public static readonly string[] PanelTabs = { "聊天", "回忆册", "相册", "她的一天", "日历", "小铺", "工作台", "设置" };

        public static readonly IReadOnlyList<SlashAction> All = new[]
        {
            new SlashAction(Chatlog, "打开聊天记录", ""),
            new SlashAction(Panel, "打开主面板", "哪一栏：" + string.Join(" / ", PanelTabs)),
            new SlashAction(Workbench, "打开工作台", ""),
            new SlashAction(Project, "打开项目", "工作台里的项目名（不填就列出全部，也可以写在指令后面）。需要先开启「陪写代码」"),
            new SlashAction(Works, "打开作品文件夹", ""),
            new SlashAction(Weather, "看天气", ""),
            new SlashAction(Focus, "专心计时（番茄钟）", "不填表示番茄钟（正在计时就停下）/ 5~180 的分钟数表示只专心一次 / 停（也可以写在指令后面）"),
            new SlashAction(Play, "和她玩一局", "玩哪一种：猜拳（不填就是猜拳）/ 骰子"),
            new SlashAction(Screenshot, "截图", "截哪：这块屏（默认）/ 框选 / 全部屏幕"),
            new SlashAction(Look, "框一块屏幕给她看", "想问她的话（可以不填，也可以写在指令后面）"),
            new SlashAction(MonitorOff, "熄屏", ""),
            new SlashAction(Hush, "让她安静一会儿", "1~1440 的分钟数（默认 60）/ 今晚 / 恢复"),
            new SlashAction(Say, "她说一句", "那句话（不经过模型，不产生费用）", ArgRequired: true),
            new SlashAction(Ask, "替你对她说一句", "要发给她的话（和你自己发送一样，她会回复）", ArgRequired: true),
            new SlashAction(Open, "打开网址或文件", "https:// 开头的完整网址，或者文件、文件夹的完整路径", ArgRequired: true),
            new SlashAction(Run, "执行命令", "一条 cmd 命令（不等它结束，遇到危险命令会先问你）", ArgRequired: true, Risky: true),
            new SlashAction(Wait, "等几秒", "秒数（1~30）", ArgRequired: true),
        };

        public static SlashAction Find(string key) =>
            All.FirstOrDefault(a => string.Equals(a.Key, (key ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>截图截哪：这块屏（鼠标所在的那块，默认）、框选、全部屏幕。</summary>
        public enum ShotScope { Screen, Region, All }

        public static ShotScope? ParseScope(string arg)
        {
            string a = (arg ?? "").Trim();
            if (a.Length == 0 || a is "这块屏" or "屏幕" or "当前屏幕" or "screen") return ShotScope.Screen;
            if (a is "框选" or "框" or "选区" or "region") return ShotScope.Region;
            if (a is "全部" or "全部屏幕" or "所有屏幕" or "all") return ShotScope.All;
            return null;
        }

        /// <summary>安静的参数：分钟数、「今晚」、「恢复」；空 = 60 分钟。认不出返回 null。</summary>
        public static string ParseHush(string arg, out int minutes)
        {
            string a = (arg ?? "").Trim().Replace("分钟", "");
            minutes = 60;
            if (a.Length == 0) return "minutes";
            if (a is "今晚" or "明早" or "到明早") return "tonight";
            if (a is "恢复" or "结束" or "停") return "stop";
            if (int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) && m >= 1 && m <= 1440) { minutes = m; return "minutes"; }
            return null;
        }

        /// <summary>等几秒的参数（1~30）；认不出返回 null。</summary>
        public static int? ParseWait(string arg) =>
            int.TryParse((arg ?? "").Trim().Replace("秒", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) && s >= 1 && s <= 30 ? s : null;

        /// <summary>能打开的：http(s) 网址、本机路径（C:\…、\\…、%APPDATA%\…）。别的协议不认（javascript:、ms-xxx: 这类）。</summary>
        public static bool IsOpenable(string arg)
        {
            string a = (arg ?? "").Trim().Trim('"');
            if (a.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || a.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return a.Length > 10 && !a.Any(char.IsWhiteSpace);
            return a.Length > 3 && ((char.IsLetter(a[0]) && a[1] == ':' && (a[2] == '\\' || a[2] == '/')) || a.StartsWith(@"\\") || a.StartsWith("%"));
        }

        /// <summary>一步给人看的写法：「安静到明早」「截图（框选）」「打开 bilibili.com」。</summary>
        public static string Describe(SlashStep s)
        {
            var a = Find(s?.Action);
            if (a == null) return $"（不认识的动作 {s?.Action}）";
            string arg = (s.Arg ?? "").Trim();
            return a.Key switch
            {
                Panel => "打开" + (arg.Length > 0 ? arg : "主面板"),
                Screenshot => "截图（" + (ParseScope(arg) switch { ShotScope.Region => "框选", ShotScope.All => "全部屏幕", _ => "这块屏" }) + "）",
                Hush => ParseHush(arg, out int m) switch { "tonight" => "安静到明早", "stop" => "不再安静", _ => $"安静 {m} 分钟" },
                Say => $"她说「{Txt.Brief(arg, 20)}」",
                Ask => $"对她说「{Txt.Brief(arg, 20)}」",
                Open => "打开 " + Txt.Brief(arg.Replace("https://", "").Replace("http://", "").TrimEnd('/'), 30),
                Run => "执行命令 " + Txt.Brief(arg, 30),
                Wait => $"等 {arg} 秒",
                Project => arg.Length > 0 ? $"打开项目「{Txt.Brief(arg, 20)}」" : a.Label + "（工作台切换到这个项目，同时打开编辑器）",
                Play => arg.Length > 0 ? "和她玩" + arg : a.Label,
                Look => arg.Length > 0 ? $"框一块给她看（问「{Txt.Brief(arg, 16)}」）" : a.Label,
                _ => a.Label,
            };
        }
    }

    /// <summary>
    /// 设置的「slash」节：输入框里整句就是某条指令（如 /2）时，本地直接执行，不发给模型、不进历史。
    /// 只认整句完全一致（半角/全角斜杠都行、不分大小写），"/2 顺便看看"这种不算，照常聊天。
    /// 例外是 look：后面能接一句话，「/看 这个报错什么意思」。
    /// </summary>
    [SettingsSection("slash", "能力与安全", "斜杠指令", Summary = "一条指令能按顺序做几件事，可以自己新建，也能让她帮你写。", Order = 6)]
    public sealed class SlashConfig
    {
        public const string Look = SlashActions.Look;
        /// <summary>内置的熄屏：mod 自己关显示器、记下他走开了（数据目录的 away.txt），不用外部脚本。</summary>
        public const string MonitorOff = SlashActions.MonitorOff;
        /// <summary>别的模块占着的指令（/5 打分、/调试），自己的指令不能叫这个。</summary>
        public static readonly string[] Reserved = { "/5", "/调试" };
        public const int MaxSteps = 8;

        [Setting("斜杠指令", Hint = "在聊天框输入 /1、/2 直接运行指令", Switch = true)]
        public bool Enabled { get; set; } = true;
        /// <summary>截图存放目录（空 = 工作区里的 screenshots）。</summary>
        [Setting("截图保存位置", Hint = "不填时保存在工作区", Level = SettingLevel.Tune, Keywords = "截图存在哪")]
        public string ScreenshotDir { get; set; } = "";
        /// <summary>截完顺手复制到剪贴板（能直接粘贴）。</summary>
        [Setting("截图后自动复制", Level = SettingLevel.Tune, Keywords = "截图顺手复制")]
        public bool CopyScreenshot { get; set; } = true;
        public List<SlashCommand> Commands { get; set; } = new List<SlashCommand>();
        /// <summary>他删掉的内置指令（Id）：不再自动补回来。</summary>
        public List<string> Removed { get; set; } = new List<string>();

        /// <summary>默认几条：/1 聊天记录、/2 熄屏、/3 截图、/4 工作台、/6 给她看、/安静、/天气、/专心、/项目（要打开「陪写代码」）、/作品、/猜拳、/骰子。都不用外部脚本。</summary>
        public static SlashConfig Default()
        {
            return new SlashConfig
            {
                Commands = new List<SlashCommand>
                {
                    new SlashCommand { Id = "chatlog", Names = new List<string> { "/1", "/聊天记录", "/记录" }, Action = SlashActions.Chatlog },
                    new SlashCommand { Id = "monitoroff", Names = new List<string> { "/2", "/息屏", "/熄屏" }, Action = MonitorOff, Say = "……屏我关了，去吧。" },
                    new SlashCommand { Id = "screenshot", Names = new List<string> { "/3", "/截图" }, Steps = new List<SlashStep> { new SlashStep(SlashActions.Screenshot, "这块屏") }, Say = "截好了，在右下角。" },
                    new SlashCommand { Id = "workbench", Names = new List<string> { "/4", "/工作台" }, Action = SlashActions.Workbench },
                    new SlashCommand { Id = "look", Names = new List<string> { "/6", "/看" }, Action = Look },
                    new SlashCommand { Id = "hush", Names = new List<string> { "/安静" }, Steps = new List<SlashStep> { new SlashStep(SlashActions.Hush, "60") }, Say = "好，我安静一会儿。" },
                    new SlashCommand { Id = "weather", Names = new List<string> { "/天气" }, Action = SlashActions.Weather },
                    new SlashCommand { Id = "focus", Names = new List<string> { "/专心" }, Action = SlashActions.Focus },
                    new SlashCommand { Id = "project", Names = new List<string> { "/项目" }, Action = SlashActions.Project },
                    new SlashCommand { Id = "works", Names = new List<string> { "/作品" }, Action = SlashActions.Works },
                    new SlashCommand { Id = "rps", Names = new List<string> { "/猜拳" }, Steps = new List<SlashStep> { new SlashStep(SlashActions.Play, "猜拳") } },
                    new SlashCommand { Id = "dice", Names = new List<string> { "/骰子" }, Steps = new List<SlashStep> { new SlashStep(SlashActions.Play, "骰子") } },
                },
            };
        }

        /// <summary>读进来以后的修正：列表不能是空引用。</summary>
        public static void Normalize(SlashConfig c)
        {
            c.Commands ??= new List<SlashCommand>();
            c.Removed ??= new List<string>();
        }

        /// <summary>
        /// 这条是哪条内置指令（删掉时记进 <see cref="Removed"/>，以后不再补回来）：有 Id 就是 Id；
        /// 老写法没 Id 的，只做一件事、和某条内置指令同一种动作就算它。自己加的返回 null。
        /// </summary>
        public static string BuiltinIdOf(SlashCommand c)
        {
            if (c == null) return null;
            if (!string.IsNullOrEmpty(c.Id)) return c.Id;
            var plan = c.Plan();
            if (plan.Count != 1) return null;
            return Default().Commands.FirstOrDefault(d => d.Plan().Count == 1 && SameStep(d.Plan()[0], plan[0]))?.Id;
        }

        /// <summary>
        /// 指令表里缺了哪条内置指令（比如后来才有的 /安静），就把默认那条补进来。已经有了的认法：同一个 Id，
        /// 或者老写法里同一种动作（1.x 时代没有 Id）。他删掉过的不补；名字已经被别的指令占了的不抢。返回是否改过。
        /// </summary>
        public bool EnsureBuiltins()
        {
            bool changed = false;
            foreach (var def in Default().Commands)
            {
                if (Removed.Contains(def.Id)) continue;
                if (Commands.Any(c => c != null && (c.Id == def.Id || (c.Id == null && c.Plan().Count == 1 && def.Plan().Count == 1
                    && SameStep(c.Plan()[0], def.Plan()[0]))))) continue;
                def.Names = def.Names.Where(n => Named(n) == null).ToList();
                if (def.Names.Count == 0) continue;
                Commands.Insert(Math.Min(Commands.Count, Default().Commands.FindIndex(d => d.Id == def.Id)), def);
                changed = true;
            }
            return changed;
        }

        /// <summary>同一种动作；「和她玩一局」还要是同一种游戏（内置的有好几条）。</summary>
        private static bool SameStep(SlashStep a, SlashStep b) => string.Equals(a.Action, b.Action, StringComparison.OrdinalIgnoreCase)
            && (!string.Equals(a.Action, SlashActions.Play, StringComparison.OrdinalIgnoreCase) || (a.Arg ?? "").Trim() == (b.Arg ?? "").Trim());

        public void Save(string path) => AtomicFile.Write(path, JsonSerializer.Serialize(this, JsonOptions.Config));

        /// <summary>像一条指令（/ 开头的一个短词）但不认识：提示可用的，别发给模型。</summary>
        public static bool LooksLikeCommand(string text)
        {
            string t = Normalize(text);
            return t.Length >= 2 && t.Length <= 9 && t[0] == '/' && !t.Substring(1).Any(c => char.IsWhiteSpace(c) || c == '/' || c == '\\' || c == '.');
        }

        public string Help(Func<string, bool> off = null) =>
            "能用的指令：" + string.Join("　", Commands.Where(c => c?.Names?.Count > 0 && !Off(c, off)).Select(c => c.Names[0] + " " + Short(c)));

        /// <summary>右键菜单「快捷指令」里列哪几条：照设置里的顺序，写「聊天记录　/1」。「小功能」那一组已经有的（安静、天气、专心、小游戏）和关着的不列。</summary>
        public IReadOnlyList<(string title, string command)> Menu(Func<string, bool> off = null) => !Enabled ? Array.Empty<(string, string)>()
            : Commands.Where(c => c?.Names?.Count > 0 && !Off(c, off) && !InMenuElsewhere.Contains(c.Id ?? "")).Select(c => (Short(c) + "　" + c.Names[0], c.Names[0])).ToList();

        private static readonly string[] InMenuElsewhere = { "hush", "weather", "focus", "rps", "dice" };

        private static string Short(SlashCommand c)
        {
            var plan = c.Plan();
            if (!string.IsNullOrWhiteSpace(c.Note)) return Txt.Brief(c.Note.Trim(), 10);
            if (plan.Count == 1) return plan[0].Action switch
            {
                SlashActions.Chatlog => "聊天记录", SlashActions.Screenshot => "截图", SlashActions.Workbench => "工作台", Look => "给她看", MonitorOff => "熄屏",
                SlashActions.Hush => "安静一会儿",
                SlashActions.Weather => "看天气",
                SlashActions.Focus => "番茄钟",
                SlashActions.Project => "打开项目",
                SlashActions.Works => "她的作品",
                _ => c.Names.Count > 1 && !string.IsNullOrWhiteSpace(c.Names[1]) ? c.Names[1].TrimStart('/', '／') : SlashActions.Find(plan[0].Action)?.Label ?? "",
            };
            return c.Names.Count > 1 && !string.IsNullOrWhiteSpace(c.Names[1]) ? c.Names[1].TrimStart('/', '／') : $"{plan.Count} 步";
        }

        public static string Normalize(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length > 0 && s[0] == '／') s = "/" + s.Substring(1);
            return s.ToLowerInvariant();
        }

        /// <summary>这条内置指令现在用不了（它的功能关着）：当没有这条，他打的那句照常聊天。他自己写的指令不算，跑的时候会说清楚。</summary>
        /// <summary>已经被占的名字。</summary>
        public IEnumerable<string> Taken(Func<string, bool> off = null) => Commands.Where(c => c?.Names != null && !Off(c, off)).SelectMany(c => c.Names);

        private static bool Off(SlashCommand c, Func<string, bool> off) => off != null && c.Id != null && c.Plan().Any(s => off((s.Action ?? "").Trim().ToLowerInvariant()));

        /// <summary>整句匹配某条指令；不是指令返回 null。off：哪些动作的功能关着。</summary>
        public SlashCommand Match(string text, Func<string, bool> off = null)
        {
            if (!Enabled) return null;
            return Named(text, off);
        }

        /// <summary>同上，不管斜杠指令的总开关开没开。</summary>
        private SlashCommand Named(string text, Func<string, bool> off = null)
        {
            string t = Normalize(text);
            if (t.Length < 2 || t[0] != '/') return null;
            return Commands.FirstOrDefault(c => c?.Names != null && !Off(c, off) && c.Names.Any(n => Normalize(n) == t));
        }

        /// <summary>后面能跟一句话的动作：给她看（/看 这个报错）、专心计时（/专心 45）、打开项目（/项目 名字）。</summary>
        private static bool TakesWords(string action) => (action ?? "").Trim().ToLowerInvariant() is Look or SlashActions.Focus or SlashActions.Project;

        /// <summary>同上，另外认上面这几种后面接的话（放进 rest）。名字以数字结尾的要隔个空格：「/6 这个」算，「/60」不算。</summary>
        public SlashCommand Match(string text, out string rest, Func<string, bool> off = null)
        {
            rest = "";
            var hit = Match(text, off);
            if (hit != null || !Enabled) return hit;
            string raw = (text ?? "").Trim(), t = Normalize(raw);
            foreach (var c in Commands.Where(c => c?.Names != null && !Off(c, off) && c.Plan().Any(s => TakesWords(s.Action))))
                foreach (string n in c.Names.Select(Normalize).Where(n => n.Length >= 2 && t.StartsWith(n)))
                {
                    if (char.IsDigit(n[^1]) && !char.IsWhiteSpace(t[n.Length])) continue;
                    rest = raw.Substring(n.Length).Trim();
                    return c;
                }
            return null;
        }

        /// <summary>
        /// 存之前查一遍：errors 有东西就不让存；warnings 只提醒（比如有跑命令的步骤）。
        /// editing = 正在改的那条原来的样子（新建时是 null），它自己占的名字不算冲突。
        /// </summary>
        public (List<string> errors, List<string> warnings) Check(SlashCommand cmd, SlashCommand editing = null)
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            if (cmd == null) { errors.Add("空的指令"); return (errors, warnings); }
            var names = (cmd.Names ?? new List<string>()).Select(n => (n ?? "").Trim()).Where(n => n.Length > 0).ToList();
            if (names.Count == 0) errors.Add("至少起一个名字，比如 /晚安");
            foreach (var n in names)
            {
                string k = Normalize(n);
                if (k[0] != '/') errors.Add($"「{n}」要以 / 开头");
                else if (k.Length < 2 || k.Length > 12) errors.Add($"「{n}」太{(k.Length < 2 ? "短" : "长")}（/ 后面 1~11 个字）");
                else if (k.Substring(1).Any(c => char.IsWhiteSpace(c) || c == '/' || c == '\\')) errors.Add($"「{n}」里不能有空格和斜杠");
                else if (Reserved.Any(r => Normalize(r) == k)) errors.Add($"「{n}」已经有别的用处了（/5 打分、/调试）");
                else if (Commands.Any(c => c != null && !ReferenceEquals(c, editing) && c.Names != null && c.Names.Any(x => Normalize(x) == k))) errors.Add($"「{n}」被别的指令用了");
            }
            if (names.Select(Normalize).Distinct().Count() < names.Count) errors.Add("名字重复了");
            var plan = cmd.Plan();
            if (plan.Count == 0) errors.Add("至少要做一件事");
            if (plan.Count > MaxSteps) errors.Add($"最多 {MaxSteps} 步");
            int i = 0;
            foreach (var s in plan)
            {
                i++;
                var a = SlashActions.Find(s.Action);
                string arg = (s.Arg ?? "").Trim();
                string at = plan.Count > 1 ? $"第 {i} 步" : "这一步";
                if (a == null) { errors.Add($"{at}：没有「{s.Action}」这个动作"); continue; }
                if (a.ArgRequired && arg.Length == 0) { errors.Add($"{at}（{a.Label}）要写{a.ArgHint.Split('（')[0]}"); continue; }
                switch (a.Key)
                {
                    case SlashActions.Panel when arg.Length > 0 && !SlashActions.PanelTabs.Contains(arg):
                        errors.Add($"{at}：主面板只有 {string.Join(" / ", SlashActions.PanelTabs)} 这几栏"); break;
                    case SlashActions.Screenshot when SlashActions.ParseScope(arg) == null:
                        errors.Add($"{at}：截图的范围只能填「这块屏」「框选」或「全部屏幕」"); break;
                    case SlashActions.Hush when SlashActions.ParseHush(arg, out _) == null:
                        errors.Add($"{at}：安静的时间只能填分钟数（1~1440）、「今晚」或「恢复」"); break;
                    case SlashActions.Focus when arg.Length > 0 && !(arg is "停" or "停止" or "番茄" or "番茄钟") && !(double.TryParse(arg.Replace("分钟", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double fm) && fm >= 5 && fm <= 180):
                        errors.Add($"{at}：专心计时只能填分钟数（5~180）或「停」，不填就是番茄钟"); break;
                    case SlashActions.Wait when SlashActions.ParseWait(arg) == null:
                        errors.Add($"{at}：等待的秒数要在 1~30 之间"); break;
                    case SlashActions.Open when !SlashActions.IsOpenable(arg):
                        errors.Add($"{at}：只能打开 http(s) 网址或者本机路径"); break;
                    case SlashActions.Run:
                        warnings.Add($"{at}会在你的电脑上执行命令：{Txt.Brief(arg, 60)}"); break;
                }
            }
            if ((cmd.Say ?? "").Length > 200) errors.Add("她说的那句话太长了（最多 200 字）");
            return (errors, warnings);
        }
    }

    /// <summary>新建指令时可以挑的模板（设置页「从模板新建」）。挑了先进编辑器，改好再存。</summary>
    public static class SlashTemplates
    {
        public sealed record Template(string Title, string Hint, SlashCommand Command);

        public static IReadOnlyList<Template> All => new[]
        {
            new Template("晚安", "安静到明早，再熄屏", new SlashCommand { Names = new List<string> { "/晚安" }, Note = "晚安",
                Steps = new List<SlashStep> { new SlashStep(SlashActions.Hush, "今晚"), new SlashStep(SlashActions.MonitorOff) }, Say = "晚安，明天见。" }),
            new Template("别吵我", "让她安静两小时", new SlashCommand { Names = new List<string> { "/别吵" }, Note = "安静两小时",
                Steps = new List<SlashStep> { new SlashStep(SlashActions.Hush, "120") }, Say = "那我不吵你了，加油。" }),
            new Template("框一块截图", "框选一块屏幕，截图后保存并复制", new SlashCommand { Names = new List<string> { "/框" }, Note = "框选截图",
                Steps = new List<SlashStep> { new SlashStep(SlashActions.Screenshot, "框选") } }),
            new Template("打开网址", "直接打开常去的网页", new SlashCommand { Names = new List<string> { "/搜" }, Note = "打开网页",
                Steps = new List<SlashStep> { new SlashStep(SlashActions.Open, "https://www.bing.com") } }),
            new Template("快捷一句话", "替你对她说一句，她会回", new SlashCommand { Names = new List<string> { "/早" }, Note = "早安",
                Steps = new List<SlashStep> { new SlashStep(SlashActions.Ask, "早上好呀") } }),
            new Template("打开回忆册", "打开主面板，直接进入回忆册", new SlashCommand { Names = new List<string> { "/回忆" }, Note = "回忆册",
                Steps = new List<SlashStep> { new SlashStep(SlashActions.Panel, "回忆册") } }),
            new Template("执行一条命令", "打开程序、运行脚本（遇到危险命令会先问你）", new SlashCommand { Names = new List<string> { "/记事本" }, Note = "记事本",
                Steps = new List<SlashStep> { new SlashStep(SlashActions.Run, "notepad") } }),
        };
    }

    /// <summary>
    /// 让她帮你写一条指令：他说想要什么，模型写一个 JSON 草稿，解析成 <see cref="SlashCommand"/> 放进编辑器——他看过、改过才存，不会自己生效。
    /// </summary>
    public static class SlashDraft
    {
        public const string Purpose = "slash";

        /// <summary>给模型的规矩：能用的动作、格式、别用的名字。off：哪些动作的功能关着，不跟她提。</summary>
        public static string System(IEnumerable<string> taken, Func<string, bool> off = null)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("你在帮用户写一条桌宠聊天框里的快捷指令（斜杠指令）。按用户的描述，只输出一个 JSON 对象，不加解释、不加代码块。");
            sb.AppendLine("格式：{\"names\":[\"/名字\"],\"steps\":[{\"action\":\"动作\",\"arg\":\"参数\"}],\"say\":\"做完桌宠说的一句，可空\",\"note\":\"几个字的说明\"}");
            sb.AppendLine("能用的动作（action：做什么；arg 怎么写）：");
            foreach (var a in SlashActions.All.Where(a => off?.Invoke(a.Key) != true))
                sb.AppendLine($"- {a.Key}：{a.Label}" + (a.ArgHint.Length > 0 ? $"；arg：{a.ArgHint}" : "；arg 不用写"));
            sb.AppendLine($"规则：名字以 / 开头，/ 后面 1~6 个字，不带空格，不用这些已经被占的：{string.Join(" ", (taken ?? Enumerable.Empty<string>()).Concat(SlashConfig.Reserved).Distinct())}；");
            sb.AppendLine($"最多 {SlashConfig.MaxSteps} 步；能用别的动作做到就别用 run；run 只写 Windows cmd 命令，绝不写删除、格式化、关机这类危险命令；");
            sb.Append("say 简短、口语，可以空着。做不到的事，steps 写空数组，note 里说明为什么。");
            return sb.ToString();
        }

        /// <summary>
        /// 把模型的回复解析成指令：去掉代码块标记、取第一个 { 到最后一个 }，名字没带 / 的补上。
        /// 解析不了返回 null 并给出原因；解析出来的还要再过 <see cref="SlashConfig.Check"/>。
        /// </summary>
        public static SlashCommand Parse(string reply, out string error)
        {
            error = null;
            string t = (reply ?? "").Trim();
            int a = t.IndexOf('{'), b = t.LastIndexOf('}');
            if (a < 0 || b <= a) { error = "她没有写出指令：" + Txt.Brief(t, 60); return null; }
            try
            {
                var c = JsonSerializer.Deserialize<SlashCommand>(t.Substring(a, b - a + 1), JsonOptions.Config);
                if (c == null) { error = "她写的内容无法识别"; return null; }
                c.Id = null; c.Action = null; c.Run = null;
                c.Names = (c.Names ?? new List<string>()).Select(n => (n ?? "").Trim()).Where(n => n.Length > 0)
                    .Select(n => n[0] == '/' || n[0] == '／' ? n : "/" + n).Distinct().ToList();
                c.Steps = (c.Steps ?? new List<SlashStep>()).Where(s => s != null && !string.IsNullOrWhiteSpace(s.Action))
                    .Select(s => new SlashStep(s.Action.Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(s.Arg) ? null : s.Arg.Trim())).ToList();
                if (c.Steps.Count == 0) { error = "她说做不到" + (string.IsNullOrWhiteSpace(c.Note) ? "" : "：" + c.Note.Trim()); return null; }
                return c;
            }
            catch (JsonException) { error = "她写的格式不对：" + Txt.Brief(t, 60); return null; }
        }
    }
}
