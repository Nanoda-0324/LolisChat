using System;
using System.Collections.Generic;
using System.Windows;
using LolisChat.Core;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她的气泡多停一会儿。
    ///
    /// VPet 的气泡字打完后只停「标点数×2 秒 + 4 秒」，一句四十来字的话十秒就淡出，他一转头就漏了。
    /// 这里在 MessageBar.Show 后面挂个 Harmony 后缀（登记在 <see cref="VPetPatches.BubbleHold"/>）：是 LolisChat 刚说的那句（Say 时记下文字），就把剩余时间拉到
    /// bubble.json 的 holdSeconds；VPet 原生的随机台词不动。鼠标放在气泡上本来就不消失，这点不变。
    ///
    /// ownBubble 开着（并且表现模块挂上了 OwnBubble）：她的话改到我们自己的气泡里（头顶，不挡她），
    /// VPet 的气泡藏起来但照常走完——说话动作什么时候收、别的 mod 听到的 OnSay 都不受影响。
    /// </summary>
    internal sealed class BubbleHoldModule : ILolisModule
    {
        private static readonly object Sync = new object();
        private static readonly List<(string text, DateTime at, bool hold)> Pending = new List<(string, DateTime, bool)>();
        // 最近 LolisChat 自己让她说的话（不被气泡消耗掉），用来分出哪些是 VPet 自己冒的
        private static readonly List<(string text, DateTime at)> Recent = new List<(string, DateTime)>();

        /// <summary>表现模块挂：她的一句话（文字、带的图、要停多少秒）交给自己的气泡；返回弹没弹（全屏时不弹）。UI 线程上调。</summary>
        internal static Func<string, UIElement, double, bool> OwnBubble;
        /// <summary>同上：自己的气泡里，这句的字还在打（true）、打完了（false）；没在显示这句是 null。</summary>
        internal static Func<string, bool?> OwnTyping;
        /// <summary>同上：自己的气泡开着。</summary>
        internal static Func<bool> OwnOpen;
        private static Func<BubbleConfig> _cfg;
        private LolisChatPlugin _host;

        public string Name => "气泡停留";

        /// <summary>补丁挂上了：VPet 每开一个气泡都会经过这里。</summary>
        internal static bool On => _cfg != null;

        /// <summary>LolisChat 要说这句了（任意线程）。几秒内 VPet 把它显示出来时就按设置停留。hold = false：过程提示，不加长。</summary>
        internal static void Mark(string text, bool hold = true)
        {
            if (_cfg == null || string.IsNullOrWhiteSpace(text)) return;
            lock (Sync)
            {
                Pending.RemoveAll(p => (DateTime.Now - p.at).TotalMinutes > 2);
                Pending.Add((text.Trim(), DateTime.Now, hold));
                if (Pending.Count > 10) Pending.RemoveAt(0);
                Recent.RemoveAll(p => (DateTime.Now - p.at).TotalMinutes > 2);
                Recent.Add((text.Trim(), DateTime.Now));
                if (Recent.Count > 20) Recent.RemoveAt(0);
            }
        }

        /// <summary>这句是 LolisChat 最近两分钟内让她说的（不是 VPet 自己或别的 mod 冒的）。</summary>
        internal static bool IsOurs(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0) return true;
            lock (Sync) return Recent.Exists(p => p.text == t && (DateTime.Now - p.at).TotalMinutes <= 2);
        }

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _cfg = () => host.Settings.Bubble.Value;
            if (!VPetPatches.Apply(VPetPatches.BubbleHold)) { _cfg = null; throw new InvalidOperationException("补丁没挂上（见上一行），气泡停留先停用"); }
            host.MW.Dispatcher.Invoke(() => SayStart.Listen(host));
            VPetPatches.Apply(VPetPatches.BubbleStream);   // 没挂上就靠气泡里的字认，差一点，别的照常
            VPetPatches.Apply(VPetPatches.SayMouth);       // 没挂上时，紧接着说的下一句偶尔不冒气泡
            Log.Write($"气泡停留就绪：她说的话至少停 {_cfg().HoldSeconds:0} 秒（bubble.json holdSeconds，0 = 照 VPet 原样）");
        }

        // Harmony 前缀：VPet 要开气泡了。返回 false = 不开（她最后一刻决定不说了）。任何异常都吞掉
        internal static bool Prefix(string text)
        {
            try { SayStart.Done(text); SayStart.Other(text); return BubbleWatch.Opening(text); }
            catch (Exception ex) { Log.Write("气泡回执异常：" + ex.Message); return true; }
        }

        // Harmony 前缀：别人的流式气泡要开了（她说话不用这种）。任何异常都吞掉
        internal static void StreamPrefix()
        {
            try { SayStart.Other(null); BubbleWatch.Replaced(); }
            catch (Exception ex) { Log.Write("气泡回执异常：" + ex.Message); }
        }

        // Harmony 后缀：VPet 刚把一句话交给气泡、算好了 timeleft（每格 0.2 秒）。任何异常都吞掉
        internal static void Postfix(MessageBar __instance, string text, UIElement msgContent, ref int ___timeleft, bool __runOriginal)
        {
            if (!__runOriginal) return;
            bool? popped = null;   // 换成自己的气泡时：弹出来了没有
            try
            {
                string t = (text ?? "").Trim();
                bool hold;
                lock (Sync)
                {
                    int i = Pending.FindIndex(p => p.text == t);
                    if (i < 0) return;
                    hold = Pending[i].hold;
                    Pending.RemoveAt(i);
                }
                var cfg = _cfg();
                double seconds = BubblePlace.HoldSeconds(___timeleft, cfg.HoldSeconds, hold);
                if (hold) ___timeleft = BubbleHold.Ticks(___timeleft, cfg.HoldSeconds);
                var own = OwnBubble;
                if (!cfg.OwnBubble || own == null) return;
                // 带的图从 VPet 气泡里摘下来放到我们的气泡里（一个控件只能有一个父亲）
                if (msgContent != null) __instance.MessageBoxContent.Children.Remove(msgContent);
                __instance.Visibility = Visibility.Hidden;
                popped = own(t, msgContent, seconds);
            }
            catch (Exception ex) { Log.Write("气泡停留异常：" + ex.Message); }
            finally { BubbleWatch.Opened(__instance, text, popped); }
        }

        public void Dispose()
        {
            _cfg = null;
            if (_host != null)
                try { _host.MW.Dispatcher.Invoke(() => { SayStart.StopListening(_host); BubbleWatch.Stop(); }); }
                catch (Exception ex) { Log.Write("气泡停留：收尾没做完 " + ex.Message); }
            VPetPatches.Remove(VPetPatches.BubbleHold);
            VPetPatches.Remove(VPetPatches.BubbleStream);
            VPetPatches.Remove(VPetPatches.SayMouth);
        }
    }
}
