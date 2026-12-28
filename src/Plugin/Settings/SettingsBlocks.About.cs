using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using P = LolisChat.Kernel.Settings.SettingsPages;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：最后一页「关于 LolisChat」——版本，和各种规矩怎么算。字在 mod\lolischat\about.md，数在 AboutFacts。
    internal static partial class SettingsBlocks
    {
        private const string GuideFile = "about.md";
        /// <summary>「快速上手」那一组的名字（about.md 里的）：排在最前面，新手引导最后一页打开的就是它。</summary>
        public const string QuickStart = "快速上手";
        /// <summary>摊开着的那几条（换页、关了再开还记得；重启 VPet 从头来）。</summary>
        private static readonly HashSet<string> _guideOpen = new HashSet<string>();

        private static void RegisterAbout()
        {
            Add(P.About, "版本和诊断", 0, BlockPlace.Top, About, "版本、许可证、读到的内容包；遇到问题时导出一份诊断报告，贴到反馈里。", "版本 关于 version 许可证 内容包 小铺 诊断 报告 反馈 bug 出错");
            IReadOnlyList<GuideCard> guide;
            try { guide = GuideBook.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(LolisChatPlugin.PluginDir) ?? "", PackModule.Folder, GuideFile))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write("设置页：「关于」的说明没读成 " + ex.Message);
                Add(P.About, "说明", 1, BlockPlace.Top, _ => Note("说明没装上（" + ex.Message + "）。重新装一次 mod 就有了。", SettingsTheme.Bad));
                return;
            }
            int order = 1;   // 「版本和诊断」是 0；快速上手排在它前面
            foreach (var group in guide.GroupBy(g => g.Group))
            {
                string lead = group.First().GroupLead;
                Add(P.About, group.Key, group.Key == QuickStart ? -1 : order++, BlockPlace.Top, v => Guide(v, group.ToList()), lead.Length > 0 ? lead : null, string.Join(" ", group.Select(Words)));
            }
        }

        /// <summary>搜索认的字：标题、说明、每一条、另写的几个词。</summary>
        private static string Words(GuideCard g) => string.Join(" ", new[] { g.Title, g.Lead, g.Keywords }.Concat(g.Lines.Select(l => l.Name + l.Text)));

        /// <summary>一组说明：一条一行（名字、一句话），点了在下面摊开；搜到的直接摊开。</summary>
        private static FrameworkElement Guide(SettingsView v, IReadOnlyList<GuideCard> topics)
        {
            var settings = v.Layout.Cards.SelectMany(c => c.Settings).ToList();
            string Fill(string text) => GuideBook.Fill(text, hole => AboutFacts.Value(hole, settings, s => v.SourceOf(s).Current));
            var asked = v.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var panel = new StackPanel();
            foreach (var topic in topics)
            {
                if (panel.Children.Count > 0) panel.Children.Add(new Border { Height = 1, Background = SettingsTheme.Divider });
                bool found = asked.Length > 0 && asked.All(q => Words(topic).Contains(q, StringComparison.OrdinalIgnoreCase));
                panel.Children.Add(Topic(topic, Fill, v.ExpandsAll || found || _guideOpen.Contains(topic.Title)));
            }
            return panel;
        }

        private static FrameworkElement Topic(GuideCard topic, Func<string, string> fill, bool open)
        {
            const double names = 150;
            var mark = SettingsTheme.Small("", SettingsTheme.Faint);
            mark.Margin = new Thickness(12, 2, 2, 0);
            DockPanel.SetDock(mark, Dock.Right);
            var title = SettingsTheme.Body(topic.Title);
            title.FontWeight = FontWeights.SemiBold;
            title.Width = names;
            title.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(title, Dock.Left);
            var head = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Padding = new Thickness(0, 10, 0, 10), Child = new DockPanel { Children = { mark, title, SettingsTheme.Body(topic.Lead, SettingsTheme.SubText) } } };
            var lines = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            void Show()
            {
                mark.Text = open ? "▾" : "▸";
                lines.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (!open || lines.Children.Count > 0) return;
                foreach (var l in topic.Lines)
                {
                    var name = SettingsTheme.Body(l.Name, SettingsTheme.SubText);
                    name.Width = names;
                    name.Margin = new Thickness(0, 0, 14, 0);
                    DockPanel.SetDock(name, Dock.Left);
                    var text = SettingsTheme.Body(fill(l.Text));
                    name.LineHeight = text.LineHeight = 23;
                    lines.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 20, 4), Children = { name, text } });
                }
            }
            head.MouseLeftButtonUp += (_, _) =>
            {
                open = !open;
                if (open) _guideOpen.Add(topic.Title); else _guideOpen.Remove(topic.Title);
                Show();
            };
            Show();
            return new StackPanel { Children = { head, lines } };
        }
    }
}
