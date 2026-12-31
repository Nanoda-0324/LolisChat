#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 「分时段设置」卡片：一份档案一行，能开关、挪先后、新建、删。一行里面见 <see cref="HoursProfileRow"/>。
    /// 改动写进「hours.profiles」，和别的设置一样能撤销。存一次页面会刷新一次：还在的行只换上新的字，不重搭，免得他填完一格按 Tab，下一格的光标没了。
    /// </summary>
    internal sealed class HoursEditor
    {
        public const string Card = "分时段设置";
        private const string Section = "hours", Key = "profiles";

        private readonly SettingsView _v;
        private readonly StackPanel _root = new StackPanel(), _list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        private readonly Dictionary<string, HoursProfileRow> _rows = new Dictionary<string, HoursProfileRow>(StringComparer.Ordinal);
        private readonly TextBlock _now = SettingsTheme.Small("", SettingsTheme.Darken(SettingsTheme.BlueGray, 0.8));
        private readonly Button _add = SettingsTheme.Button("新建档案");

        public FrameworkElement Root => _root;

        public HoursEditor(SettingsView v)
        {
            _v = v;
            _add.Click += (_, _) =>
            {
                var one = Now.Fresh();
                HoursProfileRow.Open(one.Id);   // 新建的直接展开，接着填
                Save("新建「" + one.Name + "」", all => all.Add(one));
            };
            _now.Margin = new Thickness(0, 0, 0, 8);
            foreach (var x in new FrameworkElement[]
            {
                _now, HoursTable.Heading("档案"), SettingsTheme.Small("多个档案的时段重叠时，以排列在前的档案为准。可通过右侧箭头调整顺序。", SettingsTheme.Faint),
                _list, new WrapPanel { Margin = new Thickness(0, 8, 0, 4), Children = { _add } },
            }) _root.Children.Add(x);
            v.AlsoReset(SettingsPages.Connection, Card, v.Source(Section), () => (Now.Changed(), new Dictionary<string, JsonNode> { [Key] = null! }));
            foreach (string section in new[] { Section, "companion", "selfcare", "needs", "paint", "research", "quests" }) v.Watch(section, Draw);
            Draw();
        }

        private HoursSettings Now => _v.Host.Settings.Hours.Value;

        private void Draw()
        {
            var all = Now.Profiles;
            foreach (string id in _rows.Keys.Where(id => Now.Find(id) == null).ToList()) _rows.Remove(id);
            foreach (var p in all.Where(p => !_rows.ContainsKey(p.Id))) _rows[p.Id] = new HoursProfileRow(_v, p.Id, () => Now.Find(p.Id), Save);
            var order = all.Select(p => (UIElement)_rows[p.Id].Root).ToList();
            if (!_list.Children.Cast<UIElement>().SequenceEqual(order))
            {
                _list.Children.Clear();
                foreach (var x in order) _list.Children.Add(x);
            }
            var hours = _v.Host.Kernel?.Hours.ForDisplay();
            for (int i = 0; i < all.Count; i++) _rows[all[i].Id].Show(all[i], first: i == 0, last: i == all.Count - 1, behind: hours?.Behind(all[i].Id));
            _add.IsEnabled = all.Count < HoursSettings.MostProfiles;
            string? status = Blocked(_v.Host) ?? (hours?.Status() is { } s ? "当前：" + s : null);
            _now.Text = status ?? "";
            _now.Visibility = status == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Save(string what, Action<List<HourProfile>> change)
        {
            if (Blocked(_v.Host) is not { } why) { _v.Write(Section, what, Changed(Now, change)); return; }
            _v.Toast(why, undo: false, error: true);
            Draw();
        }

        /// <summary>手改写错了、读不懂：手上的是预设的两份，存回去会盖掉他写的，先不存，这是给他看的一句为什么。读得懂是 null。</summary>
        public static string? Blocked(LolisChatPlugin host) => host.Settings.Hours.Section.Unread(Key) ? "档案内容有误，请先修正 settings.json 的 hours 节" : null;

        /// <summary>在一份抄的上面改，返回要写回「hours」节的东西。</summary>
        public static Dictionary<string, JsonNode> Changed(HoursSettings now, Action<List<HourProfile>> change)
        {
            var all = now.Profiles.Select(p => p.Copy()).ToList();
            change(all);
            return new Dictionary<string, JsonNode> { [Key] = JsonSerializer.SerializeToNode(all, KernelJson.Settings)! };
        }
    }

    /// <summary>「安静时段」那份自带档案的开关：概览的快捷、菜单栏的快捷设置拨的都是它。</summary>
    internal static class QuietSwitch
    {
        public const string Name = "安静时段", Section = "hours";

        private static HourProfile? Of(LolisChatPlugin host) => host.Settings.Hours.Value.Find(HourProfile.QuietId);

        public static bool On(LolisChatPlugin host) => host.Settings.Hours.Value.Enabled && Of(host)?.Enabled == true;

        public static string When(LolisChatPlugin host) => Of(host)?.When() ?? "";

        /// <summary>用不上时一句为什么；用得上是 null。</summary>
        public static string? Moot(LolisChatPlugin host) => (host.Setbacks() & Setback.Passive) != 0 ? "「被动应答」模式下她不会主动搭话，无需设置" : null;

        /// <summary>拨成开 / 关，要写回「hours」节的东西。总开关关着时打开它，总开关跟着开。</summary>
        public static Dictionary<string, JsonNode> To(LolisChatPlugin host, bool on)
        {
            var now = host.Settings.Hours.Value;
            if (HoursEditor.Blocked(host) is { } why) throw new FormatException(why);
            var values = HoursEditor.Changed(now, all => all.First(p => p.Id == HourProfile.QuietId).Enabled = on);
            if (on && !now.Enabled) values["enabled"] = JsonValue.Create(true);
            return values;
        }
    }
}
