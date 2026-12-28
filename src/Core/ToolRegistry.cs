using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Core
{
    public interface ITool
    {
        string Name { get; }
        string Description { get; }
        /// <summary>JSON Schema 字符串（object 类型）。</summary>
        string ParametersSchema { get; }
        /// <summary>
        /// 关着「小助手」、只聊天时也给她用：碰的是她自己的事、你们之间的事（记忆、干活、画画、委托）。
        /// 替他去看、去查、去办的都不算；不写就归小助手，新加的工具不会悄悄漏进聊天。工作台不看这一项。
        /// </summary>
        bool AlwaysInChat => false;
        Task<string> ExecuteAsync(JsonElement args, CancellationToken ct);
    }

    /// <summary>
    /// 工具表。定义按注册顺序序列化一次后缓存——tools 数组每轮逐字节相同，才不会打断缓存。
    /// 会话中途尽量不增删工具（会打断一次缓存）；别的 mod 晚到的登记（LolisChatApi）是例外，所以增删和读都加了锁。
    /// </summary>
    public sealed class ToolRegistry
    {
        private readonly List<ITool> _tools = new List<ITool>();
        private readonly Dictionary<string, ITool> _byName = new Dictionary<string, ITool>();
        private JsonArray _defs;
        private string _defsPronoun;
        private bool _errands = true;
        private CancellationTokenSource _errandStop = new CancellationTokenSource();   // 关上「小助手」时，正在办的停下
        private readonly object _sync = new object();

        /// <summary>现在给她用的。</summary>
        public IReadOnlyList<ITool> Tools { get { lock (_sync) return _tools.Where(Shown).ToList(); } }

        /// <summary>关着小助手收起来的那些：名字和位置都占着，打开以后原样回来。</summary>
        public IReadOnlyList<string> PutAway { get { lock (_sync) return _tools.Where(t => !Shown(t)).Select(t => t.Name).ToList(); } }

        /// <summary>替他办事的工具（<see cref="ITool.AlwaysInChat"/> 以外的）给不给她用；关上时正在办的（上网查、看图、外来工具）马上停。聊天这份跟着「小助手」开关走；工作台那份一直给。</summary>
        public bool Errands
        {
            get { lock (_sync) return _errands; }
            set
            {
                CancellationTokenSource stop = null;
                lock (_sync)
                {
                    if (_errands == value) return;
                    _errands = value;
                    _defs = null;
                    if (!value) (stop, _errandStop) = (_errandStop, new CancellationTokenSource());
                }
                lock (_subsets) _subsets.Clear();
                stop?.Cancel();
            }
        }

        private bool Shown(ITool t) => _errands || t.AlwaysInChat;

        public ToolRegistry Add(ITool tool)
        {
            lock (_sync)
            {
                if (_byName.ContainsKey(tool.Name)) throw new ArgumentException("重复的工具名：" + tool.Name);
                _tools.Add(tool);
                _byName[tool.Name] = tool;
                _defs = null;
            }
            lock (_subsets) _subsets.Clear();   // 运行中加的（别的 mod 登记）：按需挂载的缓存也得重来
            return this;
        }

        /// <summary>去掉一个工具（别的 mod 撤回登记时用）。返回有没有。</summary>
        public bool Remove(string name)
        {
            lock (_sync)
            {
                if (!_byName.TryGetValue(name ?? "", out var t)) return false;
                _byName.Remove(name);
                _tools.Remove(t);
                _defs = null;
            }
            lock (_subsets) _subsets.Clear();
            return true;
        }

        public JsonArray Definitions => DefinitionsForPronoun(Who.He);

        private JsonArray DefinitionsForPronoun(string pronoun)
        {
            lock (_sync)
            {
                if (_defs != null && _defsPronoun == pronoun) return _defs;
                var arr = new JsonArray();
                foreach (var t in _tools.Where(Shown))
                    arr.Add(new JsonObject
                    {
                        ["type"] = "function",
                        ["function"] = new JsonObject
                        {
                            ["name"] = t.Name,
                            ["description"] = t.Description,
                            ["parameters"] = JsonNode.Parse(t.ParametersSchema),
                        },
                    });
                if (pronoun != "他")
                    PrivacyGuard.MapToolText(arr, s => Who.WithPronoun(s, pronoun), includeExamples: false);
                _defsPronoun = pronoun;
                return _defs = arr;
            }
        }

        private readonly Dictionary<string, JsonArray> _subsets = new Dictionary<string, JsonArray>();

        /// <summary>只含指定名字的定义（按注册顺序），可再追加几条额外定义（如 more_tools）。同一组名字缓存一份。</summary>
        public JsonArray DefinitionsFor(ICollection<string> names, JsonObject extra = null)
        {
            string key, pronoun = Who.He;
            // 额外定义（more_tools 的工具清单）会跟着登记的工具变：整段算进键里
            lock (_sync) key = pronoun + ":" + string.Join(",", _tools.Where(t => Shown(t) && names.Contains(t.Name)).Select(t => t.Name)) + (extra != null ? "+" + extra.ToJsonString() : "");
            lock (_subsets)
            {
                if (_subsets.TryGetValue(key, out var hit)) return hit;
                var arr = new JsonArray();
                foreach (var d in DefinitionsForPronoun(pronoun))
                    if (names.Contains(d["function"]?["name"]?.GetValue<string>())) arr.Add(d.DeepClone());
                if (extra != null) arr.Add(extra.DeepClone());
                return _subsets[key] = arr;
            }
        }

        public async Task<string> ExecuteAsync(ToolCall call, CancellationToken ct)
        {
            ITool tool;
            bool shown;
            CancellationToken off = default;
            lock (_sync)
            {
                shown = _byName.TryGetValue(call.Name ?? "", out tool) && Shown(tool);
                if (tool != null && !tool.AlwaysInChat) off = _errandStop.Token;
            }
            if (tool == null)
                return "错误：没有叫 " + call.Name + " 的工具。";
            if (!shown)
                return Who.T("没有办：「小助手」关着，聊天里用不了 " + call.Name + "。他想让你办，得先把「小助手」打开。");
            JsonDocument doc;
            try { doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(call.Arguments) ? "{}" : call.Arguments); }
            catch (Exception ex) { return "错误：参数不是合法 JSON（" + ex.Message + "）。"; }
            using (doc)
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, off))
            {
                try { return await tool.ExecuteAsync(doc.RootElement, linked.Token).ConfigureAwait(false) ?? ""; }
                catch (OperationCanceledException) when (off.IsCancellationRequested && !ct.IsCancellationRequested)
                {
                    return tool is ModTool ? "「小助手」刚关上，外部工具可能仍在办，结果不明，别直接重来。" : "没有办完：「小助手」刚关上，停下了。";
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { return "错误：" + ex.Message; }
            }
        }

        /// <summary>取字符串参数；模型写成数字的也认。</summary>
        public static string Str(JsonElement args, string name, string fallback = null)
        {
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var v)) return fallback;
            return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : fallback;
        }

        /// <summary>取是非参数；模型写成 "true" 的也认，没填就是否。</summary>
        public static bool Flag(JsonElement args, string name) =>
            args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v)
            && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.String && string.Equals(v.GetString()?.Trim(), "true", StringComparison.OrdinalIgnoreCase));

        /// <summary>取整数参数；模型写成 12.0、"12"、"#12" 的也认。</summary>
        public static int Int(JsonElement args, string name, int fallback)
        {
            string s = Str(args, name)?.Trim().TrimStart('#');
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) && Math.Abs(d) < int.MaxValue
                ? (int)Math.Round(d) : fallback;
        }
    }
}
