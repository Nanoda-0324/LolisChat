using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「能力与安全」页。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        // ---------------- 能力与安全 ----------------

        private static FrameworkElement Mcp(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            var cfg = McpModule.LoadConfig();
            if (cfg.McpServers.Count == 0) panel.Children.Add(Note("还没配 MCP，格式和 Claude Desktop 的一样。"));
            foreach (var kv in cfg.McpServers)
            {
                string status = h.Mcp?.StatusOf(kv.Key) ?? (kv.Value.Disabled ? "已停用" : "未启动");
                var reg = h.Mcp != null && h.Mcp.Registered.TryGetValue(kv.Key, out var l) ? l : null;
                var color = status.StartsWith("运行中") ? SettingsTheme.Ok : status.StartsWith("失败") || status.StartsWith("退出") ? SettingsTheme.Bad : SettingsTheme.PaleGold;
                var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                head.Children.Add(SettingsTheme.Body("MCP · " + kv.Key));
                int cut = status.IndexOfAny(new[] { '（', '(', '：', ':' });
                head.Children.Add(SettingsTheme.Chip(cut > 0 ? status.Substring(0, cut) : status, color, status));
                if (reg != null && reg.Count > 0)
                {
                    var tools = SettingsTheme.Small($"工作台可用 {reg.Count} 个工具", SettingsTheme.Faint);
                    tools.Margin = new Thickness(10, 0, 0, 0);
                    tools.VerticalAlignment = VerticalAlignment.Center;
                    tools.ToolTip = new TextBlock { Text = string.Join("、", reg.Select(t => t.Name)), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
                    head.Children.Add(tools);
                }
                panel.Children.Add(head);
            }
            panel.Children.Add(Buttons(("编辑 mcp.json", () => OpenFile(Data("mcp.json"))), ("重新连接", () => { h.Mcp?.Reconnect(); v.Toast("正在重新连接，请几秒后切换到其他页面再回来查看", undo: false); })));
            return panel;
        }

        /// <summary>小助手：读不懂的收藏（逐行说为什么）、还没到点的提醒（能取消）。</summary>
        private static FrameworkElement ErrandNow(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            foreach (string line in h.Settings.Errand.Value.Favorites)
                if (OpenCatalog.ParseFavorite(line).why is string why) panel.Children.Add(Note($"收藏中这一行未生效：{Txt.Brief(line, 40)}（{why}）", SettingsTheme.Bad));
            if (h.Errand == null) { panel.Children.Add(Note("（小助手没启动）")); return panel; }
            var left = h.Errand.Reminders;
            panel.Children.Add(Note(left.Count == 0 ? "现在没有提醒。" : $"还没到时间的提醒 {left.Count} 个："));
            foreach (var r in left)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                row.Children.Add(SettingsTheme.Body(ReminderBook.Describe(r, h.Now)));
                var cancel = SettingsTheme.LinkButton("取消", SettingsTheme.Faint);
                cancel.Margin = new Thickness(12, 0, 0, 0);
                cancel.Click += (_, __) => { if (h.Errand.Cancel(r.Id)) { panel.Children.Remove(row); v.Toast("取消了这个提醒", undo: false); } else v.Toast("没有取消成功：可能刚好到时间，也可能未能保存，请稍后再看", undo: false); };
                row.Children.Add(cancel);
                panel.Children.Add(row);
            }
            return panel;
        }

        private static FrameworkElement PrivacyNow(SettingsView v)
        {
            var h = v.Host;
            string ep = h.Config?.ChatEndpoint ?? "";
            bool on = h.Privacy?.ActiveFor(ep) == true;
            bool trusted = PrivacyGuard.IsTrusted(h.Settings.Privacy.Value, ep);
            return Note($"现在的对话接口：{PrivacyGuard.HostOf(ep)}（{(trusted ? "受信任的接口" : "不在受信任的接口里，算中转站")}）→ {(on ? "发送前会隐去隐私信息" : "不隐去隐私信息")}", on ? SettingsTheme.Darken(SettingsTheme.GrayGreen, 0.8) : SettingsTheme.Faint);
        }

        /// <summary>天气：现在的天气和来源、搜城市（选一个就写进「weather」节，能撤销）、清掉城市。</summary>
        private static FrameworkElement WeatherCity(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            var status = SettingsTheme.Small("", SettingsTheme.SubText);
            status.TextWrapping = TextWrapping.Wrap;
            void Refresh() => status.Text = h.Weather?.Status() ?? "（天气模块没启动）";
            panel.Children.Add(status);

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var box = SettingsTheme.Input("", 240);
            try { Panuon.WPF.UI.TextBoxHelper.SetWatermark(box, "城市或区县：杭州、浦东新区……"); } catch { }
            var search = SettingsTheme.Button("搜索");
            search.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(box);
            row.Children.Add(search);
            var cfg = h.Settings.Weather.Value;
            if (cfg.HasCity)
            {
                var clear = SettingsTheme.LinkButton("清掉城市", SettingsTheme.Faint);
                clear.Margin = new Thickness(12, 0, 0, 0);
                clear.VerticalAlignment = VerticalAlignment.Center;
                clear.Click += (_, __) => v.Write("weather", "天气城市 → 不设", new System.Collections.Generic.Dictionary<string, System.Text.Json.Nodes.JsonNode> { ["city"] = null, ["lat"] = null, ["lon"] = null });
                row.Children.Add(clear);
            }
            panel.Children.Add(row);
            var hits = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            panel.Children.Add(hits);

            async void Search()
            {
                string name = box.Text.Trim();
                if (name.Length == 0) return;
                hits.Children.Clear();
                search.IsEnabled = false;
                hits.Children.Add(SettingsTheme.Small("搜索中……", SettingsTheme.Faint));
                try
                {
                    var list = await WeatherModule.SearchAsync(name);
                    hits.Children.Clear();
                    if (list.Count == 0) hits.Children.Add(SettingsTheme.Small("没找到：请换个名称再搜（城市、区县都可以），港澳台和国外的地方请用英文名", SettingsTheme.Faint));
                    foreach (var c in list)
                    {
                        var b = SettingsTheme.Button(c.Label);
                        b.Margin = new Thickness(0, 0, 6, 6);
                        b.Click += (_, __) =>
                        {
                            v.Write("weather", "天气城市 → " + c.Label, new System.Collections.Generic.Dictionary<string, System.Text.Json.Nodes.JsonNode>
                            {
                                ["city"] = c.Label, ["lat"] = c.Lat, ["lon"] = c.Lon,
                            });
                            hits.Children.Clear();
                            hits.Children.Add(SettingsTheme.Small("已设置，正在查询天气……", SettingsTheme.Faint));
                        };
                        hits.Children.Add(b);
                    }
                }
                catch (Exception ex) { hits.Children.Clear(); hits.Children.Add(SettingsTheme.Small("搜索失败：" + (ex is System.Threading.Tasks.TaskCanceledException ? "超时" : ex.Message), SettingsTheme.Bad)); }
                finally { search.IsEnabled = true; }
            }
            search.Click += (_, __) => Search();
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Search(); };
            panel.Children.Add(SettingsTheme.Small("港澳台和国外的城市用英文名搜，比如 Tokyo。", SettingsTheme.Faint));
            panel.Children.Add(SettingsTheme.Small("城市名不会发给模型。", SettingsTheme.Faint));

            Refresh();
            v.Watch("weather", Refresh);
            // 换了城市以后，天气模块在后台查；过几秒再刷一下这行
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, __) => Refresh();
            panel.Loaded += (_, __) => timer.Start();
            panel.Unloaded += (_, __) => timer.Stop();
            return panel;
        }

        /// <summary>斜杠指令：列表 + 新建 / 模板 / 让她帮你写 + 编辑器（见 <see cref="SlashPanel"/>）。</summary>
        private static FrameworkElement Slash(SettingsView v) => new SlashPanel(v).Root;
    }
}
