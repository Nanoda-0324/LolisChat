#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;

/// <summary>丙组隐私与安全修复回归测试：诊断脱敏、跨域名密钥隔离、聊天文件工具边界、危险命令绕过。</summary>
internal static partial class Program
{
    private static async Task FixTestsPrivacySecurity()
    {
        Check(Diagnosis.EndpointKind("http://localhost:1234") == "本机接口"
            && Diagnosis.EndpointKind("http://127.0.0.1/v1") == "本机接口", "诊断：本机接口单独分类");
        DiagnosisScrubTests();
        PrefixedSecretNameTests();
        TightSecretTests();
        CrossDomainKeyTests();
        await ChatFileBoundaryTests();
        DangerousCommandFixTests();
    }

    /// <summary>环境变量、配置里的密钥名常带前缀（OPENAI_API_KEY、dbPassword），发给中转站和写日志前都要遮住。</summary>
    private static void PrefixedSecretNameTests()
    {
        Console.WriteLine("[隐私安全] 带前缀的密钥名");
        var c = new PrivacyConfig();
        foreach (string line in new[] { "OPENAI_API_KEY=abc123def", "DB_PASSWORD=hunter22", "client_secret: hunter22", "dbPassword=hunter22", "refresh_token=abc123def", "AWS_SECRET_ACCESS_KEY=wJalrXUtnFEMI/K7MD", "password=hunt}er22" })
        {
            string value = line.Substring(line.IndexOfAny(new[] { '=', ':' }) + 1).Trim();
            string sent = PrivacyGuard.Scrub(line, c), logged = Log.Redact(line);
            Check(!sent.Contains(value) && !sent.Contains("er22") && !logged.Contains(value) && !logged.Contains("er22"), "带前缀的密钥名也遮：" + line.Split('=', ':')[0]);
        }
        Check(Log.Redact("{token:abcd1234}") == "{token:…}", "值后面的右花括号留着");
        Check(PrivacyGuard.Scrub("max_tokens: 4096", c) == "max_tokens: 4096" && Log.Redact("max_tokens: 4096") == "max_tokens: 4096", "max_tokens 不是密钥，不动");
    }

    /// <summary>密钥、手机号紧挨着汉字写，或者换个写法，也要遮住。下面的密钥都是编的。</summary>
    private static void TightSecretTests()
    {
        Console.WriteLine("[隐私安全] 紧挨着汉字的、换了写法的也遮");
        var c = new PrivacyConfig();
        foreach (var (line, secret) in new[]
        {
            ("这是sk-1234567890abcdef别外传", "1234567890abcdef"), ("my_sk-1234567890abcdef", "1234567890abcdef"), ("请求头Bearer eyJ1234567890abcd", "1234567890abcd"),
            ("密文是dpapi:AQAAANCMnd8BFdERjHoAwE", "AQAAANCMnd8"), ("打开http://admin:secret123@127.0.0.1:8080", "secret123"), ("redis://:secret123@10.0.0.5:6379", "secret123"),
            ("令牌eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c好了", "SflKxwRJSMeKKF2QT4"), ("Authorization: Token my_api-token_123456", "my_api-token"),
            ("-----BEGIN PGP PRIVATE KEY BLOCK-----\nabcdef\n-----END PGP PRIVATE KEY BLOCK-----", "abcdef"),
        })
            Check(!PrivacyGuard.Scrub(line, c).Contains(secret) && !Log.Redact(line).Contains(secret), "发出去、写日志都遮：" + line.Split('\n')[0].Substring(0, Math.Min(14, line.Length)));
        foreach (string phone in new[] { "13812345678", "138-1234-5678", "138 1234 5678", "+86 138-1234-5678", "008613812345678", "电话13812345678呀" })
            Check(PrivacyGuard.Scrub(phone, c).Contains("[已隐去:手机号]"), "手机号换个写法也遮：" + phone);
        Check(PrivacyGuard.Scrub("My server IP is 8.8.8.8.", c) == "My server IP is [已隐去:IP].", "公网 IP 后面跟着句号也遮，句号留着");
        foreach (string plain in new[] { "task-1234567890abcdef", "risk-assessment-for-the-project", "desk-lamp-with-long-name", "1.2.3.4.5", "2026-1223-0123", "版本 10.0.26300", "138 1234-5678" })
            Check(PrivacyGuard.Scrub(plain, c) == plain && Log.Redact(plain) == plain, "平常的字不动：" + plain);
    }

