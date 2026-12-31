using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「她」「陪伴」「她的生活」「我们之间」几页。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        /// <summary>专心计时：现在走到哪、开始番茄钟 / 专心 45 分钟 / 停止（她当场说一句）。</summary>
        private static FrameworkElement FocusNow(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            var status = SettingsTheme.Small("", SettingsTheme.SubText);
            void Refresh() => status.Text = h.Focus == null ? "（专心计时没启动）" : h.Focus.Describe() ?? "现在没有在专心计时。";
            panel.Children.Add(status);
            void Go(string arg) { if (h.Focus == null) return; v.Toast(h.Focus.Run(arg), undo: false); Refresh(); }
            var fc = h.Settings.Focus.Value;
            panel.Children.Add(Buttons(($"开始番茄钟（{fc.WorkMinutes:0} + {fc.RestMinutes:0}）", () => Go("番茄")), ("专心 45 分钟", () => Go("45")), ("停止", () => Go("停"))));
            Refresh();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            timer.Tick += (_, __) => Refresh();
            panel.Loaded += (_, __) => timer.Start();
            panel.Unloaded += (_, __) => timer.Stop();
            return panel;
        }

        // ---------------- 她 ----------------

        private static FrameworkElement Persona(SettingsView v)
        {
            var panel = new StackPanel();
            panel.Children.Add(SettingsTheme.Small($"她叫「{Who.Name}」，要改名去 VPet 的设置。", SettingsTheme.Faint));
            panel.Children.Add(TextFile(v, "persona.txt", "人设", 12, rebuild: true, "保存前会留一份旧的，在「旧版本」里找回", allowEmpty: false).Root);
            // 回复长短：reply_mode.txt 里写 verbose / concise，下一轮生效
            string modePath = Data("reply_mode.txt");
            bool verbose;
            try { verbose = File.Exists(modePath) && LolisChat.Features.Dialogue.StateExtras.ReplyMode(File.ReadAllText(modePath)) != null; } catch { verbose = false; }
            var sw = SettingsTheme.Switch(verbose);
            void Write(bool on)
            {
                try
                {
                    AtomicFile.Write(modePath, (on ? "verbose" : "concise") + "\n");
                    Log.Write("设置页：回复长短 → " + (on ? "详尽" : "简短"));
                    v.Toast("已保存 · 回复长短 → " + (on ? "详尽" : "按人设说短话"), undo: false);
                }
                catch (Exception ex) { v.Toast("未能保存：" + ex.Message, undo: false, error: true); }
            }
            sw.Checked += (_, __) => Write(true);
            sw.Unchecked += (_, __) => Write(false);
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            row.Children.Add(new StackPanel { Children = { SettingsTheme.Body("回复详尽"), SettingsTheme.Small("平时一到三句，开启后她会讲得更详细", SettingsTheme.Faint) } });
            panel.Children.Add(row);
            panel.Children.Add(TextFile(v, "core_memory.md", "手写核心记忆", 6, rebuild: true, "她每次说话都带着，写最要紧的几条").Root);
            return panel;
        }

        private static FrameworkElement Notebook(SettingsView v)
        {
            var h = v.Host;
            string p = h.NotebookPath();
            var panel = new StackPanel();
            panel.Children.Add(Note("输入「/5 8」给她刚说的那句打 8 分。"));
            string stats;
            if (!File.Exists(p)) stats = "发言本还不存在，第一次使用 /5 时会自动新建。";
            else
            {
                string md = File.ReadAllText(p);
                var scores = SpeechNotebook.ParseScores(md);
                var rated = scores.Where(s => s.Score != null).ToList();
                string avg = rated.Count > 0 ? rated.Average(s => s.Score.Value).ToString("0.0", Num.Culture) : "-";
                var last = scores.LastOrDefault();
                stats = $"打分 {scores.Count} 条（平均 {avg} 分）、味道 {SpeechNotebook.ParseFlavors(md).Count} 条、意见 {SpeechNotebook.ParseOpinions(md).Count} 条"
                    + (last == null ? "" : $"\n最近一条：{last.Date} {(last.Score?.ToString() ?? "未评")} 分「{Txt.Brief(last.Text, 40)}」");
            }
            var t = SettingsTheme.Body(stats);
            t.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(t);
            panel.Children.Add(Buttons(("打开发言本", () => OpenFile(h.NotebookPath())), ("打开所在目录", () => OpenFolder(Path.GetDirectoryName(h.NotebookPath())))));
            return panel;
        }

        // ---------------- 陪伴 ----------------

        private static FrameworkElement DriveNow(SettingsView v)
        {
            var h = v.Host;
            var d = h.SpeakDrive;
            var cfg = h.ProactiveConfig.Drive;
            if (d == null) return Note("（主动搭话模块没启动）");
            if (h.ProactiveConfig.OnlyAsked) return Note("对话模式是「被动应答」，开口欲已暂停", SettingsTheme.Faint);
            return Note(Num.Format($"现在开口欲 {d.Value:0}，每分钟开口概率 {LolisChat.Features.Companion.SpeakDrive.Probability(d.Value, cfg):P1}")
                + (d.ColdUntil > h.Now ? $"，没得到回应，{d.ColdUntil:HH:mm} 前不太想开口" : "")
                + (d.AwaitingSince > DateTime.MinValue ? $"，{d.AwaitingSince:HH:mm} 已主动搭话，等待你回复" : ""), SettingsTheme.Faint);
        }

        private static FrameworkElement MoraleNow(SettingsView v)
        {
            var h = v.Host;
            var m = h.Morale;
            if (m == null) return Note("（主动搭话模块没启动）");
            var cfg = h.ProactiveConfig.Morale;
            return Note($"现在 {m.Value:0} · " + (m.Word(cfg)?.Replace("心气：", "") ?? m.Level) + Num.Format($"，开口欲增长速度 ×{m.Rate(cfg):0.##}")
                + (m.LastUserTalk > DateTime.MinValue ? $"；你上次跟她说话 {m.LastUserTalk:MM-dd HH:mm}" : ""), SettingsTheme.Faint);
        }

        // ---------------- 她的生活 ----------------

        private static FrameworkElement PaintFolders(SettingsView v)
        {
            var h = v.Host;
            var cfg = h.Settings.Paint.Value;
            var panel = new StackPanel();
            string spend;
            try
            {
                var book = h.UsageBook();
                string Part(string period)
                {
                    var b = book.Summarize(period, h.Now);
                    var hits = b.ByTag.Where(x => x.Label.StartsWith("学画画")).ToList();
                    return Num.Format($"{hits.Where(x => x.Label.EndsWith("出图")).Sum(x => x.Requests)} 张，约 ¥{hits.Sum(x => x.CostUsd) * b.CnyRate:0.##}");
                }
                spend = $"画画花费（含问她画什么）：今天 {Part("today")}，近 30 天 {Part("month")}";
            }
            catch (Exception ex) { spend = "无法读取花费：" + ex.Message; }
            panel.Children.Add(Note(spend, SettingsTheme.Faint));
            var notice = SettingsTheme.Small("", SettingsTheme.Bad);
            var stock = SettingsTheme.Small("", SettingsTheme.Faint);
            void RefreshNotice()
            {
                stock.Text = h.StockStatus?.Invoke() ?? "";
                stock.Visibility = h.Settings.Paint.Value.Source == PaintSource.Own ? Visibility.Visible : Visibility.Collapsed;
                string msg = h.PaintStatus?.Invoke();
                notice.Text = msg ?? "";
                notice.Visibility = string.IsNullOrEmpty(msg) ? Visibility.Collapsed : Visibility.Visible;
            }
            RefreshNotice();
            v.Watch("paint", RefreshNotice);
            panel.Children.Add(notice);
            panel.Children.Add(stock);
            panel.Children.Add(Works(v, () => LolisChatPlugin.Paintings(cfg), "打开画的文件夹", "个画的文件"));
            string work = Path.Combine(LolisChatPlugin.WorkspaceDir(), "画画");
            panel.Children.Add(Buttons(
                ("打开参考图", () => OpenFolder(Dir(cfg.ReferenceDir, Path.Combine(work, "参考图")))),
                ("打开自己的仓库", () => OpenFolder(PaintModule.StockDir(cfg))),
                ("从头重新使用仓库", () => { h.StockAgain?.Invoke(); RefreshNotice(); })));
            return panel;
        }

        /// <summary>
        /// 她的画或笔记存在哪：打开文件夹；以前放在桌面的还有剩，就写一句、给个「搬到一起」。不点也不要紧，两处都读。
        /// 搬在后台做：画多的时候别卡住设置页。
        /// </summary>
        private static FrameworkElement Works(SettingsView v, Func<OutputFolders> where, string open, string what)
        {
            var panel = new StackPanel();
            void Draw()
            {
                panel.Children.Clear();
                var at = where();
                int left = 0;
                try { left = at.Left; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("设置页：以前的作品文件夹读不了 " + ex.Message); }
                if (left > 0) panel.Children.Add(Note($"桌面的「{Path.GetFileName(at.Old[0])}」里还有 {left} {what}，照样看得到。", SettingsTheme.Faint));
                var row = (Panel)Buttons((open, () => OpenFolder(where().Home)));
                if (left > 0)
                {
                    var bring = SettingsTheme.Button("从桌面移过来");
                    bring.Margin = new Thickness(0, 0, 8, 4);
                    bring.Click += async (_, __) =>
                    {
                        bring.IsEnabled = false;
                        try
                        {
                            var (moved, stayed) = await System.Threading.Tasks.Task.Run(at.BringOver);
                            Log.Write($"作品：从 {at.Old[0]} 搬了 {moved} 个到 {at.Home}，留下 {stayed} 个");
                            v.Toast(stayed == 0 ? $"已移动 {moved} 个文件" : $"已移动 {moved} 个，{stayed} 个没有移动，请检查占用、同名文件或目录链接", undo: false, error: moved == 0);
                            Draw();
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            bring.IsEnabled = true;
                            v.Toast("没有全部移动，请检查文件夹后重试", undo: false, error: true);
                        }
                    };
                    row.Children.Add(bring);
                }
                panel.Children.Add(row);
            }
            Draw();
            return panel;
        }

        /// <summary>她写好了、还没放进框里的绘画提示词：看了几张图、花了钱的，换了页也留着（这次打开 VPet 期间）。</summary>
        private static string _styleReady;
        /// <summary>她正在写的那份：换了页再回来点按钮，等的还是它，不会再花一次钱。</summary>
        private static System.Threading.Tasks.Task<(bool ok, string text)> _styleWriting;

        private static FrameworkElement PaintPrompt(SettingsView v)
        {
            var h = v.Host;
            var file = TextFile(v, "paint_prompt.txt", "绘画提示词", 8, false, "# 开头的行不发；{idea} 她想画的、{time} 时刻、{season} 季节");
            var write = SettingsTheme.Button("看参考图，写风格提示词");
            write.ToolTip = "最多查看 6 张参考图（每张请求一次看图模型），再请求一次对话模型。写好后填入上面的框，满意再点保存";
            var tip = SettingsTheme.Small("", SettingsTheme.Faint);
            tip.Margin = new Thickness(0, 4, 0, 0);
            object label = write.Content;
            const string PutIn = "把生成的内容填入框中";
            if (_styleReady != null)
            {
                write.Content = PutIn;
                tip.Text = "上次生成的内容仍在，点按钮即可填入框中，不用重新生成。";
            }
            void Put(string text)
            {
                _styleReady = text;
                if (!file.Alive()) return;   // 写的时候换了页：这个框已经不在了，先留着，回到这一页再放
                write.Content = PutIn;
                tip.Foreground = SettingsTheme.Faint;
                tip.Text = "已经写好了。框里有还没保存的内容，请在最上面选择。也可以先留着，想用时再点这个按钮，不用重新写。";
                file.Replace(text, () =>
                {
                    _styleReady = null;
                    write.Content = label;
                    tip.Text = "已经写好，填进了上面的框（还没有保存）。满意请点「保存」，不满意请点「还原」。";
                }, null);
            }
            write.Click += async (_, __) =>
            {
                if (_styleReady != null) { Put(_styleReady); return; }
                if (h.WritePaintStyle == null) { tip.Text = "画画模块未启动，请查看日志"; return; }
                write.IsEnabled = false;
                tip.Foreground = SettingsTheme.Faint;
                tip.Text = "正在分析参考图，每张约十几秒…";
                try
                {
                    var writing = _styleWriting ??= h.WritePaintStyle();
                    var (ok, text) = await writing;
                    if (ok) Put(text);
                    else { tip.Foreground = SettingsTheme.Bad; tip.Text = "没有写成：" + text; }
                }
                catch (Exception ex) { tip.Foreground = SettingsTheme.Bad; tip.Text = "没有写成：" + ex.Message; Log.Write("设置页：写风格提示词失败 " + ex); }
                finally { _styleWriting = null; write.IsEnabled = true; }
            };
            var panel = new StackPanel();
            panel.Children.Add(file.Root);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { write } });
            panel.Children.Add(tip);
            return panel;
        }

        // ---------------- 我们之间 ----------------

        private static FrameworkElement PetStats(SettingsView v)
        {
            var s = v.Host.MW.Core.Save;
            double like = s.Likability, max = Math.Max(1, s.LikabilityMax);
            var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 220 * Math.Clamp(like / max, 0, 1), Background = SettingsTheme.GrayPink };
            var bar = new Border { Width = 220, Height = 8, CornerRadius = new CornerRadius(4), Background = SettingsTheme.Tint(SettingsTheme.GrayPink, 0.2), Child = fill, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(bar);
            row.Children.Add(SettingsTheme.Body($"{like:0} / {max:0}"));
            var panel = new StackPanel();
            panel.Children.Add(row);
            panel.Children.Add(Note($"等级 {s.Level}（好感度上限随等级提升）"));
            return panel;
        }
    }
}
