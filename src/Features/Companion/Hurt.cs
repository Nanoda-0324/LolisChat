#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>「伤了心」存在盘上的那份（proactive_state.json 里的 Hurt）。</summary>
    public sealed class HurtState
    {
        public bool On { get; set; }
        /// <summary>是被晾着伤的心；false = 被凶的。</summary>
        public bool Neglected { get; set; }
        /// <summary>连着几天他在电脑前、却没理过她。</summary>
        public int Days { get; set; }
        /// <summary>正在算的那天，和那天他在电脑前却没理她的分钟数。</summary>
        public string? Day { get; set; }
        public double Minutes { get; set; }
        /// <summary>最近几次凶她的时刻；哄她一下抵掉一次。</summary>
        public List<DateTime> Scolds { get; set; } = new List<DateTime>();
        /// <summary>伤心以后哄了几下（又凶她就退一下）。</summary>
        public int Comforts { get; set; }

        /// <summary>抄一份去存盘：存的时候这边还在记账。</summary>
        public HurtState Copy() => new HurtState { On = On, Neglected = Neglected, Days = Days, Day = Day, Minutes = Minutes, Scolds = new List<DateTime>(Scolds), Comforts = Comforts };
    }

    /// <summary>
    /// 她什么时候算伤了心。样子低落（低落的站姿、动作、压低 VPet 心情）只看这个记号，不看心气的数：
    ///   · 进去只有两条路：连着好几天他在电脑前却没理过她；一天里凶她好几次。平常的扣分到低落那条线就停住。
    ///   · 出来只有一条路：他来哄，哄够几下。睡觉、过几天、重启、心气自己涨回来都不算好。
    /// 只管记账，心气的数在 <see cref="Morale"/> 里，也由它上锁。纯逻辑。
    /// </summary>
    public sealed class Hurt
    {
        /// <summary>一天里他在电脑前满这么多分钟、又没理过她，才算晾了一天。</summary>
        public const double DayMinutes = 60;
        /// <summary>这么多小时以内凶她的算在一起。</summary>
        public const double ScoldHours = 24;
        /// <summary>一口气骂的几句算一次：隔这么多分钟才算下一次。</summary>
        public const double ScoldGapMinutes = 3;
        /// <summary>同一种哄法隔这么多分钟才再算一下，换一种（道歉、摸头、喂她……）马上算。</summary>
        public const double ComfortGapMinutes = 1;

        private readonly Dictionary<string, DateTime> _comforted = new Dictionary<string, DateTime>();

        public Hurt(HurtState? state = null)
        {
            State = state ?? new HurtState();
            State.Scolds ??= new List<DateTime>();
        }

        public HurtState State { get; }
        public bool On => State.On;

        /// <summary>他在电脑前、没理她的这几分钟。返回 true = 晾够 days 天了，这一下伤了心。days ≤ 0：不会因为没人理就伤心。</summary>
        public bool Alone(DateTime now, double minutes, int days)
        {
            if (On || days <= 0) return false;
            string day = BudgetBook.DayKey(now);
            if (State.Day != day) { State.Day = day; State.Minutes = 0; }
            if (State.Minutes >= DayMinutes) return false;   // 今天已经算过，或者今天理过她
            State.Minutes += minutes;
            return State.Minutes >= DayMinutes && ++State.Days >= days && Break(neglected: true);
        }

        /// <summary>他理她了（说话、摸、喂、一起玩……哪怕是凶她）：从头数，今天也不再算。</summary>
        public void Noticed(DateTime now)
        {
            State.Days = 0;
            State.Day = now.Year < 2 ? null : BudgetBook.DayKey(now);
            State.Minutes = DayMinutes;
        }

        /// <summary>凶了她一次。返回 true = 一天里凶够 times 次了，这一下伤了心。times ≤ 0：不会因为被凶就伤心。</summary>
        public bool Scolded(DateTime now, int times)
        {
            State.Scolds.RemoveAll(t => t > now || (now - t).TotalHours >= ScoldHours);
            if (State.Scolds.Count > 0 && (now - State.Scolds[^1]).TotalMinutes < ScoldGapMinutes) return false;
            State.Scolds.Add(now);
            if (On && State.Comforts > 0) State.Comforts--;
            return !On && times > 0 && State.Scolds.Count >= times && Break(neglected: false);
        }

        /// <summary>他哄了她一下：抵掉一次凶；伤着心的记一下。返回这一下算不算数（同一种刚算过的不算）。</summary>
        /// <param name="how">怎么哄的（说话、摸、喂……）。</param>
        public bool Comforted(string how, DateTime now)
        {
            if (_comforted.TryGetValue(how, out var last) && Later.Within(last, now, TimeSpan.FromMinutes(ComfortGapMinutes))) return false;
            _comforted[how] = now;
            if (State.Scolds.Count > 0) State.Scolds.RemoveAt(State.Scolds.Count - 1);
            if (On) State.Comforts++;
            return true;
        }

        /// <summary>好了：记号、之前的账一起清掉。</summary>
        public void Heal()
        {
            State.On = State.Neglected = false;
            State.Days = State.Comforts = 0;
            State.Scolds.Clear();
        }

        /// <summary>伤了心。</summary>
        public bool Break(bool neglected)
        {
            State.On = true;
            State.Neglected = neglected;
            State.Days = State.Comforts = 0;
            State.Scolds.Clear();
            _comforted.Clear();
            return true;
        }
    }
}