    private static void DiagnosisScrubTests()
    {
        Console.WriteLine("[隐私安全] 诊断报告脱敏 & 共用密钥正则");

        // 1. 网址统一只留协议占位（包括官方域名、私有域名、IPv6 字面量、非 http 协议、带端口/查询参数）
        string urls = Diagnosis.Scrub("a=https://api.deepseek.com/v1/chat/completions；b=http://192.168.1.1:8080/api?k=1；c=ws://nas.local:9000/s；d=wss://private.internal/x；e=file:///C:/Users/阿林/secret.txt；f=ftp://box.corp/a；g=http://[::1]:8080/secret/path；h=(https://example.org/p)");
        Check(urls.Contains("https://…") && urls.Contains("http://…") && urls.Contains("ws://…") && urls.Contains("wss://…") && urls.Contains("file://…") && urls.Contains("ftp://…")
            && urls.Contains("g=http://…") && urls.Contains("h=(https://…)")
            && !urls.Contains("api.deepseek.com") && !urls.Contains("192.168.1.1") && !urls.Contains("nas.local") && !urls.Contains("private.internal") && !urls.Contains("阿林") && !urls.Contains("box.corp") && !urls.Contains("/secret/path"),
            "网址：所有协议、官方/私有域名和 IPv6 字面量统一只留协议占位，不吞中文分号和外层括号");

        // 2. 用户目录：反斜杠、正斜杠、双反斜杠、/Users、/home
        string dirs = Diagnosis.Scrub(@"C:\Users\阿林\a.txt；C:/Users/Bob/b.txt；C:\\Users\\Carol\\c.txt；/Users/Dave/d.txt；/home/erin/.ssh/id_rsa");
        Check(!dirs.Contains("阿林") && !dirs.Contains("Bob") && !dirs.Contains("Carol") && !dirs.Contains("Dave") && !dirs.Contains("erin")
            && dirs.Contains(@"%USERPROFILE%\a.txt") && dirs.Contains("%USERPROFILE%/b.txt") && dirs.Contains(@"%USERPROFILE%\\c.txt") && dirs.Contains("%USERPROFILE%/d.txt") && dirs.Contains("%USERPROFILE%/.ssh/id_rsa"),
            "用户目录：反斜杠、正斜杠、双反斜杠及 /Users /home 都遮掉");

        // 3. 裸 IPv4（含私网/回环/CGNAT/fake-ip/公网）与 IPv6（含紧贴冒号与带 zone 的方括号写法）
        string ips = Diagnosis.Scrub("v4: 192.168.1.1 10.0.0.5 172.16.2.3 127.0.0.1 100.64.0.1 198.18.0.5 8.8.8.8；v6: 2001:db8::1 fe80::1%12 [::1]:8080 [fe80::1%eth0]:8080 ::ffff:192.168.1.1 host:2001:db8::1 监听:fe80::1 addr:::1；时间 12:30:00");
        Check(!ips.Contains("192.168.1.1") && !ips.Contains("10.0.0.5") && !ips.Contains("172.16.2.3") && !ips.Contains("127.0.0.1") && !ips.Contains("100.64.0.1")
            && !ips.Contains("198.18.0.5") && !ips.Contains("8.8.8.8") && !ips.Contains("2001:db8::1") && !ips.Contains("fe80::1") && !ips.Contains("[::1]:8080") && !ips.Contains(":::1") && !ips.Contains("eth0")
            && ips.Contains("（IP）") && ips.Contains("12:30:00"),
            "裸 IP：公私网 IPv4 和 IPv6（含紧贴冒号、%zone）都遮掉，时间 12:30:00 不误伤");
        Check(Diagnosis.Scrub("[IO.Directory]::Delete") == "[IO.Directory]::Delete", "IPv6 候选不误伤 :: 方法调用");

        // 4. 裸私有域名（无协议）
        string priv = Diagnosis.Scrub("连不上 nas.local:8080 router.lan app.internal db.home.arpa wiki.intranet sso.corp my.tail1234.ts.net");
        Check(!priv.Contains("nas.local") && !priv.Contains("router.lan") && !priv.Contains("app.internal") && !priv.Contains("db.home.arpa")
            && !priv.Contains("wiki.intranet") && !priv.Contains("sso.corp") && !priv.Contains("ts.net") && priv.Contains("（私有域名）"),
            "私有域名：无协议也遮掉");

        // 5. 工作台任务名、项目名、项目目录、斜杠指令和命令只留类别和成败
        string c1 = Diagnosis.Scrub("[2026-12-19 10:00:00] run_command：退出码 1，curl -H 'Authorization: Bearer secret123456' https://api.corp/x");
        string c2 = Diagnosis.Scrub("[2026-12-19 10:00:00] run_command：超时，powershell -Command Get-Content C:\\Users\\Bob\\pw.txt");
        string c3 = Diagnosis.Scrub("[2026-12-19 10:00:00] run_command：命中「递归删除」，问他。命令：rd /s /q D:\\secret");
        string c4 = Diagnosis.Scrub("[2026-12-19 10:00:00] 工作台：一轮结束（帮我排查登录失败（生产库））");
        string c5 = Diagnosis.Scrub("[2026-12-19 10:00:00] 工作台：她从聊天打开了工作台（修复密钥错误）");
        string c6 = Diagnosis.Scrub("[2026-12-19 10:00:00] 工作台：没切到「私密项目」（当前项目的记录存不上）：boom");
        string c7 = Diagnosis.Scrub("[2026-12-19 10:00:00] 斜杠指令：危险命令没让跑 rm -rf D:\\secret");
        string c8 = Diagnosis.Scrub("[2026-12-19 10:00:00] 工作台：切到项目「报错排查」（D:\\Clients\\SecretApp，记录 3 条）");
        string c9 = Diagnosis.Scrub("[2026-12-19 10:00:00] 斜杠指令：/清理 → 安静 60 分钟 → 跑命令 rm -rf D:\\secret；她说「好」"), c10 = Diagnosis.Scrub("[2026-12-19 10:00:00] 斜杠指令：/清理 → 安静 60 分钟 → 执行命令 rm -rf D:\\secret；她说「好」");
        Check(c1.Contains("run_command：退出码 1（命令已遮）") && !c1.Contains("curl") && !c1.Contains("secret123456"), "run_command 退出码：只留类别和结果");
        Check(c2.Contains("run_command：超时（命令已遮）") && !c2.Contains("Get-Content") && !c2.Contains("pw.txt"), "run_command 超时：只留类别和结果");
        Check(c3.Contains("run_command：命中「递归删除」，问他（命令已遮）") && !c3.Contains("D:\\secret"), "run_command 命中确认：遮掉命令正文");
        Check(c4.Contains("工作台：一轮结束（任务已遮）") && !c4.Contains("生产库"), "工作台结束：遮掉任务名（含内层括号）");
        Check(c5.Contains("工作台：她从聊天打开了工作台（任务已遮）") && !c5.Contains("修复密钥错误"), "工作台打开：遮掉任务名");
        Check(c6.Contains("工作台：没切到「…」") && !c6.Contains("私密项目"), "工作台项目名：短名也遮掉");
        Check(c7.Contains("斜杠指令：危险命令没让跑（命令已遮）") && !c7.Contains("D:\\secret"), "斜杠指令危险命令：遮掉命令正文");
        Check(c8.Contains("工作台：切到项目「…」（目录已遮，记录 3 条）") && !c8.Contains("报错排查") && !c8.Contains("SecretApp"), "工作台切换项目：项目名和目录都遮掉，保留记录条数");
        Check(Array.TrueForAll(new[] { c9, c10 }, c => c.Contains("执行命令（命令已遮）") && !c.Contains("D:\\secret")), "斜杠指令描述里的执行命令（旧日志写的是跑命令）：遮掉命令正文");

        // 6. 共用密钥和联系方式规则
        string sec = Diagnosis.Scrub("pem -----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----；ghp_1234567890abcdefghij；AKIAIOSFODNN7EXAMPLE；11010119900101123X；4111 1111 1111 1111；13812345678");
        Check(!sec.Contains("PRIVATE KEY") && !sec.Contains("ghp_1234") && !sec.Contains("AKIAIOSFODNN7EXAMPLE")
            && !sec.Contains("11010119900101123X") && !sec.Contains("4111 1111") && !sec.Contains("13812345678"),
            "诊断报告复用 PrivacyGuard 的私钥/常见前缀密钥/身份证/银行卡/手机号脱敏");
        Check(Log.Redact("ghp_1234567890abcdefghij AKIAIOSFODNN7EXAMPLE http://u:p1234@a.test") == "ghp_… AKIA… http://…@a.test",
            "Log.Redact 共用规则后也遮住 ghp_/AKIA/URL 账号密码");
    }

