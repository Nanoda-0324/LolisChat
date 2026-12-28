using System;
using System.IO;
using System.Linq;
using System.Text;

/// <summary>开源要带的几样东西：许可证、给新用户的默认人设、VPet 里显示的 mod 介绍、版本号、图标、打包。</summary>
internal static partial class Program
{
    private static void RepoTests()
    {
        Console.WriteLine("[仓库] 许可证、默认人设、mod 介绍");
        string root = RepoRoot();
        Check(File.Exists(Path.Combine(root, "LICENSE")) && File.ReadAllText(Path.Combine(root, "LICENSE")).StartsWith("MIT License"), "许可证：MIT");

        string persona = Path.Combine(root, "defaults", "persona.txt");
        byte[] raw = File.Exists(persona) ? File.ReadAllBytes(persona) : Array.Empty<byte>();
        string text = Encoding.UTF8.GetString(raw);
        Check(raw.Length > 0 && !(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) && !text.Contains('\r'), "默认人设在，UTF-8 不带 BOM，换行是 LF");
        Check(text.Contains("萝莉斯") && text.Contains("主人") && text.Length > 300, "默认人设是完整的萝莉斯，不是一句话");
        Check(File.ReadAllText(Path.Combine(root, "LolisChat.csproj")).Contains(@"<EmbeddedResource Include=""defaults\persona.txt"" LogicalName=""LolisChat.defaults.persona.txt"""),
            "默认人设编进 dll（资源名和插件里取的一致）");

        // VPet 的代码插件检测不认得的资源（比如 .svg）会让整个 mod 不加载。真照它的检测跑一遍的是 tools/ModCheck.ps1
        var inside = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(root, "LolisChat.csproj")), @"<(?:EmbeddedResource|Resource) Include=""([^""]+)""").Select(x => x.Groups[1].Value).ToList();
        Check(inside.Count > 0 && inside.All(f => Path.GetExtension(f) is ".txt" or ".json" or ".xml" or ".lps" or ".csv" or ".png"), "编进 dll 的只有 VPet 检测认得的文件：" + string.Join("、", inside));

        string info = File.ReadAllText(Path.Combine(root, "mod", "info.lps"));
        Check(!info.Contains("MeiChat") && info.Contains("萝莉斯"), "VPet 里显示的 mod 介绍不再提 MeiChat");

        // 版本号：csproj 是准，info.lps（VPet 的写法 2.0.0 → 20000）和 CHANGELOG 最上面一节跟着它
        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(root, "LolisChat.csproj")), @"<Version>(\d+)\.(\d+)\.(\d+)</Version>");
        Check(m.Success, "LolisChat.csproj 写了版本号");
        if (m.Success)
        {
            string ver = $"{m.Groups[1].Value}.{m.Groups[2].Value}.{m.Groups[3].Value}";
            int lps = int.Parse(m.Groups[1].Value) * 10000 + int.Parse(m.Groups[2].Value) * 100 + int.Parse(m.Groups[3].Value);
            Check(info.Contains($"ver#{lps}:|"), $"mod/info.lps 的 ver 是 {lps}（= {ver}）");
            string changelog = Path.Combine(root, "CHANGELOG.md");
            string top = File.Exists(changelog) ? File.ReadLines(changelog).FirstOrDefault(l => l.StartsWith("## ")) : null;
            Check(top != null && top.StartsWith("## " + ver), $"CHANGELOG.md 最上面一节是 {ver}");
        }

        // LolisChat 添的两样玩耍：名字和代码里认的一致，类型是玩耍（学习、工作要套餐），部署和打包都带上
        string pet = File.ReadAllText(Path.Combine(root, "mod", "pet", "vup.lps"));
        var works = pet.Split('\n').Where(l => l.StartsWith("work:")).ToList();
        Check(pet.StartsWith("pet#vup:|path#vup:|") && works.Count == 2 && works.All(l => l.Contains("|Type#Play:|") && LolisChat.Features.Life.Hobbies.Is(l.Split("Name#")[1].Split(':')[0])), "mod/pet/vup.lps：两样玩耍");
        Check(new[] { "deploy.ps1", "pack.ps1" }.All(f => File.ReadAllText(Path.Combine(root, f)).Contains(@"$root\mod\pet")), "…部署、打包都带上它");

        // 图标：VPet 的 MOD 管理和创意工坊用 mod/icon.png（PNG，宽高从文件头读）
        byte[] png = File.Exists(Path.Combine(root, "mod", "icon.png")) ? File.ReadAllBytes(Path.Combine(root, "mod", "icon.png")) : Array.Empty<byte>();
        int W(int at) => png.Length > at + 3 ? (png[at] << 24) | (png[at + 1] << 16) | (png[at + 2] << 8) | png[at + 3] : 0;
        Check(png.Length > 24 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G' && W(16) == 512 && W(20) == 512, "mod/icon.png 是 512×512 的 PNG");
        Check(File.Exists(Path.Combine(root, "pack.ps1")) && File.ReadAllText(Path.Combine(root, "libs", "THIRD-PARTY.md")).Contains("Copyright (c) 2017 Andreas Pardeike"),
            "打包脚本在；Harmony 的许可证全文跟着发布包走");
    }

    /// <summary>
    /// 分层守门（ARCHITECTURE「分层」）：内核只用 .NET；共用件不碰领域；领域之间不直接引用，要协作走内核。
    /// 编译期只拦得住「用了 VPet」，同一个程序集里的互相引用要靠这里扫源码。已知的例外写在 Allowed 里，ARCHITECTURE「已知的欠账」里有一行。
    /// </summary>
    private static void LayerTests()
    {
        Console.WriteLine("[仓库] 分层：内核不碰上层，共用件不碰领域，领域之间不直接引用");
        string src = Path.Combine(RepoRoot(), "src");
        var bad = new System.Collections.Generic.List<string>();
        var allowed = Array.Empty<(string file, string ns)>();   // 已知的例外（有的话写在这里，ARCHITECTURE「已知的欠账」里也写一行）
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(src, file);
            var usings = File.ReadLines(file).Select(l => l.Trim()).Where(l => l.StartsWith("using ") && !l.StartsWith("using (") && !l.StartsWith("using var"))
                .Select(l => l.Substring(6).TrimEnd(';').Split('=').Last().Trim()).ToList();
            bool Uses(string ns) => usings.Any(u => u == ns || u.StartsWith(ns + "."));
            if (rel.StartsWith(@"Kernel\") && (Uses("LolisChat.Core") || Uses("LolisChat.Features") || Uses("LolisChat.Plugin") || Uses("System.Windows") || usings.Any(u => u.StartsWith("VPet"))))
                bad.Add(rel + "（内核用了上层）");
            if (rel.StartsWith(@"Core\") && (Uses("LolisChat.Features") || Uses("LolisChat.Plugin")))
                bad.Add(rel + "（共用件用了领域）");
            if (rel.StartsWith(@"Features\"))
            {
                string own = "LolisChat.Features." + rel.Split('\\')[1];
                foreach (var u in usings.Where(u => u.StartsWith("LolisChat.Features.") && u != own && !u.StartsWith(own + ".")))
                    if (!allowed.Contains((rel, u))) bad.Add($"{rel}（用了 {u}）");
                if (Uses("LolisChat.Plugin")) bad.Add(rel + "（领域用了插件层）");
            }
        }
        Check(bad.Count == 0, "分层没有越级" + (bad.Count == 0 ? "" : "：" + string.Join("；", bad)));

        // 时间：插件层里她感知的「现在」走内核时钟（模块 _k.Clock.Now，界面 host.Now）；只有下面这些用真实时间
        // （气泡倒计时、防连点、文件名时间戳、原始感知、样例数据）。新文件要用真实时间，加进这里并说明为什么
        var realTime = new[]
        {
            @"Plugin\LolisChatPlugin.cs", @"Plugin\LolisChatPlugin.Data.cs", @"Plugin\LolisChatPlugin.Debug.cs",
            @"Plugin\Features\Expression\PetBubble.cs", @"Plugin\Features\Expression\CompanionLayer.cs", @"Plugin\Features\Expression\FloatBlocks.cs", @"Plugin\Features\Expression\ShowModule.cs",
            @"Plugin\Features\Expression\BubbleHoldModule.cs", @"Plugin\Features\Abilities\WorkbenchView.cs", @"Plugin\Features\Abilities\WorkbenchView.Projects.cs",
            @"Plugin\Features\Abilities\McpModule.cs", @"Plugin\Windows\Screenshot.cs", @"Plugin\Features\Maintenance\DiagnosticReport.cs",
            @"Plugin\Features\Maintenance\LayoutMigration.cs", @"Plugin\Features\Maintenance\RestartChannel.cs", @"Plugin\Features\Maintenance\SaveSwapModule.cs",
            @"Plugin\Features\Senses\Presence.cs", @"Plugin\Features\Senses\AudioSessions.cs", @"Plugin\Features\Bond\QuestBookParts.cs",
            @"Plugin\Panel\PanelSample.cs", @"Plugin\Panel\WelcomeWindow.cs",
        };
        var clockBad = Directory.EnumerateFiles(Path.Combine(src, "Plugin"), "*.cs", SearchOption.AllDirectories)
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"DateTime\.Now\b"))
            .Select(f => Path.GetRelativePath(src, f)).Where(r => !realTime.Contains(r)).ToList();
        Check(clockBad.Count == 0, "插件层她感知的时间都走内核时钟" + (clockBad.Count == 0 ? "" : "：" + string.Join("；", clockBad)));

        // 道具的用法 VPet 登记得比插件晚，用的是不许重名的 Add：我们替它建了格子，玩具、邮件、工具就全用不了
        var slots = new System.Text.RegularExpressions.Regex(@"UseAction(\[[^\]]+\]\s*=[^=]|\.(Try)?Add\()");
        var taken = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => slots.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();
        Check(taken.Count == 0, "不替 VPet 建道具用法的格子（Item.UseAction），只往它建好的里面插" + (taken.Count == 0 ? "" : "：" + string.Join("；", taken)));

        // 「过了多久」的冷却判断都走 Later.Within：手写 (now - 上次).TotalMinutes < 多少，时钟往回拨过就一直算「刚刚」
        var cooldown = new System.Text.RegularExpressions.Regex(@"\((now|_clock\.Now|_k\.Clock\.Now) - _?[A-Za-z][\w.]*\)\.Total(Seconds|Minutes|Hours|Days) < ");
        var handmade = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (at: Path.GetFileName(f) + ":" + (i + 1), l)))
            .Where(x => cooldown.IsMatch(x.l) && !x.l.Contains("s.At).TotalMinutes < JustNowMinutes")).Select(x => x.at).ToList();
        Check(handmade.Count == 0, "冷却判断都走 Later.Within" + (handmade.Count == 0 ? "" : "：" + string.Join("；", handmade)));

        PaidLinesTests(src);

        // 斜杠指令「打开主面板」能写的栏名，就是主面板真有的那几栏
        string panel = File.ReadAllText(Path.Combine(src, @"Plugin\Panel\MainPanel.cs"));
        var tabs = System.Text.RegularExpressions.Regex.Matches(panel, @"public const string (\w+) = ""([^""]+)"";").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var shown = System.Text.RegularExpressions.Regex.Matches(panel.Split('\n').First(l => l.Contains("glyph)[] Tabs =")), @"\((\w+), """).Select(m => tabs[m.Groups[1].Value]).ToList();
        Check(shown.Count > 3 && shown.SequenceEqual(LolisChat.Features.Abilities.SlashActions.PanelTabs), "主面板的栏和斜杠指令认的栏名一样", string.Join("、", shown));

        // 界面上的小数、百分比、千分位按中文写法（Num.Format / Num.Culture），不跟系统语言走
        var ui = new[] { "Settings", "Panel", "Windows" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(src, "Plugin", d), "*.cs", SearchOption.AllDirectories));
        var spec = new System.Text.RegularExpressions.Regex(@":(P[0-9]?|F[0-9]|N[0-9]|0\.[0-9#]+)\}|ToString\(""(P|F|N)?[0-9]?(0\.[0-9#]+)?""\)");
        var numBad = ui.SelectMany(f => File.ReadLines(f).Select((l, i) => (f, l, i)))
            .Where(x => spec.IsMatch(x.l) && !x.l.Contains("Num.") && !x.l.Contains("InvariantCulture"))
            .Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.i + 1}").ToList();
        Check(numBad.Count == 0, "界面上的数字按中文写法" + (numBad.Count == 0 ? "" : "：" + string.Join("；", numBad)));

        // 日期拼成字符串（文件名、按天的键、给人看的日期）不跟系统日历走：泰国系统默认佛历，2026 年会写成 2569 年；有的区域时间分隔符不是冒号
        var dateFmt = new System.Text.RegularExpressions.Regex(@"ToString\(""[^""]*(yyyy|MM|dd|HH|mm|ss)[^""]*""\)|DateTime\.TryParse\([^,()]+, out");
        var dateBad = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, l, i)))
            .Where(x => dateFmt.IsMatch(x.l)).Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.i + 1}").ToList();
        Check(dateBad.Count == 0, "日期格式不跟系统日历走（ToString 带 CultureInfo.InvariantCulture）" + (dateBad.Count == 0 ? "" : "：" + string.Join("；", dateBad)));

        // 读 JSON 数据文件走 StateFile / AtomicFile.ReadJson（ARCHITECTURE「数据文件怎么读写」）：手写的 Deserialize(File.ReadAllText(…))
        // 分不清「没有」和「暂时读不到」，存盘时会把好好的原文件盖成空的。下面这些解析的不是一整个数据文件，或者读坏了会抛出、不会写回：
        var parseOk = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"Kernel\Base\AtomicFile.cs",                                                // 就是它
            @"Core\ConfigFile.cs", @"Core\LolisConfig.cs", @"Core\ModelProfiles.cs", @"Core\JsonFile.cs",   // 给人改的配置：读坏了抛出、沿用上一份；models.json 自带备份
            @"Plugin\LolisSettings.cs",                                                  // 导入旧版设置：只读
            @"Features\Dialogue\ChatArchive.cs", @"Kernel\Journal\JournalBook.cs",     // 一行一条，坏一行跳一行
            @"Features\Abilities\SlashCommands.cs", @"Plugin\Features\Life\ResearchModule.cs",   // 解析的是一段字符串（命令里的、活儿上挂的）
            @"Features\Expression\ChatPics.cs",                                          // 自带的说明表：只读，读坏了抛出，不写回
        };
        var jsonRead = new System.Text.RegularExpressions.Regex(@"JsonSerializer\.Deserialize<|JsonNode\.Parse\((System\.IO\.)?File\.ReadAllText");
        var jsonBad = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !parseOk.Contains(Path.GetRelativePath(src, f)))
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, l, i)))
            .Where(x => jsonRead.IsMatch(x.l)).Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.i + 1}").ToList();
        Check(jsonBad.Count == 0, "数据文件都走 StateFile / AtomicFile.ReadJson，不手写读 JSON" + (jsonBad.Count == 0 ? "" : "：" + string.Join("；", jsonBad)));

        // 官方不许 mod 直接改钱、经验、属性、好感（mod\0000_core\Mod Balance Rules.md）。只有「心气和 VPet 心情挂钩」碰心情，而且只往下压、还也只还压掉的（FeelingHold）
        var stats = new System.Text.RegularExpressions.Regex(@"\.(Money|Exp|Likability|Health|Strength|StrengthFood|StrengthDrink|StoreStrength\w*|Feeling|Level|LevelMax)\s*(\+=|-=|\*=|=(?![=>]))|(?<!存档)\.(FeelingChange|StrengthChange\w*|EatFood|TakeItem\w*)\(");
        var touched = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadLines(f).Where(l => !l.TrimStart().StartsWith("//") && stats.IsMatch(l)).Select(l => Path.GetFileName(f) + "：" + l.Trim())).ToList();
        var gives = touched.Where(l => !l.StartsWith("FeelingPress.cs：") && !l.StartsWith("CompanionModule.cs：s.FeelingChange(-")).ToList();
        Check(gives.Count == 0 && touched.Count == 3, "不直接改 VPet 的钱、经验、属性、好感" + (gives.Count == 0 ? $"（{touched.Count} 处）" : "：" + string.Join("；", gives)));

        // 她叫什么跟着 VPet 设置走（Who.Name）：代码里只在 Who 写一次默认名。例外是默认的画、笔记文件夹名（改名不搬她的画）；注释不算
        var nameBad = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(src, f).Equals(@"Core\Who.cs", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, l, i)))
            .Where(x => !x.l.TrimStart().StartsWith("//") && x.l.Replace("萝莉斯的画", "").Replace("萝莉斯的笔记", "").Contains("萝莉斯"))
            .Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.i + 1}").ToList();
        Check(nameBad.Count == 0, "她的名字只写在 Who 里，别处用 Who.Name" + (nameBad.Count == 0 ? "" : "：" + string.Join("；", nameBad)));
    }

    /// <summary>仓库根目录：从测试程序所在的地方往上找 LolisChat.csproj。</summary>
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "LolisChat.csproj"))) return dir.FullName;
        throw new InvalidOperationException("找不到仓库根目录（LolisChat.csproj）");
    }
}
