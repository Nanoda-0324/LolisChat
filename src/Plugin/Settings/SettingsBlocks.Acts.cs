#nullable enable
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「LolisActions」页（动作 mod 的设置），和概览里「搭配的模组」。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        /// <summary>「LolisActions」页最上面：装没装、会多少个，低落时的要不要。</summary>
        private static FrameworkElement ActsNow(SettingsView v)
        {
            var known = v.Host.Speech.Catalog;
            var ours = known.Where(a => a.Ours && a.Of == null).ToList();
            int low = ours.Count(a => a.Shelf == ActShelf.Low);
            return new StackPanel
            {
                Children =
                {
                    SettingsTheme.Body(ours.Count == 0
                        ? $"没有安装动作模组「LolisActions」，目前有 {known.Count} 个动作。"
                        : $"已安装 LolisActions，共 {ours.Count} 个动作" + (low > 0 ? $"，其中 {low} 个只在低落时用。" : "。")),
                    v.RowFor("companion", "morale.lowActions"),
                },
            };
        }

        /// <summary>搭配的 mod：我们自己的子 mod 在前（带设置的入口），别家的在后；没装的写装了会怎样。</summary>
        private static FrameworkElement PartnerMods(SettingsView v)
        {
            var panel = new StackPanel();
            if (v.Host.Kernel?.Partners is not { } set) { panel.Children.Add(SettingsTheme.Small("（内核没启动，认不了）", SettingsTheme.Faint)); return panel; }
            foreach (var part in Partners.All.GroupBy(p => p.Ours))
            {
                var head = SettingsTheme.Small(part.Key ? "LolisChat 的子模组" : "其他模组");
                head.Margin = new Thickness(0, part.Key ? 0 : 12, 0, 2);
                panel.Children.Add(head);
                foreach (var p in part)
                {
                    bool has = set.Has(p.Key);
                    var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    if (p.Key == PartnerKeys.Actions)
                    {
                        var go = SettingsTheme.Button("动作设置");
                        go.Margin = new Thickness(12, 0, 0, 0);
                        go.VerticalAlignment = VerticalAlignment.Center;
                        go.Click += (_, _) => v.Open(SettingsPages.Acts);
                        DockPanel.SetDock(go, Dock.Right);
                        line.Children.Add(go);
                    }
                    line.Children.Add(new StackPanel
                    {
                        Children =
                        {
                            has ? SettingsTheme.Body("✓ " + p.Name) : SettingsTheme.Body("· " + p.Name + "（没装）", SettingsTheme.SubText),
                            SettingsTheme.Small(has ? p.Adds : p.Without, SettingsTheme.Faint),
                        },
                    });
                    panel.Children.Add(line);
                }
            }
            var foot = SettingsTheme.Small("都在创意工坊，安装后重启 VPet 生效。", SettingsTheme.Faint);
            foot.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(foot);
            return panel;
        }

        /// <summary>「表现 · 她身边」里的一行：动作的设置搬到自己那一页了，从这里也能过去。</summary>
        private static FrameworkElement ActsLink(SettingsView v)
        {
            var go = SettingsTheme.GoLink("动作的开关、频率和试做 ›");
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Click += (_, _) => v.Open(SettingsPages.Acts);
            return go;
        }
    }
}