    private static void CrossDomainKeyTests()
    {
        Console.WriteLine("[隐私安全] 密钥不跨域名复用");

        // 1. SameHost
        Check(PrivacyGuard.SameHost("https://api.example.com/v1", "https://api.example.com/v1/chat/completions"), "SameHost：同协议同主机名");
        Check(PrivacyGuard.SameHost("https://API.EXAMPLE.COM/v1", "https://api.example.com/v2"), "SameHost：大小写无关");
        Check(!PrivacyGuard.SameHost("https://evil.example/v1", "https://api.example.com/v1"), "SameHost：不同域名");
        Check(!PrivacyGuard.SameHost("https://sub.api.example.com/v1", "https://api.example.com/v1"), "SameHost：子域名不算相同");
        Check(!PrivacyGuard.SameHost("http://api.example.com/v1", "https://api.example.com/v1"), "SameHost：https 降级 http 不算相同");
        Check(!PrivacyGuard.SameHost("", ""), "SameHost：空串不算相同");

        // 2. SeeImageTool.Route
        var cur = new LolisConfig { ApiBaseUrl = "https://api.deepseek.com", ApiKey = "sk-chat-secret", Model = "deepseek-flash", Profile = "DeepSeek" };
        var diffVision = SeeImageTool.Route(cur, new VisionConfig { Endpoint = "https://vl.other.example/v1", Model = "vl-m" }, "", null);
        var ownKeyVision = SeeImageTool.Route(cur, new VisionConfig { Endpoint = "https://vl.other.example/v1", Model = "vl-m" }, "vl-own-key", null);
        var sameHostVision = SeeImageTool.Route(cur, new VisionConfig { Endpoint = "https://api.deepseek.com/v1" }, "", null);
        Check(diffVision.ApiKey == "" && ownKeyVision.ApiKey == "vl-own-key" && sameHostVision.ApiKey == "sk-chat-secret",
            "看图 Route：异域名没填密钥时不继承，单独填了用自己的，同域名才继承");

        // 3. SearchProviders.Target（旧版 tavily.key 不跨域名发）
        var diffSearch = SearchProviders.Target(new SearchConfig { Provider = SearchProviders.Tavily, Endpoint = "https://evil.example/search" }, "", "tvly-legacy-secret", "");
        var diffLegacy = SearchProviders.Target(new SearchConfig { Provider = SearchProviders.Tavily, Endpoint = "https://evil.example/search" }, "", "tvly-legacy-secret", "https://relay.example/search");
        var sameLegacy = SearchProviders.Target(new SearchConfig { Provider = SearchProviders.Tavily, Endpoint = "https://api.tavily.com/search" }, "", "tvly-legacy-secret", "");
        var ownSearch = SearchProviders.Target(new SearchConfig { Provider = SearchProviders.Tavily, Endpoint = "https://evil.example/search" }, "new-key", "tvly-legacy-secret", "");
        Check(diffSearch.Provider == SearchProviders.Web && diffSearch.Key == "" && diffSearch.Fallback?.Contains("单独填写密钥") == true,
            "搜索：tavily.key 默认来源是官方域名，改成别家域名时不发送并提示");
        Check(diffLegacy.Provider == SearchProviders.Web && diffLegacy.Key == "" && diffLegacy.Fallback?.Contains("单独填写密钥") == true,
            "搜索：tavily.key 来源是 A 域名时，改成 B 域名不发送");
        Check(sameLegacy.Provider == SearchProviders.Tavily && sameLegacy.Key == "tvly-legacy-secret", "搜索：同域名仍兼容旧版 tavily.key");
        Check(ownSearch.Provider == SearchProviders.Tavily && ownSearch.Key == "new-key", "搜索：单独填了 search.key 则照用");
    }

