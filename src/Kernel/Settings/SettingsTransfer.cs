#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LolisChat.Kernel.Settings
{
    /// <summary>
    /// 设置的导出、导入（换电脑、给朋友抄一份时用）：导出的文件是一个小信封，里面装着整份 settings.json；
    /// 导入认这个信封，也认直接拷过来的 settings.json。独立的密钥文件、模型档案、人设和记忆不在里面，手填内容仍可能含隐私。纯逻辑。
    /// </summary>
    public static class SettingsTransfer
    {
        /// <summary>信封上的记号：认出这是 LolisChat 导出的设置。</summary>
        public const string Mark = "LolisChat 设置";

        /// <summary>导出：信封（记号、版本、导出时间）+ 整份设置。</summary>
        public static JsonObject Export(JsonObject settings, string version, DateTime at) => new JsonObject
        {
            ["kind"] = Mark,
            ["version"] = version ?? "",
            ["exported"] = at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            ["settings"] = settings?.DeepClone() ?? new JsonObject(),
        };

        /// <summary>
        /// 导入：读出要换上的整份设置。认导出的信封，也认 settings.json 本身（最外层每一项都是一节）。
        /// 读不懂、不像设置的返回 null，error 写原因。不是对象的项丢掉（settings.json 里每一节都是对象）。
        /// </summary>
        public static JsonObject? Import(string text, out string error, Func<string, bool>? knownSection = null)
        {
            error = "";
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(text ?? "", documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                SettingsStore.ValidateKeys(node);
            }
            catch (JsonException ex) { error = "不是 JSON：" + ex.Message; return null; }
            if (node is not JsonObject root) { error = "最外层不是对象"; return null; }
            JsonObject body;
            if (root["settings"] is JsonObject inner && root["kind"] is JsonValue kind && kind.TryGetValue<string>(out var mark) && mark == Mark) body = inner;
            else if (root.ContainsKey("kind") || root.ContainsKey("settings")) { error = "不是 LolisChat 导出的设置文件"; return null; }
            else body = root;
            var result = new JsonObject();
            foreach (var kv in body.ToList())
                if (kv.Value is JsonObject section) result[kv.Key] = section.DeepClone();
            // 仅本程序明确导出的空信封可以代表全默认。裸 JSON 至少要有一个认识的节。
            if (body.Count == 0 && !ReferenceEquals(body, root)) return result;
            if (result.Count == 0) { error = "文件中没有设置项"; return null; }
            if (knownSection == null)
            {
                var keys = typeof(SettingsTransfer).Assembly.GetTypes()
                    .SelectMany(t => t.GetCustomAttributes(typeof(SettingsSectionAttribute), false))
                    .Cast<SettingsSectionAttribute>().Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
                knownSection = keys.Contains;
            }
            if (!result.Any(kv => knownSection(kv.Key))) { error = "没有可识别的设置节"; return null; }
            return result;
        }
    }
}
