using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置页「连接与花费 · 对话线路」里的模型档案编辑区，新手引导第 2 步也用它：选服务商 → 填密钥 → 选模型 → 保存并使用。
    /// 平时只摆这三样；名称、价格收在「更多」里，接口地址只在自己填的时候摆出来（<see cref="Arrange"/>）。
    /// 能确定密钥该发给谁时自动去 /models 抓模型列表，挑一个默认的（<see cref="ModelPresets.MayAutoSend"/>：存着的密钥发给存着的地址，
    /// 刚填的密钥发给刚选的那家预设）；其余的等他自己点「抓取模型」。「连通测试」发一句 ping 看通不通、多快，顺手认出思考开关怎么写（<see cref="ThinkingSwitch"/>，界面上不摆）；没测过就「保存并使用」的，存完替他测一次。
    /// 地址一动、换档案、离开这一页，等着抓的、正在抓的都作废。
    /// 档案存在 models.json；「保存并使用」才会写进 config.json（下一轮对话就换过去）。改了没存就换一份、换页、关窗口：先替他存，存不成才问；
    /// 换了地址或密钥、又没亲手试过的，直接问（<see cref="ModelPresets.MayKeepQuietly"/>）。
    /// </summary>
    internal sealed class ModelPanel
    {
        private readonly LolisChatPlugin _host;
        private ModelProfiles _models;
        private string _editing;           // 正在编辑的档案名（改名前的）
        private readonly ComboBox _pick, _model, _currency, _preset;
        private ThinkingSwitch _think;   // 这份档案的思考开关怎么写：跟着档案、预设来，测的时候认出来的
        private string _thinkOf;         // 「关不掉思考」说的是哪家的哪个模型：表里换了模型就不算数了
        private CancellationTokenSource _probe;
        private object _profileId = new object();   // 改名不换身份，切档案才换
        private string _tested;          // 上次测通的是哪个地址、密钥、模型：保存时不用再测一遍
        private string _testing, _saved = "";   // 正在测的是哪一套；刚存完接着测的，「已保存……」那句留在结果前面
        private readonly TextBox _name, _base, _hit, _miss, _out, _offPeak;
        private readonly PasswordBox _key;
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBlock _raw = SettingsTheme.Small("", SettingsTheme.Faint);   // 接口报错的原话，放在人话下面
        private readonly KeyPageLine _keyPage = new KeyPageLine();
        private readonly TextBlock _currentLine = SettingsTheme.Small("", SettingsTheme.SubText);   // 摆着的不是在用的那份时，说一声在用哪份
        private readonly TextBlock _modelSay = SettingsTheme.Small("", SettingsTheme.SubText);      // 抓模型列表的进展，跟在模型下面，不和「已保存」抢一行
        private readonly Button _saveOnly;
        private readonly List<UIElement> _pickRow, _addressRow, _moreRows = new List<UIElement>();
        private readonly Button _moreToggle = SettingsTheme.LinkButton("");
        private bool _more;                 // 「更多」展开着
        private bool _ownAddress;           // 这份的地址不是预设里的哪一家：地址框要摆出来
        private readonly DispatcherTimer _fetchDelay;
        private string _fetchedBase = "";   // 上次抓模型用的地址
        private bool _switched;                          // 在下拉里换过服务商：存着的密钥是原来那家的，只肯发给原来的地址
        private ModelPresets.Preset _appliedPreset;   // 刚填进表单但尚未换档案的预设：自动抓模型只往这个预设对应的地址发密钥
        private CancellationTokenSource _fetchCts;
        private string _confirmed;          // 他用哪一对地址和密钥点过「抓取模型」「连通测试」：这一对该不该发，他已经拿过主意了
        private bool _loading;
        private readonly UnsavedWork _work;
        private readonly UnsavedWork.Item _unsaved;

        public FrameworkElement Root { get; }

        /// <param name="work">设置页的「没存的改动」：离开时先替他存，存不成才问。新手引导也用这一条，点「下一步」时另查模型名。</param>
        public ModelPanel(LolisChatPlugin host, UnsavedWork work = null)
        {
            _host = host;
            _work = work ?? new UnsavedWork();
            _unsaved = _work.Add("模型档案", () => _editing != null && FormText() != _loaded, () =>
            {
                string name = _name.Text.Trim();
                if (!SaveProfile(makeCurrent: false)) return _status.Text;
                Log.Write($"模型档案：离开前先存了「{name}」的改动");
                AutoSaved?.Invoke(name);
                return null;
            }, quiet: PairKnown);
            _pick = SettingsTheme.Choice(220);
            _model = VPetStyle.Apply(new ComboBox { IsEditable = true, MinWidth = 220 }, "StandardComboBoxStyle");
            _currency = SettingsTheme.Choice(80);
            _currency.Items.Add("CNY"); _currency.Items.Add("USD");
            _name = Box(); _base = Box(); _hit = Box(70); _miss = Box(70); _out = Box(70); _offPeak = Box(60);
            _key = VPetStyle.KeyBox();
            try { Panuon.WPF.UI.TextBoxHelper.SetWatermark(_base, "例如 https://api.deepseek.com"); } catch { }
            try { Panuon.WPF.UI.TextBoxHelper.SetWatermark(_offPeak, "1"); } catch { }

            _fetchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _fetchDelay.Tick += (_, __) => { _fetchDelay.Stop(); _ = FetchModels(auto: true); };
            _base.LostFocus += (_, __) =>
            {
                // 排到后面做：这时光标刚离开，「还在地址框里吗」要等焦点真的换完才准
                if (!_loading && _base.Text.Trim() != _fetchedBase) _base.Dispatcher.BeginInvoke(new Action(FetchSoon));
            };
            _base.TextChanged += (_, __) =>
            {
                _keyPage.Show(_base.Text);
                if (_loading) return;
                if (_switched) HintKey();
                StopFetching();
                _appliedPreset = ModelPresets.StillPicked(_appliedPreset, _base.Text);
                ShowVendor();
            };
            _key.PasswordChanged += (_, __) => { if (!_loading) { StopFetching(); if (_key.Password.Length > 0) FetchSoon(); } };
            _pick.SelectionChanged += (_, __) =>
            {
                if (_loading || _pick.SelectedItem is not ComboBoxItem it || (string)it.Tag == _editing) return;
                string want = (string)it.Tag;
                // 先拨回来：改了没存的先替他存，存不成（名字重了、价格不是数字……）就问，他填的不丢
                _loading = true;
                _pick.SelectedItem = _pick.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _editing);
                _loading = false;
                _work.Leave(() => Reload(select: want), only: _unsaved);
            };

            // 服务商：选了立即把地址、模型、参数和价格填进当前这份（见 ModelPresets.ApplyPreset），不另建。平时显示的是现在这个地址属于哪家
            _preset = SettingsTheme.Choice();
            _preset.ToolTip = "选择后自动填写接口地址、模型、参数和价格，密钥需填写该服务商的";
            foreach (var p in ModelPresets.All) _preset.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
            _preset.Items.Add(new ComboBoxItem { Content = "自定义", Tag = ModelPresets.Own });
            KeepWheel(_pick); KeepWheel(_preset);
            _preset.SelectionChanged += (_, __) =>
            {
                if (_loading || _preset.SelectedItem is not ComboBoxItem it || it.Tag is not ModelPresets.Preset preset) return;
                ApplySelectedPreset(preset);
            };
            var newBtn = Btn("新建"); newBtn.ToolTip = "新建空白档案，保留现有档案"; newBtn.Click += (_, __) => NewProfile();
            var delBtn = Btn("删除"); delBtn.Click += (_, __) => DeleteProfile();
            var fetchBtn = Btn("抓取模型"); fetchBtn.Click += (_, __) => _ = FetchModels(auto: false);
            var testBtn = Btn("连通测试"); testBtn.Click += (_, __) => _ = Test();
            var useBtn = Btn("保存并使用", primary: true); useBtn.Click += (_, __) => SaveAndUse();
            _saveOnly = SettingsTheme.LinkButton("仅保存"); _saveOnly.Margin = new Thickness(12, 0, 0, 0); _saveOnly.Click += (_, __) => SaveProfile(makeCurrent: false);
            _moreToggle.HorizontalAlignment = HorizontalAlignment.Left;
            _moreToggle.Click += (_, __) => ShowMore(!_more);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int row = 0;
            List<UIElement> Row(string label, FrameworkElement editor, string tip = null)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = label.Length == 0 ? null : new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 10, 5), ToolTip = tip };
                editor.Margin = new Thickness(0, 4, 0, 4);
                if (l != null && editor is StackPanel) { l.VerticalAlignment = VerticalAlignment.Top; l.Margin = new Thickness(0, 10, 10, 0); }   // 下面还跟着一行小字的：标签对齐上面的框
                Grid.SetRow(editor, row); Grid.SetColumn(editor, 1);
                grid.Children.Add(editor);
                var made = new List<UIElement> { editor };
                if (l != null) { Grid.SetRow(l, row); grid.Children.Insert(grid.Children.Count - 1, l); made.Add(l); }   // 不写字的那行不留空标签，编辑框收起来时整行都收
                row++;
                return made;
            }
            var keyRow = new DockPanel();
            DockPanel.SetDock(_keyPage.Go, Dock.Right);
            keyRow.Children.Add(_keyPage.Go);
            keyRow.Children.Add(_key);
            _pickRow = Row("档案", new StackPanel { Children = { HStack(_pick, newBtn, delBtn), _currentLine } }, "每份档案保存一套地址、密钥和模型，可随时切换");
            Row("服务商", _preset, "选择后自动填写接口地址与参数");
            Row("", new StackPanel { Children = { _keyPage.Note, _keyPage.Free } });
            _addressRow = Row("接口地址", _base, "OpenAI 兼容的地址，不带 /chat/completions");
            Row("API 密钥", keyRow, "留空表示不修改");
            Row("模型", new StackPanel { Children = { HStack(_model, fetchBtn), _modelSay } }, "可从列表选择，也可手动填写");
            Row("", _moreToggle);
            _moreRows.AddRange(Row("名称", _name));
            _moreRows.AddRange(Row("价格/百万token", HStack(Label("命中"), _hit, Label("未命中"), _miss, Label("输出"), _out, _currency), "全部填 0 表示不计费"));
            _moreRows.AddRange(Row("闲时折扣", HStack(_offPeak, Label("非高峰时段的价格倍率，1 表示不打折（DeepSeek 为 0.5）"))));

            var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
            panel.Children.Add(grid);
            var keys = HStack(testBtn, useBtn, _saveOnly);
            keys.Margin = new Thickness(0, 10, 0, 2);
            panel.Children.Add(keys);
            panel.Children.Add(_status);
            panel.Children.Add(_raw);
            Root = panel;

            Reload(select: null);
        }

        // ---------------- 档案读写 ----------------

        private void Reload(string select)
        {
            _models = _host.Models();
            _loading = true;
            _pick.Items.Clear();
            foreach (var p in _models.Items)
                _pick.Items.Add(new ComboBoxItem { Content = p.Name + (p.Name == _models.Current ? "（使用中）" : ""), Tag = p.Name });
            string want = select ?? _models.Current;
            _pick.SelectedItem = _pick.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == want) ?? _pick.Items.Cast<ComboBoxItem>().FirstOrDefault();
            _loading = false;
            if (_pick.SelectedItem is ComboBoxItem it) LoadProfile((string)it.Tag);
        }

        // ---------------- 摆哪些 ----------------

        /// <summary>服务商下拉显示现在这个地址是哪一家；对不上的就是「自定义」。只改显示，不填表。</summary>
        private void ShowVendor()
        {
            var now = ModelPresets.ByAddress(_base.Text) ?? ModelPresets.Own;
            bool was = _loading;
            _loading = true;
            _preset.SelectedItem = _preset.Items.Cast<ComboBoxItem>().First(i => ReferenceEquals(i.Tag, now));
            _loading = was;
        }

        /// <summary>
        /// 换了一份、选了一家以后重摆一遍。地址框要不要摆只在这时定：打字打到一半正好对上哪家，框不能从光标底下消失。
        /// </summary>
        private void Relayout()
        {
            ShowVendor();
            _ownAddress = ModelPresets.ByAddress(_base.Text) == null;
            Arrange();
        }

        private void ShowMore(bool more) { _more = more; Arrange(); }

        private void Arrange()
        {
            static void Show(IEnumerable<UIElement> row, bool on) { foreach (var x in row) x.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
            Show(_pickRow, _more || _models.Items.Count > 1);   // 只有一份时没什么可挑的
            Show(_addressRow, _more || _ownAddress);
            Show(_moreRows, _more);
            _moreToggle.Content = _more ? "更多 ▾" : "更多 ▸　名称、价格";
            bool inUse = _editing == _models.Current;
            _saveOnly.Visibility = inUse ? Visibility.Collapsed : Visibility.Visible;   // 在用的这份存了就生效，没有「先不换」
            _currentLine.Text = inUse || _models.CurrentProfile == null ? "" : $"当前使用：「{_models.Current}」";
            _currentLine.Visibility = _currentLine.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>鼠标停在收着的下拉框上滚滚轮，是想滚这一页，不是想换一家（换一家整张表都会改）。</summary>
        private static void KeepWheel(ComboBox box) => box.PreviewMouseWheel += (_, e) =>
        {
            if (box.IsDropDownOpen) return;
            e.Handled = true;
            (box.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };

        /// <summary>档案表变了（存、新建、删、改名）：备用线路的下拉跟着重列。</summary>
        public event Action ProfilesChanged;

        /// <summary>他没点保存就要走，替他存上了（给界面冒一句）。</summary>
        public event Action<string> AutoSaved;

        private void LoadProfile(string name)
        {
            var p = _models.Find(name);
            if (p == null) return;
            // 上一份还在抓模型列表、或者等着自动抓：都作废，结果不能落到这一份上
            if (name == _editing) StopList(); else StopFetching();
            if (name != _editing)
            {
                _profileId = new object();
                _testing = _tested = null;
            }
            _appliedPreset = null;
            _switched = false;
            _confirmed = null;
            _loading = true;
            _editing = p.Name;
            _name.Text = p.Name;
            _base.Text = p.BaseUrl;
            _key.Password = "";
            VPetStyle.KeyHint(_key, !string.IsNullOrEmpty(p.ApiKey));
            _model.Items.Clear();
            _model.Text = p.Model;
            _think = ThinkingSwitch.Of(p);
            _thinkOf = ModelNow();
            _hit.Text = Num(p.PriceHit); _miss.Text = Num(p.PriceMiss); _out.Text = Num(p.PriceOut);
            _currency.SelectedItem = string.Equals(p.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "CNY";
            _offPeak.Text = Num(p.OffPeakFactor);
            _loaded = FormText();
            _loading = false;
            Relayout();
            Status("", false);
            ModelSay("", false);
            if (_models.IsReadOnly) Status(ModelProfiles.ReadOnlyHint, true);
            else if (!string.IsNullOrWhiteSpace(p.BaseUrl) && !string.IsNullOrEmpty(p.ApiKey)) _ = FetchModels(auto: true);
        }

        /// <summary>
        /// 选中一家服务商（「自定义」也算一家，地址是空的）：就在当前这份上改，点了保存才算数。选回存着的那家就恢复原样。
        /// 框里有刚填的密钥时先不换：那是给上一家的，换了地址会发错人。
        /// </summary>
        private void ApplySelectedPreset(ModelPresets.Preset preset)
        {
            StopList();
            if (_key.Password.Length > 0 && _key.Password != _appliedPreset?.PlaceholderKey)
            {
                ShowVendor();
                Status("密钥尚未保存。请先保存，或清空密钥后再选择服务商", true);
                return;
            }
            StopProbe();
            var saved = _models.Find(_editing);
            string typed = _name.Text.Trim();
            bool keep = typed.Length > 0 && typed != saved?.Name && !ModelPresets.IsDefaultOrPresetName(typed);
            if (saved != null && !string.IsNullOrWhiteSpace(saved.BaseUrl) && (ModelPresets.ByAddress(saved.BaseUrl) ?? ModelPresets.Own) == preset)
            {
                LoadProfile(_editing);
                if (keep) _name.Text = typed;
                return;
            }
            var target = ModelPresets.ApplyPreset(preset, saved, _models.Items.Select(i => i.Name));
            _loading = true;
            _name.Text = keep ? typed : target.Name;
            _base.Text = target.BaseUrl;
            _key.Password = target.ApiKey ?? "";
            _switched = true;
            HintKey();
            _model.Items.Clear();
            _model.Text = target.Model;
            _think = ThinkingSwitch.Of(target);
            _thinkOf = ModelNow();
            _hit.Text = Num(target.PriceHit); _miss.Text = Num(target.PriceMiss); _out.Text = Num(target.PriceOut);
            _currency.SelectedItem = string.Equals(target.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "CNY";
            _offPeak.Text = Num(target.OffPeakFactor);
            _fetchedBase = "";
            _appliedPreset = preset;
            _loading = false;
            Relayout();
            Status(NeedsNewKey ? "已更换服务商，请填写其 API 密钥；保存后生效" : "", false);
            ModelSay(preset.Tip, false);
        }

        private bool MayAutoSend() =>
            ModelPresets.MayAutoSend(_base.Text.Trim(), _base.IsKeyboardFocusWithin, _key.Password.Length > 0, _appliedPreset, _models.Find(_editing)?.BaseUrl);

        /// <summary>现在这一对地址和密钥不用再问他：没动过、他亲手试过、或者是预设配好的。</summary>
        private bool PairKnown()
        {
            var old = _models.Find(_editing);
            return ModelPresets.MayKeepQuietly(_base.Text, KeyForRequest(), _key.Password.Length > 0, _appliedPreset, ModelPresets.PairOf(old?.BaseUrl, old?.ApiKey), _confirmed);
        }

        /// <summary>过一会儿自动抓；说不准密钥该发给谁就不抓，告诉他点哪儿。</summary>
        private void FetchSoon()
        {
            _fetchDelay.Stop();
            if (KeyForRequest().Length == 0) return;
            if (MayAutoSend()) { _fetchDelay.Start(); return; }
            string host = PrivacyGuard.HostOf(_base.Text.Trim());
            ModelSay(host.Length == 0 ? "请先填写完整的接口地址" : $"点「抓取模型」或「连通测试」后，才会将密钥发送给 {host}", false);
        }

        /// <summary>等着自动抓的、正在抓的都作废（地址动了、换档案、离开这一页）。</summary>
        public void StopFetching() { StopList(); StopProbe(); }

        private void StopProbe()
        {
            _testing = null;
            _probe?.Cancel();
            _probe = null;
        }

        private void StopList()
        {
            _fetchDelay.Stop();
            _fetchCts?.Cancel();
        }

        /// <summary>密钥有了、模型还空着（存着的也算）：这样她说不出话。新手引导往下走之前问一声。</summary>
        public bool NeedsModelName => KeyForRequest().Length > 0 && string.IsNullOrWhiteSpace(_model.Text);

        /// <summary>
        /// 界面上有没存的改动就存掉（新手引导点「下一步」时调：改了地址、测通了却忘了点保存，不至于白改）。
        /// 返回 null = 没改动；否则是结果，error = 没存成。
        /// </summary>
        public string SaveIfChanged(out bool error)
        {
            error = false;
            if (FormText() == _loaded) return null;
            if (error = !PairKnown()) return $"地址或密钥为新填写，尚未测试：请点「连通测试」，确认将密钥发送给 {PrivacyGuard.HostOf(_base.Text.Trim())}";
            string name = _name.Text.Trim();
            error = !SaveProfile(makeCurrent: false);
            return error ? "模型档案保存失败：" + _status.Text : "模型档案「" + name + "」已保存";
        }

        private string _loaded;   // 刚载入时界面上的样子，用来看他改没改过

        private string FormText() => string.Join("\u0001", _name.Text, _base.Text, _key.Password, _model.Text, _think,
            _hit.Text, _miss.Text, _out.Text, _currency.SelectedIndex, _offPeak.Text);

        /// <summary>界面上的值拼成一份档案（密钥留空 = 沿用原来的）。出错返回 null。</summary>
        private ModelProfile FromForm(out string error)
        {
            error = null;
            var p = new ModelProfile
            {
                Name = _name.Text.Trim(), BaseUrl = _base.Text.Trim().TrimEnd('/'), Model = (_model.Text ?? "").Trim(),
                ApiKey = KeyForRequest(),
                ThinkingParam = _think.Param, EffortStyle = _think.Effort, AlwaysThinks = _think.Always && _thinkOf == ModelNow(), Currency = (_currency.SelectedItem as string) ?? "CNY",
            };
            if (_key.Password.Length > 0 && p.ApiKey.Length == 0) { error = "密钥不能全为空格，留空可沿用原密钥"; return null; }
            // 下面几样可能收在「更多」里：填错了先展开，不然他找不到要改哪儿
            string Hidden(string why) { ShowMore(true); return why; }
            if (p.Name.Length == 0) { error = Hidden("名称不能为空"); return null; }
            if (!Uri.TryCreate(p.BaseUrl, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) { error = Hidden("接口地址须为 http(s):// 开头的网址"); return null; }
            if (!TryNum(_hit.Text, out double h) || !TryNum(_miss.Text, out double m) || !TryNum(_out.Text, out double o)) { error = Hidden("价格须填写数字（不计费填 0）"); return null; }
            if (!TryNum(_offPeak.Text, out double f) || f <= 0 || f > 1) { error = Hidden("闲时折扣须在 0 到 1 之间（1 表示不打折）"); return null; }
            if (NeedsNewKey) { error = "已更换服务商，请填写其 API 密钥"; return null; }   // 不拿空的盖掉原来那把
            p.PriceHit = h; p.PriceMiss = m; p.PriceOut = o; p.OffPeakFactor = f;
            return p;
        }

        private bool SaveProfile(bool makeCurrent)
        {
            var p = FromForm(out string err);
            if (p == null) { Status(err, true); return false; }
            var before = _models.Find(_editing);
            // 离开时也会同步当前线路，不能拿空模型盖掉能用的那份。初次引导和非当前档案仍可存草稿。
            bool inUse = _editing == _models.Current && before?.HasKey == true && !string.IsNullOrWhiteSpace(before.Model);
            if ((makeCurrent || inUse) && string.IsNullOrWhiteSpace(p.Model)) { Status("尚未选择模型", true); return false; }
            try
            {
                _models.SaveChange(LolisChatPlugin.ModelsPath, next =>
                    makeCurrent |= next.ReplaceEntry(before, p, _host.Config.Profile, _models.Current));
                if (p.Name != _editing && _host.Config.BackupProfile == _editing) _host.SetBackup(p.Name);   // 备用线路跟着改名
                // 改的就是正在用的那份：config.json 跟着改，下一轮就生效
                if (makeCurrent) _host.ApplyProfile(p.Name);
                ProfilesChanged?.Invoke();
                _editing = p.Name;   // 仍是同一份，进行中的连通测试继续归它
                Reload(select: p.Name);
                Status(makeCurrent ? "已保存并启用「" + p.Name + "」" : "已保存，未启用", false);
                _work.Recheck();
                return true;
            }
            catch (Exception ex) { Status("保存失败：" + ex.Message, true); return false; }
        }

        /// <summary>新建一份空白档案（<see cref="ModelPresets.Own"/>）。</summary>
        private void NewProfile() => _work.Leave(AddProfile, only: _unsaved);

        private void AddProfile()
        {
            string name = null;
            try
            {
                _models.SaveChange(LolisChatPlugin.ModelsPath, next =>
                {
                    name = next.FreeName(ModelPresets.Own.Name);
                    next.Items.Add(ModelPresets.Own.ToProfile(name));
                });
            }
            catch (Exception ex) { Status("保存失败：" + ex.Message, true); return; }
            ProfilesChanged?.Invoke();
            Reload(select: name);
            Status($"已新建档案「{name}」", false);
            ModelSay(ModelPresets.Own.Tip, false);
        }

        private void DeleteProfile()
        {
            if (_editing == null) return;
            if (_models.Items.Count <= 1) { Status("至少保留一份档案", true); return; }
            if (_editing == _models.Current) { Status("使用中的档案不能删除，请先启用其他档案", true); return; }
            if (MessageBox.Show(Window.GetWindow(Root), $"删除档案「{_editing}」？（账本记录会保留）", "删除档案", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try
            {
                _models.SaveChange(LolisChatPlugin.ModelsPath, next => next.RemoveEntry(_models.Find(_editing), _host.Config.Profile));
                if (_host.Config.BackupProfile == _editing) _host.SetBackup("");
            }
            catch (Exception ex) { Status("保存失败：" + ex.Message, true); return; }
            ProfilesChanged?.Invoke();
            Reload(select: null);
            Status("已删除", false);
        }

        // ---------------- 抓模型 / 连通测试 ----------------

        private string KeyForRequest() => _key.Password.Length > 0 ? _key.Password.Trim() : NeedsNewKey ? "" : _models.Find(_editing)?.ApiKey ?? "";

        /// <summary>换过服务商、还没填新的那家的密钥：存着的那把不能跟着发过去。</summary>
        private bool NeedsNewKey => _switched && _key.Password.Length == 0 && _models.Find(_editing) is { HasKey: true } old && !ModelPresets.SameOrigin(_base.Text, old.BaseUrl);

        private void HintKey() => VPetStyle.KeyHint(_key, !NeedsNewKey && !string.IsNullOrEmpty(_models.Find(_editing)?.ApiKey));

        private async Task FetchModels(bool auto)
        {
            string baseUrl = _base.Text.Trim(), key = KeyForRequest(), editing = _editing;
            if (baseUrl.Length == 0 || key.Length == 0) { if (!auto) Status("请先填写接口地址和密钥", true); return; }
            if (auto && !MayAutoSend()) return;
            _fetchedBase = baseUrl;
            if (!auto) _confirmed = ModelPresets.PairOf(baseUrl, key);
            _fetchCts?.Cancel();
            var cts = _fetchCts = new CancellationTokenSource();
            ModelSay(Fetching, false);
            try
            {
                var ids = await ModelApi.FetchModelsAsync(baseUrl, key, cts.Token);
                // 回来时已经换了一份、或者地址改了：这份列表不是给现在这张表的
                if (cts.IsCancellationRequested || _editing != editing || _base.Text.Trim() != baseUrl) return;
                // 抓的这会儿他可能自己填了模型：以框里现在的为准
                var (model, say, bad) = ModelApi.AfterFetch(ids, _model.Text, ModelPresets.ByAddress(baseUrl));
                _model.Items.Clear();
                foreach (var id in ids) _model.Items.Add(id);
                _model.Text = model;   // 替他挑的也算没存的改动：走开时一起存下，不然下次打开还是空的
                ModelSay(say, bad);
            }
            catch (OperationCanceledException) { if (_modelSay.Text == Fetching && _fetchCts == cts) ModelSay("", false); }   // 地址又动了、走开了：不出声，也别留着「正在抓」
            catch (Exception ex) { if (!cts.IsCancellationRequested) { ModelSay("", false); Trouble("未能获取模型列表", ex.Message, "可手动填写模型名"); } }
        }

        private const string Fetching = "正在获取模型列表…";

        /// <summary>存下、换过去；这一套没测过就接着测一次：通不通当场知道，思考开关也认好了。</summary>
        private void SaveAndUse()
        {
            if (!SaveProfile(makeCurrent: true) || KeyForRequest().Length == 0 || Testing() == _tested) return;
            _ = Test(_status.Text + "。");
        }

        private string ModelNow() => _base.Text.Trim().TrimEnd('/') + "\n" + (_model.Text ?? "").Trim();

        private string Testing() => ModelPresets.PairOf(_base.Text, KeyForRequest()) + "\n" + (_model.Text ?? "").Trim();

        /// <param name="saved">刚存完接着测的：「已保存……」那句，留在结果前面。同一套正在测时再点，只等那一次的结果。</param>
        private async Task Test(string saved = "")
        {
            var p = FromForm(out string err);
            if (p == null) { Status(err, true); return; }
            if (string.IsNullOrWhiteSpace(p.Model)) { Status("尚未选择模型", true); return; }
            if (string.IsNullOrEmpty(p.ApiKey)) { Status("尚未填写密钥", true); return; }
            _confirmed = ModelPresets.PairOf(p.BaseUrl, p.ApiKey);
            object profile = _profileId;
            string testing = Testing();
            if (_testing != testing || saved.Length > 0) _saved = saved;
            Status(_saved + "正在测试…（部分模型约需一分钟）", false);
            if (_testing == testing) return;
            StopProbe();
            _testing = testing;
            using var probe = _probe = new CancellationTokenSource();
            var (ok, text, found) = await ModelApi.FindSwitchAsync(p, probe.Token);
            if (_probe != probe || probe.IsCancellationRequested || profile != _profileId || _testing != testing) return;
            _probe = null;
            _testing = null;
            Log.Write(ok ? "模型档案：连通测试通过" : "模型档案：连通测试失败");
            if (Testing() != testing) return;   // 测的这会儿换了一份、改了地址：结果不是现在这张表的
            saved = _saved;
            if (!ok) { Trouble("测试未通过", text, null, saved); return; }
            _tested = testing;
            if (found != _think)
            {
                bool onlyThis = FormText() == _loaded;
                _think = found;
                _thinkOf = ModelNow();
                if (onlyThis && !SaveProfile(makeCurrent: false)) return;   // 别的都存着：认出来的这一样直接替他存；还有没存的，跟着他那次一起存
            }
            Status(saved + text + (_models.Find(_editing)?.BaseUrl != p.BaseUrl ? "。此地址尚未保存" : ""), false);
            if (_editing == _models.Current) _host.Line?.Reset();   // 测通了：下一句直接走主线路
        }

        // ---------------- 小工具 ----------------

        private void Status(string text, bool bad)
        {
            _status.Text = text;
            _status.Foreground = bad ? Brushes.Firebrick : new SolidColorBrush(Color.FromRgb(0x2B, 0xA4, 0x71));
            _raw.Text = "";
            _status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _raw.Visibility = Visibility.Collapsed;
        }

        /// <summary>模型那一行下面的小字：抓到几个、要不要自己挑。</summary>
        private void ModelSay(string text, bool bad)
        {
            _modelSay.Text = text;
            _modelSay.Foreground = bad ? SettingsTheme.Bad : SettingsTheme.SubText;
            _modelSay.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>没成：认得出是哪一类就说人话，收到的原样放在下面；认不出来就给原话。</summary>
        private void Trouble(string what, string error, string also, string before = "")
        {
            string tail = also == null ? "" : $"（{also}）";
            if (ConnectTrouble.Explain(error) is not var (kind, why)) { Status(before + (error.StartsWith(what, StringComparison.Ordinal) ? error : what + "：" + error) + tail, true); return; }
            Status($"{before}{what}：{kind}。{why}{tail}", true);
            _raw.Text = "收到的是：" + error;
            _raw.Visibility = Visibility.Visible;
        }

        private static TextBox Box(double width = double.NaN) =>
            VPetStyle.Apply(new TextBox { Padding = new Thickness(6, 3, 6, 3), Width = width }, "StandardTextBoxStyle");

        private static TextBlock Label(string s) => new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0), Foreground = Brushes.DimGray };

        private static Button Btn(string text, bool primary = false)
        {
            var b = SettingsTheme.Button(text, primary);
            b.Margin = new Thickness(6, 0, 0, 0);
            return b;
        }

        private static StackPanel HStack(params FrameworkElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            foreach (var i in items) { sp.Children.Add(i); i.VerticalAlignment = VerticalAlignment.Center; }
            if (items.Length > 0 && items[0] is Button first) first.Margin = new Thickness(0);
            return sp;
        }

        private static string Num(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        private static bool TryNum(string s, out double v) => double.TryParse(string.IsNullOrWhiteSpace(s) ? "0" : s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0;
    }
}
