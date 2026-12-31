#nullable enable
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text.Json;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Budget
{
    /// <summary>
    /// 花钱的几类。他自己发起的聊天不在这里——他找她说话永远不拦。
    /// </summary>
    public enum CostKind
    {
        /// <summary>她自己开口的一整轮对话（主动搭话）。</summary>
        Proactive,
        /// <summary>旁路请求（嘀咕、委托的一句、写纸条、选题……）。</summary>
        Side,
        /// <summary>看图。</summary>
        Vision,
        /// <summary>出图（最贵）。</summary>
        Image,
        /// <summary>联网搜索。</summary>
        Search,
    }

    public enum BudgetLevel
    {
        Thrifty,
        Balanced,
        Generous,
    }

    /// <summary>预算设置。档位决定各类每天的默认上限；细调里可以单独改某一类。</summary>
    [SettingsSection("budget", "连接与花费", "预算", Order = 3, Summary = "她自己发起的花费每天有上限，你找她聊天不算。")]
    public sealed class BudgetSettings
    {
        [Setting("预算档位", Options = "Thrifty=省钱|Balanced=平衡|Generous=尽兴", Hint = "每天的花费上限，凌晨 4 点重新计算")]
        public BudgetLevel Level { get; set; } = BudgetLevel.Balanced;

        [Setting("她主动搭话每天最多", Unit = "次", Hint = "0 表示按档位", Level = SettingLevel.Tune, Min = 0, Max = 1000, Keywords = "她主动开口每天最多")]
        public int ProactivePerDay { get; set; }

        [Setting("后台小请求每天最多", Unit = "次", Hint = "比如自言自语、发布委托、写纸条，0 表示按档位", Level = SettingLevel.Tune, Min = 0, Max = 5000, Keywords = "旁路")]
        public int SidePerDay { get; set; }

        [Setting("看图每天最多", Unit = "张", Hint = "0 表示按档位", Level = SettingLevel.Tune, Min = 0, Max = 1000)]
        public int VisionPerDay { get; set; }

        [Setting("出图每天最多", Unit = "张", Hint = "0 表示按档位", Level = SettingLevel.Tune, Min = 0, Max = 500, Costs = true)]
        public int ImagePerDay { get; set; }

        [Setting("联网搜索每天最多", Unit = "次", Hint = "0 表示按档位", Level = SettingLevel.Tune, Min = 0, Max = 1000)]
        public int SearchPerDay { get; set; }
    }

    /// <summary>
    /// 花费账房：她自己要花钱之前先来问一声。按类别每天有上限（「今天」从凌晨 4 点算起），超了就拒绝，调用方去降级。
    /// 计数存盘（state\budget.json），重启不清零。线程安全。
    ///
    /// 用法：<c>if (!budget.TryUse(CostKind.Image, "学画画", out var why)) { 降级; }</c>；
    /// 请求最后没发出去（比如还没调就出错了）用 <see cref="Refund"/> 退回。
    /// </summary>
    public sealed class BudgetBook
    {
        private sealed class Ledger
        {
            public string Day { get; set; } = "";
            public Dictionary<CostKind, int> Used { get; set; } = new Dictionary<CostKind, int>();
        }

        private readonly object _sync = new object();
        private readonly string? _path;
        private readonly IClock _clock;
        private readonly Func<BudgetSettings> _settings;
        private readonly ILog _log;
        private readonly HashSet<CostKind> _warned = new HashSet<CostKind>();
        private Ledger _ledger;
        /// <summary>账本文件在但没读到（被占着）：有上限的那几类先不放行，等读到了再说（不然重启后从零数，当天能超限）。</summary>
        private bool _unread;

        public BudgetBook(string? statePath, IClock clock, Func<BudgetSettings> settings, ILog? log = null)
        {
            _path = statePath;
            _clock = clock;
            _settings = settings;
            _log = log ?? NullLog.Instance;
            _ledger = Load();
        }

        /// <summary>某一类今天第一次到上限（界面上提醒一次）。</summary>
        public event Action<CostKind>? Exhausted;

        /// <summary>「今天」从凌晨 4 点算起（夜猫子过了零点还算前一天）。</summary>
        public static string DayKey(DateTime now) => (now.Hour < 4 ? now.Date.AddDays(-1) : now.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>各档的默认上限（0 = 不限）。平衡档比平时的用量宽得多（实测一天主动开口 5~8 次、旁路十几到三十次、出图 0~3 张）。</summary>
        public static int DefaultCap(BudgetLevel level, CostKind kind) => (level, kind) switch
        {
            (BudgetLevel.Thrifty, CostKind.Proactive) => 15,
            (BudgetLevel.Thrifty, CostKind.Side) => 40,
            (BudgetLevel.Thrifty, CostKind.Vision) => 8,
            (BudgetLevel.Thrifty, CostKind.Image) => 3,
            (BudgetLevel.Thrifty, CostKind.Search) => 8,
            (BudgetLevel.Balanced, CostKind.Proactive) => 40,
            (BudgetLevel.Balanced, CostKind.Side) => 150,
            (BudgetLevel.Balanced, CostKind.Vision) => 30,
            (BudgetLevel.Balanced, CostKind.Image) => 12,
            (BudgetLevel.Balanced, CostKind.Search) => 40,
            (BudgetLevel.Generous, CostKind.Image) => 40,
            _ => 0,
        };

        /// <summary>今天这一类的上限（0 = 不限）：细调里单独写了就按写的，没写按档位。</summary>
        public int Cap(CostKind kind)
        {
            var s = _settings();
            int custom = kind switch
            {
                CostKind.Proactive => s.ProactivePerDay,
                CostKind.Side => s.SidePerDay,
                CostKind.Vision => s.VisionPerDay,
                CostKind.Image => s.ImagePerDay,
                CostKind.Search => s.SearchPerDay,
                _ => 0,
            };
            return custom > 0 ? custom : DefaultCap(s.Level, kind);
        }

        public int Used(CostKind kind)
        {
            lock (_sync) { Roll(); return _ledger.Used.TryGetValue(kind, out int n) ? n : 0; }
        }

        /// <summary>还能用几次（不限返回 int.MaxValue）。</summary>
        public int Remaining(CostKind kind)
        {
            int cap = Cap(kind);
            return cap <= 0 ? int.MaxValue : Math.Max(0, cap - Used(kind));
        }

        /// <summary>要花一次：没到上限就记上、返回 true；到了返回 false，why 写原因（第一次到上限时写日志、触发 Exhausted）。</summary>
        public bool TryUse(CostKind kind, string purpose, out string? why) => TryUse(kind, purpose, out why, out _);

        /// <summary>同上，另外给出记在哪一天的账上（凌晨 4 点分天）：退回时带上它，跨了天的不退（不然昨天的请求会退掉今天的额度）。</summary>
        public bool TryUse(CostKind kind, string purpose, out string? why, out string day)
        {
            day = "";
            int cap = Cap(kind);
            bool first = false;
            lock (_sync)
            {
                if (_unread) _ledger = Load();
                Roll();
                _ledger.Used.TryGetValue(kind, out int used);
                if (cap > 0 && _unread)
                {
                    why = $"预算账本暂时无法读取，{Word(kind)}暂不发送（恢复后再发送）";
                    return false;
                }
                if (cap > 0 && used >= cap)
                {
                    why = $"今天的{Word(kind)}已经用满 {cap} 次（预算档位：{Word(_settings().Level)}）";
                    first = _warned.Add(kind);
                }
                else
                {
                    _ledger.Used[kind] = used + 1;
                    // 有上限的：这一次记不进账本就不算数、不放行（不然重启后这次没记过，当天能超限）
                    if (!Save() && cap > 0)
                    {
                        _ledger.Used[kind] = used;
                        why = $"预算账本未能保存，{Word(kind)}暂不发送";
                        return false;
                    }
                    why = null;
                    day = _ledger.Day;
                    return true;
                }
            }
            if (first)
            {
                _log.Write("账房", $"{why}，「{purpose}」这类先降级，明天 4 点重置");
                try { Exhausted?.Invoke(kind); } catch (Exception ex) { _log.Write("账房", "通知出错：" + ex.Message); }
            }
            return false;
        }

        /// <summary>要花一次，没额度就抛 <see cref="OverBudgetException"/>（出图、搜索这类「花一次算一次」的地方用：调用方按降级处理，别当成接口坏了）。</summary>
        /// <returns>记在哪一天的账上（退回时带上）。</returns>
        public string Use(CostKind kind, string purpose)
        {
            if (!TryUse(kind, purpose, out string? why, out string day)) throw new OverBudgetException(kind, why);
            return day;
        }

        /// <summary>记上了但最后没花出去：退回一次。day 是记账时拿到的那天；已经过了 4 点换了一天就不退。</summary>
        public void Refund(CostKind kind, string? day = null)
        {
            lock (_sync)
            {
                Roll();
                if (day != null && day != _ledger.Day) return;
                if (_ledger.Used.TryGetValue(kind, out int used) && used > 0) { _ledger.Used[kind] = used - 1; Save(); }
            }
        }

        public static string Word(CostKind kind) => kind switch
        {
            CostKind.Proactive => "主动搭话",
            CostKind.Side => "后台小请求",
            CostKind.Vision => "看图",
            CostKind.Image => "出图",
            CostKind.Search => "联网搜索",
            _ => kind.ToString(),
        };

        public static string Word(BudgetLevel level) => level switch
        {
            BudgetLevel.Thrifty => "省钱",
            BudgetLevel.Balanced => "平衡",
            BudgetLevel.Generous => "尽兴",
            _ => level.ToString(),
        };

        /// <summary>过了凌晨 4 点就换新的一天（锁里调）。</summary>
        private void Roll()
        {
            string today = DayKey(_clock.Now);
            if (_ledger.Day == today || _ledger.Day == DayKey(_clock.Now.AddDays(1))) return;   // 账上是明天：时钟刚往回校过，接着用这本，不白送一天的量
            _ledger = new Ledger { Day = today };
            _warned.Clear();
            Save();
        }

        /// <summary>读账本。暂时读不到：记着 _unread，下次要花钱时再读；坏了：坏的另存一份，从零开始。</summary>
        private Ledger Load()
        {
            if (_path == null) { _unread = false; return new Ledger(); }
            var r = AtomicFile.ReadJson<Ledger>(_path, KernelJson.State);
            bool was = _unread;
            _unread = !r.CanOverwrite;
            if (_unread && !was) _log.Write("账房", "计数暂时读不到，有上限的先不放行：" + r.Error);
            else if (!_unread && was) _log.Write("账房", "计数读到了，照常记账");
            if (r.State == ReadState.Damaged) _log.Write("账房", "计数坏了（坏的另存了一份），从零开始：" + r.Error);
            return r.Value ?? new Ledger();
        }

        /// <summary>写账本；没读到原来的账本时不写（免得把它盖掉）。返回写没写上。</summary>
        private bool Save()
        {
            if (_path == null) return true;
            if (_unread) return false;
            if (AtomicFile.TryWrite(_path, JsonSerializer.Serialize(_ledger, KernelJson.State), keepBackup: false, out string? error)) return true;
            _log.Write("账房", "计数保存失败：" + error);
            return false;
        }
    }
}