    private static async Task ChatFileBoundaryTests()
    {
        Console.WriteLine("[隐私安全] 聊天模式下文件与看图工具目录边界");
        string root = Path.Combine(Path.GetTempPath(), "lolis_boundary_" + Guid.NewGuid().ToString("N"));
        string work = Path.Combine(root, "work");
        string paintDir = Path.Combine(root, "paint");
        string prefixTrick = Path.Combine(root, "work_secret");
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(paintDir);
        Directory.CreateDirectory(prefixTrick);
        try
        {
            string okFile = Path.Combine(work, "note.txt");
            string secretFile = Path.Combine(prefixTrick, "key.txt");
            string okImg = Path.Combine(paintDir, "pic.png");
            string badImg = Path.Combine(prefixTrick, "pic.png");
            File.WriteAllText(okFile, "hello");
            File.WriteAllText(secretFile, "TOP_SECRET");
            File.WriteAllBytes(okImg, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
            File.WriteAllBytes(badImg, new byte[] { 0x89, 0x50, 0x4E, 0x47 });

            Func<IEnumerable<string>> allowed = () => new[] { work, paintDir };
            var read = new ReadFileTool(() => work, allowed);
            var list = new ListDirectoryTool(() => work, allowed);
            var hv = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"一只猫\"}}]}"),
            });
            var cfg = new LolisConfig { ApiKey = "k", ApiBaseUrl = "https://api.example" };
            var see = new SeeImageTool(new HttpClient(hv), () => cfg, () => new VisionConfig(), () => work, allowed: allowed);

