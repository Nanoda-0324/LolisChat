#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Kernel.Journal
{
    /// <summary>
    /// 事件簿里的一条：什么时候、哪类事、一句给人看的话，外加可选的结构化数据（数值、文件路径、编号……）。
    /// Text 是给人看的，写成状态书面语（「开始学习 · 学画画」），不写成她的口吻。
    /// </summary>
    public sealed class JournalEntry
    {
        public DateTime At { get; set; }
        /// <summary>事件种类，见 <see cref="JournalKinds"/>。</summary>
        public string Kind { get; set; } = "";
        public string Text { get; set; } = "";
        public Dictionary<string, string>? Data { get; set; }

        public string? Get(string key) => Data != null && Data.TryGetValue(key, out var v) ? v : null;

        public override string ToString() => $"{At:MM-dd HH:mm} [{Kind}] {Text}";
    }

    /// <summary>几个功能都要认的 Data 键。</summary>
    public static class JournalKeys
    {
        /// <summary>委托是哪一种：daily / care / quick；是哪一个；今日委托连着做完第几天。</summary>
        public const string Quest = "quest", QuestId = "questId", Streak = "streak";
        /// <summary>实现的是哪一个心愿：同一个只算一次。</summary>
        public const string WishId = "wishId";
    }

    /// <summary>
    /// 事件种类目录。种类名是「领域.事」的小写英文点分写法，新功能加种类时加在这里并写一句说明，免得各写各的。
    /// </summary>
    public static class JournalKinds
    {
        // 对话
        public const string UserSaid = "talk.user";          // 他说了一句
        public const string HerReply = "talk.her";           // 她回了一句
        public const string HerInitiative = "talk.initiative"; // 她主动开口
        public const string Monologue = "talk.monologue";    // 她自己嘀咕
        public const string VPetLine = "talk.vpet";          // VPet 自己冒的话（升级、结算、原版台词）

        // 状态
        public const string MoraleMoved = "mood.morale";     // 心气被一件事挪动（Data: delta, value, reason）
        public const string MoraleBand = "mood.band";        // 心气换档

        // 身体
        public const string Patted = "body.pat";             // 被摸头 / 摸身体
        public const string Raised = "body.raise";           // 被拎起来
        public const string Ate = "body.eat";                // 吃了东西（Data: item, type）

        // 生活
        public const string ActivityStarted = "life.start";  // 开始一件活（Data: name, kind, minutes）
        public const string ActivityEnded = "life.end";      // 收工（Data: name, reason）
        public const string CraftStage = "life.stage";       // 手艺的一步（Data: craft, stage, file）
        public const string Artifact = "life.artifact";      // 做出一件作品（Data: craft, file, title）
        public const string BookPage = "life.book";          // 书翻了一页
        public const string TravelStarted = "life.travel.start";   // 出门旅行（Data: destination, region, vehicle, trip）
        public const string TravelEnded = "life.travel.end";       // 旅行回来（Data: destination, region, vehicle, trip, minutes, result, events）
        public const string TravelNote = "life.travel.note";       // 旅行回来写了游记（Data: file, destination，可能带奖励：记一条记忆）
        public const string Recap = "life.recap";            // 写了月度 / 年终回顾（Data: file, period）
        public const string Focus = "life.focus";            // 专心计时专心完一轮（Data: minutes, round）
        public const string Errand = "life.errand";          // 替他办事：打开了什么、到点叫了他（Data: result）；只记名字，不记路径和提醒内容
        public const string Weather = "world.weather";       // 那天的天气（每天第一次查到时记一条，「她的一天」里看得到）
        public const string Music = "life.music";            // 跟着音乐应援了一场（Data: from, to, minutes, kinds, avg, peak, segments）

        // 我们之间
        public const string QuestIssued = "bond.quest.issued";
        public const string QuestDone = "bond.quest.done";
        public const string QuestExpired = "bond.quest.expired";
        public const string Cuddled = "bond.cuddle";
        public const string Sticker = "bond.sticker";
        public const string Note = "bond.note";
        public const string Unlock = "bond.unlock";
        public const string Shop = "bond.shop";              // 小铺：开张、关了又开、换了一件、过节送了一件（Data: open / switch / id, name, price）
        public const string WishMet = "bond.wish";
        public const string PlaySession = "play.session";    // 一起玩了一阵小游戏：几局、赢了几局（Data: played）
        public const string PlayReward = "play.reward";      // 玩完一局的心气（带奖励；不上「她的一天」，那边看上面这条）
        public const string Milestone = "bond.milestone";    // 到了一个里程碑：认识 100 天、她画了 50 张（Data: key, at）

        // 系统
        public const string LineNotice = "system.line";      // 换线路、断线
        public const string Debug = "system.debug";          // 调试台做的事
    }
}
