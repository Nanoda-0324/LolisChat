#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 桌面上的表情（默认关）：
    ///   · 隔一阵她自己在头边冒一张，照她现在的心情挑，不问模型、不花钱；睡着、安静、全屏、正说着话时不冒
    ///   · 他没开着聊天页时，她话后面带的那张（<see cref="ChatPicModule"/> 给她挑的）跟着气泡一起冒出来
    /// 图从 <see cref="ChatPicModule"/> 拿，规矩在 <see cref="LolisChat.Features.Expression.DeskPics"/>，画在 <see cref="StickerPop"/>。
    /// </summary>
    internal sealed class DeskPicModule : ILolisModule
    {
        private static readonly TimeSpan Beat = TimeSpan.FromSeconds(15), Remember = TimeSpan.FromMinutes(10);

        private readonly Random _rng = new Random();
        private readonly List<string> _recent = new List<string>();   // 自己冒过的，新的在前。只在界面线程上动
        private LolisChatPlugin _host = null!;
        private StickerPop _pop = null!;
        private DateTime? _next;
        private double _pace;
        private volatile Popped? _last;
        private bool _disposed;

        private sealed record Popped(string Name, string Use, DateTime At);

        public string Name => "桌面表情";

        private BubbleConfig Cfg => _host.Settings.Bubble.Value;

        /// <summary>桌面上刚冒过一张：他接着说「再来一张」就是还要。</summary>
        public bool Just => _last is { } l && Later.Within(l.At, _host.Now, TimeSpan.FromMinutes(2));

        /// <summary>检查、出图用。</summary>
        internal StickerPop Pop => _pop;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            var k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，桌面表情不启动");
            _pop = new StickerPop(host);
            host.DeskPics = this;
            k.Heartbeat.EveryAsync("桌面表情", Beat, _ => Tick(k.World.Current));
            host.State.AddFragment(() => _last is { } l && Later.Within(l.At, host.Now, Remember) ? $"你刚在桌面上冒了一张表情图「{l.Name}」（{l.Use}）" : null);
            host.Settings.Bubble.Changed += (was, c) =>
            {
                if (c.DeskPics && !was.DeskPics) _ = Now(null, asked: true, onEnable: true);   // 刚打开：当场来一张，看得见是什么样
                else if (!c.DeskPics) host.MW.Dispatcher.BeginInvoke(new Action(_pop.Gone));
            };
            k.Console.Register("桌面表情", "桌面表情 [名字]：马上在她头边冒一张；不写名字就照她现在的心情挑（设置里关着也冒，看看样子）", args => { _ = Now(args.Length > 0 ? string.Join(" ", args) : null, asked: true); return "来了，没冒出来的话原因在日志里"; });
            Log.Write($"桌面表情：{(Cfg.DeskPics ? $"开，平均 {Cfg.DeskPicMinutes:0.#} 分钟一张" : "关")}");
        }

        // ---------------- 跟着话 ----------------

        /// <summary>桌面表情开着，他也没在看聊天页：她话里带的图该摆在桌面上。任意线程。</summary>
        public bool Here => Cfg.DeskPics && !MainPanel.ChatInView;

        /// <summary>她这句带着图，要摆在桌面上：给一个回执，气泡真的冒出来了，图才跟着冒。没带、不用摆是 null。</summary>
        public IShowReceipt? Follow(string? pic) => !string.IsNullOrEmpty(pic) && Here ? new Along(this, pic) : null;

        private sealed class Along : IShowReceipt
        {
            private readonly DeskPicModule _desk;
            private readonly string _pic;
            public Along(DeskPicModule desk, string pic) => (_desk, _pic) = (desk, pic);
            public bool Before(bool last) => true;
            public bool After(bool shown)
            {
                if (shown && _desk.Here) _ = _desk.Put(_pic, () => _desk.Here);   // 这一小会儿里他打开了聊天页：图在那边
                return false;
            }
        }

        // ---------------- 自己冒 ----------------

        /// <summary>他亲手点的：设置里的「预览一张」、刚打开开关。睡着、安静时也冒。冒出来了是 null，不然是给他看的原因。</summary>
        public Task<string?> Try() => Now(null, asked: true);

        /// <summary>右键菜单「发个表情」：开关关着也发；发不出来弹一张卡说原因。UI 线程。</summary>
        public async void FromMenu()
        {
            if (await Try() is not { } why || _disposed) return;
            CornerCards.Show(new CornerCard { Key = "deskpic", Head = "发个表情", Direct = true, Body = () => SettingsTheme.Small(why) });
        }

        private async Task Tick(LolisChat.Kernel.World.WorldSnapshot w)
        {
            var c = Cfg;
            if (!c.DeskPics || c.DeskPicMinutes <= 0) { _next = null; return; }
            if (_next == null || _pace != c.DeskPicMinutes) (_next, _pace) = (DeskPics.Next(w.Now, c.DeskPicMinutes, _rng), c.DeskPicMinutes);
            if (!Later.Due(_next.Value, w.Now, DeskPics.Longest(c.DeskPicMinutes)) || DeskPics.Hold(w) != null) return;   // 到点了可是这会儿不行：等行了再冒，只欠一张
            if (await _host.MW.Dispatcher.InvokeAsync(Taken)) return;
            if (await Now(null).ConfigureAwait(false) != null && await _host.MW.Dispatcher.InvokeAsync(() => !CanPop())) return;   // 取图期间需要让路，仍留一张
            _next = DeskPics.Next(_host.Now, c.DeskPicMinutes, _rng);
        }

        private bool CanPop() => Cfg.DeskPics && Cfg.DeskPicMinutes > 0 && _host.Kernel?.World.Current is { } w && DeskPics.Hold(w) == null && !Taken();

        /// <summary>她头边正有别的：气泡、菜单、小卡片，或者正吃着东西。UI 线程。</summary>
        private bool Taken() => _pop.IsOpen || BubbleWatch.Open(_host) || SideCard.AnyOpen || FoodShow.On(_host.MW.Main) || _host.MW.Main.ToolBar?.Visibility == Visibility.Visible;

        /// <summary>马上来一张：写了名字就是那张，不写照心情挑。</summary>
        private async Task<string?> Now(string? name, bool asked = false, bool onEnable = false)
        {
            const string Failed = "显示失败，原因见日志";
            try
            {
                if (_host.Pics is not { } pics) return Failed;
                var usable = await Task.Run(pics.Usable).ConfigureAwait(false);
                if (name == null)
                {
                    var faves = pics.Faves(usable).Select(p => p.Photo).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var mood = pics.Mood();
                    var pick = await _host.MW.Dispatcher.InvokeAsync(() => asked
                        ? DeskPics.Any(usable, mood, _host.Now, _recent, p => faves.Contains(p.Photo), _rng) : DeskPics.Pick(usable, mood, _host.Now, _recent, p => faves.Contains(p.Photo), _rng));
                    if (pick == null) { Log.Write($"桌面表情：没有合适的（能用 {usable.Count} 张）"); return "暂无可用图片。请在 VPet 图库中解锁，或自行添加"; }
                    name = pick.Name;
                }
                if (!await Put(name, onEnable ? () => Cfg.DeskPics : asked ? null : CanPop).ConfigureAwait(false)) return await _host.MW.Dispatcher.InvokeAsync(() => PetPlace.CanPopUp(PetPlace.Pet(_host))) ? Failed : "她不在桌面上，或你正在全屏，无法显示";
                string use = usable.FirstOrDefault(p => p.Name == name)?.Use ?? "";
                _last = new Popped(name, use, _host.Now);
                Log.Write("桌面表情：冒了「" + name + "」");
                return null;
            }
            catch (Exception ex) { Log.Write("桌面表情：没冒出来 " + ex.Message); return Failed; }
        }

        /// <summary>把这张摆到她头边。任意线程。</summary>
        /// <param name="still">取图要花一点时间，摆之前在 UI 线程上再问一次还摆不摆；他亲手点的不问。</param>
        private async Task<bool> Put(string name, Func<bool>? still = null)
        {
            try
            {
                if (_host.Pics is not { } pics || await pics.Art(name).ConfigureAwait(false) is not { } art) return false;
                return await _host.MW.Dispatcher.InvokeAsync(() =>
                {
                    if (_disposed || still?.Invoke() == false || !_pop.Show(art, name, Cfg.DeskPicSize, TimeSpan.FromSeconds(Cfg.DeskPicSeconds))) return false;
                    _recent.Remove(name);
                    _recent.Insert(0, name);
                    if (_recent.Count > ChatPics.Avoid) _recent.RemoveAt(_recent.Count - 1);
                    return true;
                });
            }
            catch (Exception ex) { Log.Write("桌面表情：「" + name + "」没摆出来 " + ex.Message); return false; }
        }

        public void Dispose()
        {
            _disposed = true;
            _host.DeskPics = null;
            try { _host.MW.Dispatcher.Invoke(_pop.Dispose); }
            catch (Exception ex) { Log.Write("桌面表情：收尾没做完 " + ex.Message); }
        }
    }
}
