using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Play;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 本地斜杠指令（设置的「slash」节，每次输入都看一眼）：/2 熄屏、/截图、/晚安……
    /// 整句是指令才拦下，在本机按顺序做那几步，不过模型、不进历史、不算"他说话"（「替你对她说一句」那步除外，那就是一句聊天）。
    /// 动作表在 <see cref="SlashActions"/>；加一种动作：那里登记，这里的 <see cref="StepAsync"/> 接上。
    /// </summary>
    internal sealed class SlashModule : ILolisModule
    {
        private LolisChatPlugin _host;

        public string Name => "斜杠指令";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            var cfg = Load();
            host.InputInterceptors.Add(TryHandle);
            host.Slash = this;
            host.Kernel?.Console.Register("斜杠", "斜杠：有哪些斜杠指令", _ => Load().Help(Off));
            Log.Write($"斜杠指令就绪：{cfg.Commands.Count} 条，配置在 settings.json 的「slash」节");
        }

        /// <summary>当前的指令表（设置「slash」节）。少了后来加的内置指令就补上、写回（在副本上补，不改正在用的那份）。</summary>
        internal SlashConfig Load()
        {
            SlashConfig full = null;
            try
            {
                var setting = _host.Settings.Slash;
                var c = setting.Value;
                var copy = new SlashConfig { Enabled = c.Enabled, Commands = new System.Collections.Generic.List<SlashCommand>(c.Commands), Removed = new System.Collections.Generic.List<string>(c.Removed) };
                if (!copy.EnsureBuiltins()) return _last = c;
                full = copy;
                // 他手改写错了，读不懂的那段还在文件里：先用内置的，别写回去盖掉他那几条
                if (setting.Section.Unread("commands") || setting.Section.Unread("removed")) throw new FormatException("settings.json 的 slash 节里 commands 或 removed 写错了，改正后就能恢复");
                setting.Patch("commands", copy.Commands);
                Log.Write("斜杠指令：补上了新的内置指令");
                return _last = setting.Value;
            }
            catch (Exception ex)
            {
                // 存不进、读不出都不能把整张表停了：那样他打的指令会当成聊天发给模型
                if (_trouble != ex.Message) Log.Write($"斜杠指令：{(full != null ? "先用内置的，不写回设置" : "设置读不出来，先用上一份")}：{_trouble = ex.Message}");
                return full ?? _last ?? SlashConfig.Default();
            }
        }

        private SlashConfig _last;
        private string _trouble;

        /// <summary>哪个动作的功能关着。</summary>
        private bool Off(string action) => Off(_host)(action);
        internal static Func<string, bool> Off(LolisChatPlugin host) => action =>
            action == SlashActions.Project && !host.Settings.Codemate.Value.Enabled || action == SlashActions.Play && !host.Settings.Play.Value.Enabled;

        /// <summary>返回 true = 是指令，已处理（输入框那句不再交给模型）。</summary>
        private bool TryHandle(string text)
        {
            var cfg = Load();
            var cmd = cfg.Match(text, out string rest, Off);
            if (cmd == null)
            {
                if (!cfg.Enabled || !SlashConfig.LooksLikeCommand(text)) return false;
                Log.Write("斜杠指令：不认识这条");
                _host.Say("（没有 " + text.Trim() + " 这条指令。" + cfg.Help(Off) + "）");
                return true;
            }
            Log.Write($"斜杠指令：开始执行，共 {cmd.Plan().Count} 步");
            _ = Task.Run(() => RunAsync(cmd, rest));
            return true;
        }

        /// <summary>按顺序做完几步，最后她说那句。某一步没做成（取消了截图、不让跑命令）就停在那，不说那句。设置页「试一下」也走这里。</summary>
        internal async Task RunAsync(SlashCommand cmd, string rest = "")
        {
            try
            {
                var ctx = new RunState { Say = cmd.Say, Rest = rest ?? "" };
                foreach (var step in cmd.Plan())
                    if (!await StepAsync(step, ctx).ConfigureAwait(false)) return;
                if (!string.IsNullOrWhiteSpace(ctx.Say)) _host.Say(ctx.Say.Replace("{path}", ctx.Shot == null ? "" : Path.GetFileName(ctx.Shot)));
            }
            catch (Exception ex)
            {
                Log.Write("斜杠指令失败：" + ex.GetType().Name);
                _host.Say("（指令没能完成：" + ex.Message + "）");
            }
        }

        private sealed class RunState
        {
            public string Say;
            public string Rest;
            public string Shot;
        }

        /// <summary>做一步；返回 false = 停下（后面的不做，那句也不说）。</summary>
        private async Task<bool> StepAsync(SlashStep s, RunState ctx)
        {
            string arg = (s.Arg ?? "").Trim();
            var ui = _host.MW.Dispatcher;
            switch ((s.Action ?? "").Trim().ToLowerInvariant())
            {
                case SlashActions.Chatlog:
                    ui.Invoke(() => MainPanel.Open(_host, MainPanel.Chat));
                    return true;
                case SlashActions.Panel:
                    ui.Invoke(() => MainPanel.Open(_host, Array.IndexOf(SlashActions.PanelTabs, arg) >= 0 ? arg : null));
                    return true;
                case SlashActions.Workbench:
                    ui.Invoke(() => WorkbenchView.Open(_host));
                    return true;
                case SlashActions.Project:
                    return OpenProject(ctx.Rest.Length > 0 ? ctx.Rest : arg);
                case SlashActions.Works:
                    SettingsBlocks.OpenFolder(_host.WorksFolder());
                    return true;
                case SlashActions.Weather:
                    ui.Invoke(() => _host.Weather?.ShowCard());
                    return true;
                case SlashActions.Focus:
                    if (_host.Focus == null) { _host.Say("（专心计时未启动）"); return false; }
                    _host.Focus.Run(ctx.Rest.Length > 0 ? ctx.Rest : arg);
                    return true;
                case SlashActions.Play:
                    if (Off(SlashActions.Play) || _host.Play == null) { _host.Say("（「小游戏」没有开启，请在设置的「我们之间」里开启）"); return false; }
                    if (Games.Named(arg) is not Game game) { _host.Say("（没有「" + Txt.Brief(arg, 20) + "」这种玩法，可以选：" + string.Join("、", System.Linq.Enumerable.Select(Games.All, g => g.Name)) + "）"); return false; }
                    _host.Play.Open(game);
                    return true;
                case SlashActions.Screenshot:
                    ctx.Shot = await ShootAsync(SlashActions.ParseScope(arg) ?? SlashActions.ShotScope.Screen).ConfigureAwait(false);
                    return ctx.Shot != null;
                case SlashActions.Look:
                    _ = _host.LookAsync(ctx.Rest.Length > 0 ? ctx.Rest : arg, ScreenshotDir());
                    return true;
                case SlashActions.MonitorOff:
                    // 先说那句、记下他走开了，等气泡露一下脸再关屏（不然屏先黑了，那句他看不见）
                    if (!string.IsNullOrWhiteSpace(ctx.Say)) _host.Say(ctx.Say);
                    ctx.Say = null;
                    _host.Presence?.MarkAway();
                    await Task.Delay(1500).ConfigureAwait(false);
                    Log.Write("斜杠指令：熄屏" + (DisplayPower.Off() ? "" : "（没有窗口接这条消息，屏可能没关）"));
                    return true;
                case SlashActions.Hush:
                    var hush = _host.Kernel?.Hush;
                    if (hush == null) return true;
                    switch (SlashActions.ParseHush(arg, out int minutes))
                    {
                        case "tonight": hush.To(_host.Kernel.NextMorning()); break;
                        case "stop": hush.Stop(); break;
                        default: hush.For(TimeSpan.FromMinutes(minutes)); break;
                    }
                    return true;
                case SlashActions.Say:
                    if (arg.Length > 0) _host.Say(arg);
                    return true;
                case SlashActions.Ask:
                    if (arg.Length > 0) _host.TalkBox.Chat(arg, source: LineSource.Slash);
                    return true;
                case SlashActions.Open:
                    if (!SlashActions.IsOpenable(arg)) { _host.Say("（只能打开网址或者本机路径：" + Txt.Brief(arg, 40) + "）"); return false; }
                    Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(arg.Trim('"'))) { UseShellExecute = true })?.Dispose();
                    return true;
                case SlashActions.Run:
                    if (arg.Length == 0) { _host.Say("（这条指令没有写要运行什么）"); return false; }
                    // 他自己写的指令：碰到危险的先弹窗问（60 秒没人点算不跑），和工作台那件活允许没允许无关
                    if (_host.Settings.Confirm.Value.Match(arg, CommandShell.Cmd) is string hit
                        && await WorkConsentWindow.AskAsync(ui, new WorkAct { Kind = WorkActKind.Command, Target = _host.WorkDir(), Detail = arg, Purpose = "你的斜杠指令" }, new WorkQuestion("危险：" + hit.Trim(), false), null, CancellationToken.None).ConfigureAwait(false) == WorkAnswer.No)
                    {
                        Log.Write("斜杠指令：危险命令没让跑");
                        return false;
                    }
                    Process.Start(new ProcessStartInfo("cmd.exe", "/d /c \"" + arg + "\"")
                    {
                        UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _host.WorkDir(),
                    })?.Dispose();
                    return true;
                case SlashActions.Wait:
                    await Task.Delay(TimeSpan.FromSeconds(SlashActions.ParseWait(arg) ?? 1)).ConfigureAwait(false);
                    return true;
                default:
                    _host.Say("（没有这个指令动作：" + s.Action + "）");
                    return false;
            }
        }

        /// <summary>打开工作台项目：说一句现成的话，不过模型。</summary>
        private bool OpenProject(string name)
        {
            if (Off(SlashActions.Project)) { _host.Say("（「陪写代码」没有开启，请在设置的「能力与安全」里开启）"); return false; }
            var projects = _host.Projects;
            var (hit, say) = ProjectOpening.Find(projects?.Items ?? new System.Collections.Generic.List<WorkProject>(), name, projects?.Current);
            if (hit == null) { _host.Say("（" + say + "）"); return name.Length == 0; }
            var r = _host.OpenProject(hit, act => { if (Off(SlashActions.Project)) return false; act(); return true; });
            Log.Write("斜杠指令：" + (r.Done ? "打开了项目" : "打开项目失败"));
            if (r.Done) _host.Codemate?.Opened(hit.Name);
            _host.Say(r.Done ? r.Text + "。" : "（" + r.Text + "）");
            return r.Done;
        }

        // ---------------- 截图 ----------------

        /// <summary>截图：存好、（设置开着就）复制，右下角弹一张带缩略图的卡片。框选时他取消了返回 null。</summary>
        private async Task<string> ShootAsync(SlashActions.ShotScope scope)
        {
            string dir = ScreenshotDir();
            await Task.Delay(250).ConfigureAwait(false);   // 等菜单、输入框收起来，免得截进去
            string path = await _host.MW.Dispatcher.InvokeAsync(() =>
            {
                if (scope == SlashActions.ShotScope.Region) return RegionPicker.Pick(dir, "截图_", "拖动鼠标，框选要截的区域　按 Esc 取消");
                using var bmp = scope == SlashActions.ShotScope.All ? Screenshot.Grab() : Screenshot.GrabScreen();
                return Screenshot.Save(bmp, dir, "截图_");
            }).Task.ConfigureAwait(false);
            if (path == null) { Log.Write("斜杠指令：截图取消了"); return null; }
            bool copied = false;
            await _host.MW.Dispatcher.InvokeAsync(() =>
            {
                if (Load().CopyScreenshot) copied = TryCopy(path);
                ShowShotCard(path, copied);
            }).Task.ConfigureAwait(false);
            Log.Write("斜杠指令：截图存到 " + path + (copied ? "，也复制好了" : ""));
            return path;
        }

        private static bool TryCopy(string path)
        {
            try { System.Windows.Clipboard.SetImage(LoadImage(path, 0)); return true; }
            catch (Exception ex) { Log.Write("截图：没复制进剪贴板 " + ex.Message); return false; }
        }

        /// <summary>读图不锁文件（OnLoad）；width &gt; 0 时按宽度缩着读（缩略图）。</summary>
        private static BitmapImage LoadImage(string path, int width)
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            if (width > 0) img.DecodePixelWidth = width;
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return img;
        }

        /// <summary>右下角一张卡：缩略图 + 打开 / 打开文件夹 / 给她看。他刚截的，安静一会儿时也马上弹。</summary>
        private void ShowShotCard(string path, bool copied) =>
            CornerCards.Show(ShotCard(path, copied, () => _ = Task.Run(() => _host.SeeFileAsync(path, ""))));

        /// <summary>截图卡片（渲染样张也用它）。see = 点「给她看」。</summary>
        internal static CornerCard ShotCard(string path, bool copied, Action see)
        {
            const string key = "screenshot";
            void Do(Action a) { CornerCards.Close(key); try { a(); } catch (Exception ex) { Log.Write("截图卡片：" + ex.Message); } }
            return new CornerCard
            {
                Key = key,
                Head = "截图" + (copied ? " · 已复制，可以直接粘贴" : ""),
                Direct = true,
                Body = () =>
                {
                    var panel = new StackPanel();
                    try
                    {
                        panel.Children.Add(new Border
                        {
                            BorderBrush = SettingsTheme.CardBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 2, 0, 6),
                            Child = new Image { Source = LoadImage(path, 560), MaxHeight = 170, Stretch = Stretch.Uniform, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "点击打开" },
                        });
                        ((Image)((Border)panel.Children[0]).Child).MouseLeftButtonUp += (_, __) => Do(() => Open(path));
                    }
                    catch (Exception ex) { panel.Children.Add(PaperCard.Small("（无法读取缩略图：" + ex.Message + "）")); }
                    panel.Children.Add(PaperCard.Small(Path.GetFileName(path)));
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                    void Btn(string text, Action a, bool primary = false)
                    {
                        var b = SettingsTheme.Button(text, primary);
                        b.Margin = new Thickness(0, 0, 6, 0);
                        b.Click += (_, __) => Do(a);
                        row.Children.Add(b);
                    }
                    Btn("给她看", see, primary: true);
                    Btn("打开", () => Open(path));
                    Btn("打开文件夹", () => Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\""))?.Dispose());
                    panel.Children.Add(row);
                    return panel;
                },
            };
        }

        private static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

        private string ScreenshotDir()
        {
            string d = Load().ScreenshotDir;
            if (string.IsNullOrWhiteSpace(d))
                d = Path.Combine(LolisChatPlugin.WorkspaceDir(), "screenshots");
            return Environment.ExpandEnvironmentVariables(d);
        }

        public void Dispose() { }
    }
}
