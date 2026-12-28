#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 数值飘字：她的体力、饱食、口渴、心情、经验、金钱、好感因为一件事变了，就在心气飘字下面飘出来。只是显示，不改任何数。
    ///   · 摸：VPet 自己会写一行「体力- 心情+」，把那两个数拿来画成我们的，原来那行就不出了。没画成就放它照旧出。
    ///   · 吃、喝、收礼：VPet 改数值的那一小段前后各看一眼，相减就是这一口。不用 VPet 的「吃了」通知来算：
    ///     那是改完以后的事了，生日蛋糕答对了还会在通知里再吃一口，混在一起会算两遍。
    ///   · 点她时 VPet 自带的那几句、选项聊天、旅行时的话：有的带好感和数值，也是前后各看一眼。
    ///   · 收工：收工事件里的累计数。
    /// 自己慢慢掉的、心气带着动的那点心情都不飘。每个补丁各管各的，哪个挂不上就只少哪一处。
    /// </summary>
    internal sealed class ValueFloatModule : ILolisModule
    {
        private static volatile ValueFloatModule? _now;   // 补丁是静态的，只认现在装着的这个
        private LolisChatPlugin _host = null!;

        public string Name => "数值飘字";

        private static readonly VPetPatches.Spec[] Patches =
            { VPetPatches.TouchCost, VPetPatches.TouchLabel, VPetPatches.EatStart, VPetPatches.EatEnd, VPetPatches.LineGift };

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _now = this;
            foreach (var p in Patches) VPetPatches.Apply(p);
            host.Pet.WorkEnded += OnWorkEnded;
            host.Kernel?.Console.Register("飘数值", "飘数值：在她身边飘一份样例（看位置和样式，不改任何数）", _ => host.MW.Dispatcher.Invoke(() =>
                Float(FloatFrom.Eat, new[]
                {
                    new ValueDelta(PetValue.Likability, 2), new ValueDelta(PetValue.Strength, 20), new ValueDelta(PetValue.Food, 40), new ValueDelta(PetValue.Drink, -10),
                    new ValueDelta(PetValue.Feeling, 3), new ValueDelta(PetValue.Exp, 128), new ValueDelta(PetValue.Money, 96),
                }) ? "飘了" : "没飘：设置里关着，或者她现在看不见"));
        }

        public void Dispose()
        {
            _now = null;
            foreach (var p in Patches) VPetPatches.Remove(p);
        }

        /// <summary>要飘就飘。只在界面线程上调。返回这些数归我们管了没有：开着的都画了，或者开关关着、本来就不用画。</summary>
        private bool Float(string from, IReadOnlyList<ValueDelta> items)
        {
            var c = _host.Settings.Bubble.Value;
            if (_host.FeelingPress is { On: true } press)   // 她低落着：心情加上去也留不住，先压回来，这一份不飘
            {
                press.Press();
                items = items.Where(i => i.Kind != PetValue.Feeling || i.Amount < 0).ToList();
            }
            if (!c.FloatValues) return false;
            var wanted = PetValues.Wanted(c, items);
            return wanted.Count == 0 || _host.FloatValues?.Invoke(from, wanted) == true;
        }

        private void FloatSoon(string from, IReadOnlyList<ValueDelta> items)
        {
            if (items.Count == 0 || !_host.Settings.Bubble.Value.FloatValues) return;
            _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                try { Float(from, items); } catch (Exception ex) { Log.Write("数值飘字：没画出来 " + ex.Message); }
            }));
        }

        private void OnWorkEnded(WorkTimer.FinishWorkInfo info)
        {
            if (info.work == null) return;
            double got = WorkLogModule.Gained(info);
            if (got < 1) return;
            Float(FloatFrom.Work, new[] { new ValueDelta(info.work.Type == GraphHelper.Work.WorkType.Work ? PetValue.Money : PetValue.Exp, got) });
        }

        // ---------------- 摸 ----------------

        /// <summary>这条线程上 VPet 正在扣摸她的那份体力：接下来写的那行标签就是「体力- 心情+」。不认字，换了语言、改了措辞都一样。</summary>
        [ThreadStatic] private static bool _touching;

        // Harmony 前缀 / 收尾：Main.ApplyTouchAttributes
        internal static void TouchStart() => _touching = true;
        internal static void TouchEnd() => _touching = false;

        // Harmony 前缀：Main.LabelDisplayShowChangeNumber。返回 false = 原来那行不出，参数名要和 VPet 的一样
        internal static bool TouchShown(double changenum1, double changenum2)
        {
            if (!_touching || _now is not { } me) return true;
            _touching = false;
            try { return !me.Touched(changenum1, changenum2); }
            catch (Exception ex) { Log.Write("数值飘字：摸她的没画出来，照 VPet 原来的样子显示 " + ex.Message); return true; }
        }

        private bool Touched(double tired, double happier)
        {
            var c = _host.Settings.Bubble.Value;
            if (!c.FloatValues) return false;
            if (!c.FloatStrength && !c.FloatFeeling) return true;   // 两样都不要：原来那行也不出
            var items = new[] { new ValueDelta(PetValue.Strength, -tired), new ValueDelta(PetValue.Feeling, happier) };
            // 原来那行也是切到界面线程上等着画完的，这里等的不会更久；等的时候不拿锁
            return _host.MW.Dispatcher.Invoke(() => Float(FloatFrom.Touch, items));
        }

        // ---------------- 吃 ----------------

        /// <summary>这条线程上正在吃的那件、吃之前的数。自动吃在后台线程上，和他喂的互不相干。</summary>
        [ThreadStatic] private static (Food Food, ValueShot Before)? _eating;

        // Harmony 前缀：MainWindow.TakeItem(Food)，这时还没改数值
        internal static void Eat(Food __0) => _eating = Guard("吃之前", me => me.Shot() is { } shot ? (__0, shot) : ((Food, ValueShot)?)null);

        // Harmony 后缀：Food.LoadEatTimeSource。TakeItem 改完全部数值紧接着就调它，后面才是统计和通知；别处也会调，只认正在吃的那件
        internal static void Eaten(Food __instance)
        {
            if (_eating is not { } e || !ReferenceEquals(e.Food, __instance)) return;
            _eating = null;
            Guard<object>("吃完", me => { if (me.Shot() is { } after) me.FloatSoon(FloatFrom.Eat, ValueShot.Diff(e.Before, after)); return null; });
        }

        // ---------------- VPet 自带的那几句 ----------------

        [ThreadStatic] private static ValueShot? _line;

        // Harmony 前缀 / 后缀：GameSave_VPet.EatFood。喂东西不走它，只有带数值的话走
        internal static void LineStart(GameSave_VPet __instance) => _line = Guard("那句话之前", me => ReferenceEquals(__instance, me._host.MW.Core?.Save) ? me.Shot() : null);

        internal static void LineEnd()
        {
            if (_line is not { } before) return;
            _line = null;
            Guard<object>("那句话之后", me => { if (me.Shot() is { } after) me.FloatSoon(FloatFrom.Line, ValueShot.Diff(before, after)); return null; });
        }

        // ----------------

        /// <summary>现在的数；VPet 关着数据计算、数值飘字关着时不看（null）。</summary>
        private ValueShot? Shot()
        {
            if (!_host.Settings.Bubble.Value.FloatValues || _host.MW.Core is not { Controller.EnableFunction: true, Save: { } s }) return null;
            return new ValueShot(new Gauge(s.Strength, s.StoreStrength, s.StrengthMax), new Gauge(s.StrengthFood, s.StoreStrengthFood, s.StrengthMax),
                new Gauge(s.StrengthDrink, s.StoreStrengthDrink, s.StrengthMax), s.Feeling, s.Likability, s is GameSave_VPet v ? v.TotalExpGained() : null);
        }

        /// <summary>补丁里做的事：没装着就不做，出了错也只记一笔，不影响 VPet。</summary>
        private static T? Guard<T>(string when, Func<ValueFloatModule, T?> act)
        {
            try { return _now is { } me ? act(me) : default; }
            catch (Exception ex) { Log.Write($"数值飘字：{when}没看成 {ex.Message}"); return default; }
        }
    }
}
