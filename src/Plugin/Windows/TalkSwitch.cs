#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>她身上摆哪一种聊天窗口。</summary>
    internal enum TalkWindow { Pet, Agent, Off }

    /// <summary>
    /// 换桌面上的聊天窗口：桌宠式（VPet 自带，挑一句现成的话）、Agent 式（我们的输入框）、关闭。
    /// 就是替他拨 VPet 设置窗口「聊天设置」里那三个选项：存设置、摘下旧的、摆上新的都归 VPet 自己做，设置窗口里显示的也不会对不上。
    /// 那几个控件没有公开，按名字找；VPet 改了名字就换不成，别的不受影响。都在界面线程上调。
    /// </summary>
    internal static class TalkSwitch
    {
        /// <summary>VPet 设置窗口（<see cref="SettingWindow"/>）里的名字：三个单选键、挑聊天 mod 的下拉框。</summary>
        public const string SettingWindow = "winSetting", PetRadio = "RBCGPTUseLB", AgentRadio = "RBCGPTDIY", OffRadio = "RBCGPTClose", ModCombo = "cbChatAPISelect";
        /// <summary>VPet 自带的选项对话是哪个类。</summary>
        public const string PetBox = "TalkSelect";

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static readonly IReadOnlyList<(TalkWindow Kind, string Label, string Hint)> All = new[]
        {
            (TalkWindow.Pet, "桌宠式", "VPet 自带的，挑一句现成的话跟她说"),
            (TalkWindow.Agent, "Agent 式", "LolisChat 的输入框，打字跟她聊"),
            (TalkWindow.Off, "关闭", "她身上不显示聊天窗口，主面板里仍然可以聊天"),
        };

        /// <summary>现在摆着哪种；是别的聊天 mod 的、VPet 还没装好，返回 null。</summary>
        public static TalkWindow? Now(LolisChatPlugin host) => host.Talking() switch
        {
            TalkMode.Ours => TalkWindow.Agent,
            TalkMode.Original => host.MW.Main.ToolBar.MainGrid.Children.Cast<object>().Any(c => c.GetType().Name == PetBox) ? TalkWindow.Pet : TalkWindow.Off,
            _ => null,
        };

        /// <summary>调试命令「聊天窗口」：看现在是哪种，后面跟名字就换。</summary>
        public static void Attach(LolisChatPlugin host) => host.Kernel?.Console.Register("聊天窗口", "聊天窗口 [桌宠式|Agent 式|关闭]：看她身上摆着哪种，或者换一种", args => host.MW.Dispatcher.Invoke(() =>
        {
            string name = string.Concat(args);
            if (name.Length > 0)
            {
                var hit = All.Where(x => string.Equals(x.Label.Replace(" ", ""), name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hit.Count == 0) return "没有「" + name + "」：" + string.Join("、", All.Select(x => x.Label));
                To(host, hit[0].Kind);
            }
            return Now(host) is { } now ? Name(now) : "别的聊天 mod 的，或者 VPet 还没装好";
        }));

        /// <summary>换过去；换不成就抛出来说为什么。</summary>
        public static void To(LolisChatPlugin host, TalkWindow to)
        {
            if (Now(host) == to) return;
            object window = host.MW.GetType().GetProperty(SettingWindow, Any)?.GetValue(host.MW) ?? throw new InvalidOperationException("没找到 VPet 的设置窗口");
            T Part<T>(string name) where T : class => window.GetType().GetField(name, Any)?.GetValue(window) as T ?? throw new InvalidOperationException("VPet 的设置窗口里没有 " + name);
            var off = Part<RadioButton>(OffRadio);
            var pet = Part<RadioButton>(PetRadio);
            var agent = Part<RadioButton>(AgentRadio);
            var previous = pet.IsChecked == true ? pet : agent.IsChecked == true ? agent : off;
            var mods = Part<ComboBox>(ModCombo);
            int oldIndex = mods.SelectedIndex;
            int ours = host.MW.TalkAPI.FindIndex(api => api is LolisTalkBox);
            if (to == TalkWindow.Agent)
            {
                if (ours < 0 || ours >= mods.Items.Count) throw new InvalidOperationException("VPet 的聊天接口里没有 LolisChat");
                var api = host.MW.TalkAPI[ours];
                object item = mods.Items[ours];
                if (item is ComboBoxItem row) item = row.Content;
                if (!ReferenceEquals(item, api) && !Equals(item, api.APIName)) throw new InvalidOperationException("聊天接口和下拉框对不上");
            }

            try
            {
                // VPet 摘旧窗口时看当前选项，先关再改下拉框。恢复时也一样。
                Pick(off);
                if (to == TalkWindow.Agent) mods.SelectedIndex = ours;
                if (to != TalkWindow.Off) Pick(to == TalkWindow.Agent ? agent : pet);
                if (Now(host) != to) throw new InvalidOperationException("拨过去了，窗口没有跟着换");
            }
            catch
            {
                try
                {
                    if (off.IsChecked != true) Pick(off);
                    mods.SelectedIndex = oldIndex;
                    if (previous != off) Pick(previous);
                }
                catch (Exception ex) { Log.Write("聊天窗口：没能恢复原选项 " + ex.Message); }
                throw;
            }
            Log.Write("聊天窗口 → " + Name(to));
        }

        public static string Name(TalkWindow kind) => All.First(x => x.Kind == kind).Label;

        /// <summary>VPet 听的是「选上了」：已经选着的，先松开再选。</summary>
        private static void Pick(RadioButton radio)
        {
            if (radio.IsChecked == true) radio.IsChecked = false;
            radio.IsChecked = true;
        }
    }
}