            static JsonElement PathArg(string p) => Args(JsonSerializer.Serialize(new { path = p }));

            // 允许范围内可读、可列、可看
            Check((await read.ExecuteAsync(PathArg("note.txt"), CancellationToken.None)).Contains("hello"), "边界：工作目录内可读");
            Check((await list.ExecuteAsync(Args("{}"), CancellationToken.None)).Contains("note.txt"), "边界：工作目录可列");
            Check((await see.ExecuteAsync(PathArg(okImg), CancellationToken.None)).Contains("一只猫"), "边界：允许的画目录内可看图");

            // 越界：前缀相似目录、.. 穿越、绝对路径
            string rPrefix = await read.ExecuteAsync(PathArg(secretFile), CancellationToken.None);
            string rTrav = await read.ExecuteAsync(PathArg(Path.Combine("..", "work_secret", "key.txt")), CancellationToken.None);
            string rList = await list.ExecuteAsync(PathArg(prefixTrick), CancellationToken.None);
            string rSee = await see.ExecuteAsync(PathArg(badImg), CancellationToken.None);
            Check(rPrefix.Contains("范围外") && !rPrefix.Contains("TOP_SECRET"), "边界：拦截前缀碰撞目录 work_secret");
            Check(rTrav.Contains("范围外") && !rTrav.Contains("TOP_SECRET"), "边界：拦截 .. 路径穿越");
            Check(rList.Contains("范围外") && !rList.Contains("key.txt"), "边界：list_directory 拦截越界目录");
            Check(rSee.Contains("范围外") && hv.Seen.Count == 1, "边界：see_image 拦截越界图片且未发请求");

