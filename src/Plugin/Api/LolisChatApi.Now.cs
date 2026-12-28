#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
using LolisChat.Plugin;

namespace LolisChat
{
    /// <summary>协议第 2 版加的：当场就办的几件事——说一句写好的话、做个动作、打开主面板、问她现在怎么样、她那边有事时叫你一声。都不调模型、不花钱。</summary>
    public static partial class LolisChatApi
    {
        private static readonly TimeSpan SayEvery = TimeSpan.FromMinutes(1), SayWithin = TimeSpan.FromMinutes(5), UiPatience = TimeSpan.FromSeconds(3);
        private static readonly Dictionary<string, DateTime> LastSay = new Dictionary<string, DateTime>(StringComparer.Ordinal);   // 锁 Sync
        private static readonly ConcurrentDictionary<string, Action<string, string>> Ears = new ConcurrentDictionary<string, Action<string, string>>(StringComparer.Ordinal);

        /// <summary>
        /// 让她照原话说一句（text 是台词，200 字以内）；action 是一起做的动作（<see cref="Actions"/> 里的名字），不要就 null。
        /// 他看得见、她醒着、没让她安静时才说，五分钟内没轮上就算了。每个 mod 一分钟最多一句，没说出口又来一句就换成新的。返回收下了没有。
        /// 想让她用自己的口吻说，用 <see cref="Suggest"/>。
        /// </summary>
        public static bool Say(string owner, string text, string? action = null)
        {
            try
            {
                string who = OwnerName(owner), line = (text ?? "").Trim();
                if (line.Length == 0 || Host()?.Kernel is not { } k || !k.MayLead) return false;
                var now = k.Clock.Now;
                lock (Sync)
                {
                    if (LastSay.TryGetValue(who, out var last) && now >= last && now - last < SayEvery) return false;
                    LastSay[who] = now;
                }
                line = Txt.Brief(line, 200);
                string? mood = MoodActions.Find(action ?? "") == null ? null : action;
                k.Voice.Offer(new Utterance("mod：" + who, _ => Task.FromResult<SpokenLine?>(new SpokenLine(line)
                {
                    Mood = mood, Tag = "mod", HistoryStub = Who.T($"［系统·转告｜别的 mod「{who}」请你跟他说的］"),
                }))
                {
                    Key = "mod原话:" + who, Expires = now + SayWithin, NeedsAwake = true,
                    Dropped = why => Log.Write($"mod 接口：「{who}」请她说的原话作罢（{why}）"),
                });
                Log.Write($"mod 接口：「{who}」请她说原话：{Txt.Brief(line, 60)}");
                return true;
            }
            catch (Exception ex) { Log.Write("mod 接口：Say 出错 " + ex.Message); return false; }
        }

        /// <summary>让她马上做一个动作（名字见 <see cref="Actions"/>）。睡着、走着路、被拎着时做不了。返回做了没有。</summary>
        public static bool Act(string action) => OnUi(host => MoodActions.Find(action ?? "") != null && host.Speech.ActNow(action), false);

        /// <summary>她现在做得出来的动作（跟着形象包、动作包和她低落没低落变）。</summary>
        public static string[] Actions() => OnUi(host => MoodActions.All.Select(a => a.Tag).Distinct().Where(host.Speech.CanAct).ToArray(), Array.Empty<string>());

        /// <summary>打开主面板的一栏：聊天、回忆册、相册、她的一天、日历、小铺、工作台、设置。没有这一栏、小铺关着返回 false。</summary>
        public static bool Open(string page)
        {
            string tab = (page ?? "").Trim();
            if (!SlashActions.PanelTabs.Contains(tab)) return false;
            return OnUi(host =>
            {
                if (!MainPanel.Has(host, tab)) return false;
                if (tab == MainPanel.Workbench) WorkbenchView.Open(host); else MainPanel.Open(host, tab);
                return true;
            }, false);
        }

