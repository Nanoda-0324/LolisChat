using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Voice;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 学画画干完拿出一张画（手艺台上的一门手艺）。画从哪来由他选（<see cref="PaintSource"/>）：默认不产出；从仓库里拿现成的（<see cref="PaintStock"/>）；
    /// 或者用绘画模型真的画：开始「学画画」时定题材、问她一句想画什么（灵感服务的办事请求，不出声），干到时间后按设置里的「绘画提示词」把这句填进去发出去。
    /// 随手画画（<see cref="Hobbies"/>）走同一条路，只是简单：一次涂完，不临摹不分步，用涂鸦的提示词和过程质量；仓库里只拿「涂鸦」文件夹的。
    /// 画存进「萝莉斯的画」，放上展台等他看得见时举出来。
    /// 实况里挂「正在画：…」「刚画完：…（文件）」，提不提、怎么提由她自己定。配置 paint.json + paint_prompt.txt + paint.key（可空）。
    /// 想画什么：先抽一个题材（<see cref="PaintTopics"/>）：多半是今天的一件事，不然从固定方向里抽；一周内画过的不抽，他点过 ♥ 的那类多抽，
    ///   只有「聊过的事」才给她看最近的聊天；最近画过的画面告诉她别重复。
    /// 每 copyEvery 张临摹一次参考图（工作区\画画\参考图，走 /images/edits；接口不支持就退回普通画法、一周内不再试）。
    /// 接口没配好、出错、今天出图的额度用完：这张就没有，不拿别的顶。
    /// 平时收工时一次画完。分三步画（stages，默认关）：干到三分之一出草稿、三分之二在草稿上涂色、收工在涂色稿上画成成品；草稿和涂色用过程质量（默认 low），
    ///   存进「萝莉斯的画」里的「过程」文件夹，聊天记录里插带图的小标签，他在电脑前就在气泡里给他瞄一眼。接着画要接口支持 /images/edits，不支持就只出成品。
    ///   画到哪一步由手艺台存盘：VPet 重启后还在学同一件就接着画，画过的不再花钱重画。
    /// 每张图出之前问账房（设置页「试画一张」不算）。设置页能让她看参考图写一份风格提示词（看图模型逐张看画风，再合成模板）。状态 paint_state.json。
    /// </summary>
    internal sealed partial class PaintModule : ILolisModule, ICraft
    {
        public const string TurnTag = "paint";
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _promptPath;
        private PaintConfig Cfg => _host.Settings.Paint.Value;
        private readonly HttpClient _http = new HttpClient(NetProxy.Handler()) { Timeout = Timeout.InfiniteTimeSpan };
        private readonly object _sync = new object();
        private string _done; private DateTime _doneUntil;   // 「刚画完」那句和挂到几点
        private string _asked;                   // 正在画的、他点名要的那张
        private string _stage;                   // 正在画学画画的哪一步（实况用）
        private string _lastSkipReason;          // 跳过出图的原因（去重记日志）
        private readonly SemaphoreSlim _brush = new SemaphoreSlim(1, 1);   // 一次只画一张
        private const string ShowMark = "{举画状态}";
        private const string LookMark = "{想看自己}";   // 开着小助手她才有 see_image，关着就不提
        private StateFile<PaintState> _state;
        private string _statePath;
        private readonly Random _rng = new Random();

        public string Name => "画画";

        /// <summary>展台上还有她画的、没举出去的。</summary>
        private bool Waiting() => _k.Showcase.Waiting.Any(e => e.Source == Name);

        /// <summary>举出来了：聊天记录里插一个带图的小标签。</summary>
        private void OnShown(Exhibit e)
        {
            if (e.Source != Name) return;
            _host.Note("paint", Album.IsLight(e.File) ? "涂鸦完成" : "画作完成", e.File);
            Log.Write("画画：举给他看了 " + e.File);
        }

        /// <summary>脚边状态条：正在画 / 学画画中（画完动笔）/ 有张画等他回来看。</summary>
        private StatusPill Pill()
        {
            if (Cfg.Source == PaintSource.None) return null;
            var job = _host.Crafts?.Current(Name);
            string idea = job?.Get("idea");
            lock (_sync)
            {
                if (_brush.CurrentCount == 0) return new StatusPill { Kind = "paint", Text = "作画中", Tip = _asked != null ? "点名作画：" + _asked : "作画" + (idea != null ? "：" + idea : "") };
                if (job != null) return new StatusPill { Kind = "paint", Text = "构思中", Tip = $"「{job.Work}」完成后动笔" + (idea != null ? "，构思：" + idea : "") };
            }
            return Waiting() ? new StatusPill { Kind = "paint", Text = "新画作", Tip = "已画好，回到电脑前时展示" } : null;
        }

        public void RegisterTools(ToolRegistry tools) => tools.Add(new DrawTool(this));

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，画画不启动");
            _promptPath = LolisChatPlugin.DataFile("paint_prompt.txt");
            var cfg = Cfg;
            if (!File.Exists(_promptPath)) AtomicFile.Write(_promptPath, PaintLogic.DefaultPrompt);

            host.TestPaint = TestAsync;
            host.PaintGift = Gift;
            host.PaintStatus = StatusLine;
            host.StockStatus = StockStatus;
            host.StockAgain = StockAgain;
            host.WritePaintStyle = WriteStyleAsync;
            _statePath = LolisChatPlugin.DataFile("paint_state.json");
            PaintState.MigrateStray(Path.Combine(LolisChatPlugin.DataDir, "paint_state.Value.json"), _statePath);
            _state = PaintState.Open(_statePath);
            EnsureFolders(cfg);
            host.StatusPills.Add(Pill);
            host.State.AddFragment(Fragment);
            host.Crafts.Add(this);
            _k.Showcase.Shown += OnShown;
            _k.Console.Register("快进作画", "快进作画 确认：正在学画画的这张马上画完（花 1 张图的钱；开着「分三步画」再加 2 张过程图，要带「确认」）", args =>
                args.Length > 0 && args[0] == "确认" ? host.Crafts.FastForward(Name, startIfIdle: false)
                : (Cfg.Stages ? "快进会马上花 2 张过程图 + 1 张成品的钱" : "快进会马上花 1 张图的钱") + "。真要快进，发「快进作画 确认」");
            _k.Console.Register("仓库", "仓库：画的仓库里还剩几张；「仓库 重来」从头再用一遍", args => { if (args.FirstOrDefault() == "重来") StockAgain(); return StockStatus(); });
            _k.Console.Register("画", "画 确认 <想画的>：照「他点名要的」真的画一张（花一张图的钱，要带「确认」）", args =>
                args.Length == 0 ? "画什么？"
                : args[0] != "确认" ? $"照「{string.Join(" ", args)}」真画一张要花一张图的钱。真要画，发「画 确认 {string.Join(" ", args)}」"
                : args.Length == 1 ? "画什么？" : Ask(string.Join(" ", args, 1, args.Length - 1)));
            Log.Write($"画画就绪：她的画={cfg.Source}，活={string.Join("/", cfg.Works ?? new List<string>())}，问她画什么={cfg.AskIdea}，模型 {cfg.Model} {cfg.Size} {cfg.Quality}，存到 {OutDir(cfg)}"
                + $"；参考图 {PaintLogic.ImageFiles(RefDir(cfg)).Count} 张（每 {cfg.CopyEvery} 张临摹一次），自己的仓库 {PaintLogic.ImageFiles(StockDir(cfg)).Count} 张");
            string skipWhy = Route(host, cfg).Why;
            if (cfg.Source == PaintSource.Model && skipWhy != null)
                Log.Write("画画：暂不出图——" + skipWhy + "（学画画照常进行；要画请在「连接与花费 · 绘画接口」单独填地址）");
        }

        /// <summary>设置页「学画画」卡片上的提示：当前不能出图的原因，或上次失败原因。</summary>
        private string StatusLine()
        {
            var cfg = Cfg;
            if (cfg.Source != PaintSource.Model) return null;
            if (Route(cfg).Why is string why)
                return "当前不会出图：" + why + "（学画画照常进行。要出图，请到「连接与花费 · 绘画接口」单独填写地址）。";
            string lastErr;
            lock (_sync) lastErr = _state?.Value?.LastError;
            return string.IsNullOrEmpty(lastErr) ? null : "上次出图失败：" + lastErr + "（可到「连接与花费 · 绘画接口」检查）。";
        }

        internal static string RefDir(PaintConfig c) => string.IsNullOrWhiteSpace(c.ReferenceDir)
            ? Path.Combine(LolisChatPlugin.WorkspaceDir(), "画画", "参考图") : Environment.ExpandEnvironmentVariables(c.ReferenceDir.Trim());
        internal static string StockDir(PaintConfig c) => string.IsNullOrWhiteSpace(c.StockDir)
            ? Path.Combine(LolisChatPlugin.WorkspaceDir(), "画画", "仓库") : Environment.ExpandEnvironmentVariables(c.StockDir.Trim());

        /// <summary>第一次启动建好参考图、仓库两个文件夹，各放一份说明。</summary>
        private static void EnsureFolders(PaintConfig cfg)
        {
            try
            {
                foreach (var (dir, text) in new[]
                {
                    (RefDir(cfg), "这里放你喜欢的画（png / jpg / webp）。\r\n设置 → 她的生活 → 学画画 → 细调里点「看参考图，写风格提示词」，她会看这些画的画风写一份绘画提示词。\r\n学画画时，每隔几张也会挑一张来临摹（需要绘画接口支持参考图）。"),
                    (StockDir(cfg), "这里放现成的画（png / jpg / webp）。\r\n设置 → 她的生活 → 学画画 →「她的画」选「预设仓库」后，她每次学完画画就从这里拿一张，当成自己画的举给你看。\r\n按文件名的顺序拿，用过的不再拿。想让她越画越好，可以把文件名编成 01、02、03。\r\n画的名字写在文件名里（03_窗边的猫.png），或者写在旁边同名的 .txt 里。\r\n「随手画画」画的是涂鸦，只从里面的「涂鸦」文件夹拿。"),
                    (Path.Combine(StockDir(cfg), PaintStock.DoodleFolder), "这里放简单的小涂鸦（png / jpg / webp）。\r\n她「随手画画」之后从这里拿一张。「学画画」用的是上一层文件夹里的画。拿法和上一层一样：按文件名的顺序拿，用过的不再拿。"),
                })
                {
                    Directory.CreateDirectory(dir);
                    string readme = Path.Combine(dir, "说明.txt");
                    if (!File.Exists(readme)) File.WriteAllText(readme, text, new UTF8Encoding(true));
                }
            }
            catch (Exception ex) { Log.Write("画画：建参考图 / 仓库文件夹失败 " + ex.Message); }
        }

        private static string OutDir(PaintConfig c) => LolisChatPlugin.Paintings(c).Home;

        /// <summary>今天画了几张（换存放位置的那天，旧文件夹里的也算）。</summary>
        private static int CountToday(PaintConfig c, DateTime now) => LolisChatPlugin.Paintings(c).All.Sum(d => PaintLogic.CountToday(d, now));

        private string Fragment()
        {
            var job = _host.Crafts?.Current(Name);
            string idea = job?.Get("idea");
            lock (_sync)
            {
                if (_asked != null) return "正在画他点名要的：" + _asked + "（还没画好）";
                if (job != null && idea != null)
                {
                    string sketch = job.Get("sketch"), color = job.Get("color");
                    return "正在画：" + idea + (_stage != null ? $"（在{PaintLogic.StageWord(_stage)}）" : color != null ? "（颜色上好了，还差最后一步）" : sketch != null ? "（草稿打好了）" : "");
                }
                // 举没举出去要按实际情况说：还在等他回来就别说「已经举给他看了」
                if (_done != null && _k.Clock.Now < _doneUntil)
                    return _done.Replace(ShowMark, Waiting() ? "还没举给他看，等他回到电脑前再举" : "已经在气泡里举给他看了")
                        .Replace(LookMark, _host.ChatTools.Errands ? "；想看自己 see_image" : "");
                return null;
            }
        }

        public void Dispose() => _http.Dispose();
    }
}
