using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置页「连接与花费 · 对话线路」里的模型档案编辑区：选档案 → 改名称/地址/密钥/模型/价格 → 保存；
    /// 能确定密钥该发给谁时自动去 /models 抓模型列表，挑一个默认的（<see cref="ModelPresets.MayAutoSend"/>：存着的密钥发给存着的地址，
    /// 刚填的密钥发给刚选的那家预设）；其余的等他自己点「抓取模型」。「连通测试」发一句 ping 看通不通、多快。
    /// 地址一动、换档案、离开这一页，等着抓的、正在抓的都作废。
    /// 档案存在 models.json；「设为当前」才会写进 config.json（下一轮对话就换过去）。改了没存就换一份、换页、关窗口：先替他存，存不成才问；
    /// 换了地址或密钥、又没亲手试过的，直接问（<see cref="ModelPresets.MayKeepQuietly"/>）。
    /// </summary>
    internal sealed class ModelPanel
    {
        private readonly LolisChatPlugin _host;
        private ModelProfiles _models;
        private string _editing;           // 正在编辑的档案名（改名前的）
        private readonly ComboBox _pick, _model, _currency, _effort, _preset;
        private static readonly (string value, string label)[] EffortStyles = { ("deepseek", "DeepSeek 写法"), ("openai", "OpenAI 写法"), ("none", "不发") };
        private readonly TextBox _name, _base, _hit, _miss, _out, _offPeak;
        private readonly PasswordBox _key;
        private readonly CheckBox _thinking;
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBlock _raw = SettingsTheme.Small("", SettingsTheme.Faint);   // 接口报错的原话，放在人话下面
        private readonly KeyPageLine _keyPage = new KeyPageLine();
        private readonly TextBlock _currentLine = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 6) };
        private readonly DispatcherTimer _fetchDelay;
        private string _fetchedBase = "";   // 上次抓模型用的地址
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
            _thinking = new CheckBox { Content = "带 thinking 参数（DeepSeek 用，别家报错就关）", VerticalAlignment = VerticalAlignment.Center };
            _effort = SettingsTheme.Choice();
            foreach (var (v, l) in EffortStyles) _effort.Items.Add(new ComboBoxItem { Content = l, Tag = v });
            try { Panuon.WPF.UI.TextBoxHelper.SetWatermark(_base, "如 https://api.deepseek.com"); } catch { }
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
                _keyPage.Show(_base.Text, _model.Text);
                if (_loading) return;
                StopFetching();
                _appliedPreset = ModelPresets.StillPicked(_appliedPreset, _base.Text);
            };
            _model.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, __) => _keyPage.Show(_base.Text, _model.Text)));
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

            // 服务商预设：选了立即把地址、模型、参数和价格填进表单（当前档案已有密钥时自动新建一份，见 ModelPresets.ApplyPreset）
            _preset = SettingsTheme.Choice();
            _preset.ToolTip = "选了会把该服务商的地址、模型、参数和价格填进表单；当前档案已填密钥时会自动新建一份";
            _preset.Items.Add(new ComboBoxItem { Content = "选择预设…", Tag = null });
            foreach (var p in ModelPresets.All) _preset.Items.Add(new ComboBoxItem { Content = p.Name + "　" + p.CostTag, Tag = p });
            _preset.SelectedIndex = 0;
            _preset.SelectionChanged += (_, __) =>
            {
                if (_loading || _preset.SelectedItem is not ComboBoxItem it || it.Tag is not ModelPresets.Preset preset) return;
                ApplySelectedPreset(preset);
            };
            var newBtn = Btn("新建"); newBtn.ToolTip = "新建一份空白档案"; newBtn.Click += (_, __) => NewProfile(null);
            var delBtn = Btn("删除"); delBtn.Click += (_, __) => DeleteProfile();
            var fetchBtn = Btn("抓取模型"); fetchBtn.Click += (_, __) => _ = FetchModels(auto: false);
            var testBtn = Btn("连通测试"); testBtn.Click += (_, __) => _ = Test();
            var saveBtn = Btn("保存档案", primary: true); saveBtn.Click += (_, __) => SaveProfile(makeCurrent: false);
            var useBtn = Btn("保存并设为当前", primary: true); useBtn.Click += (_, __) => SaveProfile(makeCurrent: true);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int row = 0;
            void Row(string label, FrameworkElement editor, string tip = null)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 10, 5), ToolTip = tip };
                editor.Margin = new Thickness(0, 4, 0, 4);
                Grid.SetRow(l, row); Grid.SetRow(editor, row); Grid.SetColumn(editor, 1);
                grid.Children.Add(l); grid.Children.Add(editor);
                row++;
            }
            Row("档案", HStack(_pick, newBtn, delBtn));
            Row("服务商预设", _preset, "选一家，下面会自动填好");
            Row("", _keyPage.Root);
            Row("名称", _name);
            Row("接口地址", _base, "OpenAI 兼容的地址，不带 /chat/completions");
            Row("API 密钥", _key, "留空 = 不改");
            Row("模型", HStack(_model, fetchBtn), "也可以手打");
            Row("", _thinking);
            Row("档位参数", HStack(_effort, Label("思考档位怎么发给这个接口")), "DeepSeek 选「DeepSeek 写法」，Gemini 和多数中转站选「OpenAI 写法」");
            Row("价格/百万token", HStack(Label("命中"), _hit, Label("未命中"), _miss, Label("输出"), _out, _currency), "全填 0 = 不算钱");
            Row("闲时折扣", HStack(_offPeak, Label("非峰时乘这个数；1 = 不打折（DeepSeek 是 0.5）")));

            var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
            panel.Children.Add(_currentLine);
            panel.Children.Add(grid);
            panel.Children.Add(HStack(saveBtn, useBtn, testBtn));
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
                _pick.Items.Add(new ComboBoxItem { Content = p.Name + (p.Name == _models.Current ? "（当前）" : ""), Tag = p.Name });
            string want = select ?? _models.Current;
            _pick.SelectedItem = _pick.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == want) ?? _pick.Items.Cast<ComboBoxItem>().FirstOrDefault();
            _loading = false;
            var cur = _models.CurrentProfile;
            _currentLine.Text = cur == null ? "" : $"现在在用：{cur.Name} · {cur.Model} · {cur.PriceText()}";
            if (_pick.SelectedItem is ComboBoxItem it) LoadProfile((string)it.Tag);
        }

        /// <summary>档案表变了（存、新建、删、改名）：备用线路的下拉跟着重列。</summary>
        public event Action ProfilesChanged;

        /// <summary>他没点「保存档案」就要走，替他存上了（给界面冒一句）。</summary>
        public event Action<string> AutoSaved;

        private void LoadProfile(string name)
        {
            var p = _models.Find(name);
            if (p == null) return;
            // 上一份还在抓模型列表、或者等着自动抓：都作废，结果不能落到这一份上
            StopFetching();
            _appliedPreset = null;
            _confirmed = null;
            _loading = true;
            _preset.SelectedIndex = 0;
            _editing = p.Name;
            _name.Text = p.Name;
            _base.Text = p.BaseUrl;
            _key.Password = "";
            VPetStyle.KeyHint(_key, !string.IsNullOrEmpty(p.ApiKey));
            _model.Items.Clear();
            _model.Text = p.Model;
            _thinking.IsChecked = p.ThinkingParam;
            _effort.SelectedItem = _effort.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (p.EffortStyle ?? "none")) ?? _effort.Items[2];
            _hit.Text = Num(p.PriceHit); _miss.Text = Num(p.PriceMiss); _out.Text = Num(p.PriceOut);
            _currency.SelectedItem = string.Equals(p.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "CNY";
            _offPeak.Text = Num(p.OffPeakFactor);
            _loaded = FormText();
            _loading = false;
            Status("", false);
            if (_models.IsReadOnly) Status(ModelProfiles.ReadOnlyHint, true);
            else if (!string.IsNullOrWhiteSpace(p.BaseUrl) && !string.IsNullOrEmpty(p.ApiKey)) _ = FetchModels(auto: true);
        }

        /// <summary>选中服务商预设：已存密钥就新建，刚填的先留着，没有密钥才直接填表。</summary>
        private void ApplySelectedPreset(ModelPresets.Preset preset)
        {
            StopFetching();
            var applied = ModelPresets.ApplyPreset(preset, _models.Find(_editing), _models.Items.Select(i => i.Name));
            if (applied == null) return;
            if (applied.CreateNew)
            {
                NewProfile(preset);
                _loading = true;
                _preset.SelectedIndex = 0;
                _loading = false;
                return;
            }
            if (_key.Password.Length > 0)
            {
                _preset.SelectedIndex = 0;
                Status("密钥还没存。先核对地址并保存，或清空密钥再选预设", true);
                return;
            }
            var target = applied.Profile;
            _loading = true;
            _name.Text = target.Name;
            _base.Text = target.BaseUrl;
            _key.Password = target.ApiKey ?? "";
            VPetStyle.KeyHint(_key, false);
            _model.Items.Clear();
            _model.Text = target.Model;
            _thinking.IsChecked = target.ThinkingParam;
            _effort.SelectedItem = _effort.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (target.EffortStyle ?? "none")) ?? _effort.Items[2];
            _hit.Text = Num(target.PriceHit); _miss.Text = Num(target.PriceMiss); _out.Text = Num(target.PriceOut);
            _currency.SelectedItem = string.Equals(target.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "CNY";
            _offPeak.Text = Num(target.OffPeakFactor);
            _fetchedBase = "";
            _appliedPreset = preset;
            _preset.SelectedIndex = 0;
            _loading = false;
            Status($"已按「{preset.Name}」填好地址、模型和价格（还没保存）：{preset.Tip}", false);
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
            Status(host.Length == 0 ? "先把接口地址填完整" : $"点「抓取模型」或「连通测试」，才会把密钥发给 {host}", false);
        }

        /// <summary>等着自动抓的、正在抓的都作废（地址动了、换档案、离开这一页）。</summary>
        public void StopFetching()
        {
            _fetchDelay.Stop();
            _fetchCts?.Cancel();
        }

        /// <summary>密钥有了、模型还空着（存着的也算）：这样她说不出话。新手引导往下走之前问一声。</summary>
        public bool NeedsModelName => KeyForRequest().Length > 0 && string.IsNullOrWhiteSpace(_model.Text);

        /// <summary>
        /// 界面上有没存的改动就存掉（新手引导点「下一步」时调：改了地址、测通了却忘了点「保存档案」，不至于白改）。
        /// 返回 null = 没改动；否则是结果，error = 没存成。
        /// </summary>
        public string SaveIfChanged(out bool error)
        {
            error = false;
            if (FormText() == _loaded) return null;
            if (error = !PairKnown()) return $"地址或密钥是新填的，还没试过：点一下「连通测试」，确认密钥是发给 {PrivacyGuard.HostOf(_base.Text.Trim())} 的";
            string name = _name.Text.Trim();
            error = !SaveProfile(makeCurrent: false);
            return error ? "模型档案没存成：" + _status.Text : "模型档案「" + name + "」已保存";
        }

        private string _loaded;   // 刚载入时界面上的样子，用来看他改没改过

        private string FormText() => string.Join("\u0001", _name.Text, _base.Text, _key.Password, _model.Text, _thinking.IsChecked, _effort.SelectedIndex,
            _hit.Text, _miss.Text, _out.Text, _currency.SelectedIndex, _offPeak.Text);

        /// <summary>界面上的值拼成一份档案（密钥留空 = 沿用原来的）。出错返回 null。</summary>
        private ModelProfile FromForm(out string error)
        {
            error = null;
            var p = new ModelProfile
            {
                Name = _name.Text.Trim(), BaseUrl = _base.Text.Trim().TrimEnd('/'), Model = (_model.Text ?? "").Trim(),
                ApiKey = KeyForRequest(),
                ThinkingParam = _thinking.IsChecked == true, Currency = (_currency.SelectedItem as string) ?? "CNY",
                EffortStyle = (_effort.SelectedItem as ComboBoxItem)?.Tag as string ?? "none",
            };
            if (_key.Password.Length > 0 && p.ApiKey.Length == 0) { error = "密钥不能全是空白，留空可沿用原来的"; return null; }
            if (p.Name.Length == 0) { error = "名称不能空"; return null; }
            if (!Uri.TryCreate(p.BaseUrl, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) { error = "接口地址要是 http(s):// 开头的网址"; return null; }
            if (!TryNum(_hit.Text, out double h) || !TryNum(_miss.Text, out double m) || !TryNum(_out.Text, out double o)) { error = "价格要填数字（不算钱就填 0）"; return null; }
            if (!TryNum(_offPeak.Text, out double f) || f <= 0 || f > 1) { error = "闲时折扣填 0–1 之间（1 = 不打折）"; return null; }
            p.PriceHit = h; p.PriceMiss = m; p.PriceOut = o; p.OffPeakFactor = f;
            return p;
        }

        private bool SaveProfile(bool makeCurrent)
        {
            var p = FromForm(out string err);
            if (p == null) { Status(err, true); return false; }
            if (makeCurrent && string.IsNullOrWhiteSpace(p.Model)) { Status("还没选模型", true); return false; }
            var before = _models.Find(_editing);
            try
            {
                _models.SaveChange(LolisChatPlugin.ModelsPath, next =>
                    makeCurrent |= next.ReplaceEntry(before, p, _host.Config.Profile, _models.Current));
                if (p.Name != _editing && _host.Config.BackupProfile == _editing) _host.SetBackup(p.Name);   // 备用线路跟着改名
                // 改的就是正在用的那份：config.json 跟着改，下一轮就生效
                if (makeCurrent) _host.ApplyProfile(p.Name);
                ProfilesChanged?.Invoke();
                Reload(select: p.Name);
                Status(makeCurrent ? "已保存，下一轮对话就用「" + p.Name + "」" : "已保存（还没设为当前）", false);
                _work.Recheck();
                return true;
            }
            catch (Exception ex) { Status("存不进去：" + ex.Message, true); return false; }
        }

        /// <summary>新建一份档案：空白的，或者照某家服务商的预设先填好地址（<see cref="ModelPresets"/>）。</summary>
        private void NewProfile(ModelPresets.Preset preset = null) => _work.Leave(() => AddProfile(preset), only: _unsaved);

        private void AddProfile(ModelPresets.Preset preset)
        {
            string name = null;
            try
            {
                _models.SaveChange(LolisChatPlugin.ModelsPath, next =>
                {
                    name = next.FreeName(preset?.Name ?? "新档案");
                    next.Items.Add(preset != null ? preset.ToProfile(name) : new ModelProfile { Name = name, Currency = "CNY", OffPeakFactor = 1, ThinkingParam = false });
                });
            }
            catch (Exception ex) { Status("存不进去：" + ex.Message, true); return; }
            ProfilesChanged?.Invoke();
            Reload(select: name);
            _appliedPreset = preset;
            Status(preset != null ? $"建好了「{name}」：{preset.Tip}" : "建好了：填好地址和密钥，点「抓取模型」", false);
        }

        private void DeleteProfile()
        {
            if (_editing == null) return;
            if (_models.Items.Count <= 1) { Status("至少留一份", true); return; }
            if (_editing == _models.Current) { Status("正在用的这份不能删，先切到别的", true); return; }
            if (MessageBox.Show(Window.GetWindow(Root), $"删掉档案「{_editing}」？（账本里用它记过的那些，以后按 flash 牌价估算）", "删除档案", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try
            {
                _models.SaveChange(LolisChatPlugin.ModelsPath, next => next.RemoveEntry(_models.Find(_editing), _host.Config.Profile));
                if (_host.Config.BackupProfile == _editing) _host.SetBackup("");
            }
            catch (Exception ex) { Status("存不进去：" + ex.Message, true); return; }
            ProfilesChanged?.Invoke();
            Reload(select: null);
            Status("删了", false);
        }

        // ---------------- 抓模型 / 连通测试 ----------------

        private string KeyForRequest() => _key.Password.Length > 0 ? _key.Password.Trim() : _models.Find(_editing)?.ApiKey ?? "";

        private async Task FetchModels(bool auto)
        {
            string baseUrl = _base.Text.Trim(), key = KeyForRequest(), editing = _editing;
            if (baseUrl.Length == 0 || key.Length == 0) { if (!auto) Status("先填接口地址和密钥", true); return; }
            if (auto && !MayAutoSend()) return;
            _fetchedBase = baseUrl;
            if (!auto) _confirmed = ModelPresets.PairOf(baseUrl, key);
            _fetchCts?.Cancel();
            var cts = _fetchCts = new CancellationTokenSource();
            Status(Fetching, false);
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
                Status(say, bad);
            }
            catch (OperationCanceledException) { if (_status.Text == Fetching && _fetchCts == cts) Status("", false); }   // 地址又动了、走开了：不出声，也别留着「正在抓」
            catch (Exception ex) { if (!cts.IsCancellationRequested) Trouble("抓不到模型列表", ex.Message, "可以手打模型名"); }
        }

        private const string Fetching = "正在抓模型列表…";

        private async Task Test()
        {
            var p = FromForm(out string err);
            if (p == null) { Status(err, true); return; }
            if (string.IsNullOrWhiteSpace(p.Model)) { Status("还没选模型", true); return; }
            if (string.IsNullOrEmpty(p.ApiKey)) { Status("还没填密钥", true); return; }
            _confirmed = ModelPresets.PairOf(p.BaseUrl, p.ApiKey);
            Status("正在测试…", false);
            var (ok, text) = await ModelApi.PingAsync(p, CancellationToken.None);
            if (ok) Status(text + (_models.Find(_editing)?.BaseUrl != p.BaseUrl ? "。这个地址还没保存" : ""), false);
            else Trouble("不通", text, null);
            if (ok && p.Name == _models.Current) _host.Line?.Reset();   // 测通了：下一句直接走主线路
            Log.Write(ok ? "模型档案：连通测试通过" : "模型档案：连通测试失败");
        }

        // ---------------- 小工具 ----------------

        private void Status(string text, bool bad)
        {
            _status.Text = text;
            _status.Foreground = bad ? Brushes.Firebrick : new SolidColorBrush(Color.FromRgb(0x2B, 0xA4, 0x71));
            _raw.Text = "";
        }

        /// <summary>没成：认得出是哪一类就说人话，收到的原样放在下面；认不出来就给原话。</summary>
        private void Trouble(string what, string error, string also)
        {
            string tail = also == null ? "" : $"（{also}）";
            if (ConnectTrouble.Explain(error) is not var (kind, why)) { Status((error.StartsWith(what, StringComparison.Ordinal) ? error : what + "：" + error) + tail, true); return; }
            Status($"{what}：{kind}。{why}{tail}", true);
            _raw.Text = "收到的是：" + error;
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
