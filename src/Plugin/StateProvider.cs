using System;
using System.Globalization;
using System.Text;
using LolisChat.Core;
using VPet_Simulator.Windows.Interface;
using LolisChat.Features.Dialogue;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 每轮一行实况，拼在本轮 user 消息开头（不进 system，见 PromptAssembler）。
    /// 例：［实况 11-30 周一 17:20｜桌宠：空闲｜前台：chrome（窗口「某视频 - Google Chrome」）］
    /// </summary>
    internal sealed class StateProvider
    {
        private readonly IMainWindow _mw;
        private string _lastOtherApp; // VPet 自己在前台时，报上一个别的程序

        private readonly Func<DateTime> _now;

        public StateProvider(IMainWindow mw, Func<DateTime> now) { _mw = mw; _now = now; }

        public enum Kind { Normal, OneShot, SideOnly, Acts }
        private readonly System.Collections.Generic.List<(Func<string> f, Kind kind, bool raw)> _fragments = new System.Collections.Generic.List<(Func<string>, Kind, bool)>();

        /// <summary>
        /// 模块挂一段附加实况（如「刚干完：…」），按挂的顺序排在前台窗口后面。
        /// 返回 null/空就不显示。只在 Start 阶段挂（单线程），之后只读。
        /// 注意：这一行每轮都变、在最新 user 消息里，不影响缓存；但别往里塞长段落。
        /// </summary>
        /// <param name="raw">片段里是别人写的原文（书页这类）：不换称呼（<see cref="Who"/>）。</param>
        public void AddFragment(Func<string> fragment, bool raw = false) => _fragments.Add((fragment, Kind.Normal, raw));

        /// <summary>
        /// 一次性片段：读一次就清掉（或读了会记次数、记「提过了」）。只给他那边的对话轮用，
        /// 嘀咕这类旁路请求拼实况时跳过它们，免得把该在下次对他说话时出现的提醒先吃掉。
        /// </summary>
        public void AddOneShot(Func<string> fragment, bool raw = false) => _fragments.Add((fragment, Kind.OneShot, raw));

        /// <summary>只给旁路请求（嘀咕）看的片段：不消耗任何东西的「偷看」版（比如书架当前那页、心愿）。</summary>
        public void AddSideOnly(Func<string> fragment, bool raw = false) => _fragments.Add((fragment, Kind.SideOnly, raw));

        /// <summary>说动作标签的片段：只给这回能标动作的请求看。写小报、回顾这类不许标的看到了会照着标，标签就印在正文里。</summary>
        public void AddActs(Func<string> fragment) => _fragments.Add((fragment, Kind.Acts, false));

        private readonly System.Collections.Generic.List<Func<string, string>> _replies = new System.Collections.Generic.List<Func<string, string>>();

        /// <summary>要看他这几句说了什么才定的片段（她自己开口的回合给的是 null）。同样只在 Start 阶段挂；旁路请求没有，排在最后。</summary>
        public void AddReply(Func<string, string> fragment) => _replies.Add(fragment);

        private readonly System.Collections.Generic.List<Func<bool>> _hideForeground = new System.Collections.Generic.List<Func<bool>>();

        /// <summary>任一条件为真时不报前台窗口（如他熄屏走了、开关关了）。同样只在 Start 阶段挂。</summary>
        public void AddForegroundGuard(Func<bool> hide) => _hideForeground.Add(hide);

        private bool ForegroundHidden()
        {
            foreach (var h in _hideForeground)
            {
                try { if (h()) return true; } catch { }
            }
            return false;
        }

        /// <summary>foreground = false：不报前台窗口（她自己开口的回合用——给了窗口标题，她就只会拿它当话头）。</summary>
        /// <param name="side">旁路请求（嘀咕）：跳过一次性片段，带上只给旁路看的片段。</param>
        /// <param name="acts">这回能不能标动作（<see cref="AddActs"/>）。</param>
        /// <param name="his">他这几句的原话（回他的那轮才有）。</param>
        /// <param name="once">一次性片段读到的记在这里：这一轮收回重发时再给进来，读过的还在。</param>
        public string Line(bool foreground = true, bool side = false, bool acts = true, string his = null, System.Collections.Generic.IDictionary<Func<string>, string> once = null)
        {
            var now = _now();
            var sb = new StringBuilder("［实况 ");
            sb.Append(now.ToString("MM-dd", CultureInfo.InvariantCulture)).Append(' ').Append(Txt.WeekDay(now)).Append(' ').Append(now.ToString("HH:mm", CultureInfo.InvariantCulture));
            string pet = PetState();
            if (pet != null) sb.Append("｜桌宠：").Append(pet);
            string fg = !foreground || ForegroundHidden() ? null : Foreground();
            if (fg != null) sb.Append("｜前台：").Append(fg);
            void Add(Func<string> f, bool raw)
            {
                string extra = null;
                try { extra = f(); } catch { }
                if (!raw) extra = Who.T(extra);   // 我们写的片段里指他的「他」按设置换；前台窗口标题、书页原文不换
                // 整行实况靠「［…］」和换行来认，片段里（书页、记忆、歌名）带了就会认错，换掉
                if (!string.IsNullOrWhiteSpace(extra)) sb.Append('｜').Append(Txt.OneLine(extra).Replace('［', '【').Replace('］', '】'));
            }
            foreach (var (f, kind, raw) in _fragments)
            {
                if (kind == (side ? Kind.OneShot : Kind.SideOnly) || kind == Kind.Acts && !acts) continue;
                Add(kind == Kind.OneShot && once != null ? () => once.TryGetValue(f, out string read) && !string.IsNullOrWhiteSpace(read) ? read : once[f] = f() : f, raw);
            }
            if (!side) foreach (var f in _replies) Add(() => f(his), raw: false);
            return sb.Append('］').ToString();
        }

        private string PetState()
        {
            try
            {
                var (raw, trip, where) = _mw.Dispatcher.Invoke(() =>
                {
                    var t = VPetTravel.Now(_mw);
                    return (_mw.Main.State.ToString(), t, VPetTravel.Destination(_mw, t));
                });
                if (raw == "Travel") return LolisChat.Features.Life.TripWords.OnRoad(trip, where);
                string doing = raw switch
                {
                    "Nomal" => "空闲",
                    "Work" => "在干活",
                    "Sleep" => "在睡觉",
                    _ => raw,
                };
                return LolisChat.Features.Life.TripWords.Aside(trip) is string aside ? doing + "；" + aside : doing;
            }
            catch { return null; }
        }

        private string Foreground()
        {
            var fg = Desktop.Foreground();
            if (fg == null) return _lastOtherApp;
            var (pid, proc, title) = fg.Value;
            if (pid == Environment.ProcessId) return _lastOtherApp == null ? null : "（正对着我）刚才在用 " + _lastOtherApp;
            return _lastOtherApp = ForegroundNote.Of(proc, title);   // 标题带不带，发出去的那一刻按发给谁定（PrivacyGuard.Filter）
        }
    }
}
