using System.Text.Encodings.Web;
using System.Text.Json;

namespace LolisChat.Core
{
    /// <summary>全项目就这三种 JSON 写法，中文都不转义。</summary>
    public static class JsonOptions
    {
        /// <summary>给人改的小配置（proactive.json 这类）：camelCase；读的时候不挑大小写，容忍注释和多余的逗号。</summary>
        public static readonly JsonSerializerOptions Config = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>config.json 和程序自己的数据（历史、记忆、各种进度）：属性名照原样。</summary>
        public static readonly JsonSerializerOptions Data = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>同 Data，写成一行。</summary>
        public static readonly JsonSerializerOptions Compact = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    }
}
