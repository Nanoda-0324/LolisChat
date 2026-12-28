using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using LolisChat.Kernel;

namespace LolisChat.Core
{
    /// <summary>
    /// 按键读改 JSON 配置文件（config.json、models.json 这类）：只动给定的键，其余键原样保留。
    /// </summary>
    public static class JsonFile
    {
        /// <summary>别的模组的只读配置。只试读一次，出错由调用方跳过，不在外部目录做存档恢复。</summary>
        internal static T ReadExternal<T>(string path) where T : class =>
            JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions.Config);

        public static JsonObject Read(string path)
        {
            string text = AtomicFile.Read(path);
            if (text == null) return new JsonObject();
            var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return node as JsonObject ?? throw new JsonException(Path.GetFileName(path) + " 最外层不是对象");
        }

        /// <summary>带点的键（"drive.mode"）走进嵌套对象：返回最里层的对象，key 变成最后一段。create：没有就建；否则没有返回 null。</summary>
        private static JsonObject Enter(JsonObject o, ref string key, bool create)
        {
            for (int dot; o != null && (dot = key.IndexOf('.')) >= 0; key = key.Substring(dot + 1))
            {
                string head = key.Substring(0, dot);
                var sub = o[head] as JsonObject;
                if (sub == null && create) o[head] = sub = new JsonObject();
                o = sub;
            }
            return o;
        }

        private static JsonNode Find(JsonObject o, string key) => Enter(o, ref key, false) is JsonObject at && at.TryGetPropertyValue(key, out var v) ? v : null;

        /// <summary>取值转成字符串给界面显示；没有就返回 fallback。key 可以带点。</summary>
        public static string Get(JsonObject o, string key, string fallback = "")
        {
            var v = Find(o, key);
            if (v == null) return fallback;
            return v.GetValueKind() switch
            {
                JsonValueKind.String => v.GetValue<string>(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => v.ToJsonString(),
            };
        }

        /// <summary>取字符串数组（一行一个，给多行文本框用）；不是数组就返回空。</summary>
        public static List<string> GetList(JsonObject o, string key)
        {
            if (Find(o, key) is JsonArray a)
                return a.Where(x => x != null && x.GetValueKind() == JsonValueKind.String).Select(x => x.GetValue<string>()).ToList();
            return new List<string>();
        }

        /// <summary>把改过的键写回文件（原子写）。值按类型放：bool、数字、字符串。读、改、写一气做完：两处同时改不同的键，谁的都不丢。</summary>
        public static void Patch(string path, IReadOnlyDictionary<string, object> values)
        {
            lock (AtomicFile.LockOf(path)) PatchLocked(path, values);
        }

        private static void PatchLocked(string path, IReadOnlyDictionary<string, object> values)
        {
            var root = Read(path);
            foreach (var kv in values)
            {
                string key = kv.Key;
                var o = Enter(root, ref key, create: true);
                o[key] = kv.Value switch
                {
                    null => null,
                    bool b => JsonValue.Create(b),
                    int i => JsonValue.Create(i),
                    long l => JsonValue.Create(l),
                    double d => JsonValue.Create(d),
                    string s => JsonValue.Create(s),
                    IEnumerable<string> list => new JsonArray(list.Select(x => (JsonNode)JsonValue.Create(x)).ToArray()),
                    _ => JsonValue.Create(kv.Value.ToString()),
                };
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AtomicFile.Write(path, root.ToJsonString(JsonOptions.Data));
        }
    }
}
