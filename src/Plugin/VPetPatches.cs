using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using HarmonyLib;
using LolisChat.Core;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 改 VPet 自己行为的 Harmony 补丁，全登记在这里：挂在 VPet 的哪个方法上、给哪个功能用、补丁方法是哪个。
    /// 挂之前按签名找方法；VPet 更新后对不上（方法没了、参数变了、补丁要读的字段改名了），挂不上的那一个功能停用并记日志，别的照常。
    /// 调试命令「补丁」看每个挂上没有。
    ///
    /// 新加一个补丁：在这里加一项 <see cref="Spec"/>、放进 <see cref="All"/>；功能模块启动时 <see cref="Apply"/>，退出时 <see cref="Remove"/>。
    /// 补丁方法写在功能模块里（internal static），里面任何异常都要自己吞掉，绝不影响 VPet 原来的方法。
    /// </summary>
    internal static class VPetPatches
    {
        /// <summary>一个补丁：挂在 Type.Method(Args) 上，前缀、后缀、收尾至少有一个。</summary>
        internal sealed class Spec
        {
            public string Feature { get; init; } = "";
            private Type _type;
            public Type Type { get => _type ??= Find(TypeName); init => _type = value; }
            /// <summary>VPet 主程序里的类型写全名：那个程序集没引用，用的时候从加载了的里面找。</summary>
            public string TypeName { get; init; }
            public string Method { get; init; } = "";
            public Type[] Args { get; init; } = Type.EmptyTypes;
            public MethodInfo Prefix { get; init; }
            public MethodInfo Postfix { get; init; }
            /// <summary>收尾：原来的方法抛了也会来（后缀不会）。</summary>
            public MethodInfo Finalizer { get; init; }

            /// <summary>同一个方法上挂了好几个时，前缀排在最后跑。</summary>
            public bool Last { get; init; }

            public string Describe => $"{Type?.Name ?? TypeName}.{Method}({string.Join(", ", Args.Select(a => a.Name))})";

            private static Type Find(string name)
            {
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    try { if (a.GetType(name, false) is Type t) return t; }
                    catch { }   // 别的 mod 带来的程序集缺依赖时，光问一句有没有也会抛
                return null;
            }

            internal MethodInfo Target() =>
                Type?.GetMethod(Method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, Args, null);
        }

        private const string HarmonyId = "lolischat";
        private static Harmony _harmony;
        private static readonly Dictionary<string, string> _state = new Dictionary<string, string>();

        /// <summary>气泡停留：VPet 开气泡之前问一次这句还说不说；算好停多久以后，是她的话就拉长（还能换成自己的气泡），记下是哪一句画出来了。</summary>
        public static readonly Spec BubbleHold = new Spec
        {
            Feature = "气泡停留",
            Type = typeof(MessageBar),
            Method = nameof(MessageBar.Show),
            Args = new[] { typeof(string), typeof(string), typeof(string), typeof(UIElement) },
            Prefix = typeof(BubbleHoldModule).GetMethod(nameof(BubbleHoldModule.Prefix), BindingFlags.NonPublic | BindingFlags.Static),
            Postfix = typeof(BubbleHoldModule).GetMethod(nameof(BubbleHoldModule.Postfix), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>气泡被顶掉：别的 mod 用流式气泡说话，把她刚开、还没出字的那个换掉了。</summary>
        public static readonly Spec BubbleStream = new Spec
        {
            Feature = "气泡被顶掉",
            Type = typeof(MessageBar),
            Method = nameof(MessageBar.Show),
            Args = new[] { typeof(string), typeof(SayInfoWithStream) },
            Prefix = typeof(BubbleHoldModule).GetMethod(nameof(BubbleHoldModule.StreamPrefix), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>说话的起手：上一句的气泡到点要她收嘴时，先看看是不是下一句已经张嘴了。</summary>
        public static readonly Spec SayMouth = new Spec
        {
            Feature = "说话的起手",
            Type = typeof(MessageBar),
            Method = "EndSayAnimation",
            Prefix = typeof(SayStart).GetMethod(nameof(SayStart.MayClose), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>睡下收活：她真的睡下之前，先把手上的活按「手动停止」收掉。</summary>
        public static readonly Spec WorkSettle = new Spec
        {
            Feature = "睡下收活",
            Type = typeof(Main),
            Method = nameof(Main.DisplaySleep),
            Args = new[] { typeof(bool) },
            Prefix = typeof(WorkSettleModule).GetMethod(nameof(WorkSettleModule.Prefix), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>睡觉前：她真的躺下之前，先揉揉眼睛或者打个哈欠。排在「睡下收活」后面，那边要看她手上有没有活。</summary>
        public static readonly Spec Bedtime = new Spec
        {
            Feature = "睡觉前",
            Type = typeof(Main),
            Method = nameof(Main.DisplaySleep),
            Args = new[] { typeof(bool) },
            Prefix = typeof(BedtimeModule).GetMethod(nameof(BedtimeModule.Prefix), BindingFlags.NonPublic | BindingFlags.Static),
            Last = true,
        };

        /// <summary>样子跟着心气：VPet 算完她现在是开心、平常还是低落以后，换成按心气算的。</summary>
        public static readonly Spec MoodLook = new Spec
        {
            Feature = "样子跟着心气",
            Type = typeof(GameSave_VPet),
            Method = nameof(GameSave_VPet.CalMode),
            Postfix = typeof(MoodLookModule).GetMethod(nameof(MoodLookModule.Postfix), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>自动购买：VPet 每次结算后看缺什么、自己花钱买。没到「才自己买」的线先不让买，留给他喂；她低落、心情压着时不为心情买。</summary>
        public static readonly Spec AutoShop = new Spec
        {
            Feature = "先等他喂，不急着自己买",
            TypeName = "VPet_Simulator.Windows.MainWindow",
            Method = "lowStrength",
            Prefix = typeof(ShopGate).GetMethod(nameof(ShopGate.MayShop), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>买进背包不算喂：商店付完钱时，看是买了就吃还是放进背包。</summary>
        public static readonly Spec ShopBag = new Spec
        {
            Feature = "买进背包不算喂",
            TypeName = "VPet_Simulator.Windows.winBetterBuy",
            Method = "PurchaseItem",
            Args = new[] { typeof(Food), typeof(int), typeof(bool) },
            Postfix = typeof(ShopBag).GetMethod(nameof(Plugin.ShopBag.Bought), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>喂她总有动画：上一回吃到一半被打断，VPet 会漏放下一回的。</summary>
        public static readonly Spec FoodAgain = new Spec
        {
            Feature = "喂她总有动画",
            TypeName = "VPet_Simulator.Windows.MainWindow",
            Method = nameof(IMainWindow.DisplayFoodAnimation),
            Args = new[] { typeof(string), typeof(System.Windows.Media.ImageSource) },
            Prefix = typeof(FoodShow).GetMethod(nameof(FoodShow.Again), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>数值飘字·摸：VPet 扣摸她的体力、加心情的那一段。</summary>
        public static readonly Spec TouchCost = new Spec
        {
            Feature = "数值飘字·摸她",
            Type = typeof(Main),
            Method = nameof(Main.ApplyTouchAttributes),
            Prefix = typeof(ValueFloatModule).GetMethod(nameof(ValueFloatModule.TouchStart), BindingFlags.NonPublic | BindingFlags.Static),
            Finalizer = typeof(ValueFloatModule).GetMethod(nameof(ValueFloatModule.TouchEnd), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>数值飘字·摸：那一段里写的「体力- 心情+」换成我们的；别的字照旧。</summary>
        public static readonly Spec TouchLabel = new Spec
        {
            Feature = "数值飘字·原来那行",
            Type = typeof(Main),
            Method = nameof(Main.LabelDisplayShowChangeNumber),
            Args = new[] { typeof(string), typeof(double), typeof(double), typeof(int) },
            Prefix = typeof(ValueFloatModule).GetMethod(nameof(ValueFloatModule.TouchShown), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>数值飘字·吃：吃一件东西，数值改之前。</summary>
        public static readonly Spec EatStart = new Spec
        {
            Feature = "数值飘字·吃之前",
            TypeName = "VPet_Simulator.Windows.MainWindow",
            Method = nameof(IMainWindow.TakeItem),
            Args = new[] { typeof(Food) },
            Prefix = typeof(ValueFloatModule).GetMethod(nameof(ValueFloatModule.Eat), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>数值飘字·吃：数值刚改完、还没通知别人的时候。</summary>
        public static readonly Spec EatEnd = new Spec
        {
            Feature = "数值飘字·吃完",
            Type = typeof(Food),
            Method = "LoadEatTimeSource",   // 写成 nameof 编不过：Food 的基类在 Panuon.WPF 里，没引用
            Args = new[] { typeof(IMainWindow) },
            Postfix = typeof(ValueFloatModule).GetMethod(nameof(ValueFloatModule.Eaten), BindingFlags.NonPublic | BindingFlags.Static),
        };

        /// <summary>数值飘字·VPet 自带的话：有的点一下带好感、数值。</summary>
        public static readonly Spec LineGift = new Spec
        {
            Feature = "数值飘字·自带的话",
            Type = typeof(GameSave_VPet),
            Method = nameof(GameSave_VPet.EatFood),
            Args = new[] { typeof(IFood) },
            Prefix = typeof(ValueFloatModule).GetMethod(nameof(ValueFloatModule.LineStart), BindingFlags.NonPublic | BindingFlags.Static),
            Postfix = typeof(ValueFloatModule).GetMethod(nameof(ValueFloatModule.LineEnd), BindingFlags.NonPublic | BindingFlags.Static),
        };

        public static IReadOnlyList<Spec> All { get; } =
            new[] { BubbleHold, BubbleStream, SayMouth, WorkSettle, Bedtime, MoodLook, AutoShop, ShopBag, FoodAgain, TouchCost, TouchLabel, EatStart, EatEnd, LineGift };

        /// <summary>挂一个补丁。找不到方法、或者 Harmony 挂不上（签名、字段对不上），返回 false：这个功能先停用，日志里记一笔。</summary>
        public static bool Apply(Spec s)
        {
            var target = s.Target();
            if (target == null) return Fail(s, $"VPet 里找不到 {s.Describe}（多半是 VPet 更新了）");
            if (s.Prefix == null && s.Postfix == null && s.Finalizer == null) return Fail(s, "补丁方法没找到（代码里改了名字？）");
            try
            {
                _harmony ??= new Harmony(HarmonyId);
                _harmony.Patch(target,
                    prefix: s.Prefix != null ? new HarmonyMethod(s.Prefix) { priority = s.Last ? Priority.Last : -1 } : null,
                    postfix: s.Postfix != null ? new HarmonyMethod(s.Postfix) : null,
                    finalizer: s.Finalizer != null ? new HarmonyMethod(s.Finalizer) : null);
                Set(s, "挂上了");
                return true;
            }
            catch (Exception ex) { return Fail(s, $"挂不上 {s.Describe}：{ex.Message}"); }
        }

        /// <summary>这个功能设置里关着，不挂（「补丁」里写明原因）。</summary>
        public static void Skip(Spec s, string why) => Set(s, "没挂：" + why);

        /// <summary>卸掉这个功能的补丁（模块退出时）。</summary>
        public static void Remove(Spec s)
        {
            try
            {
                var target = s.Target();
                if (_harmony != null && target != null)
                    foreach (var patch in new[] { s.Prefix, s.Postfix, s.Finalizer }.Where(p => p != null)) _harmony.Unpatch(target, patch);   // 只卸自己的：同一个方法上可能还有别的功能挂着
                Set(s, "卸掉了");
            }
            catch { /* 退出时卸不掉也没关系 */ }
        }

        /// <summary>每个补丁的情况，外加现在的 VPet 里还找不找得到目标方法（调试命令「补丁」）。</summary>
        public static string Report()
        {
            var lines = new List<string>();
            foreach (var s in All)
            {
                string state;
                lock (_state) state = _state.TryGetValue(s.Feature, out var v) ? v : "还没挂";
                lines.Add($"「{s.Feature}」{state}；{s.Describe} {(s.Target() != null ? "在" : "找不到（VPet 更新了？）")}");
            }
            return string.Join("\n", lines);
        }

        private static void Set(Spec s, string state) { lock (_state) _state[s.Feature] = state; }

        private static bool Fail(Spec s, string why)
        {
            Set(s, "停用：" + why);
            Log.Write($"补丁：「{s.Feature}」{why}，这个功能先停用，别的照常");
            return false;
        }
    }
}
