using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace LolisChat.Core
{
    // 这一层（src/Core）不引用任何 VPet 类型，测试工程可以直接编译它。

    public sealed class ToolCall
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Arguments { get; set; }
    }

    /// <summary>一条 OpenAI 兼容格式的消息。持久化和发送用的是同一个对象，保证历史原样重发、前缀不变。</summary>
    public sealed class Msg
    {
        public string Role { get; set; }
        public string Content { get; set; }
        /// <summary>思考内容。只在当轮工具循环里回传，轮次结束就清掉，不落盘。</summary>
        [JsonIgnore]
        public string Reasoning { get; set; }

        // 保留旧历史里的空字段。即使退出落在工具执行中途，也不读写当轮思考。
        [JsonInclude, JsonPropertyName("Reasoning")]
        internal string SavedReasoning => null;
        public List<ToolCall> ToolCalls { get; set; }
        public string ToolCallId { get; set; }
        public DateTime At { get; set; } = DateTime.Now;
        /// <summary>
        /// 她这句开头的表情标签（[闪亮] 这类，已从 Content 拆掉）。发给模型时再拼回开头：
        /// 让她看得到自己一直在用标签，不然历史里一个都没有，越往后越不加，开口就没动作了。
        /// </summary>
        public string Mood { get; set; }
        /// <summary>她听出来他那句是什么口气（「凶」「哄」「夸」，见 <see cref="ToneTag"/>；已从 Content 拆掉）。和 Mood 一样，发给模型时拼回开头。</summary>
        public string Tone { get; set; }
        /// <summary>跟在这句后面发的表情图的名字（见 <see cref="PicTag"/>；已从 Content 拆掉）。发给模型时拼回最后。</summary>
        public string Pic { get; set; }
        /// <summary>她说这句时手上在做什么（「学习：学书法」「睡觉」）；只给聊天记录看，不发给模型。</summary>
        public string Doing { get; set; }
        /// <summary>他连着发的几条合成一次问的：每条各多少字，聊天记录照样一条一条显示。只有一条时是 null；不发给模型。</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<int> Cuts { get; set; }

        /// <summary>去掉实况行的正文，照 <see cref="Cuts"/> 拆回他一条一条发的样子；对不上（改过、没记）就是整段一条。</summary>
        public IEnumerable<string> Lines(string text)
        {
            if (Cuts == null || Cuts.Exists(n => n < 0) || Cuts.Sum(n => (long)n) + Cuts.Count - 1 != text.Length) { yield return text; yield break; }
            int at = 0;
            foreach (int n in Cuts) { yield return text.Substring(at, n); at += n + 1; }
        }

        public static Msg System(string text) => new Msg { Role = "system", Content = text };
        public static Msg User(string text) => new Msg { Role = "user", Content = text };
        public static Msg Assistant(string text) => new Msg { Role = "assistant", Content = text };
        public static Msg Tool(string callId, string output) => new Msg { Role = "tool", ToolCallId = callId, Content = output };

        public bool HasToolCalls => ToolCalls != null && ToolCalls.Count > 0;

        public int CharCount
        {
            get
            {
                int n = Content?.Length ?? 0;
                if (ToolCalls != null)
                    foreach (var c in ToolCalls) n += (c.Arguments?.Length ?? 0) + (c.Name?.Length ?? 0);
                return n;
            }
        }
    }

    public sealed class Usage
    {
        public int Prompt;
        public int Completion;
        public int CacheHit;
        public int CacheMiss;
        public int Reasoning;
    }

    public sealed class ChatResult
    {
        public Msg Message;
        public Usage Usage;
        public string FinishReason;
        /// <summary>到了输出上限还没写完（带着工具调用的不算）。正文可能是空的，也可能断在半句：都不能当成她写好了，更不是她没话说。</summary>
        public bool Unfinished => FinishReason == "length" && Message?.HasToolCalls != true;
        /// <summary>没写完，而且正文一个字没有：地方全拿去想了。</summary>
        public bool ThoughtOut => Unfinished && string.IsNullOrWhiteSpace(Message?.Content);
        /// <summary>没写完的原因，一句话；写完了是 null。</summary>
        public string Shortfall => ThoughtOut ? "思考占满了输出上限，没写出正文" : Unfinished ? "到了输出上限，断在半句" : null;
        public string Model;
        /// <summary>这次实际走的档案（可能是备用线路），记账和算钱按它。</summary>
        public string Profile;
        /// <summary>这次发给的接口地址；记账时只留协议和域名。</summary>
        public string BaseUrl;
        internal UsageLedger.Rate SentRate;
        internal Usage Unrecorded;   // 重问的首笔已记时，只剩最后一次的用量
        internal bool Recorded;      // 重问没成、退回首答时，它已经记过账，不再记
    }
}
