using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HarmonyLib;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 数值飘字：真的 VPet 主控件放在屏幕外面，摸她、喂她、收工、委托，看她头边画出来的是什么、VPet 原来那行还出不出。算法、排位置在 CoreTest 里测。
///   PluginRig floats &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
///   设 LOLIS_RIG_SHOTS=文件夹：顺手把几种样子存成 PNG（浅色、深色桌面各一张）
/// </summary>
internal static partial class Program
{
    /// <summary>开着数据计算的控制器。</summary>
    public class Counting : DispatchProxy
    {
        protected override object Invoke(MethodInfo m, object[] args) => m.Name == "get_EnableFunction" ? true : Quiet.Default(m.ReturnType);
    }

    /// <summary>插件起来之前：存档换成真的那种（有总经验、等级），数据计算开着。</summary>
    private static void ReadyFloats(IMainWindow w)
    {
        w.Core.Save = new GameSave_VPet("小测") { Likability = 50 };
        w.Core.Controller = DispatchProxy.Create<IController, Counting>();
        FakeWindow.Of(w).Give(nameof(IMainWindow.GameSavesData), new GameSave_v2("小测"));   // 吃东西要看上次什么时候吃过
    }

    /// <summary>装着的 VPet 里，吃东西那个方法还在不在、改完数值是不是紧接着调 LoadEatTimeSource、后面才是通知。只读元数据，不装进来。</summary>
    private static string RealEat()
    {
        string dir = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VPetDir").Value;
        using var pe = new PEReader(File.OpenRead(Path.Combine(dir, "VPet-Simulator.Windows.dll")));
        var md = pe.GetMetadataReader();
        var win = md.TypeDefinitions.Select(md.GetTypeDefinition).First(t => md.GetString(t.Name) == "MainWindow" && md.GetString(t.Namespace) == "VPet_Simulator.Windows");
        var take = win.GetMethods().Select(md.GetMethodDefinition).First(m => md.GetString(m.Name) == "TakeItem");
        byte[] il = pe.GetMethodBody(take.RelativeVirtualAddress).GetILBytes();
        var calls = new List<string>();
        for (int i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] is not (0x28 or 0x6F)) continue;   // call、callvirt
            int token = BitConverter.ToInt32(il, i + 1);
            if (token >> 24 != 0x0A || (token & 0xFFFFFF) > md.MemberReferences.Count) continue;
            string name = md.GetString(md.GetMemberReference((MemberReferenceHandle)System.Reflection.Metadata.Ecma335.MetadataTokens.Handle(token)).Name);
            if (name is "LoadEatTimeSource" or "Invoke" or "set_Likability" or "StrengthChange" or "FeelingChange") calls.Add(name);
        }
        return string.Join(" ", calls);
    }

    private static readonly List<(double Tired, double Happier)> _costs = new List<(double, double)>();
    private static void OnCost(double changenum1, double changenum2) { lock (_costs) _costs.Add((changenum1, changenum2)); }

    private static async Task Floats(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        var mw = ((MainPlugin)mod).MW;
        var save = (GameSave_VPet)mw.Core.Save;
        object show = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ShowModule");
        object layer = GetField(show, "_layer"), blocks = GetField(layer, "_blocks"), pet = Get(mod, "Pet"), cfg = Get(Get(Get(mod, "Settings"), "Bubble"), "Value");
        void Set(string name, bool on) => cfg.GetType().GetProperty(name).SetValue(cfg, on);
        string Texts(object e) => e switch
        {
            TextBlock t => t.Text,
            StackPanel s when s.Children.Count > 0 && s.Children[0] is StackPanel => string.Join(" ", s.Children.Cast<object>().Select(Texts)),
            StackPanel s => string.Concat(s.Children.Cast<object>().Select(Texts)),
            _ => "",
        };
        // 画出来的每一块：行和行之间「／」，块和块之间「｜」
        Task<string> Seen() => Ui(() => string.Join("｜", ((System.Collections.IEnumerable)GetField(blocks, "_views")).Cast<object>()
            .Select(v => string.Join("／", ((StackPanel)GetField(v, "Box")).Children.Cast<object>().Select(Texts)))));
        var label = (UIElement)GetField(_main, "LabelDisplay");
        var words = (TextBlock)GetField(_main, "LabelDisplayText");
        Task<string> Old() => Ui(() => label.Visibility == Visibility.Visible && label.Opacity > 0 ? words.Text : "");
        async Task Fresh()
        {
            await Ui(() => { Call(blocks, "Clear"); label.Visibility = Visibility.Collapsed; });
            save.Strength = 100; save.StrengthFood = 50; save.StrengthDrink = 50; save.Feeling = 60; save.Likability = 50;
            save.StoreStrength = save.StoreStrengthFood = save.StoreStrengthDrink = 0;
        }
        Task Touch() => Task.Run(() => _main.ApplyTouchAttributes());   // VPet 也是在后台线程上扣的
        var eat = new VPet_Simulator.Windows.MainWindow(mw);

        Ok(RealEat() is var il && System.Text.RegularExpressions.Regex.IsMatch(il, @"StrengthChange .*FeelingChange .*set_Likability LoadEatTimeSource( Invoke)*$"), "装着的 VPet：吃东西时改完数值就调 LoadEatTimeSource，后面才通知", il);

        await Fresh(); await Touch();
        Ok(await Seen() == "体力 −2 心情 +1" && await Old() == "", "摸一下：飘我们的，VPet 原来那行不出", await Seen() + "；原来那行：" + await Old());
        await Ui(() => Call(layer, "ClickPet", "摸摸头")); await Ui(() => { });
        for (int i = 0; i < 4; i++) await Touch();
        Ok(await Seen() == "♥ 摸摸头／体力 −10 心情 +5", "连着摸：心气在上、数值在下，在一块里往上加", await Seen());
        await Task.Delay(2600);
        Ok(await Seen() == "", "停手以后收得干干净净", await Seen());

        await Fresh(); await Ui(() => _main.State = VPet_Simulator.Core.Main.WorkingState.Sleep); await Task.Run(() => _main.DisplayTouchHead());
        Ok((await Seen()).EndsWith("体力 −2 心情 +1") && _main.DisplayType.Type != GraphInfo.GraphType.Touch_Head, "她睡着时摸她：数值照扣照飘，人不起来", await Seen() + "；" + _main.DisplayType);
        await Ui(() => _main.State = VPet_Simulator.Core.Main.WorkingState.Nomal);

        // 几条线程同时扣，VPet 自己算的「扣了多少」就会互相串：和它报的比，不和 10、5 比
        new Harmony("lolischat.rig.floats").Patch(typeof(Main).GetMethod("LabelDisplayShowChangeNumber"), new HarmonyMethod(typeof(Program).GetMethod(nameof(OnCost), Any)) { priority = Priority.First });
        await Fresh(); await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Touch()));
        Ok(_costs.Count == 5 && await Seen() == $"体力 −{_costs.Sum(c => c.Tired):0} 心情 +{_costs.Sum(c => c.Happier):0}", "几条线程一起来：不丢不重", $"{await Seen()}；VPet 报的：{string.Join("、", _costs)}");

        await Fresh(); await Task.Run(() => _main.LabelDisplayShowChangeNumber("想吃东西了 {0:0}", 3));
        Ok(await Old() == "想吃东西了 3" && await Seen() == "", "VPet 用那个标签写的别的话：照旧出", await Old() + "；" + await Seen());

        await Fresh(); Set("FloatValues", false); await Touch();
        Ok((await Old()).Contains('2') && await Seen() == "", "关了数值飘字：VPet 原来那行回来", await Old() + "；" + await Seen());
        Set("FloatValues", true); Set("FloatStrength", false); Set("FloatFeeling", false);
        await Fresh(); await Touch();
        Ok(await Old() == "" && await Seen() == "", "体力、心情两个小开关都关：两行都没有", await Old() + "；" + await Seen());
        Set("FloatFeeling", true); await Touch();
        Ok(await Seen() == "心情 +1", "只留心情：只飘心情", await Seen());
        Set("FloatStrength", true);

        await Fresh(); var busy = Ui(() => Thread.Sleep(700)); var late = Touch();
        Ok(await Task.WhenAny(late, Task.Delay(8000)) == late && await Seen() == "体力 −2 心情 +1", "界面正忙着：等它忙完照样画，不卡死", await Seen());
        await busy;
        await Fresh(); var window = await Ui(() => Application.Current.MainWindow);
        await Ui(window.Hide); await Touch();
        Ok((await Old()).Contains('2') && await Seen() == "", "她的窗口藏着、画不出来：放 VPet 原来那行", await Old() + "；" + await Seen());
        await Ui(window.Show);

        Food Rice(string name = "虚构饭") => new Food { Name = name, Type = Food.FoodType.Meal, StrengthFood = 40, StrengthDrink = -10, Feeling = 3, Likability = 1 };
        await Fresh(); await Task.Run(() => eat.TakeItem(Rice()));
        Ok(await Wait("饱食") == "♥ 好感 +1／饱食 +40 口渴 −10／心情 +3", "吃一口：存着慢慢消化的那半也算进去", await Seen());
        await Fresh(); eat.Told = f => { if (f.Name == "虚构蛋糕") { save.Strength -= 7; eat.TakeItem(Rice("奖励")); } };
        await Task.Run(() => eat.TakeItem(new Food { Name = "虚构蛋糕", Type = Food.FoodType.Snack, StrengthFood = 6 }));
        eat.Told = null;
        Ok(await Wait("饱食 +46") == "♥ 好感 +1／饱食 +46 口渴 −10／心情 +3", "吃的通知里又吃一口（生日蛋糕答对了）：各算各的，等着时掉的体力不算", await Seen());
        await Fresh(); var both = Rice();
        await Ui(() => both.LoadEatTimeSource(mw));
        await Task.Delay(100);
        Ok(await Seen() == "", "商店刷列表也会叫到那一步：没在吃就不飘", await Seen());

        await Fresh(); save.StrengthFood = 95; await Task.Run(() => eat.TakeItem(Rice()));
        Ok((await Wait("饱食")).Contains($"饱食 +{save.StrengthMax - 95:0} "), "快饱了：只飘装得下的", await Seen());
        await Fresh(); save.Likability = save.LikabilityMax;
        await Task.Run(() => eat.TakeItem(Rice())); await Wait("饱食");
        Ok(!(await Seen()).Contains("好感"), "好感满了：不飘好感", await Seen());

        // 官方不许 mod 直接改属性：我们自己的奖励只给心气，VPet 的数一个都不动
        string Stats() => FormattableString.Invariant($"{save.Money}/{save.Exp}/{save.Likability}/{save.Feeling}/{save.Strength}/{save.StrengthFood}/{save.StrengthDrink}/{save.Health}");
        object journal = Get(Get(mod, "Kernel"), "Journal"), pat = Activator.CreateInstance(T("LolisChat.Features.Bond.Quest"));
        void Prize(string kind, object reward) => Call(journal, "Add", kind, "虚构", Call(reward, "ToData", (object)null), null);
        await Fresh(); string stats = Stats();
        Prize("bond.quest.done", T("LolisChat.Features.Bond.QuestBook").GetMethod("DoneReward").Invoke(null, new[] { pat }));
        Ok((await Wait("委托")).StartsWith("♥ 委托完成 · 心气 +") && !(await Seen()).Contains("好感") && Stats() == stats, "委托完成：只加心气，好感、心情都不动", await Seen() + "；" + stats + " → " + Stats());
        await Fresh(); stats = Stats();
        Prize("bond.milestone", T("LolisChat.Features.Bond.Milestones").GetProperty("Prize").GetValue(null));
        Ok((await Wait("里程碑")).StartsWith("♥ 里程碑 · 心气 +") && Stats() == stats, "到了里程碑：也只加心气", await Seen() + "；" + stats + " → " + Stats());

        await Fresh(); await Task.Run(() => save.EatFood(new Food { Name = "一句话", Likability = 1, Feeling = 2 }));
        Ok(await Wait("好感") == "♥ 好感 +1／心情 +2", "点她时自带的那句话带好感、心情：也飘", await Seen());

        async Task<string> Finish(GraphHelper.Work.WorkType type, double count, WorkTimer.FinishWorkInfo.StopReason why)
        {
            await Fresh();
            var work = new GraphHelper.Work { Type = type, Name = "虚构活", FinishBonus = 0.2 };
            await Ui(() => ((Action<WorkTimer.FinishWorkInfo>)GetField(pet, "_end"))(new WorkTimer.FinishWorkInfo(work, count, why)));
            return await Seen();
        }
        Ok(await Finish(GraphHelper.Work.WorkType.Work, 100, WorkTimer.FinishWorkInfo.StopReason.TimeFinish) == "金钱 +120", "干完活：挣的连完成奖励一起飘", await Seen());
        Ok(await Finish(GraphHelper.Work.WorkType.Study, 100, WorkTimer.FinishWorkInfo.StopReason.MenualStop) == "经验 +100", "学到一半停下：没给的那份奖励不算", await Seen());
        Ok(await Finish(GraphHelper.Work.WorkType.Study, 0.3, WorkTimer.FinishWorkInfo.StopReason.MenualStop) == "", "刚开始就停：不飘", await Seen());

        // 自理程度：VPet 七成就想自己买，先不让，等他来喂；他一直没管才让买
        FakeWindow.Of(((MainPlugin)mod).MW).Give("Set", AutoShopping.On());
        await Fresh(); save.StrengthFood = 55; save.StrengthDrink = 90; save.Feeling = save.FeelingMax * 0.8;
        for (int i = 0; i < 5; i++) eat.lowStrength();
        Ok(eat.Bought == 0 && (await Command(mod, "吃喝")).Contains("饿，想找他"), "饱腹 55%：不自己买，想找他", $"买了 {eat.Bought} 次；" + await Command(mod, "吃喝"));
        save.StrengthFood = 35; eat.lowStrength();
        Ok(eat.Bought == 1, "掉到 35% 他还没管：自己买", $"买了 {eat.Bought} 次");
        save.StrengthFood = 90; save.Feeling = save.FeelingMax * 0.4; eat.lowStrength();
        Ok(eat.Bought == 1, "心情四成：不自己买礼物", $"买了 {eat.Bought} 次");
        void Tier(double shop, double gift) { object n = Get(Get(Get(mod, "Settings"), "Needs"), "Value"); n.GetType().GetProperty("ShopBelow").SetValue(n, shop); n.GetType().GetProperty("GiftBelow").SetValue(n, gift); }
        Tier(0.7, 0.5); eat.lowStrength();
        Ok(eat.Bought == 2, "「全靠自己」：和 VPet 自己的规矩一样，一缺就买", $"买了 {eat.Bought} 次");
        Tier(0.4, 0.35); eat.Bought = 0;

        // 低落时：心情压在三成，VPet 不许因为心情低一直自己买礼物
        await Fresh(); double max = save.FeelingMax;
        Heartbroken(mod, true); await Ui(() => { });
        Ok(save.Feeling == max * 0.3, "伤了心：心情马上压到三成", $"{save.Feeling}/{max}");
        await Fresh(); save.Feeling = 30; save.StrengthFood = save.StrengthDrink = 90; await Task.Run(() => eat.TakeItem(new Food { Name = "虚构礼物", Type = Food.FoodType.Gift, Feeling = 40, Likability = 1 }));
        Ok(await Wait("好感") == "♥ 好感 +1" && save.Feeling == max * 0.3, "低落时送她东西：心情涨不上去，也不飘「心情 +」；好感照加", await Seen() + $"；{save.Feeling}");
        for (int i = 0; i < 20; i++) eat.lowStrength();
        Ok(eat.Bought == 0, "低落时：VPet 不会因为心情低一直自己买礼物", $"买了 {eat.Bought} 次");
        save.StrengthFood = 20; eat.lowStrength();
        Ok(eat.Bought == 1, "…饿了照样自己买吃的", $"买了 {eat.Bought} 次");
        void Spend() => ((Action)GetField(_main, "FunctionSpendHandle"))?.Invoke();
        double Taken() => (double)Get(Get(mod, "FeelingPress"), "Taken");
        double owed = Taken();
        save.Feeling = 4; Spend();
        Ok(save.Feeling == 30 && Taken() == owed - 26, "心情掉得太低：从压掉的里拿一点，托在 VPet 掉好感的线（25）上面", $"{save.Feeling}；账 {owed} → {Taken()}");
        save.Feeling = max; Spend();
        for (int i = 0; i < 9; i++) { save.Feeling = 1; Spend(); }
        Ok(save.Feeling == 1 && Taken() == 0, "…压掉的都垫完了：不再托，随 VPet 自己的规矩掉", $"{save.Feeling}；账 {Taken()}");
        save.Feeling = max; Spend();
        foreach (string how in new[] { "摸摸头", "抱抱", "击掌" }) Call(Get(mod, "Morale"), "Petted", Get(mod, "Now"), Get(Get(mod, "ProactiveConfig"), "Morale"), how);
        await Task.Delay(100);
        Ok(save.Feeling >= max * 0.5, "哄好了：心情回到一半", $"{save.Feeling}/{max}");
        save.Feeling = 20; save.StrengthFood = 90; eat.lowStrength();
        Ok(eat.Bought == 2, "…心情掉到线下又能自己买礼物", $"买了 {eat.Bought} 次");

        await Shots(layer, blocks, Fresh, eat, save);
        await Fresh();
        string log = ReadShared(Directory.GetFiles(_root, "log.txt", SearchOption.AllDirectories).First());
        Ok(!log.Contains("没画出来") && !log.Contains("没看成") && !log.Contains("画不出来"), "日志里没有报错", string.Join("\n", log.Split('\n').Where(l => l.Contains("没画出来") || l.Contains("没看成") || l.Contains("画不出来"))));
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("数值飘字有不对的");

        // 画出来的字里有它了，再把现在画着的拿回来；八秒没有就原样交回去
        async Task<string> Wait(string text) { for (int i = 0; i < 160; i++) { string s = await Seen(); if (s.Contains(text)) return s; await Task.Delay(50); } return await Seen(); }
    }

    /// <summary>几种样子各存一张图：左边浅色桌面，右边深色桌面。</summary>
    private static async Task Shots(object layer, object blocks, Func<Task> fresh, VPet_Simulator.Windows.MainWindow eat, GameSave_VPet save)
    {
        string dir = Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        // 她平时的大小，后面垫一张真的立绘
        string vpet = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VPetDir").Value;
        string standing = Directory.EnumerateFiles(Path.Combine(vpet, "mod", "0000_core", "pet", "vup", "Default", "Nomal"), "*.png", SearchOption.AllDirectories).OrderBy(f => f).First();
        await Ui(() => { var win = Application.Current.MainWindow; win.Width = win.Height = 250; });
        await Task.Delay(300);
        async Task Shot(string name)
        {
            await Task.Delay(400);
            await Ui(() =>
            {
                var win = Application.Current.MainWindow;
                var canvas = (Canvas)GetField(layer, "_canvas");
                double w = canvas.ActualWidth, h = canvas.ActualHeight;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                    foreach (int side in new[] { 0, 1 })
                    {
                        dc.PushTransform(new TranslateTransform(side * w, 0));
                        dc.DrawRectangle(new SolidColorBrush(side == 0 ? Color.FromRgb(0xF7, 0xDF, 0xE2) : Color.FromRgb(0x30, 0x38, 0x4A)), null, new Rect(0, 0, w, h));
                        dc.DrawImage(new BitmapImage(new Uri(standing)), new Rect((w - win.ActualWidth) / 2, (h - win.ActualHeight) / 2, win.ActualWidth, win.ActualHeight));
                        dc.DrawRectangle(new VisualBrush(canvas) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) }, null, new Rect(0, 0, w, h));
                        dc.Pop();
                    }
                var bmp = new RenderTargetBitmap((int)(w * 2), (int)h, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(visual);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
                using var file = File.Create(Path.Combine(dir, name + ".png"));
                png.Save(file);
            });
        }
        await fresh();
        for (int i = 0; i < 3; i++) { await Ui(() => Call(layer, "ClickPet", "摸摸头")); await Task.Run(() => _main.ApplyTouchAttributes()); }
        await Ui(() => Call(layer, "Pet", "摸摸头", 2));
        await Shot("摸头");
        await fresh(); save.Strength = 60;
        await Task.Run(() => eat.TakeItem(new Food { Name = "虚构大餐", Strength = 20, StrengthFood = 40, StrengthDrink = -10, Feeling = 3, Likability = 1, Exp = 30 }));
        await Ui(() => { Call(layer, "Morale", "心愿成真", 15.0); Call(layer, "Morale", "委托完成", 5.0); Call(layer, "Morale", "被晾着", -12.0); });
        await Shot("吃到心愿单上的");
        // 她靠着屏幕右边：能用的宽度换成窄的
        object room = blocks.GetType().GetField("_room", Any).GetValue(blocks);
        await fresh();
        await Ui(() => { var c = (Canvas)GetField(layer, "_canvas"); blocks.GetType().GetField("_room", Any).SetValue(blocks, (Func<(double, double)>)(() => (4.0, c.ActualWidth - 260))); });
        for (int i = 0; i < 2; i++) { await Ui(() => Call(layer, "ClickPet", "摸摸头")); await Task.Run(() => _main.ApplyTouchAttributes()); }
        await Task.Run(() => eat.TakeItem(new Food { Name = "虚构大餐", Strength = 20, StrengthFood = 40, StrengthDrink = -10, Feeling = 3, Likability = 1, Exp = 30 }));
        await Shot("靠着屏幕右边");
        await Ui(() => blocks.GetType().GetField("_room", Any).SetValue(blocks, room));
    }
}

