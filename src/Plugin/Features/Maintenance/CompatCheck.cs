using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 兼容检查（调试命令「兼容检查」，诊断报告里也有一行）：LolisChat 用到的 VPet 接口还在不在。
    /// VPet 更新以后（比如旅行 DLC 跟着的那次本体更新）先跑它：只用反射看有没有，不调用任何东西。
    /// 少了的那一项对应的功能会出错，照着清单修、重新编译。
    /// </summary>
    internal static class CompatCheck
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>一项要查的：显示名、查法。</summary>
        private static IEnumerable<(string what, Func<bool> ok)> Items(LolisChatPlugin host)
        {
            var main = typeof(VPet_Simulator.Core.Main);
            var mw = host.MW.GetType();
            var save = host.MW.Core?.Save?.GetType();
            bool Member(Type t, string name) => t != null && t.GetMember(name, Any).Length > 0;
            bool Enum(Type t, params string[] names) => t != null && t.IsEnum && names.All(n => System.Enum.GetNames(t).Contains(n));
            bool Method(Type t, string name, int args) => t != null && t.GetMethods(Any).Any(m => m.Name == name && m.GetParameters().Length == args);

            yield return ("Main.WorkingState（Nomal / Work / Sleep / Travel）", () => Enum(typeof(VPet_Simulator.Core.Main.WorkingState), "Nomal", "Work", "Sleep", "Travel"));
            yield return ("GraphHelper.Work.WorkType（Work / Study / Play）", () => Enum(typeof(VPet_Simulator.Core.GraphHelper.Work.WorkType), "Work", "Study", "Play"));
            foreach (var m in new[] { "State", "NowWork", "MainGrid", "DisplayType", "TravelName", "TravelItem", "RoomName", "DisplayTravel" })
                yield return ("Main." + m, () => Member(main, m));
            yield return ("Main.DisplaySleep(bool)（睡下收活的补丁）", () => Method(main, "DisplaySleep", 1));
            yield return ("Main.DisplayToNomal()", () => Method(main, "DisplayToNomal", 0));
            foreach (var m in new[] { "PetGrid", "PetGrid2", "DisplayBLoopingForce", "GraphDisplayHandler" })
                yield return ("Main." + m + "（坐着聊天、举牌子这些姿势）", () => Member(main, m));
            yield return ("GameCore.TouchEvent、TouchArea（伸手等你回应：点她那一下不再算摸头）", () => Member(typeof(VPet_Simulator.Core.GameCore), "TouchEvent") && Method(typeof(VPet_Simulator.Core.TouchArea), "Touch", 1));
            yield return ("Main 的坐、躺、睡三种动画类型", () => Enum(typeof(VPet_Simulator.Core.GraphInfo.GraphType), "StateONE", "StateTWO", "Sleep", "Say", "Default", "Idel"));
            yield return ("MainWindow.SavesLoad(1 个参数)（存档自检换档）", () => Method(mw, "SavesLoad", 1));
            yield return ("MainWindow.Set.SaveTimes（存档自检）", () => mw.GetProperty("Set", Any)?.GetValue(host.MW)?.GetType().GetProperty("SaveTimes", Any) is PropertyInfo p && p.CanRead && p.CanWrite);
            foreach (var m in new[] { "Core", "TalkBoxCurr", "TalkAPI", "Photos" })
                yield return ("MainWindow." + m, () => Member(mw, m));
            yield return ("MainWindow.OnModInfo / Plugins（认搭配 mod）", () => Member(mw, "OnModInfo") && Member(mw, "Plugins"));
            var bar = typeof(VPet_Simulator.Core.ToolBar);
            yield return ("ToolBar.gdPanel / pFeeling / tFeeling / EventMenuPanelShow（状态面板里的心气条）", () => Member(bar, "gdPanel") && Member(bar, "pFeeling") && Member(bar, "tFeeling") && Member(bar, "EventMenuPanelShow"));
            yield return ("存档统计 GetInt / SetInt（连点摸摸也算次数）", () => VPetStats.Available(host.MW));
            foreach (var m in new[] { "Level", "Money", "Exp", "Strength", "StrengthMax", "StrengthFood", "StrengthDrink", "StoreStrength", "StoreStrengthFood", "StoreStrengthDrink", "Feeling", "FeelingMax", "Likability", "LikabilityMax", "Mode" })
                yield return ("存档." + m, () => Member(save, m));
            var schedule = typeof(VPet_Simulator.Windows.Interface.ScheduleTask);
            foreach (var m in new[] { "PackageWork", "PackageStudy", "IsOn", "AutoRenew" })
                yield return ("日程表." + m + "（自己去工作、学习要套餐）", () => Member(schedule, m));
            yield return ("效果.IsScheduleOn（她自己开的活照套餐抽成）", () => Member(typeof(VPet_Simulator.Windows.Interface.Buff), "IsScheduleOn") && Member(mw, "Buff") && Member(mw, "ScheduleTask"));
            if (VPetTravel.Missing(host.MW) is { } gone)
                yield return ("旅行 DLC 的接口" + (gone.Count == 0 ? "" : "（少了 " + string.Join("、", gone) + "）"), () => gone.Count == 0);
            yield return ("存档.TotalExpGained()（数值飘字的经验）", () => Method(save, "TotalExpGained", 0));
            yield return ("存档.FeelingChange(1 个参数)（心气和心情挂钩）", () => Method(save, "FeelingChange", 1));
        }

        /// <summary>完整清单（调试命令用）。</summary>
        public static string Report(LolisChatPlugin host)
        {
            var lines = new List<string> { Versions(host), "补丁：", VPetPatches.Report() };
            var items = Items(host).ToList();
            var missing = new List<string>();
            lines.Add($"接口（{items.Count} 项）：");
            foreach (var (what, ok) in items)
            {
                bool has;
                try { has = ok(); } catch { has = false; }
                lines.Add((has ? "　在　　" : "　找不到 ") + what);
                if (!has) missing.Add(what);
            }
            lines.Add(missing.Count == 0 ? "都在。" : $"有 {missing.Count} 项找不到：对应的功能会出错，照着改、拿新的 VPet 重新编译。");
            if (host.Kernel?.Partners is LolisChat.Kernel.World.PartnerSet partners)
                lines.Add("搭配 mod：" + partners.Summary());
            return string.Join("\n", lines);
        }

        /// <summary>一行摘要（诊断报告用）。</summary>
        public static string Summary(LolisChatPlugin host)
        {
            var missing = new List<string>();
            int n = 0;
            foreach (var (what, ok) in Items(host))
            {
                n++;
                bool has;
                try { has = ok(); } catch { has = false; }
                if (!has) missing.Add(what);
            }
            return missing.Count == 0 ? $"VPet 接口：{n} 项都在" : $"VPet 接口：{n} 项里找不到 {missing.Count} 项（{string.Join("、", missing)}）";
        }

        /// <summary>VPet 的版本，和 mod 自己 info.lps 里声明的 gamever 比一比。</summary>
        public static string Versions(LolisChatPlugin host)
        {
            string vpet = VPetVersion(host);
            int? now = VPetBuild(host) ?? GameVersion.Number(vpet);
            if (ModGameVer() is not int made) return "VPet " + vpet;
            string text = $"VPet {vpet}；mod 声明适配 {GameVersion.Text(made)}（mod/info.lps 的 gamever {made}）";
            if (now is int a && a > made) text += $"——VPet 更新过：下面都在的话，把 gamever 改成 {a}";
            else if (now is int b && b < made) text += "——这台 VPet 比 mod 适配的旧，有的功能可能用不了";
            return text;
        }

        /// <summary>VPet 的版本字（MainWindow 上叫 Version 的属性，或者 verison / version 字段）。</summary>
        public static string VPetVersion(LolisChatPlugin host)
        {
            try
            {
                object mw = host.MW;
                var t = mw.GetType();
                if (t.GetProperty("Version", Any)?.GetValue(mw) is object v && v.ToString() is string vs && vs.Length > 0) return vs;
                if (VPetBuild(host) is int n) return GameVersion.Text(n);
            }
            catch { }
            return "（读不到）";
        }

        private static int? VPetBuild(LolisChatPlugin host)
        {
            try
            {
                object mw = host.MW;
                foreach (var name in new[] { "verison", "version", "Verison" })
                    if (mw.GetType().GetField(name, Any)?.GetValue(mw) is int n) return n;
            }
            catch { }
            return null;
        }

        /// <summary>mod 文件夹里 info.lps 写的 gamever（dll 在它的 plugin\ 下面）。</summary>
        private static int? ModGameVer()
        {
            try
            {
                string plugin = Path.GetDirectoryName(typeof(CompatCheck).Assembly.Location);
                string info = Path.Combine(Path.GetDirectoryName(plugin) ?? "", "info.lps");
                var m = Regex.Match(File.Exists(info) ? File.ReadAllText(info) : "", @"gamever#(\d+)");
                return m.Success ? int.Parse(m.Groups[1].Value) : null;
            }
            catch { return null; }
        }
    }
}