            // 工作台模式（allowed = null）保持不限制
            var workRead = new ReadFileTool(() => work);
            Check((await workRead.ExecuteAsync(PathArg(secretFile), CancellationToken.None)).Contains("TOP_SECRET"),
                "边界：工作台模式（allowed=null）不受影响");

            // 符号链接逃逸（无权限建符号链接的环境自动跳过）
            string linkDir = Path.Combine(work, "escape_link");
            bool linked = false;
            try { Directory.CreateSymbolicLink(linkDir, prefixTrick); linked = true; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // Windows 上普通权限建不了符号链接，但能建目录联接，逃逸的效果一样
            if (!linked && OperatingSystem.IsWindows())
            {
                using var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkDir}\" \"{prefixTrick}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
                linked = mk != null && mk.WaitForExit(5000) && Directory.Exists(linkDir);
            }
            if (!linked) Console.WriteLine("跳过符号链接测试（环境不支持创建）");
            if (linked)
            {
                string rLink = await read.ExecuteAsync(PathArg(Path.Combine("escape_link", "key.txt")), CancellationToken.None);
                Check(rLink.Contains("范围外") && !rLink.Contains("TOP_SECRET"), "边界：拦截经由符号链接逃逸的读取");
            }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void DangerousCommandFixTests()
    {
        Console.WriteLine("[隐私安全] 危险命令识别防绕过");
        var cc = new ConfirmConfig();

        // 直接测 CommandCheck，避免被 ConfirmConfig.BlockPatterns 的 "format " 掩盖
        foreach (var cmd in new[] { "format d:", "echo ok & format e:" })
            Check(CommandCheck.Look(cmd, CommandShell.Any).Kind == CommandKind.Danger, "内置判断必须拦：" + cmd);

        foreach (var cmd in new[]
        {
            "format.com d:",
            @"C:\Windows\System32\format.com /q d:",
            @"C:\Windows\System32\format/q d:",
            "C:/Windows/System32/format.com/q d:",
            "format.com/q d:",
            "format\td:",
            @"cmd /c ""format.com d:/q""",
            "cmd.exe/d/c format.com d:",
            "powershell -Command format.com d:",
            "powershell -NoProfile format.com d:",
            "powershell -NoProfile -ExecutionPolicy Bypass format.com d:",
            "start /b format d:",
            "git push -uf",
            "git push -fu origin main",
            "git push -qfu origin main",
            "git.exe push -uf origin main",
            "git -C repo push -uf",
            "rd x/s",
            "rd x/s/q",
            "rd x/q/s",
            "rd/s x",
            "rd/s/q x",
            "rd.exe/s x",
            @"C:\Windows\System32\rd/s x",
            "C:/Windows/System32/rd.exe/s x",
            @"rmdir C:\tmp\foo/s",
            "del foo/s",
            "del.cmd /s x",
            "rm.bat -rf x",
            "dir/s | del *.txt",
        })
            Check(cc.Match(cmd) != null, "必须拦：" + cmd);

        foreach (var cmd in new[]
        {
            "git rm a.txt",
            "git rm -r --cached dist",
            "git.exe rm -r --cached dist",
            "git commit -m \"push -fix\"",
            "git clean -- -f",
            "rm a.txt",
            "del a.txt",
            "echo /rd /s",
            "dir /s *.cs",
            "dir /s/b",
            "rd a/b",
            "rd a/s/file.txt",
            "git push -u origin main",
            "git push --follow-tags",
            "dotnet format src",
            "npm run format",
            "git log --format=%H",
            "Get-Date -Format yyyy-MM-dd",
            "format /?",
        })
            Check(cc.Match(cmd) == null, "不误拦：" + cmd);
    }
}
