using System;
using System.Collections.Generic;
using System.Text;
using LolisChat.Core;

namespace LolisChat.Features.Dialogue
{
    /// <summary>
    /// 拼请求。为了缓存，顺序固定为：
    ///   [system：人设 + 常驻记忆 + 规则]（会话内不变）→ 历史（原样）→ 本轮 user（开头带一行实况）
    /// 会变的东西（时间、前台窗口、桌宠状态）只出现在最新一条 user 里，前面的前缀每轮都一样。
    /// system 里有她的名字和他的称呼，随时会被他改：和拼的时候不一样了就重建，免得关掉以后旧的还在发。
    /// </summary>
    public sealed class PromptAssembler
    {
        private readonly Func<string> _buildSystem;
        private string _system;
        private Who.Names _builtWith;

        public PromptAssembler(Func<string> buildSystem) { _buildSystem = buildSystem; }

        public string SystemText
        {
            get
            {
                var now = Who.Current;
                string had = _system;
                if (had != null && now == _builtWith) return had;
                if (had != null) Log.Write("名字或称呼改了，重建 system（缓存会失效一次）");
                string built = Who.With(now, _buildSystem);
                (_system, _builtWith) = (built, now);
                return built;
            }
        }

        /// <summary>下一次请求重建 system。只在缓存反正要失效的时候调（会话开始、历史裁剪后）。</summary>
        public void Invalidate() => _system = null;

        public List<Msg> Build(IReadOnlyList<Msg> history, bool lean = false, int leanToolChars = 300)
        {
            var list = new List<Msg>(history.Count + 1) { Msg.System(SystemText) };
            var h = SkipSilent(history);
            list.AddRange(lean ? Lean(h, leanToolChars) : h);
            return list;
        }

        /// <summary>
        /// 系统发起的那几轮（主动搭话、定点……）她选择不出声、只回了「…」：这一对不发给模型。
        /// 留着既费 token，又会让她看着前几轮都在沉默而更倾向沉默。历史里照存，聊天记录照显示。
        /// 她自己开口时把活动说成「挂着、挂机、进度条」的旧话也一样跳过（免得照着自己学，越说越像在操作程序）；
        /// 只跳他没接话的：后面紧跟着他的话，就得留着，不然他那句没头没尾。
        /// </summary>
        public static IReadOnlyList<Msg> SkipSilent(IReadOnlyList<Msg> history)
        {
            List<Msg> res = null;
            for (int i = 0; i < history.Count; i++)
            {
                var m = history[i];
                if (m.Role == "user" && i + 1 < history.Count
                    && ChatLog.StripState(m.Content).StartsWith("［系统·")
                    && history[i + 1].Role == "assistant" && !history[i + 1].HasToolCalls
                    && (LolisChat.Core.Speech.IsSilent(history[i + 1].Content)
                        ? i + 2 == history.Count || history[i + 2].Role == "user"
                        : Detached.IsMatch(history[i + 1].Content ?? "") && i + 2 < history.Count && history[i + 2].Role == "user"
                          && ChatLog.StripState(history[i + 2].Content).StartsWith("［系统·")))
                {
                    if (res == null) { res = new List<Msg>(history.Count); for (int j = 0; j < i; j++) res.Add(history[j]); }
                    i++;   // 连同她那句一起跳过
                    continue;
                }
                res?.Add(m);
            }
            return (IReadOnlyList<Msg>)res ?? history;
        }

        private static readonly System.Text.RegularExpressions.Regex Detached =
            new System.Text.RegularExpressions.Regex("挂(着|完|机|会|研究|学习|文案)|进度条");

        private static readonly System.Text.RegularExpressions.Regex StateHead =
            new System.Text.RegularExpressions.Regex(@"^［实况 (\d{2}-\d{2})[^］]*?(\d{1,2}:\d{2})[^］]*］");

        /// <summary>
        /// 精简副本（没缓存时用）：最后一条 user 之前的 user 消息，开头实况行缩成「［12-02 21:55］」；
        /// 最后一条 user 之前的工具结果截到 toolChars 字。最新这一轮原样（这一轮的工具结果她还要用）。
        /// </summary>
        public static List<Msg> Lean(IReadOnlyList<Msg> history, int toolChars = 300)
        {
            int lastUser = -1;
            for (int i = history.Count - 1; i >= 0; i--) if (history[i].Role == "user") { lastUser = i; break; }
            var res = new List<Msg>(history.Count);
            for (int i = 0; i < history.Count; i++)
            {
                var m = history[i];
                if (i >= lastUser || m.Content == null) { res.Add(m); continue; }
                string c = m.Content;
                if (m.Role == "user")
                {
                    var hit = StateHead.Match(c);
                    if (hit.Success) c = "［" + hit.Groups[1].Value + " " + hit.Groups[2].Value + "］" + c.Substring(hit.Length);
                }
                else if (m.Role == "tool" && toolChars > 0 && c.Length > toolChars)
                    c = c.Substring(0, toolChars) + "…（旧结果已截短，原文 " + c.Length + " 字）";
                if (ReferenceEquals(c, m.Content)) { res.Add(m); continue; }
                res.Add(new Msg { Role = m.Role, Content = c, ToolCalls = m.ToolCalls, ToolCallId = m.ToolCallId, At = m.At });
            }
            return res;
        }

