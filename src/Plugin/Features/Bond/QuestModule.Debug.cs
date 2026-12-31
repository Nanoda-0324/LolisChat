using System;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>委托的调试命令：看手上的、马上出一道、收回、试说。</summary>
    internal sealed partial class QuestModule
    {
        private void RegisterCommands() => _k.Console.RegisterAsync("委托",
            "委托 [<种类> [daily] | 试说 <种类> [daily] [报喜] | 撤回 | note | unlock]：不带参数看手上的委托；<种类> 马上出一个（pat hold feed chat music sleep ask water walk，她会真的说出口）；"
            + "试说 = 只看她会怎么说，不说出口（花一个后台小请求；试说 note = 小纸条）；撤回 = 把最新那个还开着的收回（不奖不罚，没说出口的也不会再说）；note / unlock 排纸条或解锁（会真的进心愿簿）",
            args => args.Length > 1 && args[0] == "试说" ? Rehearse(string.Join(" ", args[1..]))
                : Task.FromResult(args.Length == 0 ? _host.QuestStatus() : args[0] == "撤回" ? DebugWithdraw() : DebugIssue(string.Join(" ", args), _k.Clock.Now)));

        /// <summary>
        /// 调试：马上出一个委托（种类 pat / hold / feed / chat / music / sleep / ask / water / walk，加 daily 是今日委托），
        /// 或者排一张小纸条（note）、排下一个解锁（unlock）——这两个会真的进心愿簿。返回结果。
        /// </summary>
        private string DebugWithdraw()
        {
            var q = _book.Withdraw();
            if (q == null) return "手上没有开着的委托";
            Log.Write($"小委托：撤回「{QuestText.Title(q)}」（不奖不罚）");
            return $"撤回了「{QuestText.Title(q)}」：不算完成也不算过期，不奖不罚";
        }

        internal string DebugIssue(string raw, DateTime now)
        {
            raw = (raw ?? "").Trim().ToLowerInvariant();
            if (raw.Contains("unlock"))
            {
                // 调试：直接排下一个解锁点（不改贴纸数）
                int at = QuestBook.NextUnlockAt(_book.State.Stickers.Count);
                _book.QueueUnlock(at);
                return $"排了一个解锁（{at} 枚：{Unlock.Label(QuestBook.UnlockKindAt(at))}）";
            }
            if (raw.Contains("note"))
            {
                _book.QueueNote("调试：试写一张");
                return "排了一张小纸条";
            }
            var q = DebugPick(raw, now);
            if (q == null) return $"「{raw}」出不了题";
            _book.Issue(q);
            OfferLine(q, report: false);
            return $"出题「{QuestText.Title(q)}」（{(q.Daily ? "今日委托" : "随口一句")}），排进开口仲裁，他看得见时说";
        }

        /// <summary>调试：照命令里写的种类出一道题，还不进委托簿。</summary>
        private Quest DebugPick(string raw, DateTime now)
        {
            var kind = Enum.GetValues(typeof(QuestKind)).Cast<QuestKind>().FirstOrDefault(k => raw.Contains(k.ToString().ToLowerInvariant()));
            var only = new QuestConfig { Disabled = Enum.GetNames(typeof(QuestKind)).Where(n => n != kind.ToString()).ToList() };
            var ctx = new QuestContext { Now = now, Morale = _k.World.Current.Morale, MusicSense = true, SittingMinutes = 180 };
            return QuestGen.Pick(raw.Contains("daily"), ctx, _rng, null, only);
        }

        /// <summary>调试：这道题（或者小纸条）她会怎么说。只看，不说出口、不进委托簿（花一个后台小请求）。</summary>
        private Task<string> Rehearse(string raw)
        {
            raw = raw.ToLowerInvariant();
            if (raw.Contains("note")) return _host.Rehearse("小纸条", NoteRequest("他今天把你托他的事做完了（投喂：零食），谢谢他", byUser: true));
            if (DebugPick(raw, _k.Clock.Now) is not { } q) return Task.FromResult($"「{raw}」出不了题");
            bool report = raw.Contains("报喜");
            return _host.Rehearse(QuestText.Title(q) + (report ? " 报喜" : ""), LineRequest(report ? QuestPrompts.Report(q, q.Daily && Cfg.Cuddle) : QuestPrompts.Announce(q), byUser: true));
        }
    }
}
