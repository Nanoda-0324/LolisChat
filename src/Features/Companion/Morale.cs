using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 心气（0~100，平时 60 上下）：比开口欲慢得多的一个底色，几个小时、几天地变。
    ///   往下掉：她主动说的话被晾着、他好几个小时没跟她说话、被他凶（关键词）、说的话被打了低分（「不理她会失落」关着时只剩被凶、低分）
    ///   往上回：他跟她说话、回了她主动说的那句、夸她/谢她（关键词）、打了高分
    /// 平常怎么扣都停在「低落」那条线（<see cref="MoraleConfig.LookLowBelow"/>）上。真低落要先伤了心（<see cref="Hurt"/>：好几天没人理，或者一直被凶），
    /// 伤了心就不会自己好，得他来哄（夸、道歉、摸、喂、一起玩……），哄够 <see cref="MoraleConfig.HealTimes"/> 下才算好。
    /// 用在两处：
    ///   · 开口欲的涨速倍率（灰心时开口少，高兴时多一点）
    ///   · 实况行里的一个词，比如「心气：有点灰心（主动说的话他没理）」——只在明显偏离平常时出现，不给数字，让她自己带进语气
    /// 线程：定时器线程调 Step，对话线程调 UserSaid 等，全部上锁。
    /// </summary>
    public sealed class Morale
    {
        private readonly object _sync = new object();
        public double Value { get; private set; }
        public string Reason { get; private set; }
        public DateTime LastUserTalk { get; private set; }
        private DateTime _lastTalkGain = DateTime.MinValue, _lastStep = DateTime.MinValue;
        private Hurt _hurt;

        /// <param name="contentMinutes">上次关掉时「心满意足」还剩多少分钟。</param>
        public Morale(double value, string reason, DateTime lastUserTalk, HurtState hurt = null, double contentMinutes = 0) => Resume(value, reason, lastUserTalk, hurt, contentMinutes);

        /// <summary>从存的接着来。启动时存档读不到、过一会儿才读到的，也用它换上（伤着心的还伤着）；他这期间说过话的照新的算。</summary>
        public void Resume(double value, string reason, DateTime lastUserTalk, HurtState hurt = null, double contentMinutes = 0)
        {
            lock (_sync)
            {
                _content = Math.Max(0, contentMinutes);
                _hurt = new Hurt(hurt);
                Value = Math.Clamp(value, 0, 100);
                Reason = reason;
                // 存档里只有原因文字：除了「被夸」「高分」「收到心愿」，其余都是坏事
                _reasonNegative = !string.IsNullOrEmpty(reason) && !reason.Contains("夸") && !reason.Contains("高分") && !reason.Contains("心心念念");
                if (lastUserTalk > LastUserTalk) LastUserTalk = lastUserTalk;
            }
        }

        /// <summary>
        /// 时间推进：高于平常（Start）时慢慢往回落（刚过平常时每小时 HighDecayPerHour，越高落得越快，100 处是 2.5 倍：小高兴留得久，又不会一直顶在高位）；
        /// 他好几个小时没说话就慢慢往下掉（深夜安静时段不算）；
        /// 夜里睡着时慢慢缓回来（每小时 NightGainPerHour，最多到 NightCap）：睡一觉气就消了一半。缓着的时候不再扣别的。伤了心的不缓，要他来哄；
        /// 他明明可以理她、却好几天没理：伤了心（见 <see cref="Hurt"/>）；
        /// 刚实现了心愿、心满意足的那阵子（<see cref="ContentMinutes"/>）前几样都不扣。
        /// </summary>
        /// <param name="away">他不在电脑前（息屏或长时间没动键鼠）：冷落扣得慢（AwayLonelyFactor）。</param>
        /// <param name="feeling">VPet 心情比例 0~1（拿不到传 -1）：低于 LowFeelingBelow 时心气也跟着慢慢往下（软扣分）。</param>
        /// <param name="nightSleep">她正睡夜觉（白天打盹不算）。</param>
        /// <param name="reachable">他这会儿看得见她、能跟她说话（没在全屏、没有别的聊天 mod 管着她、她在家醒着）：不然没理她不算晾着。</param>
        /// <param name="asleep">她睡着（不管白天夜里）：心满意足的那阵子先不走。</param>
        public void Step(DateTime now, MoraleConfig c, bool quietHours, bool away = false, double feeling = -1, bool nightSleep = false, bool reachable = true, bool asleep = false, bool? minds = null)
        {
            double broke = double.NaN;
            lock (_sync)
            {
                broke = StepLocked(now, c, quietHours, away, feeling, nightSleep, reachable, asleep || nightSleep, minds ?? c.Neglect);
            }
            if (!double.IsNaN(broke)) Move(broke, MoraleWhy.Lonely);
            else Turned();
        }

        /// <summary>返回伤了心那一下掉了多少；没伤心是 NaN。</summary>
        private double StepLocked(DateTime now, MoraleConfig c, bool quietHours, bool away, double feeling, bool nightSleep, bool reachable, bool asleep, bool minds)
        {
            double minutes = _lastStep == DateTime.MinValue ? 0 : Math.Clamp((now - _lastStep).TotalMinutes, 0, 10);
            _lastStep = now;
            bool content = _content > 0 && !_hurt.On;
            if (content && !asleep) _content = Math.Max(0, _content - minutes);
            if (!content && Value > c.Start && c.HighDecayPerHour > 0)
            {
                Value = Math.Max(c.Start, Value - DecayPerHour(Value, c) * minutes / 60.0);
                if (MoraleBand.IsNormal(Value)) { Reason = null; _reasonNegative = false; }
            }
            double rested = Math.Min(c.NightCap, c.Start);
            if (_hurt.On && _hurt.State.Neglected && (!minds || c.NeglectDays <= 0)) HealLocked(c);   // 「不理她会失落」关掉了、换成「被动应答」了：不再为这个伤心
            if (nightSleep && !_hurt.On && c.NightGainPerHour > 0 && Value <= rested)   // 缓到头了也在这里停住，不然饿着睡时会在这条线上下来回跳
            {
                Value = Math.Min(rested, Value + c.NightGainPerHour * minutes / 60.0);
                if (MoraleBand.IsNormal(Value)) { Reason = null; _reasonNegative = false; }
                return double.NaN;
            }
            if (!content && c.FeelingLink && !_hurt.On && feeling >= 0 && feeling < c.LowFeelingBelow)
                AddSoftLocked(-c.LowFeelingLossPerHour * minutes / 60.0, "身上不舒服（饿了、渴了或玩得不够）", c);
            if (!minds || quietHours || LastUserTalk == DateTime.MinValue) return double.NaN;
            if (!away && reachable && _hurt.Alone(now, minutes, c.NeglectDays)) return BreakLocked("他好几天没理你了", c);
            if (content || Later.Within(LastUserTalk, now, TimeSpan.FromHours(c.LonelyAfterHours))) return double.NaN;
            double f = away ? Math.Clamp(c.AwayLonelyFactor, 0, 1) : 1;
            AddSoftLocked(-c.LonelyLossPerHour * f * minutes / 60.0, "他好久没跟你说话了", c);
            return double.NaN;
        }

        private double _content;

        /// <summary>心满意足（<see cref="Treat"/> 之后）还剩多少分钟：这阵子心气不自己往下掉，晾着她也不扣，只有凶她、打低分照扣。她睡着、VPet 没开的时间不算在里面。</summary>
        public double ContentMinutes { get { lock (_sync) return _content; } }
        private bool ContentLocked => _content > 0 && !_hurt.On;

        /// <summary>给他看的那句（状态栏提示）：「心愿成真，心气还能稳住约 9 小时（她睡着不算）」；没有是 null。</summary>
        public string ContentNote()
        {
            lock (_sync) return !ContentLocked ? null : "心愿达成，心气还能保持约 " + (_content >= 60 ? Num.Format($"{_content / 60:0} 小时") : Num.Format($"{Math.Ceiling(_content):0} 分钟")) + "（她睡着时不计时）";
        }

        /// <summary>伤着心（低落）：样子、动作、压低 VPet 心情都看它。</summary>
        public bool IsHurt { get { lock (_sync) return _hurt.On; } }

        /// <summary>伤心的账，抄一份（存盘用）。</summary>
        public HurtState HurtState { get { lock (_sync) return _hurt.State.Copy(); } }

        /// <summary>伤了心（true）/ 被哄好了（false）。在锁外触发。</summary>
        public event Action<bool> HurtChanged;
        private bool? _turn;

        private void Turned()
        {
            bool? t;
            lock (_sync) { t = _turn; _turn = null; }
            if (t is bool on) try { HurtChanged?.Invoke(on); } catch { }
        }

        /// <summary>伤心时心气落到哪：冷落最多扣到的那个数，至少比低落的线低 5。</summary>
        public static double HurtTo(MoraleConfig c) => Math.Clamp(Math.Min(c.SoftFloor, c.LookLowBelow - 5), 0, 100);

        /// <summary>哄好了，心气至少到这里；没哄好之前怎么加都差一点。</summary>
        public static double HealAt(MoraleConfig c) => c.LookLowBelow + MoodLook.Margin;

        /// <summary>还要哄几下才好；没伤心是 0。</summary>
        public int ComfortsLeft(MoraleConfig c) { lock (_sync) return _hurt.On ? Math.Max(1, HealTimes(c) - _hurt.State.Comforts) : 0; }

        private static int HealTimes(MoraleConfig c) => Math.Max(1, c.HealTimes);

        private double BreakLocked(string reason, MoraleConfig c)
        {
            double before = Value;
            Value = Math.Min(Value, HurtTo(c));
            Reason = reason;
            _reasonNegative = true;
            _content = 0;
            _turn = true;
            return Value - before;
        }

        private void HealLocked(MoraleConfig c)
        {
            _hurt.Heal();
            Value = Math.Max(Value, HealAt(c));
            if (_reasonNegative) { Reason = null; _reasonNegative = false; }   // 已经哄好了，不再挂着「他好几天没理你了」
            _turn = false;
        }

        /// <summary>马上伤心 / 马上好（调试命令「低落」用）。</summary>
        public void Force(bool hurt, MoraleConfig c)
        {
            lock (_sync)
            {
                if (hurt == _hurt.On) return;
                if (hurt) { _hurt.Break(neglected: true); BreakLocked("他好几天没理你了", c); }
                else HealLocked(c);
            }
            Turned();
        }

        /// <summary>没带时刻进来的那几样（奖励、打分）按这个算：最近一拍，或者他最近一次理她。</summary>
        private DateTime Clock => _lastStep > LastUserTalk ? _lastStep : LastUserTalk;

        /// <summary>
        /// 他哄她的那类（夸、道歉、摸、喂、一起玩……）：加分（冷却里的 gain 是 0，照样算哄了一下），抵掉一次凶。
        /// 伤着心的数着下数：哄一下心气往上走一截，哄够了就好了。看下数不看分数：各种哄法加多少差得远，按分数算有的一下就好、有的摸半小时也不好。
        /// </summary>
        private double CareLocked(string how, double gain, string reason, MoraleConfig c, DateTime now)
        {
            double before = Value;
            TalkLocked(gain, c, reason);
            _hurt.Noticed(now);
            if (!_hurt.Comforted(how, now) || !_hurt.On) return Value - before;
            int done = _hurt.State.Comforts, all = HealTimes(c);
            if (done >= all) HealLocked(c);
            else Value = Math.Max(Value, HurtTo(c) + (HealAt(c) - 0.5 - HurtTo(c)) * done / all);
            return Value - before;
        }

        /// <summary>平常聊天、回她的话、做完她的委托：照加；伤着心时最多加到快好了那儿，光聊正事哄不好。</summary>
        private double TalkLocked(double gain, MoraleConfig c, string reason = null)
        {
            double before = Value;
            AddLocked(gain, reason, c);
            if (_hurt.On) Value = Math.Min(Value, Math.Max(before, HealAt(c) - 0.5));
            return Value - before;
        }

        /// <summary>高于平常时每小时回落多少：Start 处 1 倍，100 处 2.5 倍。</summary>
        public static double DecayPerHour(double value, MoraleConfig c)
            => c.HighDecayPerHour * (1 + 1.5 * Math.Clamp((value - c.Start) / Math.Max(1, 100 - c.Start), 0, 1));

        /// <summary>他说了一句。返回这句被认成了什么（给日志）："凶" / "夸" / "哄" / null。道歉、哄人的话里带着凶的词（「我不该叫你闭嘴」）不算凶。</summary>
        public string UserSaid(string text, DateTime now, MoraleConfig c)
        {
            string kind = null;
            double d = double.NaN;
            lock (_sync)
            {
                NoticedLocked(now);
                string t = text ?? "";
                bool sorry = c.SootheWords.Any(w => !string.IsNullOrEmpty(w) && t.Contains(w));
                kind = !sorry && IsAngryAtHer(t, c) ? ToneTag.Scold
                    : sorry && SadLocked ? ToneTag.Soothe
                    : c.PraiseWords.Any(w => !string.IsNullOrEmpty(w) && t.Contains(w)) ? ToneTag.Praise : null;
                if (kind != null) d = ToneLocked(kind, now, c);
                else if (!Later.Within(_lastTalkGain, now, TimeSpan.FromMinutes(c.TalkGainCooldownMinutes)))
                {
                    _lastTalkGain = now;
                    d = TalkLocked(c.TalkGain, c);
                }
            }
            if (!double.IsNaN(d)) Told(kind, d, c);
            return kind;
        }

        /// <summary>她回他的话时听出来的口气（<see cref="ToneTag"/>），词表当场没认出来的才来这里。返回算成了什么；心气不低时的「哄」就是平常说话，返回 null。</summary>
        public string Heard(string tone, DateTime now, MoraleConfig c)
        {
            double d;
            lock (_sync)
            {
                if (tone is not (ToneTag.Scold or ToneTag.Soothe or ToneTag.Praise) || tone == ToneTag.Soothe && !SadLocked) return null;
                d = ToneLocked(tone, now, c);
            }
            Told(tone, d, c);
            return tone;
        }

        /// <summary>这会儿道歉、安慰才算哄她。</summary>
        private bool SadLocked => _hurt.On || Value < MoraleBand.NormalFrom;

        private double ToneLocked(string kind, DateTime now, MoraleConfig c)
        {
            if (kind != ToneTag.Scold) return CareLocked("说", c.PraiseGain, kind == ToneTag.Praise ? "被他夸了" : null, c, now);
            double d = AddLocked(-c.AngerLoss, "刚被他凶了", c);
            return _hurt.Scolded(now, c.ScoldTimes) ? d + BreakLocked("他一直凶你", c) : d;
        }

        private void Told(string kind, double d, MoraleConfig c)
        {
            Move(d, MoraleWhy.Of(kind));
            if (kind == ToneTag.Scold) Sadden(c);
        }

        /// <summary>
        /// 是不是在凶她。只命中词不够（「这破 bug 烦死了」是在骂 bug）：
        /// 带「你」、或者词本身是冲人的祈使（别…/闭嘴/少说…/滚…/你…）、或者整句几乎就是这个词（「烦死了」）才算。
        /// </summary>
        public static bool IsAngryAtHer(string text, MoraleConfig c)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0) return false;
            foreach (var w in c.AngerWords)
            {
                if (string.IsNullOrEmpty(w) || !t.Contains(w)) continue;
                if (t.Contains("你")) return true;
                if (w.StartsWith("别") || w.StartsWith("闭") || w.StartsWith("少") || w.StartsWith("滚") || w.StartsWith("你")) return true;
                string rest = new string(t.Replace(w, "").Where(ch => !char.IsPunctuation(ch) && !char.IsWhiteSpace(ch) && "了啊吧呀～~".IndexOf(ch) < 0).ToArray());
                if (rest.Length <= 1) return true;
            }
            return false;
        }

        /// <summary>他和她一起做了点什么、没说话（玩小游戏）：算理她了，「好久没说话」从现在重新算；不加分。</summary>
        public void Accompanied(DateTime now)
        {
            lock (_sync) NoticedLocked(now);
        }

        private void NoticedLocked(DateTime now)
        {
            LastUserTalk = now;
            _hurt.Noticed(now);
        }

        /// <summary>
        /// 他摸了她（摸头、摸身体）：算理她了——不冷落、心气小涨（PetGainCooldownMinutes 内只算一次）。
        /// 拎起来的也涨，但不算理过她、也不算哄：多半只是把她挪个地方。
        /// </summary>
        public void Petted(DateTime now, MoraleConfig c, string what = MoraleWhy.Pat)
        {
            double d = 0;
            lock (_sync)
            {
                bool fresh = !Later.Within(_lastPetGain, now, TimeSpan.FromMinutes(c.PetGainCooldownMinutes));
                if (fresh) _lastPetGain = now;
                double gain = fresh ? c.PetGain : 0;
                if (what != MoraleWhy.Raised) LastUserTalk = now;
                d = what == MoraleWhy.Raised ? TalkLocked(gain, c) : CareLocked(what is MoraleWhy.Pat or MoraleWhy.Body ? "摸" : what, gain, null, c, now);
            }
            Move(d, what);   // 冷却里也发（d = 0）：飘一个不带数字的小心，让他知道她感觉到了
        }
        private DateTime _lastPetGain = DateTime.MinValue;

        /// <summary>他喂她吃了东西（他在电脑前时，见 <see cref="Moments.FedByHim"/>）：算理她——不冷落、心气小涨（cooldown 内只算一次）。</summary>
        public void Fed(DateTime now, MoraleConfig c, double amount, double cooldownMinutes, string what = MoraleWhy.Fed)
        {
            double d = 0;
            lock (_sync)
            {
                bool fresh = !Later.Within(_lastFeedGain, now, TimeSpan.FromMinutes(cooldownMinutes));
                if (fresh) _lastFeedGain = now;
                LastUserTalk = now;
                d = CareLocked("喂", fresh ? Math.Max(0, amount) : 0, null, c, now);
            }
            Move(d, what);
        }
        private DateTime _lastFeedGain = DateTime.MinValue;

        /// <summary>
        /// 心愿成真（他买给她心愿单上的东西）：心气 +TreatGain，越难得的加得越多，最难得的直接加满；之后「心满意足」一阵（<see cref="ContentMinutes"/>）。
        /// 伤着心时算哄了一下；难得的（level 过半）当场就哄好了。
        /// </summary>
        /// <param name="level">有多难得，0~1（<see cref="LolisChat.Kernel.Journal.Reward.Level"/>）。</param>
        public void Treat(MoraleConfig c, string reason, double level = 0)
        {
            double d;
            level = Math.Clamp(level, 0, 1);
            lock (_sync)
            {
                double before = Value;
                if (_hurt.On && level >= 0.5) HealLocked(c);
                CareLocked(MoraleWhy.Wish, c.TreatGain, reason, c, Clock);
                if (!_hurt.On)
                {
                    double to = before + (100 - before) * level;
                    if (to > Value) { double more = to - Value; Value = to; AfterAdd(more, reason); }
                    if (c.ContentHours > 0) _content = Math.Max(_content, c.ContentHours * 60 * (1 + level));
                }
                d = Value - before;
            }
            Move(d, MoraleWhy.Wish);
        }

        /// <summary>
        /// 小委托完成、贴贴成功这类奖励：心气 +amount（高位照常打折）。
        /// 委托完成、到了里程碑不算哄：「起来走走」「早点睡」他离开、熄屏就算做到了，日子到了也不用他做什么，都不是在理她；真理她的那些（摸摸、夸夸）做的时候已经算过。
        /// </summary>
        public void Reward(MoraleConfig c, double amount, string what)
        {
            double d;
            lock (_sync) d = what is MoraleWhy.QuestDone or MoraleWhy.Milestone ? TalkLocked(amount, c) : CareLocked(what, amount, null, c, Clock);
            Move(d, what);
        }

        /// <summary>随口提的小委托过期没做：小小失落（软扣分，受下限保护）。「不理她会失落」关着时不扣。</summary>
        public void Letdown(MoraleConfig c, double amount, string what)
        {
            if (!c.Neglect || ContentMinutes > 0 && !IsHurt) return;
            double d; lock (_sync) d = AddSoftLocked(-Math.Abs(amount), "随口提的小要求他没理", c); Move(d, what);
        }

        public void Answered(MoraleConfig c, bool late = false) { double d; lock (_sync) d = TalkLocked(c.AnsweredGain, c); Move(d, late ? MoraleWhy.AnsweredLate : MoraleWhy.Answered); }

        /// <summary>主动说的话被晾着：软扣分、心情跟着掉一点。「不理她会失落」关着时什么都不做。</summary>
        public void Ignored(MoraleConfig c)
        {
            if (!c.Neglect || ContentMinutes > 0 && !IsHurt) return;
            double d; lock (_sync) d = AddSoftLocked(-c.IgnoredLoss, "主动说的话他没理", c); Move(d, MoraleWhy.Ignored); Sadden(c);
        }

        /// <summary>
        /// 心气被一件具体的事挪动了（给飘字、聊天记录小标签）：实际变化量（打折、下限之后；摸头冷却里是 0）、事由。
        /// 时间推进（高兴回落、冷落慢慢掉）不发。在锁外触发。
        /// </summary>
        public event Action<double, string> Moved;

        private void Move(double delta, string what)
        {
            try { Moved?.Invoke(delta, what); } catch { }
            Turned();
        }

        /// <summary>
        /// 她受了委屈（被凶、被晾、低分），VPet 的心情也掉一点：参数是心情上限的比例（0.03 = 掉 3%）。只往下带，不往上加：官方不许 mod 直接给收益。
        /// 在锁外触发；订阅方去改 VPet 存档（要切 UI 线程就 BeginInvoke，别同步等）。冷落慢慢扣的不触发。
        /// </summary>
        public event Action<double> FeelingDropped;

        private void Sadden(MoraleConfig c)
        {
            if (!c.FeelingLink || c.FeelingDown <= 0) return;
            try { FeelingDropped?.Invoke(c.FeelingDown); } catch { }
        }

        /// <summary>
        /// 软扣分（他好久没说话、主动说的话没回）：最多扣到 SoftFloor，不会因为他忙了一整天就掉到 0。
        /// 只有被凶、被打低分这类他真的表了态的，才能往 SoftFloor 下面扣（没伤心时，什么都扣不过低落那条线）。
        /// </summary>
        private double AddSoftLocked(double delta, string reason, MoraleConfig c)
        {
            if (delta >= 0) return AddLocked(delta, reason, c);
            if (Value <= c.SoftFloor) return 0;
            return AddLocked(Math.Max(delta, c.SoftFloor - Value), reason, c);
        }

        /// <summary>没伤心、心气却在低落那条线下面（旧版存下来的，那时冷落半天就能低落）：抬回线上。返回是否抬过。</summary>
        public bool LiftToLine(MoraleConfig c)
        {
            lock (_sync)
            {
                if (_hurt.On || Value >= c.LookLowBelow) return false;
                Value = c.LookLowBelow;
                return true;
            }
        }

        public void Scored(int score, MoraleConfig c)
        {
            double d = double.NaN;
            lock (_sync)
            {
                if (score <= 4) d = AddLocked(-c.LowScoreLoss, "说的话被他打了低分", c);
                else if (score >= 8) d = CareLocked(MoraleWhy.HighScore, c.HighScoreGain, "说的话被他打了高分", c, Clock);
            }
            if (!double.IsNaN(d)) Move(d, score <= 4 ? MoraleWhy.LowScore : MoraleWhy.HighScore);
            if (score <= 4) Sadden(c);
        }

        private bool _reasonNegative;

        /// <summary>高于平常时往上加的量打折：越接近 100 越难涨（平常值处不打折，100 处打到 MinGainFactor）。</summary>
        public static double GainFactor(double value, MoraleConfig c)
        {
            if (!c.DiminishGains || value <= c.Start) return 1;
            return Math.Clamp((100 - value) / Math.Max(1, 100 - c.Start), c.MinGainFactor, 1);
        }

        /// <summary>返回实际挪动了多少（打折、夹到 0~100 之后）。</summary>
        private double AddLocked(double delta, string reason, MoraleConfig c)
        {
            double before = Value;
            if (delta > 0) delta *= GainFactor(Value, c) * (Value < MoraleBand.NormalFrom ? Math.Max(1, c.LowGainBoost) : 1);
            Value = Math.Clamp(Value + delta, 0, 100);
            if (delta < 0 && !_hurt.On) Value = Math.Max(Value, Math.Min(before, c.LookLowBelow));   // 没伤心：什么都扣不过低落那条线
            AfterAdd(delta, reason);
            return Value - before;
        }

        private void AfterAdd(double delta, string reason)
        {
            // 往下掉时记住原因；回到平常范围就把原因清掉
            if (delta < 0 && reason != null) { Reason = reason; _reasonNegative = true; }
            else if (delta > 0 && reason != null && Value >= MoraleBand.NormalTo) { Reason = reason; _reasonNegative = false; }
            // 往上走了而原因还是之前那句坏事（比如「主动说的话他没理」），那句已经过去了：清掉，别挂成「挺高兴（他没理）」
            else if (delta > 0 && _reasonNegative && Value >= MoraleBand.NormalFrom) { Reason = null; _reasonNegative = false; }
            if (MoraleBand.IsNormal(Value)) { Reason = null; _reasonNegative = false; }
        }

        /// <summary>开口欲的涨速倍率。</summary>
        public double Rate(MoraleConfig c) => c.Enabled ? MoraleBand.Of(Value, c.LowStyle).Rate : 1;

        /// <summary>心气低时的样子（<see cref="MoraleStyle"/>）：陪伴每拍从设置里抄过来，给只拿得到心气、拿不到设置的地方（状态栏、聊天页）用。</summary>
        public string Style { get; set; } = MoraleStyle.Persona;

        /// <summary>现在在哪一档（给状态栏和设置页看）。</summary>
        public string Level { get { lock (_sync) return ContentLocked && Value >= MoraleBand.NormalTo ? "心满意足" : MoraleBand.Of(Value, Style).Name; } }

        /// <summary>给他看的说法（状态栏、设置页、事件簿）：哪一档、为什么；低落时加一句要哄。</summary>
        public string Plain(MoraleConfig c)
        {
            string word = Word(c);
            string text = word == null ? Level : word.Replace("心气：", "").Split('；')[0];
            int left = ComfortsLeft(c);
            return left > 0 ? text + $"，要哄才会好（还差 {left} 下）" : text;
        }

        /// <summary>实况行里的那个词；平常时返回 null（不打扰）。高兴的档位刚碰上坏事（还没掉下来）也不提，免得「挺高兴（刚被他凶了）」。</summary>
        public string Word(MoraleConfig c)
        {
            if (!c.Enabled) return null;
            double v; string r; bool bad, hurt;
            lock (_sync) { v = Value; r = Reason; bad = _reasonNegative; hurt = _hurt.On; }
            if (MoraleBand.IsNormal(v) || (v >= MoraleBand.NormalTo && bad)) return null;
            var band = MoraleBand.Of(v, c.LowStyle);
            return "心气：" + band.Text + (string.IsNullOrEmpty(r) ? "" : "（" + r + "）") + (band.Note == null ? "" : "；" + band.Note) + (hurt ? "；" + NeedsCare : "");
        }

        private const string NeedsCare = "还没缓过来，在等他来哄；他有正事、有难处时照样认真帮他";
    }
}
