#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LolisChat.Kernel.Storage
{
    /// <summary>
    /// 一条坏了只丢那一条的列表：手改坏了、写错了类型的读不出来就跳过，别的照样留着（默认是整份文件都读不出来）。
    /// 给一条一条互不相干的记录用，标在属性上：<c>[JsonConverter(typeof(LenientList&lt;MoraleDay&gt;))]</c>。
    /// </summary>
    public sealed class LenientList<T> : JsonConverter<List<T>> where T : class
    {
        public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var list = new List<T>();
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var one in doc.RootElement.EnumerateArray())
            {
                try { if (one.Deserialize<T>(options) is T item) list.Add(item); }
                catch (JsonException) { }
            }
            return list;
        }

        public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var item in value) JsonSerializer.Serialize(writer, item, options);
            writer.WriteEndArray();
        }
    }
}
