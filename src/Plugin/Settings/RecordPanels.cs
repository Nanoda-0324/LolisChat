using System;
using System.Globalization;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Memory;

namespace LolisChat.Plugin
{
    /// <summary>设置页「记忆与记录」「连接与花费」里的两块：她的日记、用量账本（以后主面板的「她的一天」也用得上）。</summary>
    internal static class RecordPanels
    {
        /// <summary>
        /// 她每天补写的前一天日记（日记模块每 30 分钟看一次，有对话没日记的那天就写），新的在上。
        /// 日记本身是记忆里的一条（类型 diary）：最近几篇以摘要常驻，更早的进档案；改、删去「记忆」。
        /// </summary>
        public static FrameworkElement Diary(LolisChatPlugin host, int max = 30)
        {
            var body = new StackPanel();
            try
            {
                var diaries = host.Memory.Live.Where(e => e.Type == "diary").OrderByDescending(e => e.Timestamp).ToList();
                if (diaries.Count == 0) { body.Children.Add(SettingsTheme.Small("还没有日记：聊过天的第二天她会补写一篇。")); return body; }
                foreach (var e in diaries.Take(max))
                {
                    string text = e.Content ?? "";
                    int colon = text.IndexOf("日记：", StringComparison.Ordinal);
                    if (colon >= 0 && colon < 12) text = text.Substring(colon + 3);
                    var head = SettingsTheme.Small(e.Timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + Txt.WeekDay(e.Timestamp) + "　#" + e.Id + "　" + MemoryTier.Name(e.Tier), SettingsTheme.Darken(SettingsTheme.BlueGray, 0.75));
                    head.FontWeight = FontWeights.SemiBold;
                    body.Children.Add(new Border
                    {
                        BorderBrush = SettingsTheme.Divider, BorderThickness = new Thickness(0, body.Children.Count == 0 ? 0 : 1, 0, 0), Padding = new Thickness(0, 8, 0, 8),
                        Child = new StackPanel
                        {
                            Children =
                            {
                                head,
                                new TextBox { Text = text.Trim(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = SettingsTheme.BodySize, Foreground = SettingsTheme.Text, Margin = new Thickness(0, 3, 0, 0), Padding = new Thickness(0) },
                            },
                        },
                    });
                }
                if (diaries.Count > max) body.Children.Add(SettingsTheme.Small($"更早的 {diaries.Count - max} 篇在「记忆」里搜「日记」。"));
            }
            catch (Exception ex) { body.Children.Add(SettingsTheme.Small("无法读取：" + ex.Message, SettingsTheme.Bad)); }
            return body;
        }

        /// <summary>用量：选时间段 → 总览、按来源、按天。</summary>
        public static FrameworkElement Usage(LolisChatPlugin host)
        {
            var body = new StackPanel();
            var pick = SettingsTheme.Choice();
            pick.MinWidth = 140;
            var periods = new[] { ("today", "今天"), ("yesterday", "昨天"), ("week", "最近 7 天"), ("month", "最近 30 天"), ("all", "全部") };
            foreach (var p in periods) pick.Items.Add(p.Item2);
            var openDir = SettingsTheme.Button("打开账本文件夹");
            openDir.Margin = new Thickness(0);
            openDir.Click += (_, __) => SettingsBlocks.OpenFolder(LolisChatPlugin.DataFile("usage"));
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(openDir, Dock.Right);
            top.Children.Add(openDir);
            top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { pick } });
            var result = new StackPanel();

