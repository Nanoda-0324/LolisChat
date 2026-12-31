using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「记忆与记录」页。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        // ---------------- 记忆与记录 ----------------

        private static FrameworkElement Memory(SettingsView v)
        {
            var tab = MemoryPanel.Build(v.Host, v.Unsaved);
            var content = (FrameworkElement)tab.Content;
            tab.Content = null;
            content.Margin = new Thickness(0, 4, 0, 0);
            content.Height = 470;
            SettingsTheme.Soften(content);
            return content;
        }

        private static FrameworkElement Backups(SettingsView v)
        {
            string dir = Path.Combine(LolisChatPlugin.DataDir, "backups");
            int n = Directory.Exists(dir) ? Directory.GetDirectories(dir).Length : 0;
            var panel = new StackPanel();
            int layout = LolisChatPlugin.Layout.DetectVersion();
            panel.Children.Add(Note($"数据目录：{LolisChatPlugin.DataDir}（{(layout >= 2 ? "2.0 布局：persona、connections、chats、memory、logs 分开放" : "1.x 布局：文件都平铺在根目录")}）\n备份：{n} 份（迁移前、大改前自动备份；人设、提示词的旧版本在 backups\\texts）"
                + (layout >= 2 && LayoutMigration.RollbackLine() is string back && back.Length > 0 ? "\n" + back : ""), SettingsTheme.Faint));
            panel.Children.Add(Buttons(("打开数据目录", () => OpenFolder(LolisChatPlugin.DataDir)), ("打开备份文件夹", () => OpenFolder(dir))));
            return panel;
        }

        /// <summary>知识库：书架上现在有什么、打开文件夹。</summary>
        private static FrameworkElement KnowledgeShelfBlock(SettingsView v)
        {
            var panel = new StackPanel();
            var src = v.Host.Knowledge.Sources();
            panel.Children.Add(SettingsTheme.Small(src.Count == 0
                ? "目前是空的。请在文件夹里放入 .txt 或 .md（UTF-8），「#」开头的行作为小标题，放入后一分钟内生效。"
                : $"现在有 {src.Sum(s => s.chunks)} 段，来自 {src.Count} 个来源（文件 {src.Count(s => s.source.StartsWith(KnowledgeModule.FilePrefix))} 个）。", SettingsTheme.SubText));
            panel.Children.Add(Buttons(("打开知识库文件夹", () => { Directory.CreateDirectory(KnowledgeModule.Folder); OpenFolder(KnowledgeModule.Folder); })));
            return panel;
        }
    }
}
