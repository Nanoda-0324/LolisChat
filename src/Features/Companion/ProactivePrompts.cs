using System;
using System.Globalization;
using System.IO;
using System.Text;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// proactive_prompt.txt：[proactive] / [scheduled] / [activity] 三节，# 开头是注释。
    /// 占位符 {time} {idle} {events}。每次开口前重读，改完即生效；某节空着就用内置默认。
    /// 文件里一个分节标记都没有时，整份当 [proactive] 用（与旧版一致）。
    /// </summary>
    public static class ProactivePrompts
    {
        // 只给一句话：时间、状态、刚干完什么都已经在实况行里。不列由头、不定格式——让她自己想说什么说什么。
        public const string Proactive =
            "［系统｜这会儿你想开口了｜这句不是他打的］想说就说，不想说只回「…」。";

        public const string Scheduled =
            "［系统｜{time}，一天差不多到头了｜这句不是他打的］想对他说句什么就说，不想说只回「…」。";

        /// <summary>到定点时她已经睡下：接在 [scheduled] 后面（不进 proactive_prompt.txt，改了提示词也照样接）。</summary>
        public const string Asleep = "你已经睡下了，这是半梦半醒说的：短短一句，说完接着睡。";

        public const string Activity =
            "［系统｜你刚干完：{events}｜这句不是他打的］想提就提，不想提只回「…」。";

        // 自言自语：不是说给他听的。{mood} 按心气填（Monologue.Mood）。
        public const string MonologueText =
            "［系统｜你在自己嘀咕，不是说给他听的｜这句不是他打的］心情：{mood}。就着手上的事或此刻的心情念叨一句，十几个字，只说给自己听。不想出声只回「…」。";

        // 他在写代码时，她在旁边说的一句：不带实况、不带最近聊天，只告诉她这几样。{project} 不让说、不知道时是空的。
        public const string CodingText =
            "［系统｜{time}，他在写代码，这一段写了 {minutes} 分钟{project}，刚停下手｜这句不是他打的］你在旁边陪着，看不见他写的是什么。想到什么就轻轻说一句，二十个字以内，说完不用他回。不想说只回「…」。";

        /// <summary>
        /// 以前几版的默认文案。proactive.txt 第一次打开时会把默认的写进去，他没改过的那几节就停在旧的上：认出来按现在的用。
        /// 改默认文案时把换下来的那句加进来。
        /// </summary>
        private static readonly string[] Retired =
        {
            "［系统｜你在自己嘀咕，不是说给他听的｜这句不是他打的］就着手上的事或此刻的心情念叨一句，十几个字，"
            + "不喊主人、不问他问题、不写动作括号，很少带喵。心情：{mood}。不想出声只回「…」。",
            "［系统｜{time}，他在写代码，这一段写了 {minutes} 分钟{project}，刚停下手｜这句不是他打的］你在旁边陪着，想到什么就轻轻说一句，二十个字以内。"
            + "你没看见他写的是什么：别评论代码，别猜他卡在哪。别每次都催他休息，也别问要他回答的话。不想说只回「…」。",
        };

        public static string Default(ProactiveKind kind) => kind switch
        {
            ProactiveKind.Coding => CodingText,
            ProactiveKind.Scheduled => Scheduled,
            ProactiveKind.Activity => Activity,
            ProactiveKind.Monologue => MonologueText,
            _ => Proactive,
        };

        /// <summary>
        /// 这一轮结束后留在历史里的短版（长提示只给当次请求看）。活动那条保留结算行，聊天记录窗口靠它显示备注。
        /// </summary>
        public static string HistoryStub(ProactiveKind kind, DateTime now, double idleMinutes, string events) => kind switch
        {
            ProactiveKind.Scheduled => $"［系统·定点搭话｜{now:HH:mm}，你说了晚上那句］",
            ProactiveKind.Activity => "［系统·搭话机会｜你刚干完活，系统记了一笔］\n" + (events ?? "").Trim(),
            ProactiveKind.Monologue => MonologueStub,
            ProactiveKind.Coding => Codemate.Stub,
            _ => $"［系统·主动搭话｜静默 {Math.Max(0, idleMinutes):0} 分钟，你自己开了口］",
        };

        /// <summary>自言自语那轮留在历史里的短版；聊天记录、日记、发言本靠这个开头认出下一句是嘀咕。</summary>
        public const string MonologueStub = "［系统·自言自语｜你自己嘀咕了一句，不是对他说的］";

        public static string Section(ProactiveKind kind) => kind switch
        {
            ProactiveKind.Scheduled => "scheduled",
            ProactiveKind.Activity => "activity",
            ProactiveKind.Monologue => "monologue",
            ProactiveKind.Coding => "coding",
            _ => "proactive",
        };

        public static void EnsureFile(string path)
        {
            if (File.Exists(path)) return;
            var sb = new StringBuilder();
            sb.AppendLine("# 主动搭话提示词 —— 直接改正文，保存后下次开口即生效，不用重启。");
            sb.AppendLine("# [proactive] 静默太久时自己开口；[scheduled] 每天定点那一句；[activity] 活儿干完的搭话机会；[monologue] 自己嘀咕；[coding] 陪写代码。");
            sb.AppendLine("# 占位符：{time} 当前时刻、{idle} 距上次对话分钟数、{events} 刚干完的活儿；[coding] 里还有 {minutes} 写了几分钟、{project} 项目名（设置里允许才有）。# 开头的行跳过。");
            sb.AppendLine("# 某一节留空或删掉，就退回内置默认文案。");
            foreach (var k in new[] { ProactiveKind.Idle, ProactiveKind.Scheduled, ProactiveKind.Activity, ProactiveKind.Monologue, ProactiveKind.Coding })
            {
                sb.AppendLine().AppendLine("[" + Section(k) + "]").AppendLine(Default(k));
            }
            AtomicFile.Write(path, sb.ToString());
        }

        /// <summary>读出某一节的正文；文件缺失/读失败/该节为空都返回内置默认。</summary>
        public static string Load(string path, ProactiveKind kind)
        {
            string fallback = Default(kind);
            try
            {
                if (!File.Exists(path)) return fallback;
                var lines = File.ReadAllLines(path);
                bool hasSection = Array.Exists(lines, l => IsHeader((l ?? "").Trim()));
                string wanted = Section(kind);
                string current = hasSection ? null : "proactive";
                var body = new StringBuilder();
                foreach (var raw in lines)
                {
                    string t = (raw ?? "").Trim();
                    if (IsHeader(t)) { current = t.Substring(1, t.Length - 2).Trim().ToLowerInvariant(); continue; }
                    if (t.StartsWith("#")) continue;
                    if (current == wanted) body.AppendLine(raw.TrimEnd());
                }
                string text = body.ToString().Trim();
                return text.Length > 0 && Array.IndexOf(Retired, text) < 0 ? text : fallback;
            }
            catch (Exception ex)
            {
                Log.Write("读搭话提示词失败，用内置默认：" + ex.Message);
                return fallback;
            }
        }

        public static string Fill(string template, DateTime now, double idleMinutes, string events, string mood = null, CodingNow coding = null)
        {
            return (template ?? "")
                .Replace("{mood}", mood ?? "平平常常")
                .Replace("{time}", now.ToString("HH:mm", CultureInfo.InvariantCulture))
                .Replace("{idle}", idleMinutes < 0 ? "0" : ((int)idleMinutes).ToString())
                .Replace("{minutes}", coding == null ? "" : coding.Minutes.ToString("0", CultureInfo.InvariantCulture))
                .Replace("{project}", coding?.Project == null ? "" : "，项目叫「" + coding.Project + "」")
                .Replace("{events}", events ?? "");
        }

        /// <summary>只认那几个节名，和他自己起的英文节名（「[old]」这种留着备份的，不能混进上一节）：正文里单独一行的「[注意]」不是新的一节。</summary>
        private static bool IsHeader(string t) => t.Length > 2 && t[0] == '[' && t[^1] == ']'
            && Array.TrueForAll(t.Substring(1, t.Length - 2).Trim().ToCharArray(), c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    }
}