            FrameworkElement Section(string title)
            {
                var t = SettingsTheme.Small(title, SettingsTheme.SubText);
                t.FontWeight = FontWeights.SemiBold;
                t.Margin = new Thickness(0, 14, 0, 4);
                return t;
            }
            Grid Table(string[] head, IEnumerable<string[]> rows)
            {
                var g = new Grid();
                for (int c = 0; c < head.Length; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                int r = 0;
                void Line(string[] cells, bool header)
                {
                    g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var band = new Border { Background = header ? SettingsTheme.Background : Brushes.Transparent, BorderBrush = SettingsTheme.Divider, BorderThickness = new Thickness(0, 0, 0, header ? 0 : 1) };
                    Grid.SetRow(band, r); Grid.SetColumnSpan(band, head.Length); g.Children.Add(band);
                    for (int c = 0; c < cells.Length; c++)
                    {
                        var t = new TextBlock
                        {
                            Text = cells[c], FontSize = SettingsTheme.SmallSize + 0.5, Foreground = header ? SettingsTheme.SubText : SettingsTheme.Text, TextWrapping = TextWrapping.Wrap,
                            HorizontalAlignment = c > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(c == 0 ? 6 : 14, 4, 6, 4),
                        };
                        Grid.SetRow(t, r); Grid.SetColumn(t, c); g.Children.Add(t);
                    }
                    r++;
                }
                Line(head, true);
                foreach (var cells in rows) Line(cells, false);
                return g;
            }
            string Yuan(double usd, double rate) => "¥" + (usd * rate).ToString("0.0000", Num.Culture);

            void Show()
            {
                result.Children.Clear();
                try
                {
                    string key = periods[Math.Max(0, pick.SelectedIndex)].Item1;
                    var b = host.UsageBook().Summarize(key, host.Now);
                    var t = b.Total;
                    if (t.Requests == 0) { result.Children.Add(SettingsTheme.Small("这段时间没有请求。")); return; }
                    result.Children.Add(Section("总览 · " + t.Label));
                    result.Children.Add(Table(new[] { "项目", "数值" }, new[]
                    {
                        new[] { "花费", Yuan(t.CostUsd, b.CnyRate) + Num.Format($"（汇率 {b.CnyRate:0.00}）") },
                        new[] { "　其中峰时（工作日 9–12、14–18）", $"{t.PeakRequests} 次 · {Yuan(t.CostPeakUsd, b.CnyRate)}" },
                        new[] { "　其余时段", $"{t.Requests - t.PeakRequests} 次 · {Yuan(t.CostOffPeakUsd, b.CnyRate)}" },
                        new[] { "请求", $"{t.Requests} 次，平均每次 {Yuan(t.CostUsd / t.Requests, b.CnyRate)}" },
                        new[] { "输入", Num.Format($"{t.Prompt:N0} tokens（平均每次 {t.Prompt / t.Requests:N0}）") },
                        new[] { "　缓存命中", Num.Format($"{t.CacheHit:N0}，命中率 {t.CacheRate:0.0}%") },
                        new[] { "输出", Num.Format($"{t.Completion:N0} tokens，其中思考 {t.Reasoning:N0}") },
                    }));
                    result.Children.Add(Section("按来源"));
                    result.Children.Add(Table(new[] { "来源", "次数", "输入", "输出", "命中率", "花费", "平均每次" },
                        b.ByTag.Select(s => new[] { s.Label, s.Requests.ToString(), s.Prompt.ToString("N0", Num.Culture), s.Completion.ToString("N0", Num.Culture), s.CacheRate.ToString("0.0", Num.Culture) + "%", Yuan(s.CostUsd, b.CnyRate), Yuan(s.CostUsd / Math.Max(1, s.Requests), b.CnyRate) })));
                    if (b.ByDay.Count > 1)
                    {
                        result.Children.Add(Section("按天"));
                        result.Children.Add(Table(new[] { "日期", "次数", "输入", "输出", "命中率", "花费" },
                            b.ByDay.AsEnumerable().Reverse().Select(s => new[] { s.Label, s.Requests.ToString(), s.Prompt.ToString("N0", Num.Culture), s.Completion.ToString("N0", Num.Culture), s.CacheRate.ToString("0.0", Num.Culture) + "%", Yuan(s.CostUsd, b.CnyRate) })));
                    }
                    var note = SettingsTheme.Small("按档案里填写的价格计算，没填的按 deepseek-flash 估算。", SettingsTheme.Faint);
                    note.Margin = new Thickness(0, 10, 0, 0);
                    result.Children.Add(note);
                }
                catch (Exception ex) { result.Children.Add(SettingsTheme.Small("读取账本失败：" + ex.Message, SettingsTheme.Bad)); }
            }
            pick.SelectionChanged += (_, __) => Show();
            pick.SelectedIndex = 0;
            body.Children.Add(top);
            body.Children.Add(result);
            return body;
        }
    }
}
