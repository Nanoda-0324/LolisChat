#nullable enable
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Core
{
    /// <summary>
    /// 别的 mod 通过 LolisChatApi 登记进来的聊天工具。只用 .NET 自带的类型（字符串进、字符串出），对方不用引用 LolisChat 的任何类型。
    /// 名字统一加「mod_」前缀、只留小写字母数字下划线，免得和自带工具撞名；说明前面标上是哪个 mod 的。
    /// 对方的代码在线程池上跑、限时，抛异常或超时都变成给她看的一句话，不影响这一轮。
    /// 不知道对方的工具会碰什么，所以归「小助手」管：关着时不给她用。
    /// </summary>
    public sealed class ModTool : ITool
    {
        private readonly Func<string, string> _execute;
        private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.Ordinal);

        public ModTool(string owner, string name, string description, string? parametersSchema, Func<string, string> execute, TimeSpan? timeout = null)
        {
            Owner = string.IsNullOrWhiteSpace(owner) ? "未署名的 mod" : owner.Trim();
            OriginalName = (name ?? "").Trim();
            Name = SafeName(OriginalName);
            Purpose = (description ?? "").Trim();
            Description = SourceNote(Owner) + Purpose;
            var schema = ReadSchema(parametersSchema);
            HasValidSchema = schema != null;
            ParametersSchema = schema ?? EmptySchema;
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            Timeout = timeout ?? TimeSpan.FromSeconds(30);
        }

        public string Owner { get; }
        internal string OriginalName { get; }
        public string Name { get; }
        /// <summary>给模型看的说明：「（来自 mod「X」）」+ 用途。</summary>
        public string Description { get; }
        /// <summary>登记时写的用途（不带来源）。</summary>
        public string Purpose { get; }

        private static string SourceNote(string owner) => $"（来自 mod「{owner}」）";

        /// <summary>去掉说明开头的来源括注，只剩用途（按需挂载的工具清单只写用途）。</summary>
        public static string StripSource(string? description)
        {
            string d = description ?? "";
            if (!d.StartsWith("（来自 mod「", StringComparison.Ordinal)) return d;
            int end = d.IndexOf("」）", StringComparison.Ordinal);
            return end < 0 ? d : d.Substring(end + 2);
        }
        internal bool HasValidSchema { get; }
        public string ParametersSchema { get; }
        public TimeSpan Timeout { get; }

        /// <summary>
        /// 模型只认英文字母、数字、下划线：「Weather Now!」→「mod_weather_now」。
        /// 名字里有中文这类字符的，换掉后会撞名（「查天气」「读书」都只剩「mod_tool」），所以后面接一段按原名算的固定编号：
        /// 「查天气」→「mod_tool_xxxxxx」，同一个名字每次都一样（撤回时写原名也找得到）。
        /// </summary>
        public static string SafeName(string? name)
        {
            string raw = (name ?? "").Trim();
            string s = new string(raw.ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '_').ToArray());
            while (s.Contains("__")) s = s.Replace("__", "_");
            s = s.Trim('_');
            if (s.StartsWith("mod_", StringComparison.Ordinal)) s = s.Substring(4);
            if (s.Length == 0) s = "tool";
            if (s.Length > 32) s = s.Substring(0, 32);
            if (raw.Any(c => c > 127)) s += "_" + Fnv(raw).ToString("x6");
            return "mod_" + s;
        }

        /// <summary>FNV-1a（32 位）：跨进程、跨版本都一样的短编号（不用 string.GetHashCode，它每次启动都不同）。</summary>
        private static uint Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) { h ^= c; h *= 16777619; }
            return h & 0xFFFFFF;
        }

        /// <summary>参数说明要是一个 JSON 对象；空的、读不懂的换成「没有参数」。</summary>
        public static string ValidSchema(string? schema) => ReadSchema(schema) ?? EmptySchema;

        private const string EmptySchema = """{"type":"object","properties":{}}""";

        // 同名键在读取时能通过，稍后遍历工具说明时却会令整轮请求失败。
        private static bool UniqueKeys(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Array) return node.EnumerateArray().All(UniqueKeys);
            if (node.ValueKind != JsonValueKind.Object) return true;
            var names = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            return node.EnumerateObject().All(p => names.Add(p.Name) && UniqueKeys(p.Value));
        }

        private static string? ReadSchema(string? schema)
        {
            if (string.IsNullOrWhiteSpace(schema)) return EmptySchema;
            try
            {
                using var doc = JsonDocument.Parse(schema);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !UniqueKeys(root)) return null;
                if (root.TryGetProperty("type", out var type) && (type.ValueKind != JsonValueKind.String || !type.ValueEquals("object"))) return null;
                if (root.TryGetProperty("properties", out var fields) && fields.ValueKind != JsonValueKind.Object) return null;
                if (root.TryGetProperty("required", out var req) && (req.ValueKind != JsonValueKind.Array ||
                    req.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String))) return null;
                return schema;
            }
            catch (JsonException) { return null; }
        }

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string raw = args.ValueKind == JsonValueKind.Undefined ? "{}" : args.GetRawText();
            ct.ThrowIfCancellationRequested();
            // 取消只能结束等待。直到回调自己返回，别让同一笔操作又办一次。
            if (!_running.TryAdd(raw, 0)) return "错误：上一次还在办，结果不明，别重复调用。";
            var run = Task.Run(() =>
            {
                try
                {
                    if (ct.IsCancellationRequested) return "";
                    return _execute(raw) ?? "";
                }
                catch { return $"错误：mod「{Owner}」的工具出错，结果不明，别直接重来。"; }
                finally { _running.TryRemove(raw, out _); }
            });
            var first = await Task.WhenAny(run, Task.Delay(Timeout, ct)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (first != run) return $"错误：mod「{Owner}」的工具 {Timeout.TotalSeconds:0} 秒没回话。可能还在后台跑，先看看做成没有，别直接重来";
            return await run.ConfigureAwait(false);
        }
    }
}
