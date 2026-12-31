using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 菜单「快捷设置 → 聊天窗口」：桌宠式、Agent 式、关闭换来换去，她身上摆的、VPet 设置窗口里选着的都要对。
/// VPet 的主窗口开不起来，设置窗口用替身：照它的 CGPType_Checked、RemoveTalkBox、LoadTalkDIY 写的；名字另外拿真的 VPet 对一遍。
/// </summary>
internal static partial class Program
{
    /// <summary>VPet 自带的选项对话的替身：插件只认类名。</summary>
    private sealed class TalkSelect : UserControl { }

    private sealed class PretendSetting
    {
        internal readonly RadioButton RBCGPTUseLB = new RadioButton(), RBCGPTClose = new RadioButton(), RBCGPTDIY = new RadioButton();
        internal readonly ComboBox cbChatAPISelect = new ComboBox();
        private readonly StackPanel _group = new StackPanel();
        private readonly List<ITalkAPI> _apis;
        private readonly Panel _body;
        private UIElement _box;
        public int Index;
        public string Saved = "";

        public PretendSetting(List<ITalkAPI> apis, Panel body, int index)
        {
            (_apis, _body, Index) = (apis, body, index);
            foreach (var api in apis) cbChatAPISelect.Items.Add(api.APIName);
            cbChatAPISelect.SelectedIndex = index;
            foreach (var r in new[] { RBCGPTUseLB, RBCGPTClose, RBCGPTDIY }) { _group.Children.Add(r); r.Checked += (_, _) => Changed(); }
            cbChatAPISelect.SelectionChanged += (_, _) => { Index = cbChatAPISelect.SelectedIndex; if (RBCGPTDIY.IsChecked == true) Load(); };
        }

        private void Changed()
        {
            Saved = RBCGPTUseLB.IsChecked == true ? "LB" : RBCGPTDIY.IsChecked == true ? "DIY" : "OFF";
            if (Saved == "DIY") Load();
            else if (Saved == "OFF") Remove();
            else { Remove(); _box = new TalkSelect(); _body.Children.Add(_box); }
        }

        private void Remove()
        {
            if (_box != null) { _body.Children.Remove(_box); _box = null; }
            if (Index != -1) _body.Children.Remove(_apis[Index].This);
        }

        private void Load() { Remove(); if (Index != -1) _body.Children.Add(_apis[Index].This); }
    }

    /// <summary>别的聊天 mod。</summary>
    private sealed class RivalTalk : ITalkAPI
    {
        public UIElement This { get; } = new Border();
        public string APIName => "虚构的聊天";
        public void Setting() { }
    }

    private static async Task TalkWindows(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        var mw = ((MainPlugin)mod).MW;
        MenuItem Quick() => _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().First(m => m.Header as string == "快捷设置");
        MenuItem Root() => Quick().Items.OfType<MenuItem>().First(m => ((string)m.Header).StartsWith("聊天窗口"));
        void Unfold() => Quick().RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
        string Look() => Root().Header + "：" + string.Join("、", Root().Items.OfType<MenuItem>().Select(m => (m.IsChecked ? "✓" : "") + m.Header));
        void Click(string name) { var m = Root().Items.OfType<MenuItem>().First(x => (string)x.Header == name); m.IsChecked = !m.IsChecked; m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }
        object ours = Get(mod, "TalkBox");
        string Body() => string.Join("、", _main.ToolBar.MainGrid.Children.Cast<object>().Where(c => c == ours || c is TalkSelect or Border { Tag: "别的" }).Select(c => c == ours ? "我们的" : c is TalkSelect ? "原版的" : "别的"));

        // 字都放得下：装上 VPet 的主题（每项定宽），把弹出来的那一栏排一遍，量每项的字
        await Ui(() => Dress(Application.Current.Resources));
        string Cut(string column) => string.Join("、", Column(column).Select(x => x.Room + 0.5 < x.Text ? $"{x.Name}（要 {x.Text:0}，只有 {x.Room:0}）" : null).Where(x => x != null));
        List<(string Name, double Text, double Room, double Width)> Column(string column)
        {
            var root = _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().First(m => m.Header as string == column);
            root.ApplyTemplate();
            root.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            var all = new List<(string, double, double, double)>();
            foreach (var top in root.Items.OfType<MenuItem>().Where(m => m.HasItems && m.Visibility == Visibility.Visible).Prepend(root))
            {
                if (top != root) top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
                top.ApplyTemplate();
                var sheet = Inside<System.Windows.Controls.Primitives.Popup>(top).First().Child as FrameworkElement;
                sheet.Measure(new Size(2000, 2000)); sheet.Arrange(new Rect(sheet.DesiredSize)); sheet.UpdateLayout();
                foreach (var m in top.Items.OfType<MenuItem>().Where(m => m.Header is string && m.Visibility == Visibility.Visible))
                {
                    var words = new TextBlock { Text = (string)m.Header, FontSize = m.FontSize, FontFamily = m.FontFamily };
                    words.Measure(new Size(9999, 9999));
                    var place = Inside<ContentPresenter>(m).First(c => c.Content == m.Header);
                    all.Add(((string)m.Header, words.DesiredSize.Width, ((FrameworkElement)place.Parent ?? (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(place)).ActualWidth - (m.IsChecked ? 24 : 0) - (m.HasItems ? 29 : 0), m.ActualWidth));
                }
            }
            return all;
        }
        static IEnumerable<T> Inside<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
                if (c is T hit) yield return hit;
                foreach (var x in Inside<T>(c)) yield return x;
            }
        }
        foreach (string column in new[] { "快捷设置", "小功能", "快捷指令", "LolisChat" }) Ok(await Ui(() => Cut(column)) == "", $"菜单「{column}」：每项的字都放得下", await Ui(() => Cut(column)));
        double usual = await Ui(() => Column("快捷设置")[0].Width);
        object proactive = Get(mod, "ProactiveConfig"); var talk = proactive.GetType().GetProperty("Talk"); object both = talk.GetValue(proactive);
        talk.SetValue(proactive, Enum.Parse(talk.PropertyType, "Asked"));
        var marked = await Ui(() => Column("快捷设置"));
        Ok(marked.Any(x => x.Name == "陪写代码 · 部分暂停") && await Ui(() => Cut("快捷设置")) == "" && marked[1].Width > usual, "「被动应答」：标着「部分暂停」的也放得下，这一栏跟着变宽", await Ui(() => Cut("快捷设置")) + "；" + marked[1].Width);
        talk.SetValue(proactive, both);
        Ok(await Ui(() => Column("快捷设置")[1].Width) == usual, "…拨回来，还是原来那么宽", usual.ToString());

