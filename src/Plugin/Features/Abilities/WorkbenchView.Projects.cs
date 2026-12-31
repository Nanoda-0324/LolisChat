using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>左栏：项目列表，切换、新建、改名、清空、移除。</summary>
    internal sealed partial class WorkbenchView
    {
        // ---------------- 左栏：项目 ----------------

        private readonly ListBox _projects = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(8, 0, 8, 0), ItemContainerStyle = Row };

        /// <summary>一个项目一行：选着的是白底圆角的一块，和主面板的侧栏一样。</summary>
        private static Style Row => _row ??= SettingsTheme.Parse<Style>(
            "<Style TargetType='ListBoxItem'><Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Margin' Value='0,1,0,1'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value>"
            + "<ControlTemplate TargetType='ListBoxItem'><Border x:Name='Box' Background='Transparent' CornerRadius='10' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border><ControlTemplate.Triggers>"
            + "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='Background' Value='#99FFFFFF'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='Box' Property='Background' Value='White'/></Trigger>"
            + "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
        private static Style _row;

        private FrameworkElement _side;
        private Border _unfold;
        private readonly TextBlock _current = new TextBlock
        {
            Margin = new Thickness(6, 0, 0, 0), MaxWidth = 160, FontSize = 13, Foreground = ChatLook.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        /// <summary>收起、摊开了告诉主面板，下次打开还是那样。</summary>
        private readonly Action<bool> _folding;

        private FrameworkElement BuildProjectPanel()
        {
            var title = new DockPanel { Margin = new Thickness(14, 8, 8, 4) };
            var fold = Chevron("\uE76B", null, "收起项目栏", () => Fold(true));
            DockPanel.SetDock(fold, Dock.Right);
            title.Children.Add(fold);
            title.Children.Add(new TextBlock { Text = "项目", Foreground = ChatLook.SubText, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var add = ChatLook.Button("＋ 新项目", secondary: true);
            add.Margin = new Thickness(10, 8, 10, 12);
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            add.ToolTip = "选一个文件夹，她会在里面做任务";
            add.Click += (_, __) => AddProject();
            _projects.SelectionChanged += (_, __) =>
            {
                if (_projects.SelectedItem is ListBoxItem it && it.Tag is string name && name != _host.Projects.Current) SwitchTo(name);
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_projects, ScrollBarVisibility.Disabled);   // 长的省略掉，全名在提示里
            var panel = new DockPanel { Width = 180 };
            DockPanel.SetDock(title, Dock.Top);
            DockPanel.SetDock(add, Dock.Bottom);
            panel.Children.Add(title);
            panel.Children.Add(add);
            panel.Children.Add(_projects);
            FillProjects();
            return new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = panel }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
        }

        /// <summary>收起、摊开项目栏的小箭头；label：旁边跟着的字。</summary>
        private static Border Chevron(string glyph, TextBlock label, string tip, Action click)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(new TextBlock { Text = glyph, FontFamily = MainPanel.IconFont, FontSize = 11, Foreground = ChatLook.SubText, VerticalAlignment = VerticalAlignment.Center });
            if (label != null) line.Children.Add(label);
            var b = new Border { Child = line, Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Cursor = Cursors.Hand, ToolTip = tip };
            b.MouseEnter += (_, __) => b.Follow(Border.BackgroundProperty, nameof(PanelDress.Soft));
            b.MouseLeave += (_, __) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (_, __) => click();
            return b;
        }

        /// <summary>收起后项目栏整个不占地方，顶栏左边剩一个小箭头和现在这个项目的名字，点它摊开。</summary>
        private void Fold(bool folded)
        {
            _side.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
            _unfold.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
            _folding?.Invoke(folded);
        }

        private void FillProjects()
        {
            _projects.Items.Clear();
            foreach (var p in _host.Projects.Items)
            {
                string dir = string.IsNullOrWhiteSpace(p.Dir) ? _host.WorkDir() : p.Dir;
                var text = new StackPanel { Margin = new Thickness(4, 3, 4, 3) };
                text.Children.Add(new TextBlock { Text = p.Name, Foreground = ChatLook.Text, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = Txt.Folder(dir), Foreground = ChatLook.SubText, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
                var it = new ListBoxItem { Content = text, Tag = p.Name, ToolTip = dir, Padding = new Thickness(6, 3, 6, 4), ContextMenu = ProjectMenu(p) };
                _projects.Items.Add(it);
                if (p.Name != _host.Projects.Current) continue;
                _projects.SelectedItem = it;
                _current.Text = p.Name;
            }
        }

        private ContextMenu ProjectMenu(WorkProject p)
        {
            var m = new ContextMenu();
            MenuItem Item(string header, Action act) { var i = new MenuItem { Header = header }; i.Click += (_, __) => act(); m.Items.Add(i); return i; }
            Item("打开文件夹", () => { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + (string.IsNullOrWhiteSpace(p.Dir) ? _host.WorkDir() : p.Dir) + "\""); } catch { } });
            if (p.History != WorkProjects.DefaultHistory) Item("换文件夹…", () => ChangeFolder(p));
            Item("改名…", () =>
            {
                string to = Ask("改名", "项目名：", p.Name);
                if (to == null) return;
                string from = p.Name;
                if (!_host.Projects.Rename(from, to)) { MessageBox.Show(Host, "名字没有填，或者和别的项目重复了。", "改名"); return; }
                if (!_host.SaveProjects()) { _host.Projects.Rename(p.Name, from); NotSaved("改名"); }
                FillProjects();
            });
            Item("清空记录（先存档）", () => ClearHistory(p));
            if (p.History != WorkProjects.DefaultHistory)
                Item("从列表移除（不删文件）", () =>
                {
                    if (_host.WorkBusy) return;
                    if (MessageBox.Show(Host, $"要把「{p.Name}」从列表里移除吗？文件夹和记录文件都会保留。", "移除", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    // 正开着它：先切到别的（记录存不上就切不走，也就不移除），再从列表拿掉
                    bool wasCurrent = _host.Projects.Current == p.Name;
                    if (wasCurrent && !_host.SwitchProject(_host.Projects.Items.First(i => i != p).Name)) { FillProjects(); NotSaved("移除"); return; }
                    int at = _host.Projects.Items.IndexOf(p);
                    _host.Projects.Remove(p.Name);
                    if (!_host.SaveProjects()) { if (_host.Projects.Find(p.Name) == null) _host.Projects.Items.Insert(Math.Clamp(at, 0, _host.Projects.Items.Count), p); NotSaved("移除"); }
                    FillProjects();
                    if (wasCurrent) Rerender();
                });
            return m;
        }

        /// <summary>项目列表存不进盘：界面已经改回去了，说清楚。</summary>
        private void NotSaved(string what) => MessageBox.Show(Host, $"没能{what}：项目列表无法保存（文件被占用，或者磁盘已满）。已经恢复原样，请过一会儿再试。", what);

        private void AddProject()
        {
            if (_host.WorkBusy) return;
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择一个文件夹作为项目", UseDescriptionForTitle = true, SelectedPath = _host.WorkbenchDir() };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath)) return;
            var existing = _host.Projects.Items.FirstOrDefault(i => string.Equals((i.Dir ?? "").TrimEnd('\\'), dlg.SelectedPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            var p = existing ?? _host.Projects.Add(dlg.SelectedPath, rel => File.Exists(LolisChatPlugin.DataFile(rel)));
            if (!_host.SaveProjects() && existing == null) { _host.Projects.Items.Remove(p); FillProjects(); NotSaved("添加项目"); return; }
            SwitchTo(p.Name);
            FillProjects();
        }

        /// <summary>项目的文件夹挪了地方：换成新的，记录接着用。</summary>
        private void ChangeFolder(WorkProject p)
        {
            if (_host.WorkBusy) return;
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = $"请选择「{p.Name}」现在所在的文件夹", UseDescriptionForTitle = true, SelectedPath = p.Dir };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath)) return;
            string was = p.Dir;
            p.Dir = dlg.SelectedPath;
            if (!_host.SaveProjects()) { p.Dir = was; FillProjects(); NotSaved("换文件夹"); return; }
            Consent.AskAgain();   // 允许的是原来那个文件夹里的事
            FillProjects();
            Log.Write($"工作台：「{p.Name}」换了文件夹");
        }

        private void SwitchTo(string name)
        {
            if (_host.WorkBusy) { FillProjects(); AddNote("（正在做任务，请等做完再切换项目）", Brushes.Gray); return; }
            if (!_host.SwitchProject(name)) { FillProjects(); return; }
            Rerender();
        }

        /// <summary>别处（「/项目」、她替他打开项目）要换项目：工作台开着就连左边选中的、右边的记录一起换。UI 线程。</summary>
        public static bool Switch(LolisChatPlugin host, string name)
        {
            if (!host.SwitchProject(name)) return false;
            if (_open != null) { _open.FillProjects(); _open.Rerender(); }
            return true;
        }

        /// <summary>输入框里有没发的字（面板关着时留下的也算）。</summary>
        public static bool HasDraft => !string.IsNullOrWhiteSpace(_open != null ? _open._input.Text : _left);

        private void Rerender()
        {
            _list.Children.Clear();
            _cards.Clear();
            RenderHistory();
            SetPhase("空闲");
        }

        private void ClearHistory(WorkProject p)
        {
            if (_host.WorkBusy) return;
            if (MessageBox.Show(Host, $"要把「{p.Name}」的工作记录存档，然后重新开始记录吗？\n（旧记录保存在数据目录，文件名带有时间）", "清空记录", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            string opened = _host.Projects.Current;
            try
            {
                if (_host.Projects.Current != p.Name && !_host.SwitchProject(p.Name)) throw new IOException($"没能切换到「{p.Name}」，没有清空");
                // 按数据目录的布局找真正的文件（2.0 起默认那段在 chats 里）；有旧记录时先存档成功再清，存档失败就不清
                string path = LolisChatPlugin.DataFile(p.History);
                // 清之前核对：打开着的确实是要清的那一份（不然存档的是 B、清掉的是 A）
                if (!string.Equals(Path.GetFullPath(_host.WorkHistory.Path ?? ""), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"当前打开的记录不是「{p.Name}」的，没有清空");
                _host.WorkHistory.Save();
                if (_host.WorkHistory.Messages.Count > 0)
                {
                    if (!File.Exists(path)) throw new FileNotFoundException("找不到要存档的记录文件，没有清空", path);
                    File.Copy(path, Path.ChangeExtension(path, null) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
                }
                var before = _host.WorkHistory.Messages;
                _host.WorkHistory.Clear();
                try { _host.WorkHistory.Save(); }
                catch { foreach (var m in before) _host.WorkHistory.Add(m); throw; }   // 盘上还是旧的：接回来，两边一样
                Consent.End();
                FillProjects();
                Rerender();
                AddNote("（已重新开始，之前的记录已存档）", Brushes.Gray);
                Log.Write($"工作台：清空「{p.Name}」的记录（已存档）");
            }
            catch (Exception ex)
            {
                // 可能已经切到那个项目了才失败：左边选中的、右边显示的都对回真正开着的那份
                FillProjects();
                if (_host.Projects.Current != opened) Rerender();
                AddNote("（清空失败：" + ex.Message + "）", Brushes.Firebrick);
            }
        }

        /// <summary>一行输入的小对话框；取消返回 null。</summary>
        private string Ask(string title, string label, string value)
        {
            var tb = SettingsTheme.Input(value);
            var ok = ChatLook.Button("确定");
            var w = new Window { Title = title, Owner = Host, Width = 320, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, Background = ChatLook.WindowBg };
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
            sp.Children.Add(tb);
            ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(ok);
            w.Content = sp;
            ok.Click += (_, __) => w.DialogResult = true;
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) w.DialogResult = true; };
            w.Loaded += (_, __) => { tb.Focus(); tb.SelectAll(); };
            return w.ShowDialog() == true ? tb.Text.Trim() : null;
        }
    }
}
