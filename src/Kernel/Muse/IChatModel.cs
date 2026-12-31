#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Kernel.Muse
{
    /// <summary>发给模型的一条消息。Role：system / user / assistant。</summary>
    public sealed class ChatMessage
    {
        public ChatMessage(string role, string content) { Role = role; Content = content; }
        public string Role { get; }
        public string Content { get; }

        public static ChatMessage System(string text) => new ChatMessage("system", text);
        public static ChatMessage User(string text) => new ChatMessage("user", text);
    }

    /// <summary>一次请求的参数。</summary>
    public sealed class ModelOptions
    {
        /// <summary>输出上限；0 = 跟聊天的设置一样。</summary>
        public int MaxTokens { get; init; } = 400;
        /// <summary>开不开思考（开就跟聊天的思考档位走）。旁路请求几乎都不开（思考能占掉一半输出，还慢）。</summary>
        public bool Thinking { get; init; }
        /// <summary>记账用的来源标签（「quest」「diary」……）。</summary>
        public string Tag { get; init; } = "side";
        /// <summary>请求真的发出去了时叫一声（没填密钥、没连上不叫）：记账的人靠它决定没成时退不退次数。实现方必须接。</summary>
        public Action? OnSent { get; init; }
        /// <summary>扩容前再占一次名额。返回 null 表示停止，返回的退还动作仅在没发出时使用。</summary>
        public Func<Action?>? ReserveRetry { get; init; }
    }

    /// <summary>模型的回答。</summary>
    public sealed class ModelReply
    {
        public bool Ok { get; init; }
        public string Text { get; init; } = "";
        public string? Error { get; init; }
        /// <summary>接口是通的，但到了输出上限还没写完（字数全用来想了，或者断在半句）：Ok = false，原因在 <see cref="Error"/>。</summary>
        public bool Unfinished { get; init; }
        public int PromptTokens { get; init; }
        public int CompletionTokens { get; init; }

        public static ModelReply Fail(string error) => new ModelReply { Ok = false, Error = error };
    }

    /// <summary>
    /// 模型接口（OpenAI 兼容的 /chat/completions）。宿主接到真正的客户端上（带线路切换、隐私防护、记账）；
    /// 测试和「一天模拟器」用假的。
    /// </summary>
    public interface IChatModel
    {
        /// <summary>线路都不通、正在歇着：一句「几点再试」；能发是 null。她自己发起的请求歇着时不发。</summary>
        string? Resting => null;

        Task<ModelReply> CompleteAsync(IReadOnlyList<ChatMessage> messages, ModelOptions options, CancellationToken ct);
    }
}
