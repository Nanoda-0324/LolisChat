using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「连接与花费」页（模型档案、线路、绘画接口、用量）。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        // ---------------- 连接与花费 ----------------

        private static FrameworkElement Models(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            var editor = new ModelPanel(h, v.Unsaved);
            // 今天老是写不完：原因和办法写在最上面，换了模型就收掉
            var cut = SettingsTheme.Small("", SettingsTheme.Bad);
            void ShowCut() { cut.Text = h.Answers?.Text() ?? ""; cut.Visibility = cut.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
            ShowCut();
            editor.ProfilesChanged += ShowCut;
            panel.Children.Add(cut);
            var models = editor.Root;
            models.Margin = new Thickness(0, 4, 0, 8);
            SettingsTheme.Soften(models);
            panel.Children.Add(models);
            v.OnLeave(editor.StopFetching);
            editor.AutoSaved += name => v.Toast($"模型档案「{name}」已保存", undo: false);
            // 备用线路：档案名是活的，下拉现搭
            var pick = SettingsTheme.Choice();
            bool filling = false;
            void Fill()
            {
                filling = true;
                pick.Items.Clear();
                pick.Items.Add(new ComboBoxItem { Content = "不用", Tag = "" });
                foreach (var p in h.Models().Items) pick.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
                string cur = h.Config?.BackupProfile ?? "";
                pick.SelectedItem = pick.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == cur) ?? pick.Items[0];
                filling = false;
            }
            Fill();
            editor.ProfilesChanged += Fill;   // 上面改名、新建、删档案后跟着重列
            pick.SelectionChanged += (_, __) =>
            {
                if (filling || pick.SelectedItem is not ComboBoxItem it) return;
                string name = (string)it.Tag;
                try { h.SetBackup(name); }
                catch (Exception ex) { Fill(); v.Toast("备用线路未能保存：" + ex.Message, undo: false, error: true); return; }
                v.Toast("已保存 · 备用线路 → " + it.Content, undo: false);
            };
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);
            row.Children.Add(new StackPanel { Children = { SettingsTheme.Body("备用线路"), SettingsTheme.Small("主线路断开时使用，恢复后自动切换回来", SettingsTheme.Faint) } });
            panel.Children.Add(row);
            return panel;
        }

        private static FrameworkElement PaintLine(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            var key = KeyFile(v, "paint.key", "绘画密钥", "只发送给当前出图地址，换地址后要重填", () => PaintLogic.Endpoint(h.Settings.Paint.Value, h.Config?.ApiBaseUrl));
            panel.Children.Add(key.Root);
            var models = SettingsTheme.Choice();
            models.Visibility = Visibility.Collapsed;
            models.Margin = new Thickness(0, 0, 8, 0);
            Button fetch = SettingsTheme.Button("抓取模型"), test = SettingsTheme.Button("连通测试"), draw = SettingsTheme.Button("试画一张");
            draw.ToolTip = "会真的生成一张图，按上面的价格收费（点两次才画）。画好后自动打开，不算她的画作";
            var tip = SettingsTheme.Small("抓取模型和连通测试不产生费用。", SettingsTheme.Faint);
            tip.Margin = new Thickness(0, 4, 0, 0);
            async Task Run(string doing, Func<PaintConfig, string, Task<(bool ok, string text)>> act)
            {
                fetch.IsEnabled = test.IsEnabled = draw.IsEnabled = false;
                try
                {
                    var cfg = h.Settings.Paint.Value;
                    string typed = key.ReadFor(PaintLogic.Endpoint(cfg, h.Config?.ApiBaseUrl));
                    if (typed == null) { tip.Foreground = SettingsTheme.Bad; tip.Text = KeyMoved; return; }
                    tip.Foreground = SettingsTheme.Faint;
                    tip.Text = doing + "（" + PrivacyGuard.HostOf(PaintModule.Route(h, cfg, typed).Endpoint) + "）…";
                    var (ok, text) = await act(cfg, typed);
                    Log.Write("设置页：" + doing + (ok ? "，通过" : "，失败"));
                    tip.Foreground = ok ? SettingsTheme.Darken(SettingsTheme.GrayGreen, 0.8) : SettingsTheme.Bad;
                    tip.Text = text + (ok && typed.Length > 0 ? "。框里的密钥还没有保存，请点「保存」" : "");
                }
                catch (Exception ex)
                {
                    string why = ex is HttpRequestException { StatusCode: not null } ? ex.Message : LineGuard.Reason(ex);
                    Log.Write("设置页：" + doing + "，失败：" + Diagnosis.TurnFailure(ex));
                    tip.Foreground = SettingsTheme.Bad;
                    tip.Text = "没有成功：" + why;
                }
                finally { fetch.IsEnabled = test.IsEnabled = draw.IsEnabled = true; }
            }
            fetch.Click += async (_, __) => await Run("抓取绘画模型", async (cfg, typed) =>
            {
                var (_, list, k, why) = PaintModule.Route(h, cfg, typed);
                if (why != null) return (false, why);
                var ids = PaintLogic.ImageModels(await ModelApi.FetchModelsAsync(list, k, CancellationToken.None));
                models.Items.Clear();
                foreach (var id in ids) models.Items.Add(new ComboBoxItem { Content = id, Tag = id });
                models.Visibility = ids.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (ids.Count > 0) models.IsDropDownOpen = true;
                return ids.Count > 0 ? (true, $"获取到 {ids.Count} 个绘画模型，请在左边的下拉框里选择") : (false, "接口没有返回模型列表，请在上面的「绘画模型」里手动填写");
            });
            models.SelectionChanged += (_, __) => { if (models.SelectedItem is ComboBoxItem it) v.Set("paint", "model", (string)it.Tag); };
            test.Click += async (_, __) => await Run("测试绘画接口", (cfg, typed) =>
            {
                var (_, list, k, why) = PaintModule.Route(h, cfg, typed);
                if (why != null) return Task.FromResult((false, why));
                return ModelApi.CheckModelAsync(list, k, cfg.Model, CancellationToken.None);
            });
            // 试画要真花钱：点第一下只问一句，5 秒内再点一下才画
            object drawLabel = draw.Content;
            var armed = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            armed.Tick += (_, __) => { armed.Stop(); draw.Content = drawLabel; };
            v.OnLeave(armed.Stop);
            draw.Click += async (_, __) =>
            {
                if (!armed.IsEnabled)
                {
                    draw.Content = "再点一次：生成一张图，会产生费用";
                    armed.Start();
                    return;
                }
                armed.Stop();
                draw.Content = drawLabel;
                await Run("试画一张，一般几十秒", async (cfg, typed) =>
                {
                    if (h.TestPaint == null) return (false, "画画模块未启动，请查看日志");
                    var sw = Stopwatch.StartNew();
                    string path = await h.TestPaint(cfg, typed);
                    try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); } catch { }
                    return (true, $"画好了，用时 {sw.Elapsed.TotalSeconds:0} 秒：{Path.GetFileName(path)}");
                });
            };
            panel.Children.Add(new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { models, fetch, test, draw } });
            panel.Children.Add(tip);
            return panel;
        }

        private static FrameworkElement BudgetToday(SettingsView v)
        {
            var book = v.Host.Kernel?.Budget;
            if (book == null) return Note("（预算还没有启动）");
            var names = new[] { (CostKind.Proactive, "主动搭话"), (CostKind.Side, "后台小请求"), (CostKind.Vision, "看图"), (CostKind.Image, "出图"), (CostKind.Search, "联网搜索") };
            return Note("今天已用：" + string.Join("，", names.Select(n => { int cap = book.Cap(n.Item1); return $"{n.Item2} {book.Used(n.Item1)}/{(cap <= 0 ? "不限" : cap.ToString())}"; }))
                + "。每天凌晨 4 点重新计算。", SettingsTheme.Faint);
        }
    }
}
