using System;
using System.Linq;
using System.Windows;
using LolisChat.Core;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 表现：把她身上发生的事让他看得见。
    ///   · 心气被一件事挪动了（摸头、聊天、回她、被晾、打分、心愿）→ 她身边飘字（伴随层）+ 聊天记录里一个小标签；数值飘字（<see cref="ValueFloatModule"/>）也画在那一层
    ///   · 她开活、收工 → 聊天记录里一个小标签（读书、画画、心愿在各自模块里记）
    ///   · 她说的话 → 自己的气泡（头顶，不挡她）；她在忙时开口 → 头顶冒个小表情（VPet 那时不播说话动作）
    ///   · 脚边状态条：心气小心 + 她在做的事；心气换档时飘一句「心气 ↑ 有点开心」
    /// 开关在 bubble.json：floatText / chatChips / ownBubble / statusStrip / busyEmote。
    /// </summary>
    internal sealed class ShowModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private CompanionLayer _layer;
        private FireworkSky _sky;
        private PetBubble _bubble;
        private StatusStrip _strip;
        private MoraleBar _moraleBar;
        private PetClicks _clicks;
        private int _queued;   // 已经往 UI 线程丢了一拍还没执行：不再丢
        private double _lastBandFrom = double.NaN;
        private volatile string _doing;   // 她手上在做什么（缓存：对话线程直接读，不切 UI 线程）

        public string Name => "表现";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _layer = new CompanionLayer(host) { HeadRect = () => PetPlace.Head(host) };
            _sky = new FireworkSky(host);
            _bubble = new PetBubble(host);
            _strip = new StatusStrip(host);
            BubbleHoldModule.OwnBubble = (text, extra, seconds) =>
            {
                try { return _bubble.Show(text, extra, seconds); }
                catch (Exception ex) { Log.Write("表现：自己的气泡出错 " + ex.Message); return false; }
            };
            BubbleHoldModule.OwnTyping = _bubble.IsTyping;
            BubbleHoldModule.OwnOpen = () => _bubble.IsOpen;
            BubbleHoldModule.OwnBounce = loud => _bubble.Bounce(loud);
            host.BusyEmote = mood => { if (host.Settings.Bubble.Value.BusyEmote) _layer.Emote(mood); };
            host.Celebrate = n => { if (host.Settings.Bubble.Value.FloatText) _layer.Burst(n); };
            host.Fireworks = () => { if (host.Settings.Bubble.Value.FloatText) _sky.Show(); };
            if (host.Kernel != null) host.Kernel.Journal.Added += OnReward;
            host.Float = (text, up) => { if (host.Settings.Bubble.Value.FloatText) _layer.Float(text, up); };
            host.FloatValues = _layer.Values;
            host.Agent.DoingProvider = () => _doing;
            host.State.AddActs(host.Speech.LowNote);
            // 每 3 秒（心跳）刷一次她身边的东西（状态条、忙时表情）：要碰窗口，丢到 UI 线程做
            var k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，表现不启动");
            k.Console.Register("飘字", "飘字 <文字>：在她身边飘一行字（看位置和样式）", args => { host.Float?.Invoke(args.Length == 0 ? "♥ 摸摸头 · 心气 +2" : string.Join(" ", args), true); return "飘了"; });
            k.Console.Register("爱心", "爱心 [颗数]：在她头顶冒一团爱心", args => { host.Celebrate?.Invoke(args.Length > 0 && int.TryParse(args[0], out int n) ? n : 12); return "冒了"; });
            k.Console.Register("动作", "动作 [表情或动作]：只做动作不说话（自若 认真 闪亮 害羞 比心，或者打哈欠、撇头……），干活时动作也照做；不写名字就列出现在做得出来的动作", args => host.MW.Dispatcher.Invoke(() =>
            {
                if (args.Length == 0) return "做得出来的动作：" + (MoodTag.Actions.Any(MoodTag.Suits) ? string.Join("、", MoodTag.Actions.Where(MoodTag.Suits)) : "没有");
                string tag = args[0], was = $"；当时她在：{host.MW.Main.State} · {host.MW.Main.DisplayType}";
                if (!MoodActions.IsAction(tag)) { host.PlayMood(tag); return "播了表情（在忙就冒小表情代替）" + was; }
                if (!host.Speech.CanAct(tag)) return $"没做：现在的形象里没有「{tag}」（动作 mod 没启用，或者在设置「LolisActions」里关掉了），或者她正低落而这个动作没有低落时的画（设置里关了「低落时的动作」也算没有），或者它只在低落时做";
                return (host.Speech.ActNow(tag) ? "做了" : "没做：她这会儿腾不出来（睡觉、被摸、被拎、走路……）") + was;
            }));
            k.Console.Register("姿势", "姿势：她现在是什么样子、包里有哪些姿势（坐着聊天、听你打字、准备睡觉时说话、说梦话、举牌子、伸手等你击掌……）；想看着她说就再用「说」", _ => host.MW.Dispatcher.Invoke(host.Pose.Describe));
            k.Console.Register("动作表", "动作表：VPet 现在这个形象里的动画（名字、类型、有哪几段），给动作表对名字用", _ => host.MW.Dispatcher.Invoke(() =>
            {
                var gl = host.MW.Core.Graph.GraphsList;
                var lines = new System.Collections.Generic.List<string>();
                foreach (var kv in gl.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var first = kv.Value.Values.SelectMany(x => x).FirstOrDefault();
                    string modes = string.Join("/", kv.Value.Values.SelectMany(x => x).Select(g => g.GraphInfo.ModeType.ToString()).Distinct());
                    lines.Add($"{kv.Key}｜{first?.GraphInfo.Type}｜{string.Join(",", kv.Value.Keys)}｜{modes}");
                }
                return $"共 {gl.Count} 个（名字｜类型｜段｜状态）：\n" + string.Join("\n", lines);
            }));
            k.Heartbeat.Every("表现", TimeSpan.FromSeconds(3), _ =>
            {
                if (System.Threading.Interlocked.Exchange(ref _queued, 1) == 1) return;
                host.MW.Dispatcher.BeginInvoke(new Action(() => { System.Threading.Interlocked.Exchange(ref _queued, 0); Tick(); }));
            });
            if (host.Morale != null) host.Morale.Moved += OnMoraleMoved;
            _clicks = new PetClicks(host, _layer.ClickPet);
            try { host.MW.Dispatcher.Invoke(_clicks.Hook); }
            catch (Exception ex) { Log.Write("表现：听不到点击，连点摸头只按 VPet 的摸头事件冒心：" + ex.Message); }
            // VPet 状态面板里的心气条：设置开关随时生效
            host.Think = new ThinkPose(host);
            SettingsDoor.Open(host);
            host.Pose = new PoseTalk(host);
            host.State.AddFragment(() => host.Pose?.Staying is { } stay ? "你正" + stay.Doing : null);
            _moraleBar = new MoraleBar(host);
            try { host.MW.Dispatcher.Invoke(() => { if (host.Settings.Bubble.Value.MoraleBar) _moraleBar.Attach(); }); } catch (Exception ex) { Log.Write("心气条：" + ex.Message); }
            void Acts()
            {
                try { if (host.Speech.RefreshActions()) host.RebuildSystemPrompt("动作或旁白的开关改了"); }
                catch (Exception ex) { Log.Write("动作：设置改了没接上 " + ex.Message); }
            }
            host.Settings.Body.Changed += (_, _) => host.MW.Dispatcher.BeginInvoke(new Action(Acts));
            host.Settings.Bubble.Changed += (_, c) => host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                Acts();
                if (c.MoraleBar && !_moraleBar.Attached) _moraleBar.Attach();
                else if (!c.MoraleBar && _moraleBar.Attached) { _moraleBar.Detach(); Log.Write("心气条：拿掉了"); }
            }));
            host.Settings.Proactive.Changed += (_, c) =>
            {
                if (c.Morale.LowActions != LowArt.On) host.MW.Dispatcher.BeginInvoke(new Action(() => { Acts(); Log.Write("低落时的动作：" + On(LowArt.On)); }));
            };
            host.Pet.WorkStarted += w =>
            {
                if (w == null) return;
                _doing = $"{Verb(w)}：{SelfCareModule.DisplayName(w)}";
                Chip("life", $"开始{Verb(w)} · {SelfCareModule.DisplayName(w)}");
            };
            host.Pet.WorkEnded += i =>
            {
                _doing = null;
                if (i.work == null) return;
                Chip("life", $"{(i.Reason.ToString() == "TimeFinish" ? "完成" : "中止")} · {SelfCareModule.DisplayName(i.work)}");
            };
            var b = host.Settings.Bubble.Value;
            Log.Write($"表现就绪：飘字 {On(b.FloatText)}，聊天记录小标签 {On(b.ChatChips)}，随机动作 {On(b.AutoMotion)}，自己的气泡 {On(b.OwnBubble)}，脚边状态条 {On(b.StatusStrip)}，忙时表情 {On(b.BusyEmote)}");
        }

        private static string On(bool b) => b ? "开" : "关";

        /// <summary>每 3 秒：刷脚边状态条；心气换档了飘一句。</summary>
        private void Tick()
        {
            try
            {
                // 调试：数据目录里放 say.flag（内容 = 一句话，开头可带 [害羞] 这种表情）就让她说出来：不调模型、不进历史，看气泡和表情用
                string flag = System.IO.Path.Combine(LolisChatPlugin.DataDir, "say.flag");
                if (System.IO.File.Exists(flag))
                {
                    string raw = System.IO.File.ReadAllText(flag).Trim();
                    System.IO.File.Delete(flag);
                    var (mood, line) = MoodTag.Parse(raw);
                    if (!string.IsNullOrWhiteSpace(line)) { Log.Write("调试：say.flag 让她说「" + Txt.Brief(line, 30) + "」"); System.Threading.Tasks.Task.Run(() => _host.Say(line.Trim(), mood)); }
                }

                try { _doing = ReadDoing(); } catch { }
                if (_moraleBar?.Attached == true && _host.MW.Main.ToolBar?.BdrPanel?.Visibility == Visibility.Visible) _moraleBar.Refresh();
                var b = _host.Settings.Bubble.Value;
                var pills = new System.Collections.Generic.List<StatusPill>();
                if (b.StatusStrip)
                    foreach (var f in _host.StatusPills) { try { var p = f(); if (p != null) pills.Add(p); } catch { } }
                _strip.Refresh(b.StatusStrip, pills);

                var m = _host.Morale;
                if (m == null || !_host.ProactiveConfig.Morale.Enabled) return;
                var band = LolisChat.Features.Companion.MoraleBand.Of(m.Value, m.Style);
                if (!double.IsNaN(_lastBandFrom) && band.From != _lastBandFrom && b.FloatText)
                {
                    bool up = band.From > _lastBandFrom;
                    _layer.Float($"心气 {(up ? "↑" : "↓")} {band.Name}", up);
                }
                _lastBandFrom = band.From;
            }
            catch (Exception ex) { Log.Write("表现：状态刷新出错 " + ex.Message); }
        }

        private static string Verb(GraphHelper.Work w) => w.Type switch
        {
            GraphHelper.Work.WorkType.Study => "学习",
            GraphHelper.Work.WorkType.Play => "玩耍",
            _ => "工作",
        };

        /// <summary>她现在手上在做什么（UI 线程上读 VPet 状态）：「学习：学书法」「睡觉」；闲着为 null。</summary>
        private string ReadDoing()
        {
            var main = _host.MW.Main;
            switch (main.State.ToString())
            {
                case "Work": return main.NowWork != null ? $"{Verb(main.NowWork)}：{SelfCareModule.DisplayName(main.NowWork)}" : null;
                case "Sleep": return "睡觉";
                case "Travel": return "出门";
                default: return null;
            }
        }

        private void OnMoraleMoved(double delta, string what)
        {
            var b = _host.Settings.Bubble.Value;
            int n = (int)Math.Round(delta, MidpointRounding.AwayFromZero);
            bool pet = FloatFrom.Of(what) == FloatFrom.Touch;
            if (b.FloatText)
            {
                if (pet) _layer.Pet(what, n);   // 每摸一下马上冒小心，连着摸就累加 ×N（「疯狂摸摸」那种连点也跟得上）
                else _layer.Morale(what, delta);
            }
            if (n != 0 && what != MoraleWhy.Together) Chip(n > 0 ? "up" : "down", ChatNotes.MoraleText(delta, MoraleWhy.Formal(what)));
        }

        /// <summary>往聊天记录里记一笔小事（chatChips 关了就不记）。</summary>
        private void Chip(string kind, string text)
        {
            _host.Note(kind, text);
        }

        /// <summary>别的领域在事件簿里记的奖励：冒爱心、做个动作这两项归表现管（见 <see cref="LolisChat.Kernel.Journal.Reward"/>）。</summary>
        private void OnReward(LolisChat.Kernel.Journal.JournalEntry e)
        {
            try
            {
                var r = LolisChat.Kernel.Journal.Reward.From(e);
                if (r == null) return;
                if (r.Hearts > 0) _host.Celebrate?.Invoke(r.Hearts);
                if (r.Mood != null) _host.PlayMood(r.Mood);
            }
            catch (Exception ex) { Log.Write("表现：奖励的爱心、动作没做出来 " + ex.Message); }
        }

        public void Dispose()
        {
            if (_host?.Kernel != null) _host.Kernel.Journal.Added -= OnReward;
            BubbleHoldModule.OwnBubble = null;
            BubbleHoldModule.OwnTyping = null;
            BubbleHoldModule.OwnOpen = null;
            BubbleHoldModule.OwnBounce = null;
            try { _host?.MW.Dispatcher.Invoke(() => { _bubble?.Dispose(); _strip?.Dispose(); _moraleBar?.Detach(); _clicks?.Dispose(); _host.Pose?.Dispose(); }); } catch { }
            _layer?.Close();
            _sky?.Dispose();
        }
    }
}