        /// <summary>
        /// 她现在怎么样，没启动好时是空的。键：name 名字；activity 在干什么（Idle / Working / Studying / Playing / Sleeping / Traveling / Other）、activityName 那件活叫什么；
        /// morale 心气 0～100、moraleLevel 心气档位、low 低落没有；canSee 他看不看得见她；quiet 是不是该安静（安静时段、让她安静一会儿）。真假写成 true / false，数字用小数点。
        /// </summary>
        public static IReadOnlyDictionary<string, string> Status()
        {
            var now = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                if (Host() is not { Kernel: { } k } host) return now;
                WorldSnapshot w = k.World.Current;
                string Yes(bool b) => b ? "true" : "false";
                now["name"] = Who.Name;
                now["activity"] = w.Activity.ToString();
                now["activityName"] = w.ActivityName ?? "";
                now["morale"] = w.Morale.ToString("0.#", CultureInfo.InvariantCulture);
                now["moraleLevel"] = host.Morale?.Level ?? "";
                now["low"] = Yes(host.Morale?.IsHurt == true);
                now["canSee"] = Yes(w.CanSee);
                now["quiet"] = Yes(!w.MayStart);
            }
            catch (Exception ex) { Log.Write("mod 接口：Status 出错 " + ex.Message); }
            return now;
        }

        /// <summary>
        /// 她那边有事时叫你一声：heard(种类, 一句说明)，种类见改装指南（life.start 开工、bond.quest.done 完成委托、bond.milestone 到了里程碑……）。聊天说了什么不告诉你。
        /// 在后台线程上来，抛了异常只记日志。同一个 owner 再登记就换成新的，传 null 等于不听了。
        /// </summary>
        public static bool Listen(string owner, Action<string, string>? heard)
        {
            string who = OwnerName(owner);
            if (heard == null) return Ears.TryRemove(who, out _);
            Ears[who] = heard;
            return true;
        }

        // 对外说明不引用事件簿正文。增加事件时，先决定是否公开，再同步改装指南。
        internal static string? PublicSummary(string kind) => kind switch
        {
            JournalKinds.MoraleMoved => "心气有变化",
            JournalKinds.MoraleBand => "心气换档",
            JournalKinds.Patted => "被摸了摸",
            JournalKinds.Raised => "被拎起来",
            JournalKinds.Ate => "吃了东西",
            JournalKinds.ActivityStarted => "开工",
            JournalKinds.ActivityEnded => "收工",
            JournalKinds.CraftStage => "手艺有进展",
            JournalKinds.Artifact => "完成作品",
            JournalKinds.BookPage => "翻了一页书",
            JournalKinds.TravelStarted => "出发旅行",
            JournalKinds.TravelEnded => "旅行回来",
            JournalKinds.TravelNote => "写了游记",
            JournalKinds.Recap => "写了回顾",
            JournalKinds.Focus => "完成一轮专心",
            JournalKinds.Errand => "办好了一件事",
            JournalKinds.Weather => "记录了天气",
            JournalKinds.Music => "听完音乐",
            JournalKinds.QuestIssued => "提出委托",
            JournalKinds.QuestDone => "完成委托",
            JournalKinds.QuestExpired => "委托过期",
            JournalKinds.Cuddled => "贴贴",
            JournalKinds.Sticker => "获得贴纸",
            JournalKinds.Note => "写了纸条",
            JournalKinds.Unlock => "有了新约定",
            JournalKinds.Shop => "小铺有变化",
            JournalKinds.WishMet => "实现心愿",
            JournalKinds.PlaySession => "玩了小游戏",
            JournalKinds.PlayReward => "获得小游戏奖励",
            JournalKinds.Milestone => "到了里程碑",
            _ => null,
        };

        private static void Heard(JournalEntry e)
        {
            string kind = e.Kind;
            if (Ears.IsEmpty || PublicSummary(kind) is not string text) return;
            foreach (var (who, heard) in Ears.ToArray())
                _ = Task.Run(() =>
                {
                    try { heard(kind, text); }
                    catch (Exception ex) { Log.Write($"mod 接口：「{who}」听事件时出错 {ex.Message}"); }
                });
        }

        private static string OwnerName(string? owner) => string.IsNullOrWhiteSpace(owner) ? "未署名的 mod" : owner.Trim();
        private static LolisChatPlugin? Host() { lock (Sync) return _host; }

        /// <summary>到 UI 线程上做，等它做完；没启动、出错、三秒没轮上都算没做成（对方可能正占着 UI 线程等我们，不能一直等）。</summary>
        private static T OnUi<T>(Func<LolisChatPlugin, T> act, T otherwise)
        {
            try
            {
                if (Host() is not { } host) return otherwise;
                var ui = host.MW.Dispatcher;
                if (ui.CheckAccess()) return act(host);
                var turn = ui.InvokeAsync(() => act(host));
                if (turn.Task.Wait(UiPatience)) return turn.Result;
                turn.Abort();
                return otherwise;
            }
            catch (Exception ex) { Log.Write("mod 接口：没做成 " + (ex.InnerException ?? ex).Message); return otherwise; }
        }
    }
}
