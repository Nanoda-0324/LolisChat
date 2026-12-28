using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace LolisChat.Core
{
    /// <summary>
    /// 把 OpenAI 兼容的 SSE 流（data: {...} 一行一块，data: [DONE] 结束）拼回一条完整消息。
    /// 纯逻辑，一行一行喂；返回这一行带来的正文增量、思考增量、是否结束。
    /// </summary>
    public sealed class StreamAccumulator
    {
        private readonly StringBuilder _content = new StringBuilder();
        private readonly StringBuilder _reasoning = new StringBuilder();
        private readonly SortedDictionary<int, (string id, string name, StringBuilder args)> _calls = new SortedDictionary<int, (string, string, StringBuilder)>();
        private readonly HashSet<int> _objectArgs = new HashSet<int>();
        internal bool Started => _content.Length > 0 || _reasoning.Length > 0 || _calls.Count > 0;
        private string _finish, _model;
        private Usage _usage;

        public (string content, string reasoning, bool end) Feed(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:")) return (null, null, false);
            string data = line.Substring(5).Trim();
            if (data == "[DONE]") return (null, null, true);
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (root.TryGetProperty("model", out var md) && md.ValueKind == JsonValueKind.String) _model = md.GetString();
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object) _usage = DeepSeekClient.ParseUsage(u);
            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            {
                // 流里夹着报错（余额不足、上游挂了）：别当成「什么都没说」
                string err = DeepSeekClient.ErrorOf(root);
                if (err.Length > 0) throw new System.Net.Http.HttpRequestException("接口报错" + err, null, System.Net.HttpStatusCode.OK);
                return (null, null, false);
            }
            var choice = choices[0];
            if (choice.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String) _finish = fr.GetString();
            if (!choice.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object) return (null, null, false);

            string c = null, r = null;
            if (delta.TryGetProperty("content", out var cv) && cv.ValueKind == JsonValueKind.String) { c = cv.GetString(); _content.Append(c); }
            if (delta.TryGetProperty("reasoning_content", out var rv) && rv.ValueKind == JsonValueKind.String) { r = rv.GetString(); _reasoning.Append(r); }
            if (delta.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
            {
                foreach (var tc in tcs.EnumerateArray())
                {
                    int idx = tc.TryGetProperty("index", out var iv) && iv.ValueKind == JsonValueKind.Number ? iv.GetInt32() : _calls.Count;
                    if (!_calls.TryGetValue(idx, out var cur)) cur = (null, null, new StringBuilder());
                    if (tc.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString().Length > 0) cur.id = id.GetString();
                    if (tc.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object)
                    {
                        if (fn.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String) cur.name = (cur.name ?? "") + nm.GetString();
                        if (fn.TryGetProperty("arguments", out var ar) && ar.ValueKind != JsonValueKind.Null)
                        {
                            // 有的兼容接口直接给完整对象，不能再把别的片段拼到它前后。
                            string part = ar.ValueKind == JsonValueKind.String ? ar.GetString() : ar.GetRawText();
                            if (part.Length > 0)
                            {
                                if (_objectArgs.Contains(idx) || ar.ValueKind != JsonValueKind.String && (ar.ValueKind != JsonValueKind.Object || cur.args.Length > 0))
                                    throw new JsonException("工具参数格式不一致");
                                if (ar.ValueKind == JsonValueKind.Object) _objectArgs.Add(idx);
                                cur.args.Append(part);
                            }
                        }
                    }
                    _calls[idx] = cur;
                }
            }
            return (c, r, false);
        }

        public ChatResult Result()
        {
            var m = new Msg { Role = "assistant" };
            // 和非流式一致：有正文给正文；只调工具时 content 为 null；什么都没有给空串
            m.Content = _content.Length > 0 ? _content.ToString() : (_calls.Count > 0 ? null : "");
            if (_reasoning.Length > 0) m.Reasoning = _reasoning.ToString();
            if (_calls.Count > 0)
                m.ToolCalls = _calls.Values.Select(v => new ToolCall
                {
                    Id = string.IsNullOrEmpty(v.id) ? Guid.NewGuid().ToString("N") : v.id,
                    Name = v.name,
                    Arguments = v.args.Length == 0 ? "{}" : v.args.ToString(),
                }).ToList();
            return new ChatResult { Message = m, FinishReason = _finish, Model = _model, Usage = _usage ?? new Usage() };
        }
    }
}
