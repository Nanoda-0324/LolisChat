using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

/// <summary>
/// 设置页：改了没存就换页、搜设置、换一条、关窗口，都问一声；密钥不自动发给说不准的地址。真插件、真界面，窗口开在屏幕外面（规矩本身在 CoreTest 里测，这里看编辑框有没有都接上）。
///   PluginRig panel &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    private static Window _panel;
    private static FrameworkElement _settings;

    private static Task<TResult> Ui<TResult>(Func<TResult> f) => Application.Current.Dispatcher.InvokeAsync(f).Task;
    private static Task Ui(Action f) => Application.Current.Dispatcher.InvokeAsync(f).Task;

    /// <summary>等到界面上是这样，最多等这么久。</summary>
    private static async Task<bool> Soon(Func<bool> ok, double seconds = 8) { for (int i = 0; i < seconds * 40; i++) { if (await Ui(ok)) return true; await Task.Delay(25); } return false; }

    /// <summary>这个元素里面的所有元素（按界面写的顺序）。</summary>
    private static IEnumerable<DependencyObject> Inside(DependencyObject root)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return c;
            foreach (var x in Inside(c)) yield return x;
        }
    }

    private static object Unsaved => Get(_settings, "Unsaved");
    private static bool Asking => (bool)Get(Unsaved, "Asking");
    private static string Question => (string)Get(Unsaved, "Question") + (string)GetOrNull(Unsaved, "Trouble");
    private static string PageNow => (string)Get(_settings, "CurrentPage");
    private static DependencyObject PageBody => (DependencyObject)Get(_settings, "PageContent");

    private static Button Key(string label, DependencyObject under = null) => Inside(under ?? _settings).OfType<Button>().Last(b => b.Content as string == label);
    private static void Press(string label, DependencyObject under = null, bool any = false)
    {
        // any：不管是哪种按钮（分段的那种是 RadioButton、ToggleButton）
        if (any) Click(Pressable(under ?? _settings, label)); else Key(label, under).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    /// <summary>写着 label 的那一行里的输入控件。</summary>
    private static T Beside<T>(string label) where T : FrameworkElement
    {
        foreach (var l in Inside(PageBody).OfType<TextBlock>().Where(t => t.Text == label))
        {
            if (l.Parent is Grid g && g.Children.OfType<T>().FirstOrDefault(x => Grid.GetRow(x) == Grid.GetRow(l)) is T inGrid) return inGrid;
            if (l.Parent is Grid g2 && g2.Children.OfType<Panel>().Where(x => Grid.GetRow(x) == Grid.GetRow(l)).SelectMany(x => Inside(x)).OfType<T>().FirstOrDefault() is T nested) return nested;
            if (l.Parent is Panel p && p.Children.OfType<T>().FirstOrDefault(x => x != (object)l) is T inPanel) return inPanel;
        }
        throw new InvalidOperationException($"「{PageNow}」页上没找到「{label}」");
    }

    private static TextBox Holding(string text) => Inside(PageBody).OfType<TextBox>().First(t => t.Text.Contains(text));

    private static void GoPage(string page) => Call(_settings, "Open", page);

    /// <summary>打开主面板的「设置」（真的那个窗口，放在屏幕外面，不抢焦点）。</summary>
    private static Task OpenPanel(object mod) => Ui(() =>
    {
        var type = T("LolisChat.Plugin.MainPanel");
        _panel = (Window)Activator.CreateInstance(type, Any, null, new[] { mod, false }, null);
        _panel.WindowStartupLocation = WindowStartupLocation.Manual;
        _panel.Left = _panel.Top = -6000;
        _panel.ShowActivated = _panel.ShowInTaskbar = false;
        _panel.Show();
        Call(_panel, "Select", "设置");
        _settings = (FrameworkElement)Call(_panel, "ViewOf", "设置");
        Call(_settings, "ForPreview", false, true);   // 「细调」都展开，折着的编辑框也搭出来
    });

    private static async Task Panel(object mod)
    {
        void Ok(bool ok, string what) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what); if (!ok) _wrong++; }
        string File_(string name) => System.IO.File.ReadAllText((string)T("LolisChat.Plugin.LolisChatPlugin").GetMethod("DataFile", Any).Invoke(null, new object[] { name }));
        await OpenPanel(mod);

        // ---- 人设：换页、搜索 ----
        await Ui(() => { GoPage("她"); Holding("你叫小测").Text += "\n改了一句"; GoPage("陪伴"); });
        Ok(await Ui(() => Asking && PageNow == "她" && Question == "「人设」有修改还没有保存。"), "人设改了没存就换页：停下来问");
        await Ui(() => Press("留在这里"));
        Ok(await Ui(() => !Asking && PageNow == "她" && Holding("改了一句") != null), "留在这里：还在原来那页，字还在");
        await Ui(() => { ((TextBox)GetField(_settings, "_search")).Text = "预算"; });
        await Task.Delay(600);
        Ok(await Ui(() => Asking && Holding("改了一句") != null), "没存就搜设置：先问");
        await Ui(() => Press("留在这里"));
        await Task.Delay(600);
        Ok(await Ui(() => !Asking && ((TextBox)GetField(_settings, "_search")).Text == "" && Holding("改了一句") != null), "…留在这里：搜索框退空，过一会儿也不再搜");
        await Ui(() => { GoPage("陪伴"); Press("保存", (DependencyObject)Bar()); });
        Ok(await Ui(() => !Asking && PageNow == "陪伴") && File_("persona.txt").Contains("改了一句"), "点保存：真的写进文件，再换页");

        // ---- 关窗口 ----
        await Ui(() => { GoPage("她"); Holding("改了一句").Text = "你叫小测。整个换掉"; Call(_panel, "Select", "聊天"); });
        Ok(await Ui(() => !Asking), "切到「聊天」栏：不问，字还在那边");
        await Ui(() => _panel.Close());
        Ok(await Ui(() => _panel.IsVisible && Asking && (string)GetField(_panel, "_tab") == "设置"), "在「聊天」栏关窗口：不关，切到「设置」问");
        await Ui(() => Press("不要了"));
        await Task.Delay(200);
        Ok(await Ui(() => !_panel.IsVisible) && File_("persona.txt").Contains("改了一句"), "不要了：关掉，文件没动");
        await OpenPanel(mod);
        await Ui(() => _panel.Close());
        Ok(await Ui(() => !_panel.IsVisible), "都存着：直接关");
        await OpenPanel(mod);

        // ---- 旧版本放回框里 ----
        await Ui(() => { GoPage("她"); Holding("改了一句").Text += "\n又一句"; });
        await Ui(() => Press("放回框里", Around(Holding("又一句"))));
        Ok(await Ui(() => Asking && Holding("又一句") != null), "框里有没存的，放回旧版本：先问");
        await Ui(() => Press("不要了"));
        Ok(await Ui(() => !Asking && Holding("你叫小测").Text.EndsWith("说话短一点。")), "…不要了：旧的那版放进框里");
        await Ui(() => Press("还原", Around(Holding("你叫小测"))));

        // ---- 记忆 ----
        await Ui(() =>
        {
            GoPage("记忆与记录");
            var list = Inside(PageBody).OfType<ListBox>().First();
            list.SelectedIndex = 0;
            Beside<TextBox>("摘要").Text = "爱吃面条";
            Press("新建");
        });
        Ok(await Ui(() => Asking && Beside<TextBox>("摘要").Text == "爱吃面条" && Question == "「记忆」有修改还没有保存。"), "记忆改了没存就新建：先问");
        await Ui(() => Press("留在这里"));
        await Ui(() => { Inside(PageBody).OfType<TextBox>().First(t => (t.ToolTip as string)?.StartsWith("按字搜") == true).Text = "找不到的字"; });
        Ok(await Ui(() => Asking), "…没存就搜字：先问");
        await Ui(() => Press("留在这里"));
        Ok(await Ui(() => Inside(PageBody).OfType<TextBox>().First(t => (t.ToolTip as string)?.StartsWith("按字搜") == true).Text == "" && Beside<TextBox>("摘要").Text == "爱吃面条"
            && Inside(PageBody).OfType<ListBox>().First().Items.Count == 1), "…留在这里：搜的字退掉，列表和右边都没动");
        await Ui(() => { Press("新建"); Press("保存", (DependencyObject)Bar()); });
        Ok(await Ui(() => !Asking && Beside<TextBox>("摘要").Text == "") && File_("memory.json").Contains("爱吃面条"), "…保存：存上了，再给一张空的");
        await Ui(() => { Inside(PageBody).OfType<ListBox>().First().SelectedIndex = 0; });
        Ok(await Ui(() => !Asking && Beside<TextBox>("摘要").Text == "爱吃面条"), "空的没写东西：换一条不问");

        // ---- 斜杠指令 ----
        await Ui(() => { GoPage("能力与安全"); Press("新建指令"); });
        Ok(await Ui(() => { Press("新建指令"); return !Asking; }), "刚打开、没动过的指令：再新建不问");
        await Ui(() => { Beside<TextBox>("说明").Text = "我的"; Inside(PageBody).OfType<Button>().First(b => b.Content as string == "改").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); });
        Ok(await Ui(() => Asking && Beside<TextBox>("说明").Text == "我的"), "指令没存就去改另一条：先问");
        await Ui(() => Press("保存", (DependencyObject)Bar()));
        Ok(await Ui(() => Asking && Question.Contains("名字") && Beside<TextBox>("说明").Text == "我的"), "…还没起名字存不成：留在这条，说明原因");
        await Ui(() => Press("不要了"));
        Ok(await Ui(() => !Asking && Beside<TextBox>("说明").Text != "我的"), "…不要了：换成另一条");

        // ---- 模型档案 ----
        TakeDid();
        await Ui(() => { GoPage("连接与花费"); Beside<TextBox>("价格/百万token").Text = "一块钱"; GoPage("陪伴"); });
        Ok(await Ui(() => Asking && PageNow == "连接与花费" && Question.Contains("价格须填写数字")), "模型档案存不成：不悄悄丢，问，带着原因");
        await Ui(() => { Beside<TextBox>("价格/百万token").Text = "2"; Press("保存", (DependencyObject)Bar()); });
        Ok(await Ui(() => !Asking && PageNow == "陪伴") && File_("models.json").Contains("\"priceHit\": 2"), "…改好了点保存：存上，换页");
        await Ui(() => { GoPage("连接与花费"); Beside<TextBox>("价格/百万token").Text = "3"; GoPage("陪伴"); });
        Ok(await Ui(() => !Asking && PageNow == "陪伴") && File_("models.json").Contains("\"priceHit\": 3"), "模型档案能存就替他存，不打扰");

        await Ui(() => GoPage("连接与花费"));
        await Task.Delay(1500);
        TakeDid();
        await Ui(() => { Beside<PasswordBox>("API 密钥").Password = "sk-another"; });
        await Task.Delay(1500);
        Ok(TakeDid() == "", "刚填的密钥、没动过的旧地址：不自动发");
        await Ui(() => Press("抓取模型", Beside<ComboBox>("模型").Parent));
        await Task.Delay(500);
        Ok(TakeDid() == "抓模型 Bearer sk-another", "…点了「抓取模型」才发");
        await Ui(() => { Beside<PasswordBox>("API 密钥").Password = ""; Beside<TextBox>("接口地址").Text = "http://127.0.0.1:1/v1"; });
        await Task.Delay(1500);
        Ok(TakeDid() == "", "换了地址：存着的密钥不自动发");
        await Ui(() => GoPage("陪伴"));
        Ok(await Ui(() => Asking && PageNow == "连接与花费") && !File_("models.json").Contains("127.0.0.1:1/"), "…换了地址没试过就走：不悄悄存，先问");
        await Ui(() => Press("保存", (DependencyObject)Bar()));
        Ok(await Ui(() => !Asking && PageNow == "陪伴") && File_("models.json").Contains("127.0.0.1:1/"), "…他自己点了保存：存");
        await Ui(() => GoPage("连接与花费"));
        await Ui(() => { Beside<TextBox>("接口地址").Text = "不是网址"; GoPage("陪伴"); });
        await Ui(() => Press("不要了"));
        Ok(await Ui(() => PageNow == "陪伴"), "模型档案也能不要了");
        await PanelHours(mod, Ok, File_);
        await PanelEasy(mod, Ok, File_);
        await Ui(() => _panel.Close());
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("设置页有不对的");
    }

    private static object GetField(object o, string name) => o.GetType().GetField(name, Any).GetValue(o);
    private static void SetField(object o, string name, object value) => o.GetType().GetField(name, Any).SetValue(o, value);

    /// <summary>「保存 / 不要了 / 留在这里」那一条。</summary>
    private static object Bar() => Inside(_settings).OfType<StackPanel>().First(p => p.Children.OfType<Button>().Any(b => b.Content as string == "留在这里"));

    /// <summary>编辑框所在的那一块（框、按钮、旧版本）。</summary>
    private static DependencyObject Around(FrameworkElement box) => box.Parent;
}