        /// <summary>聊天用的规矩。errands：「小助手」开着，替他看、查、办的工具都在；关着就只聊天，换成教她直说办不了。</summary>
        public static string RulesFor(bool errands) =>
            RulesHead + (errands ? LookFirst : "") + DoForReal + (errands ? ToWorkbench : JustChat) + RulesBody + Asking.Rule + MoodTag.TalkRule;

        private const string RulesHead =
@"【说话与干活】
纯文本口语，不用 Markdown 和列表符号，分段就换行。
";

        private const string LookFirst =
@"涉及文件、网页、他电脑上的东西，先用工具看真的再开口，不凭印象说；干完活结论说清就停。
";

        private const string DoForReal =
@"要做的事（开始或停下活动、去睡、记东西、画画给他）必须真的调用对应工具；写在话里、括号里都不算做了，没调工具就别说已经做了。
";

        private const string ToWorkbench =
@"改文件、跑命令、多步骤的活在工作台干：用 open_workbench 把任务带过去，跟他说一声；他在那边按了发送才开始。
";

        private const string JustChat =
@"他想让你看屏幕，请他用 /6 框一块，现在就能看。别的你现在碰不到：看文件、上网查、开东西、到点叫他，要先打开「小助手」（菜单栏「自定 → 快捷设置」里）；改文件、跑命令的活让他去工作台（/4）。一句带过，他没提就别提；没看过的别装看过，拿不准的就说不知道。
";

        private const string RulesBody =
@"每条用户消息开头的［实况 …］是系统附上的状态，不是他打的字：照着它调语气，别复述，也别解释；只有最后一条说的是现在，前面的都过去了。前台窗口你只知道进程名和标题，看不见里面的画面，也看不见他本人；没看见的别说成看见了。
上面的核心记忆是全文；常用记忆只有摘要，要细节就 recall 带编号；档案只列了主题，用到时按主题或关键词 recall，查不到就说不知道，别凭印象编。新记的下次才写进上面。
";

        /// <summary>工作台用的规矩：他能看到每一步，所以不必边做边播报；重在计划、确认、结论。</summary>
        public const string WorkRules =
@"【工作台】
你现在在工作台里干活。他能实时看到你每一步：调了什么工具、参数、结果都在他眼前，所以不用边做边播报，也不用把输出再念一遍；他问的，要直接答出来。
口吻还是你自己，但说话以干活为主：几步以上的活，开工时用一两句说打算怎么做，接着就动手；中间只在要他拿主意时停下来问；做完给结论、改了哪些地方、他还要做什么。
要做的事必须真的调工具，写在话里不算做了。要他点头的操作由系统弹窗问，你照常调就行；他没同意的，别换个办法绕过去。
先看再改：改文件前先读；改完能验证就验证（编译、跑测试、再读一遍）。拿不准的路径、配置先查，查不到就直说。
每条用户消息开头那行［实况 …］是系统附上的时间和工作目录，不是他打的字。
上面的核心记忆是全文；常用记忆只有摘要，要细节就 recall 带编号；档案只列了主题，用到时 recall，查不到就说不知道，别凭印象编。";

        public static string BuildSystem(string persona, string coreMemory) => BuildSystem(persona, coreMemory, RulesFor(errands: true));

        public static string BuildSystem(string persona, string coreMemory, string rules)
        {
            var sb = new StringBuilder();
            sb.AppendLine((persona ?? "").Trim());
            if (!string.IsNullOrWhiteSpace(coreMemory))
            {
                sb.AppendLine();
                sb.AppendLine("【我记得的】");
                sb.AppendLine(coreMemory.Trim());
            }
            sb.AppendLine();
            sb.Append(rules ?? RulesFor(errands: true));
            return sb.ToString();
        }

        public static string ComposeUser(string stateLine, string text) =>
            string.IsNullOrWhiteSpace(stateLine) ? text : stateLine.Trim() + "\n" + text;
    }
}