        await Ui(Unfold);
        Ok(await Ui(Look) == "聊天窗口：桌宠式、Agent 式、✓关闭", "聊天窗口：她身上什么都没摆，选着的是「关闭」", await Ui(Look));
        await Ui(() => Click("桌宠式"));
        Ok(await Ui(() => Look() + Body()) == "聊天窗口 · 切换失败：桌宠式、Agent 式、✓关闭", "找不到 VPet 的设置窗口：说没换成，选着的不变", await Ui(() => Look() + Body()));

        PretendSetting set = null;
        await Ui(() =>
        {
            var other = new RivalTalk();
            ((Border)other.This).Tag = "别的";
            mw.TalkAPI.Insert(0, other);
            FakeWindow.Of(mw).winSetting = set = new PretendSetting(mw.TalkAPI, _main.ToolBar.MainGrid, 0);
        });
        foreach (var (name, box, saved) in new[] { ("桌宠式", "原版的", "LB"), ("Agent 式", "我们的", "DIY"), ("桌宠式", "原版的", "LB"), ("关闭", "", "OFF"), ("Agent 式", "我们的", "DIY"), ("关闭", "", "OFF") })
        {
            await Ui(() => Click(name));
            string look = await Ui(Look), on = await Ui(Body);
            Ok(look.StartsWith("聊天窗口：") && look.Contains("✓" + name) && look.Count(c => c == '✓') == 1 && on == box && set.Saved == saved, $"换成「{name}」：她身上只有{(box == "" ? "空的" : box)}，VPet 的设置跟着变", look + "；" + on + "；" + set.Saved);
        }
        // 原来用着别的聊天 mod：不能留下两个
        await Ui(() => { set.cbChatAPISelect.SelectedIndex = 0; set.RBCGPTDIY.IsChecked = true; Unfold(); });
        Ok(await Ui(() => Look() + "；" + Body()) == "聊天窗口：桌宠式、Agent 式、关闭；别的", "用着别的聊天 mod：三个都不勾", await Ui(() => Look() + "；" + Body()));
        await Ui(() => Click("Agent 式"));
        Ok(await Ui(Body) == "我们的" && set.Index == 1, "…点「Agent 式」：换成我们的，那个收走了", await Ui(Body) + "；" + set.Index);
        await Ui(() => Click("Agent 式"));
        Ok(await Ui(() => Look() + "；" + Body()) == "聊天窗口：桌宠式、✓Agent 式、关闭；我们的", "再点一下已经选着的：还是它", await Ui(() => Look() + "；" + Body()));
        await Ui(() => { Click("关闭"); FakeWindow.Of(mw).winSetting = null; mw.TalkAPI.RemoveAt(0); });

        // 名字拿真的 VPet 对一遍：只读名字，不把它装进来（它用的 .NET 比台架新）
        string exe = Path.Combine(typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VPetDir").Value, "VPet-Simulator.Windows.dll");
        using var pe = new PEReader(File.OpenRead(exe));
        var names = pe.GetMetadataReader();
        HashSet<string> Has(string type)
        {
            var t = names.TypeDefinitions.Select(names.GetTypeDefinition).Where(t => names.GetString(t.Name) == type).ToList();
            return t.SelectMany(x => x.GetFields().Select(f => names.GetString(names.GetFieldDefinition(f).Name)).Concat(x.GetProperties().Select(q => names.GetString(names.GetPropertyDefinition(q).Name)))).Append(t.Count > 0 ? type : "").ToHashSet();
        }
        var real = new HashSet<string>(Has("MainWindow").Concat(Has("winGameSetting")).Concat(Has("TalkSelect")));
        string missing = string.Join("、", new[] { "winSetting", "RBCGPTUseLB", "RBCGPTDIY", "RBCGPTClose", "cbChatAPISelect", "TalkSelect" }.Where(n => !real.Contains(n)));
        Ok(missing == "", "这台电脑上的 VPet 里，这几个名字都在", "少了 " + missing);
    }
}
