using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「实验室」页。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        // ---------------- 实验室 ----------------

        private static FrameworkElement AllParams(SettingsView v)
        {
            // 默认只列改过的（两百多项全列太长）；打开开关看全部
            var holder = new ContentControl { Focusable = false };
            var all = SettingsTheme.Switch(false);
            all.Checked += (_, __) => holder.Content = ParamTable(v, false);
            all.Unchecked += (_, __) => holder.Content = ParamTable(v, true);
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(all, Dock.Right);
            top.Children.Add(all);
            top.Children.Add(new TextBlock { Text = "列出全部（默认只列改过的）", FontSize = SettingsTheme.BodySize, Foreground = SettingsTheme.Text, VerticalAlignment = VerticalAlignment.Center });
            holder.Content = ParamTable(v, true);
            return new StackPanel { Children = { top, holder } };
        }

        private static FrameworkElement ParamTable(SettingsView v, bool changedOnly)
        {
            var grid = new Grid();
            foreach (var w in new[] { double.NaN, 150.0, 150.0, 44.0 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(w) ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            int r = 0;
            void Cell(UIElement e, int col)
            {
                Grid.SetRow(e, r); Grid.SetColumn(e, col);
                grid.Children.Add(e);
            }
            void Next() { r++; grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); }
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(SettingsTheme.Small("项（页 · 卡 · 键）"), 0); Cell(SettingsTheme.Small("现在"), 1); Cell(SettingsTheme.Small("默认"), 2);
            foreach (var card in v.Layout.Cards)
                foreach (var (sec, s) in card.Settings)
                {
                    var src = v.SourceOf(sec);
                    if (src == null) continue;
                    object now = s.GetValue(src.Current), def0 = s.GetValue(src.Defaults);
                    bool changed = !s.Same(now, def0);
                    if (changedOnly && !changed) continue;
                    Next();
                    var name = new StackPanel { Margin = new Thickness(0, 3, 8, 3) };
                    name.Children.Add(SettingsTheme.Body(s.Label));
                    name.Children.Add(SettingsTheme.Small($"{card.Page} · {card.Title} · {sec.Key}.{s.Path}", SettingsTheme.Faint));
                    Cell(name, 0);
                    string Brief(object x) { string t = s.Display(x).Replace("\n", " / "); return t.Length > 24 ? t.Substring(0, 24) + "…" : t.Length == 0 ? "（空）" : t; }
                    var cur = SettingsTheme.Small(Brief(now), changed ? SettingsTheme.Darken(SettingsTheme.PaleGold, 0.7) : SettingsTheme.SubText);
                    cur.VerticalAlignment = VerticalAlignment.Center;
                    Cell(cur, 1);
                    var def = SettingsTheme.Small(Brief(def0), SettingsTheme.Faint);
                    def.VerticalAlignment = VerticalAlignment.Center;
                    Cell(def, 2);
                    if (changed)
                    {
                        var undo = SettingsTheme.LinkButton("还原");
                        undo.VerticalAlignment = VerticalAlignment.Center;
                        string section = sec.Key, path = s.Path;
                        undo.Click += (_, __) => { v.Reset(section, path); undo.Visibility = Visibility.Collapsed; cur.Text = Brief(def0); };
                        Cell(undo, 3);
                    }
                }
            return grid;
        }

        private static FrameworkElement DebugCommands(SettingsView v)
        {
            var h = v.Host;
            var input = SettingsTheme.Input("帮助", mono: true);
            var run = SettingsTheme.Button("执行", primary: true);
            run.Margin = new Thickness(8, 0, 0, 0);
            var output = SettingsTheme.MultiLine("", 10, mono: true);
            output.IsReadOnly = true;
            output.FontSize = SettingsTheme.SmallSize;
            output.Background = SettingsTheme.Background;
            output.Margin = new Thickness(0, 8, 0, 0);
            async Task Go()
            {
                string line = input.Text.Trim();
                if (line.Length == 0 || h.Kernel == null) return;
                run.IsEnabled = false;
                try
                {
                    string result = await Task.Run(() => h.Kernel.Console.RunAsync(line));
                    output.Text = "> " + line + "\n" + result;
                }
                catch (Exception ex) { output.Text = "> " + line + "\n出错：" + ex.Message; }
                finally { run.IsEnabled = true; }
            }
            run.Click += async (_, __) => await Go();
            input.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await Go(); };
            var top = new DockPanel();
            DockPanel.SetDock(run, Dock.Right);
            top.Children.Add(run);
            top.Children.Add(input);
            return new StackPanel { Children = { top, output } };
        }

        private static FrameworkElement SpeakLog(SettingsView v)
        {
            var lines = new List<string>();
            try
            {
                string p = Data("speak_log.txt");
                if (File.Exists(p))
                    using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null) { lines.Add(line); if (lines.Count > 12) lines.RemoveAt(0); }
                    }
            }
            catch { }
            var shown = lines.Select(l => l.Length > 21 && l[0] == '[' ? l.Substring(6, 11) + l.Substring(21) : l);
            var box = SettingsTheme.MultiLine(lines.Count == 0 ? "（还没有记录）" : string.Join("\n", shown), 12, mono: true);
            box.IsReadOnly = true;
            box.FontSize = SettingsTheme.SmallSize;
            box.Background = SettingsTheme.Background;
            return box;
        }

        private static FrameworkElement Previews(SettingsView v)
        {
            var h = v.Host;
            return Buttons(
                ("渲染全部预览", () => { _ = Task.Run(() => h.Kernel?.Console.RunAsync("渲染")); v.Toast("正在渲染，约半分钟后查看 settings_preview 文件夹", undo: false); }),
                ("打开预览文件夹", () => OpenFolder(Data("settings_preview"))));
        }
    }
}
