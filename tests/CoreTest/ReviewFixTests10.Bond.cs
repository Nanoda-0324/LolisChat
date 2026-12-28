#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Features.Memory;
using Api = LolisChat.LolisChatApi;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixRewardCommit()
    {
        using var temp = new PaintSandbox();
        string dir = temp.Next(), wish = Path.Combine(dir, "wish.json"), quests = Path.Combine(dir, "quests.json");
        var now = new DateTime(2026, 12, 26, 14, 0, 0);
        var journal = new JournalBook(dir, new ManualClock(now));
        var w = new Wishlist(wish);
        w.Refresh(new[] { new Wishlist.Item { Name = "虚构", Type = "Gift", Price = 12 } }, now.AddHours(-1), new Random(1));
        using (Hold(wish, FileShare.Read))
            Check(!w.Ate("虚构", now) && w.Now.Name == "虚构", "心愿没存上，不发奖也不清空");
        w = new Wishlist(wish);
        w.Ate("虚构", now);
        w = new Wishlist(wish);
        Check(!w.Now.Rewarded && w.Now.LastFulfilled == "虚构", "心愿刚完成就中断，重启有待发记录");
        var b = new QuestBook(quests);
        var q = new Quest { Kind = QuestKind.Ask, Announced = true, Daily = true, IssuedAt = now.AddMinutes(-5), Deadline = now.AddHours(1) };
        b.Issue(q);
        using (Hold(quests, FileShare.Read))
            Check(b.Judge(q.Id, "好", now, out _) == null && b.State.Stickers.Count == 0 && b.Active().Count == 1, "判定没存上，不发奖也不贴纸");
        b = new QuestBook(quests);
        b.Judge(q.Id, "好", now, out _);
        string file = Path.Combine(dir, "2026-12.jsonl");
        File.WriteAllText(file, "");
        using (Hold(file, FileShare.Read))
        {
            b.Award(journal, b.State.History.Single());
            w.Award(journal, "虚构", new Reward(), retry: true);
        }
        Check(journal.Recent(10).Count == 0, "事件簿拒写时不提前通知奖励");
        for (int i = 0; i < 2; i++)
        {
            new QuestBook(quests).RetryRewards(journal, now.AddMinutes(1));
            using (Hold(wish, FileShare.Read)) new Wishlist(wish).Award(journal, "虚构", new Reward(), retry: true);
        }
        Check(journal.Recent(10, JournalKinds.QuestDone).Single().Get(JournalKeys.QuestId) == q.Id
            && journal.Recent(10, JournalKinds.WishMet).Count == 1, "贴纸和待发心愿重启补记，两次只发一份");
    }

    private static void FixUnlockSwitch()
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Bond/QuestModule.cs"));
        int send = text.IndexOf("await _k.Muse.AskAsync(", text.IndexOf("void OfferUnlock(", StringComparison.Ordinal), StringComparison.Ordinal);
        int done = text.IndexOf("_book.UnlockDone(", send, StringComparison.Ordinal);
        Check(text[send..done].Contains("!Cfg.Enabled || !Cfg.Unlocks"), "小约定返回后先查开关再写入");
    }

    private static void FixQuestDelivery()
    {
        using var temp = new PaintSandbox();
        string path = Path.Combine(temp.Next(), "quests.json");
        var b = new QuestBook(path);
        var now = new DateTime(2026, 12, 26, 11, 0, 0);
        b.QueueNote("同一原因");
        b.QueueNote("同一原因");
        b.QueueUnlock(10);
        bool Note() => b.BeginNote("同一原因");
        bool UnlockNow() => b.BeginUnlock(10);
        using (Hold(path, FileShare.Read))
            Check(!Note() & !UnlockNow(), "受理写不进委托簿，不请求纸条或约定");
        Check(Note() && UnlockNow(), "解除占用后两笔都可受理");
        using (Hold(path, FileShare.Read))
        {
            Check(!b.KeepNote("同一原因", "字条", now), "结果没存好时不展示纸条");
            Check(b.UnlockDone(10, "称呼", now) == null, "结果没存好时不宣布约定");
        }
        var back = new QuestBook(path);
        Check(back.State.PendingNotes.Count == 1 && back.PeekUnlock() == null, "结果写失败重启不重发，也不吞同名的下一笔");
        b.FlushDelivery();
        back = new QuestBook(path);
        Check(back.State.Notes.Count == 1 && back.State.Unlocks.Count == 1 && back.State.PendingNotes.Count == 1, "只重试保存内容，未重复请求");
        Check(back.BeginNote("同一原因"), "同原因的下一笔能受理");
        back.ReturnNote("同一原因");
        back.QueueUnlock(30);
        Check(back.BeginUnlock(30), "另一档小约定能受理");
        back.ReturnUnlock(30);
        var refused = new QuestBook(path);
        Check(refused.PeekUnlock()?.at == 30 && refused.State.PendingNotes.Count == 1, "预算拒绝，两种待办都能重新取到");
    }

    private static void FixForgottenHint()
    {
        using var temp = new PaintSandbox();
        var at = new DateTime(2026, 12, 26, 12, 0, 0);
        string path = Path.Combine(temp.Next(), "rapport.json");
        StateFile<RapportState> Load() => new StateFile<RapportState>(path, JsonOptions.Data);
        var file = Load();
        var s = file.Value;
        Rapport.Learn(s, "蓝气球", "虚构解释", at.AddDays(-1), new[] { "蓝气球" }, _ => 0);
        var queued = Rapport.Heard(s, "蓝气球", at).word!;
        string? Take() => Rapport.Take(s, Rapport.Key(queued.Say), at);
        Check(file.Save() && Take()!.Contains("虚构解释"), "仍在词表里时可取当前解释");
        var retry = new SaveRetry(file.Save, new ManualClock(at));
        using (Hold(path, FileShare.Read))
        {
            Rapport.Forget(s, "蓝 气球！");
            retry.Mark();
            Check(!retry.Flush(now: true) && Take() == null, "忘掉后即使保存失败也不能发送已排队的解释");
        }
        Check(retry.Flush(now: true) && Load().Value.Words.Count == 0, "解除占用后补存，重启不再有旧解释");
    }

    private static void FixJudgeArgs()
    {
        var now = new DateTime(2026, 12, 26, 14, 0, 0);
        var b = new QuestBook(null);
        Quest Ask(string id) => new Quest { Id = id, Kind = QuestKind.Water, Announced = true,
            IssuedAt = now, Deadline = now.AddHours(1) };
        b.Issue(Ask("one"));
        string shown = b.Fragment(now);
        bool Apply(string json, DateTime at)
        {
            using var doc = JsonDocument.Parse(json);
            var args = doc.RootElement;
            if (!b.JudgmentArgs(args, shown, out string id, out string comment)) return false;
            return b.Judge(id, comment, at, out _) != null;
        }
        const string single = """{"comment":"好"}""";
        Check(!Apply("""{"id":"one","comment":"好"}""", now.AddMinutes(-1)), "未到签发时刻不判定");
        foreach (string bad in new[] { "{}", "[]", """{"comment":4}""", """{"comment":" "}""",
            """{"id":[],"comment":"好"}""", """{"id":null,"comment":"好"}""", """{"id":"","comment":"好"}""",
            """{"id":false,"id":"one","comment":"好"}""" })
            Check(!Apply(bad, now) && b.State.Stickers.Count == 0, "畸形判定参数不勾选 " + bad);
        b.Issue(Ask("two"));
        shown = b.Fragment(now);
        Check(Apply("""{"id":"one","comment":"好"}""", now) && !Apply(single, now) && b.State.Stickers.Count == 1,
            "本轮展示两件，勾完一件后仍不能省略编号");
        shown = b.Fragment(now);
        Check(Apply(single, now) && !Apply(single, now) && b.State.Stickers.Count == 2, "新轮只展示一件可简写，重复不生效");
    }

    private static void FixWishIdentity()
    {
        var at = new DateTime(2026, 12, 26, 12, 0, 0);
        var gift = new Wishlist.Item { Name = "同名", Price = 100, Type = "Gift" };
        var other = new Wishlist.Item { Name = "同名", Price = 0, Type = "Snack" };
        var rng = new Random(1);
        var wish = new Wishlist(null);
        bool Give(Wishlist.Item item, params Wishlist.Item[] shop) => wish.Accept(item, shop, at);
        wish.Refresh(new[] { gift }, at, rng);
        Check(!Give(other, gift, other) && !Give(gift, gift, gift), "同名零价零食、无法区分的两件都不兑现");
        Check(Give(gift, gift, other), "唯一匹配的礼物可兑现");
        var stale = new Wishlist(null);
        stale.Refresh(new[] { gift }, at, rng);
        stale.Refresh(Array.Empty<Wishlist.Item>(), at.AddDays(4), rng);
        Check(stale.Now.Name == gift.Name, "物品表暂时是空的，保留原心愿");
        stale.Refresh(new[] { other }, at.AddDays(4), rng);
        Check(stale.Now.Name == null, "确认原物下架，没有替代品也撤下");
        var old = new Wishlist(null);
        old.Now.Name = gift.Name;
        old.FillType(new[] { gift, new Wishlist.Item { Name = "同名", Price = 100, Type = "Meal" } });
        Check(old.Now.Type == null, "旧档无类别，不凭第一件同名物推断");
    }
}
