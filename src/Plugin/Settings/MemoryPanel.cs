using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Memory;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置页「记忆与记录 · 记忆」那一块：左边列表（按层筛、按字搜），右边改一条（层、主题、摘要、全文、钉住）。
    /// 点「保存这条」才存盘；没存就换一条、换层、搜字、新建、换页，都先问（<see cref="UnsavedWork"/>）。
    /// 进 system 要等下次重建——可以点「立即生效」（缓存失效一次）。
    /// </summary>
    internal static class MemoryPanel
    {
        public static TabItem Build(LolisChatPlugin host, UnsavedWork unsaved)
        {
            var mem = host.Memory;
            var stats = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 6) };
            var tierPick = SettingsTheme.Choice(90);
            tierPick.Margin = new Thickness(0, 0, 6, 0);
            foreach (var t in new[] { "全部", "核心", "常用", "档案" }) tierPick.Items.Add(t);
            tierPick.SelectedIndex = 0;
            var search = VPetStyle.Apply(new TextBox { Padding = new Thickness(6, 3, 6, 3), ToolTip = "按字搜（全文、摘要、主题）" }, "StandardTextBoxStyle");
            var list = VPetStyle.Apply(new ListBox { Margin = new Thickness(0, 6, 0, 0) }, "ListBoxStyle");

            var eTier = SettingsTheme.Choice(90);
            foreach (var t in new[] { "核心", "常用", "档案" }) eTier.Items.Add(t);
            var eTopic = VPetStyle.Apply(new TextBox { Padding = new Thickness(6, 3, 6, 3) }, "StandardTextBoxStyle");
            var eSummary = VPetStyle.Apply(new TextBox { Padding = new Thickness(6, 3, 6, 3) }, "StandardTextBoxStyle");
            var eContent = VPetStyle.Apply(new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 220, Padding = new Thickness(4), VerticalContentAlignment = VerticalAlignment.Top }, "StandardTextBoxStyle");
            var ePinned = new CheckBox { Content = "钉住（不自动升降层）", Margin = new Thickness(0, 6, 0, 0) };
            var eInfo = new TextBlock { Foreground = Brushes.Gray, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            var status = new TextBlock { Foreground = Brushes.SeaGreen, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            MemoryEntry current = null;
            string loaded = "";             // 右边刚载入时的样子，用来看他改没改过
            bool filling = false;           // 程序在动左边（重列、拨回去），不是他点的
            string shownText = "";          // 左边现在按什么列的：他选了留下时拨回来
            int shownTier = 0;
            UnsavedWork.Item item = null;

            string[] tiers = { MemoryTier.Core, MemoryTier.Common, MemoryTier.Archive };

            void RefreshStats()
            {
                var live = mem.Live.ToList();
                var budget = host.Settings.Memory.Value;
                int coreChars = live.Where(e => e.Tier == MemoryTier.Core).Sum(e => e.Content.Length);
                int common = live.Count(e => e.Tier == MemoryTier.Common);
                stats.Text = $"核心 {live.Count(e => e.Tier == MemoryTier.Core)} 条 {coreChars}/{budget.CoreChars} 字　常用 {common}/{budget.CommonItems} 条　"
                    + $"档案 {live.Count(e => e.Tier == MemoryTier.Archive)} 条（{mem.ArchiveTopics().Count} 个主题）　日记 {live.Count(e => e.Type == "diary")} 篇";
                stats.Foreground = coreChars > budget.CoreChars || common > budget.CommonItems ? Brushes.Firebrick : Brushes.DimGray;
            }

            string Form() => string.Join("\u0001", eTier.SelectedIndex, eTopic.Text, eSummary.Text, eContent.Text, ePinned.IsChecked);

            // 只管左边：重列，选中 select 那条（不在列表里就不选）。右边不动
            void RefreshList(int? select = null)
            {
                filling = true;
                shownText = search.Text;
                shownTier = tierPick.SelectedIndex;
                string tier = tierPick.SelectedIndex <= 0 ? null : tiers[tierPick.SelectedIndex - 1];
                string q = search.Text.Trim();
                var items = mem.Live
                    .Where(e => tier == null || e.Tier == tier)
                    .Where(e => q.Length == 0 || (e.Content + e.Summary + e.Topic).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(e => Array.IndexOf(tiers, e.Tier)).ThenBy(e => e.Topic).ThenByDescending(e => e.Timestamp).ToList();
                list.Items.Clear();
                foreach (var e in items)
                    list.Items.Add(new ListBoxItem
                    {
                        Content = $"#{e.Id} [{MemoryTier.Name(e.Tier)}{(string.IsNullOrEmpty(e.Topic) ? "" : "·" + e.Topic)}] {e.Summary}",
                        Tag = e.Id, ToolTip = e.Content,
                    });
                if (select != null)
                    foreach (ListBoxItem it in list.Items) if ((int)it.Tag == select) { list.SelectedItem = it; it.BringIntoView(); break; }
                filling = false;
                RefreshStats();
            }

            void Show(MemoryEntry e)
            {
                current = e;
                bool has = e != null;
                eTier.SelectedIndex = has ? Array.IndexOf(tiers, e.Tier) : -1;
                eTopic.Text = e?.Topic ?? ""; eSummary.Text = e?.Summary ?? ""; eContent.Text = e?.Content ?? "";
                ePinned.IsChecked = e?.Pinned == true;
                eInfo.Text = has ? $"#{e.Id}　{e.Timestamp:yyyy-MM-dd HH:mm}　类型 {e.Type}　被查 {e.Hits} 次{(e.LastUsed == null ? "" : $"，最近 {e.LastUsed:MM-dd HH:mm}")}" : "选一条，或点「新建」";
                loaded = Form();
            }

            void Pick(int? id)
            {
                filling = true;
                list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(it => (int)it.Tag == id);
                filling = false;
            }

            list.SelectionChanged += (_, __) =>
            {
                if (filling) return;
                int? want = (list.SelectedItem as ListBoxItem)?.Tag as int?;
                if (want == current?.Id) return;
                Pick(current?.Id);   // 先拨回来：问完了再真的换过去
                unsaved.Leave(() => { Pick(want); Show(want is int id ? mem.Get(id) : null); }, only: item);
            };

            // 换层、搜字：原来那条不在新列表里了，右边也跟着空出来
            void Filter()
            {
                if (filling) return;
                unsaved.Leave(() =>
                {
                    RefreshList(current?.Id);
                    Show(list.SelectedItem is ListBoxItem it ? mem.Get((int)it.Tag) : null);
                }, () =>
                {
                    filling = true;
                    search.Text = shownText;
                    tierPick.SelectedIndex = shownTier;
                    filling = false;
                }, item);
            }
            tierPick.SelectionChanged += (_, __) => Filter();
            search.TextChanged += (_, __) => Filter();

            Button Btn(string text, Action a)
            {
                var b = SettingsTheme.Button(text);
                b.Margin = new Thickness(0, 8, 8, 0);
                b.Click += (_, __) => { try { a(); } catch (Exception ex) { status.Foreground = Brushes.Firebrick; status.Text = ex.Message; } };
                return b;
            }
            // 存右边这条。null = 存上了；否则是没存成的原因
            string Save()
            {
                string tier = eTier.SelectedIndex >= 0 ? tiers[eTier.SelectedIndex] : MemoryTier.Common;
                if (string.IsNullOrWhiteSpace(eContent.Text)) { status.Foreground = Brushes.Firebrick; return status.Text = "全文不能是空的"; }
                int id;
                if (current == null)
                    id = mem.AddFromPanel(tier, eContent.Text, eSummary.Text, eTopic.Text, ePinned.IsChecked == true).Id;
                else
                {
                    id = current.Id;
                    if (!mem.Update(id, tier, eTopic.Text, eSummary.Text, eContent.Text, ePinned.IsChecked == true))
                    {
                        current = null;   // 改着的工夫被整理或删掉了：字还在框里，再存就当新的一条
                        status.Foreground = Brushes.Firebrick;
                        return status.Text = $"#{id} 已经不在了（刚被整理或删掉）。再存一次就当新的一条记下";
                    }
                }
                Log.Write($"设置页：记忆 #{id} 已保存");
                RefreshList(id);
                Show(mem.Get(id));
                status.Foreground = Brushes.SeaGreen; status.Text = $"#{id} 已保存。下次重建时进 system（或点「立即生效」）";
                unsaved.Recheck();
                return null;
            }
            item = unsaved.Add("记忆", () => Form() != loaded, Save);
            var saveBtn = Btn("保存这条", () => Save());
            var newBtn = Btn("新建", () => unsaved.Leave(() =>
            {
                Pick(null);
                Show(null);
                eTier.SelectedIndex = 1;
                loaded = Form();
                eContent.Focus();
            }, only: item));
            var delBtn = Btn("删除", () =>
            {
                if (current == null) return;
                if (MessageBox.Show($"删除 #{current.Id}「{current.Summary}」？（软删除，memory.json 里还留着）", "删除记忆", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                mem.ForgetId(current.Id);
                Log.Write($"设置页：删除记忆 #{current.Id}");
                Show(null); RefreshList();
                unsaved.Recheck();
            });
            var applyBtn = Btn("立即生效", () =>
            {
                host.RebuildSystemPrompt();
                status.Foreground = Brushes.SeaGreen; status.Text = "下一轮对话会用新的记忆（缓存失效一次）";
            });

            // 布局：上 统计 + 筛选；左 列表；右 编辑
            var filter = new DockPanel();
            DockPanel.SetDock(tierPick, Dock.Left);
            filter.Children.Add(tierPick);
            filter.Children.Add(search);

            var left = new DockPanel { Margin = new Thickness(0, 0, 10, 0) };
            DockPanel.SetDock(filter, Dock.Top);
            left.Children.Add(filter);
            left.Children.Add(list);

            var right = new StackPanel();
            right.Children.Add(Row("层", eTier));
            right.Children.Add(Row("主题", eTopic));
            right.Children.Add(Row("摘要", eSummary));
            right.Children.Add(new TextBlock { Text = "全文", Margin = new Thickness(0, 6, 0, 2) });
            right.Children.Add(eContent);
            right.Children.Add(ePinned);
            right.Children.Add(eInfo);
            var btns = new WrapPanel();
            foreach (var b in new[] { saveBtn, newBtn, delBtn, applyBtn }) btns.Children.Add(b);
            right.Children.Add(btns);
            right.Children.Add(status);

            var grid = new Grid { Margin = new Thickness(14) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumnSpan(stats, 2);
            grid.Children.Add(stats);
            Grid.SetRow(left, 1); grid.Children.Add(left);
            var rightScroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(rightScroll, 1); Grid.SetColumn(rightScroll, 1); grid.Children.Add(rightScroll);

            RefreshList();
            Show(null);
            return new TabItem { Header = "记忆", Content = grid };
        }

        private static FrameworkElement Row(string label, FrameworkElement editor)
        {
            var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var l = new TextBlock { Text = label, Width = 40, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(l, Dock.Left);
            d.Children.Add(l);
            d.Children.Add(editor);
            return d;
        }
    }
}
