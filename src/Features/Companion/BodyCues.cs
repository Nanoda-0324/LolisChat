#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>一件能让她做个动作的事。</summary>
    /// <param name="Name">叫什么（调试、日志里用）。</param>
    /// <param name="GapMinutes">同一件事至少隔多久；0 = 不管。</param>
    /// <param name="WaitSeconds">她腾不出身子时最多等多久，过了就算了。</param>
    /// <param name="Acts">做哪个（<see cref="MoodActions"/> 里的标签），挑一个这会儿做得出的。低落专用的也写在一起。</param>
    public sealed record BodyCue(string Name, double GapMinutes, double WaitSeconds, params string[] Acts)
    {
        /// <summary>什么时候算，给他看的一句。</summary>
        public string When { get; init; } = "";
        /// <summary>等回复时想到一半做的：不排队，见 <see cref="BodyCues.OfTool"/>。</summary>
        public bool WhileThinking { get; init; }
        /// <summary>VPet 刚启动那会儿也算（别的不算：那时会把关着期间的旧事一次补记好几条）。</summary>
        public bool AtStart { get; init; }
    }

    /// <summary>
    /// 事情带动作：有事发生时她直接做个动作，不问模型。哪件事做什么、谁先谁后都在这张表里，加一件就加一行，再写清它从哪听来。
    /// 只记「发生了什么」，动作等真要做的时候才挑：那时她的心情可能已经变了。纯逻辑；她腾不腾得出来、怎么播在插件层。
    /// </summary>
    public static class BodyCues
    {
        /// <summary>离上一个动作（不管哪来的）至少隔这么久，免得她动个不停。</summary>
        public const double RestMinutes = 3;
        /// <summary>离开多久才算「他回来了」、多久算「好久才回来」；全屏多久出来才探头看看他。</summary>
        public const double BackMinutes = 20, LateMinutes = 180, ScreenMinutes = 20;
        /// <summary>刚启动这么久以内不算数的，见 <see cref="BodyCue.AtStart"/>。</summary>
        public const double SettleMinutes = 1;
        /// <summary>事情刚发生先等这么一下：VPet 自己多半正要为它说句话（收工的结算），别抢在前面。</summary>
        public const double BreathSeconds = 1;

        /// <summary>排在前面的先做：几件事挤在一起时只做一件。</summary>
        public static readonly IReadOnlyList<BodyCue> All = new[]
        {
            new BodyCue("到了里程碑", 60, 12 * 3600, "欢呼", "击掌") { AtStart = true, When = "陪伴的里程碑" },   // 他不在时到的，留到他回来
            new BodyCue("他好久才回来", LateMinutes, 25, "抱抱", "贴贴", "招手", "背过身去", "揪衣角") { When = "离开三小时以上" },
            new BodyCue("他回来了", 30, 25, "招手", "探头") { When = "离开二十分钟以上" },
            new BodyCue("他从全屏里出来", 60, 25, "探头", "招手") { When = "全屏二十分钟以上" },
            new BodyCue("干完活", 60, 25, "骄傲", "打哈欠") { When = "工作、学习做满了时间" },
            new BodyCue("委托过期", 60, 25, "泄气", "委屈", "摊手") { When = "小委托没有按时完成" },
            new BodyCue("查东西", 0, 0, "查资料") { WhileThinking = true, When = "帮你上网、翻文件时" },
            new BodyCue("记下来", 0, 0, "记笔记") { WhileThinking = true, When = "把你说的记进记忆时" },
        };

        public static BodyCue? Find(string? name) => All.FirstOrDefault(c => c.Name == name);

        /// <summary>事件簿里的这一条算哪件事；都不算是 null。</summary>
        public static BodyCue? Of(JournalEntry e) => e.Kind switch
        {
            // 装上新版时补齐的那条没有 key，不为它欢呼
            JournalKinds.Milestone when e.Get("key") != null => Find("到了里程碑"),
            // 做满了时间的工作、学习；玩耍、中途停下的不算
            JournalKinds.ActivityEnded when e.Get("reason") == "TimeFinish" && e.Get("type") is "Work" or "Study" => Find("干完活"),
            // 她催他喝水、早睡的那种过期不扣心气，也就不泄气
            JournalKinds.QuestExpired when Reward.From(e) is { Morale: < 0 } => Find("委托过期"),
            _ => null,
        };

        /// <summary>他离开这么多分钟又回来了，算哪件事。</summary>
        public static BodyCue? OfReturn(double minutes) => minutes >= LateMinutes ? Find("他好久才回来") : minutes >= BackMinutes ? Find("他回来了") : null;

        /// <summary>他全屏打游戏、看片这么多分钟，出来了（人一直在，不算离开）。</summary>
        public static BodyCue? OfScreen(double minutes) => minutes >= ScreenMinutes ? Find("他从全屏里出来") : null;

        /// <summary>聊天时她用了这个工具，算哪件事。翻记忆不算：那时她说的是「想一想」，本来就在思考。</summary>
        public static BodyCue? OfTool(string? tool) => tool switch
        {
            "search_web" or "read_webpage" or "read_file" or "list_directory" => Find("查东西"),
            "remember" or "note_takeaway" => Find("记下来"),
            _ => null,
        };

        /// <summary>这件事做哪个：低落专用的做得出来就先挑它们，不然从做得出来的里面随机挑；一个都做不出来是 null。</summary>
        public static string? Pick(BodyCue cue, Func<string, bool> able, Func<double> rand)
        {
            var can = cue.Acts.Where(able).ToList();
            var low = can.Where(t => MoodActions.Find(t) is { LowOnly: true }).ToList();
            if (low.Count > 0) can = low;
            return can.Count == 0 ? null : can[Math.Min(can.Count - 1, (int)(rand() * can.Count))];
        }
    }

    /// <summary>
    /// 等着做动作的事：只留一件，要紧的顶掉不要紧的，等太久就扔掉；做过了记着，同一件事隔够了才再来。
    /// 「被摸、被拎、被喂」有自己的位子（BodyLanguageModule），不在这儿排。哪个线程都能叫。
    /// </summary>
    public sealed class BodyCueDesk
    {
        private readonly object _sync = new object();
        private readonly DateTime _since;
        private readonly Dictionary<string, DateTime> _done = new Dictionary<string, DateTime>();
        private (BodyCue Cue, DateTime From, DateTime Until)? _waiting;

        /// <param name="since">什么时候启动的。</param>
        public BodyCueDesk(DateTime since) { _since = since; }

        /// <summary>发生了一件事。返回排上了没有。</summary>
        public bool Note(BodyCue cue, DateTime now)
        {
            if (cue.WhileThinking || !cue.AtStart && Later.Within(_since, now, TimeSpan.FromMinutes(BodyCues.SettleMinutes))) return false;
            lock (_sync)
            {
                if (_done.TryGetValue(cue.Name, out var last) && Later.Within(last, now, TimeSpan.FromMinutes(cue.GapMinutes))) return false;
                if (Waiting(now) is { } first && Rank(first) < Rank(cue)) return false;
                _waiting = (cue, now.AddSeconds(BodyCues.BreathSeconds), now.AddSeconds(cue.WaitSeconds));
                return true;
            }
        }

        /// <summary>现在等着的是哪件；没有、等太久了是 null。</summary>
        public BodyCue? Waiting(DateTime now)
        {
            lock (_sync)
            {
                if (_waiting is { } w && now > w.Until) _waiting = null;
                return _waiting?.Cue;
            }
        }

        /// <summary>等着的那件现在能做了：是哪件；还没到时候、没有是 null。</summary>
        public BodyCue? Ready(DateTime now)
        {
            lock (_sync) return Waiting(now) is { } cue && now >= _waiting!.Value.From ? cue : null;
        }

        /// <summary>这件事办完了。did：真做了动作（做了才开始算间隔）。等的工夫里又排上了更要紧的，那件留着。</summary>
        public void Settle(BodyCue cue, bool did, DateTime now)
        {
            lock (_sync)
            {
                if (did) _done[cue.Name] = now;
                if (_waiting?.Cue == cue) _waiting = null;
            }
        }

        /// <summary>上次为这件事做动作是什么时候；没做过是 null。</summary>
        // 排队期间可能换了动作、关了这一条，或延长了间隔。结算仍用原来排队的对象。
        internal BodyCue? Recheck(BodyCue queued, ActRules rules, DateTime now)
        {
            lock (_sync)
            {
                if (!ReferenceEquals(Ready(now), queued) || rules.Tune(BodyCues.Find(queued.Name)) is not { } cue) return null;
                return _done.TryGetValue(cue.Name, out var last) && Later.Within(last, now, TimeSpan.FromMinutes(cue.GapMinutes)) ? null : cue;
            }
        }

        public DateTime? LastDone(BodyCue cue) { lock (_sync) return _done.TryGetValue(cue.Name, out var at) ? at : null; }

        private static int Rank(BodyCue cue)
        {
            for (int i = 0; i < BodyCues.All.Count; i++) if (BodyCues.All[i].Name == cue.Name) return i;
            return int.MaxValue;
        }
    }

    /// <summary>
    /// 他离开了多久才回来。只看键鼠；电脑睡过去的那段也算（那时一拍都没有，中间空出来的就是）。
    /// 离开期间全屏过的不算：多半在看片、用手柄打游戏，人一直在。
    /// </summary>
    public sealed class Absence
    {
        private DateTime _last;
        private double _gone;
        private bool _watching;

        /// <summary>每拍一次。他刚回来：返回离开了几分钟；还没回来、没离开过、不算数的是 0。</summary>
        /// <param name="here">多少秒以内动过键鼠算他在。</param>
        public double Step(DateTime now, double idleSeconds, bool fullscreen, double here)
        {
            double passed = _last == default ? 0 : Math.Max(0, (now - _last).TotalSeconds);
            _last = now;
            if (idleSeconds >= here)
            {
                _gone = Math.Max(idleSeconds, _gone + passed);
                _watching |= fullscreen;
                return 0;
            }
            double away = _gone == 0 && passed <= here ? 0 : Math.Max(0, _gone + passed - idleSeconds);   // 一直都在：两拍之间那点空当不算
            bool counts = !_watching && !fullscreen;
            _gone = 0;
            _watching = fullscreen;
            return counts ? away / 60 : 0;
        }
    }
}
