using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置页「能力与安全 · 斜杠指令」的编辑区：列出每条指令（改、删），新建、从模板新建、让她帮你写；
    /// 编辑器里改名字、一步一步排要做的事、做完她说的那句，存之前过 <see cref="SlashConfig.Check"/>（有错不让存，跑命令的步骤标出来）。
    /// 写进 settings.json 的「slash」节，和别的设置一样能撤销。
    /// </summary>
    internal sealed class SlashPanel
    {
        private const string Section = "slash";
        private readonly SettingsView _v;
        private readonly LolisChatPlugin _host;
        private readonly StackPanel _list = new StackPanel();
        private readonly StackPanel _editor = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBox _ask = SettingsTheme.Input("", 360);
        private readonly Button _askBtn = SettingsTheme.Button("写一条");
        private readonly TextBlock _askStatus = SettingsTheme.Small("", SettingsTheme.Faint);

        // 编辑器
        private List<string> _editingNames;   // 正在改的那条原来的名字；新建是 null
        private string _editingId;
        private SlashCommand _original;
        private TextBox _names, _note, _say;
        private StackPanel _steps;
        private TextBlock _problems;
        private Button _save;
        private string _opened;               // 编辑器刚打开时的样子，用来看他改没改过；null = 打开时就算没存的（她刚写好的草稿）
        private readonly UnsavedWork.Item _unsaved;
        private SlashCommand _draft;          // 她写好了、还没放进编辑器的（手上那条没存，先问他）
        private readonly Button _useDraft = SettingsTheme.LinkButton("填入编辑器");

        public FrameworkElement Root { get; }

        public SlashPanel(SettingsView v)
        {
            _v = v;
            _host = v.Host;
            var root = new StackPanel();
            root.Children.Add(_list);

            var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var add = SettingsTheme.Button("新建指令");
            add.Click += (_, __) => Edit(new SlashCommand { Steps = new List<SlashStep> { new SlashStep(SlashActions.Say) } }, null);
            tools.Children.Add(add);
            var tpl = SettingsTheme.Choice();
            tpl.MinWidth = 180;
            tpl.Items.Add(new ComboBoxItem { Content = "从模板新建…", IsEnabled = false });
            foreach (var t in SlashTemplates.All) tpl.Items.Add(new ComboBoxItem { Content = $"{t.Title}　{t.Hint}", Tag = t });
            tpl.SelectedIndex = 0;
            tpl.SelectionChanged += (_, __) =>
            {
                if ((tpl.SelectedItem as ComboBoxItem)?.Tag is SlashTemplates.Template t) Edit(Free(t.Command.Clone()), null);
                tpl.SelectedIndex = 0;
            };
            tools.Children.Add(tpl);
            root.Children.Add(tools);

            var askRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            try { Panuon.WPF.UI.TextBoxHelper.SetWatermark(_ask, "让她帮你写：比如「输入 /下班 就安静到明早、关闭屏幕」"); } catch { }
            _ask.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) AskDraft(); };
            _askBtn.Margin = new Thickness(8, 0, 0, 0);
            _askBtn.Click += (_, __) => AskDraft();
            askRow.Children.Add(_ask);
            askRow.Children.Add(_askBtn);
            root.Children.Add(askRow);
            _askBtn.ToolTip = "请模型写一条，可能收费。取回已有草稿不重复请求";
            if (_host.SlashWriting != null)
            {
                _askBtn.Content = "取回草稿";
                _askStatus.Text = "上次的请求还保留着，点击取回，不会重复产生费用。";
            }
            _askStatus.Margin = new Thickness(0, 3, 0, 0);
            root.Children.Add(_askStatus);
            _useDraft.HorizontalAlignment = HorizontalAlignment.Left;
            _useDraft.Visibility = Visibility.Collapsed;
            _useDraft.Click += (_, __) => { if (_draft != null) Offer(_draft); };
            root.Children.Add(_useDraft);

            root.Children.Add(_editor);
            var raw = SettingsTheme.LinkButton("直接编辑 settings.json 的「slash」节");
            raw.Margin = new Thickness(0, 10, 0, 0);
            raw.HorizontalAlignment = HorizontalAlignment.Left;
            raw.Click += (_, __) => SettingsBlocks.OpenDataFile("settings.json");
            root.Children.Add(raw);
            Root = root;

            _unsaved = v.Unsaved.Add("斜杠指令", () => _editor.Visibility == Visibility.Visible && Form() != _opened, Save);
            v.Watch(Section, RefreshList);
            RefreshList();
        }

        /// <summary>渲染样张：编辑器打开着「晚安」模板的样子（不存）。</summary>
        public static FrameworkElement Demo(LolisChatPlugin host)
        {
            var p = new SlashPanel(new SettingsView(host));
            p.Edit(Free(SlashTemplates.All[0].Command.Clone()), null);
            return new Border { Width = 640, Background = SettingsTheme.CardBg, Padding = new Thickness(16), Child = p.Root };
        }

        private SlashConfig Current() => _host.Slash?.Load() ?? _host.Settings.Slash.Value;

        /// <summary>同一条指令：名字一样（顺序也一样）。设置每次读出来都是新对象，不能按引用比。</summary>
        private static bool Same(SlashCommand c, IReadOnlyCollection<string> names) =>
            c?.Names != null && names != null && c.Names.Count == names.Count && c.Names.Zip(names).All(p => SlashConfig.Normalize(p.First) == SlashConfig.Normalize(p.Second));

        /// <summary>模板、她写的草稿：不带内置身份。</summary>
        private static SlashCommand Free(SlashCommand c) { c.Id = null; return c; }

        // ---------------- 列表 ----------------

        private void RefreshList()
        {
            _list.Children.Clear();
            var cfg = Current();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int r = 0;
            foreach (var c in cfg.Commands.Where(c => c?.Names?.Count > 0))
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var names = SettingsTheme.Body(string.Join(" ", c.Names));
                names.TextWrapping = TextWrapping.Wrap;
                names.Margin = new Thickness(0, 4, 8, 4);
                var what = new StackPanel { Margin = new Thickness(0, 4, 8, 4) };
                var desc = SettingsTheme.Small(c.Describe(), SettingsTheme.SubText);
                desc.TextWrapping = TextWrapping.Wrap;
                what.Children.Add(desc);
                if (c.Risky) what.Children.Add(SettingsTheme.Small("会在你的电脑上执行命令", SettingsTheme.PaleGold));
                var acts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4), VerticalAlignment = VerticalAlignment.Top };
                var edit = SettingsTheme.LinkButton("改");
                var cmd = c;
                edit.Click += (_, __) => Edit(cmd.Modern(), cmd);
                var del = SettingsTheme.LinkButton("删", SettingsTheme.Faint);
                del.Margin = new Thickness(10, 0, 0, 0);
                del.Click += (_, __) => Delete(cmd);
                acts.Children.Add(edit);
                acts.Children.Add(del);
                Grid.SetRow(names, r); Grid.SetRow(what, r); Grid.SetRow(acts, r);
                Grid.SetColumn(what, 1); Grid.SetColumn(acts, 2);
                grid.Children.Add(names); grid.Children.Add(what); grid.Children.Add(acts);
                r++;
            }
            if (r == 0) _list.Children.Add(SettingsTheme.Small("还没有指令。", SettingsTheme.Faint));
            else _list.Children.Add(grid);
        }

        // 读错时 Current 为了让指令还能用，会临时返回默认表。不能把它当成用户的原表写回。
        private string BeforeWrite(SlashCommand original, out SlashConfig cfg)
        {
            cfg = null;
            var section = _host.Settings.Slash.Section;
            string why = null;
            if (!_host.Settings.Sure(Section) || section.Unread("commands") || section.Unread("removed"))
                why = "指令表读取不完整，请先检查 settings.json 的 slash 节";
            else
            {
                cfg = Current();
                if (original == null) return null;
                var matches = cfg.Commands.Where(c => Same(c, original.Names)).ToList();
                if (matches.Count != 1 || !JsonNode.DeepEquals(JsonSerializer.SerializeToNode(original, KernelJson.Settings),
                    JsonSerializer.SerializeToNode(matches[0], KernelJson.Settings)))
                    why = "这条指令有变动或重名，请核对后重新打开";
            }
            if (why != null) _v.Toast(why, undo: false, error: true);
            return why;
        }

        private void Delete(SlashCommand c)
        {
            if (_unsaved.IsDirty && Same(c, _editingNames)) { _v.Toast("请先保存或取消正在编辑的指令", undo: false); return; }
            if (BeforeWrite(c, out var cfg) != null) return;
            var list = cfg.Commands.Where(x => !Same(x, c.Names)).ToList();
            var removed = new List<string>(cfg.Removed);
            string id = SlashConfig.BuiltinIdOf(c);
            if (id != null && !removed.Contains(id)) removed.Add(id);
            if (Write("删除指令 " + c.Names[0], list, removed) != null) return;
            if (_editor.Visibility == Visibility.Visible && Same(c, _editingNames)) Close();   // 正改着的就是它：收掉，不然一点「保存」又回来了
        }

        /// <returns>null = 存上了；否则是没存上的原因。</returns>
        private string Write(string what, List<SlashCommand> commands, List<string> removed = null)
        {
            var values = new Dictionary<string, JsonNode> { ["commands"] = JsonSerializer.SerializeToNode(commands, KernelJson.Settings) };
            if (removed != null) values["removed"] = JsonSerializer.SerializeToNode(removed, KernelJson.Settings);
            string why = _v.Write(Section, what, values);
            RefreshList();
            return why;
        }

        // ---------------- 编辑器 ----------------

        /// <summary>打开编辑器；手上那条改了还没存的先问。original = 正在改的那条（新建、模板、草稿是 null）。</summary>
        private void Edit(SlashCommand draft, SlashCommand original) => _v.Unsaved.Leave(() => Open(draft, original), only: _unsaved);

        /// <summary>编辑器里现在的样子（拼成一串，只用来比）。</summary>
        private string Form() => string.Join("\u0001", new[] { _names?.Text, _note?.Text, _say?.Text }
            .Concat(_steps == null ? Array.Empty<string>() : _steps.Children.OfType<FrameworkElement>().Select(r => ((Func<SlashStep>)r.Tag)()).Select(s => s.Action + "\u0002" + s.Arg)));

        private void Close()
        {
            _editor.Visibility = Visibility.Collapsed;
            _editor.Children.Clear();
            _v.Unsaved.Recheck();
        }

        private void Open(SlashCommand draft, SlashCommand original)
        {
            _editingNames = original?.Names?.ToList();
            _editingId = original?.Id;
            _original = original;
            _editor.Children.Clear();
            _editor.Visibility = Visibility.Visible;
            var box = new StackPanel();
            box.Children.Add(SettingsTheme.Body(original == null ? "新建指令" : "编辑指令 " + original.Names.FirstOrDefault()));

            _names = SettingsTheme.Input(string.Join(" ", draft.Names ?? new List<string>()), 260);
            _note = SettingsTheme.Input(draft.Note ?? "", 260);
            _say = SettingsTheme.Input(draft.Say ?? "", 360);
            try
            {
                Panuon.WPF.UI.TextBoxHelper.SetWatermark(_names, "/晚安 /gn（空格隔开，几个都行）");
                Panuon.WPF.UI.TextBoxHelper.SetWatermark(_note, "两三个字，比如「晚安」");
                Panuon.WPF.UI.TextBoxHelper.SetWatermark(_say, "可不填。截图里 {path} 会替换为文件名");
            }
            catch { }
            box.Children.Add(Field("名字", _names));
            box.Children.Add(Field("说明", _note));
            box.Children.Add(SettingsTheme.Small("按顺序做：", SettingsTheme.SubText));
            _steps = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
            foreach (var s in draft.Plan()) _steps.Children.Add(StepRow(s));
            box.Children.Add(_steps);
            var addStep = SettingsTheme.LinkButton("＋ 添加步骤");
            addStep.HorizontalAlignment = HorizontalAlignment.Left;
            addStep.Margin = new Thickness(0, 4, 0, 6);
            addStep.Click += (_, __) =>
            {
                if (_steps.Children.Count >= SlashConfig.MaxSteps) return;
                _steps.Children.Add(StepRow(new SlashStep(SlashActions.Say)));
                Validate();
            };
            box.Children.Add(addStep);
            box.Children.Add(Field("完成后她说", _say));
            _problems = SettingsTheme.Small("");
            _problems.TextWrapping = TextWrapping.Wrap;
            _problems.Margin = new Thickness(0, 6, 0, 0);
            box.Children.Add(_problems);

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            _save = SettingsTheme.Button("保存", primary: true);
            _save.Click += (_, __) => Save();
            var cancel = SettingsTheme.Button("取消");
            cancel.Click += (_, __) => Close();
            row.Children.Add(_save);
            row.Children.Add(cancel);
            box.Children.Add(row);

            foreach (var t in new[] { _names, _note, _say }) t.TextChanged += (_, __) => Validate();
            _editor.Children.Add(SettingsTheme.Card(box));
            Validate();
            _opened = Form();
            _editor.BringIntoView();
        }

        private static FrameworkElement Field(string label, FrameworkElement input)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var l = SettingsTheme.Small(label, SettingsTheme.SubText);
            l.Width = 70;
            l.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(l, Dock.Left);
            row.Children.Add(l);
            input.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(input);
            return row;
        }

        /// <summary>一步：挑动作、写参数（不要参数的动作不显示输入框），上移、下移、删掉。</summary>
        private FrameworkElement StepRow(SlashStep s)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var pick = SettingsTheme.Choice();
            pick.Width = 150;
            foreach (var a in SlashActions.All) pick.Items.Add(new ComboBoxItem { Content = a.Label, Tag = a.Key });
            var arg = SettingsTheme.Input(s.Arg ?? "", 260);
            arg.Margin = new Thickness(6, 0, 0, 0);
            void Sync()
            {
                var a = SlashActions.Find((pick.SelectedItem as ComboBoxItem)?.Tag as string);
                arg.Visibility = a == null || a.ArgHint.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                try { Panuon.WPF.UI.TextBoxHelper.SetWatermark(arg, a?.ArgHint ?? ""); } catch { }
                arg.ToolTip = a?.ArgHint;
            }
            pick.SelectedItem = pick.Items.Cast<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, s.Action, StringComparison.OrdinalIgnoreCase)) ?? pick.Items[0];
            Sync();
            pick.SelectionChanged += (_, __) => { Sync(); Validate(); };
            arg.TextChanged += (_, __) => Validate();
            row.Children.Add(pick);
            row.Children.Add(arg);
            void Act(string text, Action a)
            {
                var b = SettingsTheme.LinkButton(text);
                b.Margin = new Thickness(8, 0, 0, 0);
                b.Click += (_, __) => { a(); Validate(); };
                row.Children.Add(b);
            }
            Act("↑", () => Move(row, -1));
            Act("↓", () => Move(row, 1));
            Act("✕", () => { if (_steps.Children.Count > 1) _steps.Children.Remove(row); });
            row.Tag = (Func<SlashStep>)(() => new SlashStep((pick.SelectedItem as ComboBoxItem)?.Tag as string ?? "", arg.Visibility == Visibility.Visible && arg.Text.Trim().Length > 0 ? arg.Text.Trim() : null));
            return row;
        }

        private void Move(FrameworkElement row, int by)
        {
            int i = _steps.Children.IndexOf(row), j = i + by;
            if (i < 0 || j < 0 || j >= _steps.Children.Count) return;
            _steps.Children.RemoveAt(i);
            _steps.Children.Insert(j, row);
        }

        private SlashCommand FromEditor() => new SlashCommand
        {
            Id = _editingId,
            Names = (_names?.Text ?? "").Split(new[] { ' ', '　', ',', '，' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n[0] == '/' || n[0] == '／' ? n : "/" + n).ToList(),
            Note = string.IsNullOrWhiteSpace(_note?.Text) ? null : _note.Text.Trim(),
            Say = string.IsNullOrWhiteSpace(_say?.Text) ? null : _say.Text.Trim(),
            Steps = _steps.Children.OfType<FrameworkElement>().Select(r => ((Func<SlashStep>)r.Tag)()).ToList(),
        };

        /// <summary>每改一下查一遍：有错就把「保存」灰掉，跑命令的步骤标黄。</summary>
        private (List<string> errors, List<string> warnings) Validate()
        {
            if (_problems == null || _steps == null) return (new List<string>(), new List<string>());
            var cfg = Current();
            var editing = _editingNames == null ? null : cfg.Commands.FirstOrDefault(c => Same(c, _editingNames));
            var (errors, warnings) = cfg.Check(FromEditor(), editing);
            _problems.Text = string.Join("\n", errors.Select(e => "✕ " + e).Concat(warnings.Select(w => "！" + w)));
            _problems.Foreground = errors.Count > 0 ? SettingsTheme.Bad : SettingsTheme.PaleGold;
            if (_save != null) _save.IsEnabled = errors.Count == 0;
            return (errors, warnings);
        }

        /// <returns>null = 存上了；否则是没存成的原因。</returns>
        private string Save()
        {
            if (BeforeWrite(_original, out var cfg) is string conflict) return conflict;
            var (errors, _) = Validate();
            if (errors.Count > 0) return string.Join("；", errors);
            var cmd = FromEditor();
            var list = cfg.Commands.ToList();
            int i = _editingNames == null ? -1 : list.FindIndex(c => Same(c, _editingNames));
            if (i >= 0) list[i] = cmd; else list.Add(cmd);
            string why = Write((i >= 0 ? "编辑指令 " : "新建指令 ") + cmd.Names[0], list);
            if (why == null) Close();   // 没写进去就开着，他排好的步骤不丢
            return why;
        }

        // ---------------- 让她帮你写 ----------------

        private async void AskDraft()
        {
            if (!_askBtn.IsEnabled) return;   // 她正在写：连按回车不多问几次
            string want = _ask.Text.Trim();
            if (_host.SlashWriting == null && want.Length == 0) { _askStatus.Text = "请先输入想要的指令"; return; }
            var muse = _host.Kernel?.Muse;
            if (muse == null) { _askStatus.Text = "内核未启动，无法请她写"; return; }
            _askBtn.IsEnabled = false;
            _askStatus.Foreground = SettingsTheme.Faint;
            _askStatus.Text = "正在生成……";
            try
            {
                var writing = _host.SlashWriting ??= muse.AskAsync(MuseRequest.Errand(SlashDraft.Purpose, SlashDraft.System(Current().Taken(SlashModule.Off(_host)), SlashModule.Off(_host)), want, 500, byUser: true));
                var r = await writing;
                if (!_v.Unsaved.Has(_unsaved) || _host.SlashWriting != writing) return;
                if (!r.Ok) { FinishWriting(); _askStatus.Text = "没有写成：" + (r.Error ?? "模型没有回复"); return; }
                var draft = SlashDraft.Parse(r.Text, out string error);
                if (draft == null) { FinishWriting(); _askStatus.Text = error; return; }
                Log.Write("斜杠指令：她帮写了一条草稿");
                Offer(draft);
            }
            catch (Exception ex)
            {
                if (_v.Unsaved.Has(_unsaved)) { FinishWriting(); _askStatus.Text = "没有写成：" + ex.Message; }
            }
            finally { _askBtn.IsEnabled = true; }
        }

        private void FinishWriting()
        {
            _host.SlashWriting = null;
            _askBtn.Content = "写一条";
        }

        /// <summary>把她写的放进编辑器；手上那条还没存的先问，他选了留着也不丢，「填入编辑器」随时能再点。</summary>
        private void Offer(SlashCommand draft)
        {
            _draft = draft;
            _useDraft.Visibility = Visibility.Visible;
            _askStatus.Foreground = SettingsTheme.Faint;
            _askStatus.Text = $"已经写好 {string.Join(" ", draft.Names)}。正在编辑的这条还没有保存，请在最上面选择。也可以先留着";
            _v.Unsaved.Leave(() =>
            {
                FinishWriting();
                _draft = null;
                _useDraft.Visibility = Visibility.Collapsed;
                Open(draft, null);
                _opened = null;   // 花钱写的，没存就走也要问
                _askStatus.Text = "已经写好，在下方。请查看、修改后再保存（不保存不会生效）" + (draft.Risky ? "。里面有执行命令的步骤，请确认清楚再保存" : "");
                _askStatus.Foreground = draft.Risky ? SettingsTheme.PaleGold : SettingsTheme.Faint;
            }, only: _unsaved);
        }
    }
}