namespace VPet_Simulator.Windows
{
    /// <summary>假的 VPet 主窗口：只有吃东西那一个方法，改数值的次序照着真的来（补丁按全名找它）。</summary>
    public class MainWindow
    {
        private readonly IMainWindow _w;
        /// <summary>VPet 吃完以后的通知。</summary>
        public Action<Food> Told;
        public MainWindow(IMainWindow w) { _w = w; }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void TakeItem(Food item)
        {
            var s = _w.Core.Save;
            s.Exp += item.Exp;
            s.StrengthChange(item.Strength / 2); s.StoreStrength += item.Strength / 2;
            s.StrengthChangeFood(item.StrengthFood / 2); s.StoreStrengthFood += item.StrengthFood / 2;
            s.StrengthChangeDrink(item.StrengthDrink / 2); s.StoreStrengthDrink += item.StrengthDrink / 2;
            s.FeelingChange(item.Feeling);
            s.Likability += item.Likability;
            item.LoadEatTimeSource(_w);
            Told?.Invoke(item);
        }

        /// <summary>自己买了几回东西。</summary>
        public int Bought;

        /// <summary>VPet 每次结算以后看缺什么、自己买：饱腹、口渴低于七成，或者心情低于一半（真的那个还要看开关和钱）。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void lowStrength()
        {
            var s = _w.Core.Save;
            if (s.StrengthFood < s.StrengthMax * 0.7 || s.StrengthDrink < s.StrengthMax * 0.7 || s.Feeling < s.FeelingMax * 0.5) Bought++;
        }
    }
}
