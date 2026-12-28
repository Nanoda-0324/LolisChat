using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 工具按需挂载（没缓存的线路用，config.LeanTools）：平时只挂几个常用工具，其余按他这句话的关键词挂上；
    /// 都没对上时她还能调 more_tools 把要的工具挂上（这一轮立刻可用）。挂过的工具接下来几轮继续挂着。
    /// 有缓存的线路别开：每轮工具表不同，前缀缓存会断。
    /// </summary>
    public sealed class ToolGate
    {
        public const string MetaName = "more_tools";
        public const int StickyTurns = 3;

        public static readonly string[] CoreTools = { "recall", "remember", "control_pet", "start_activity", "stop_activity" };

        private static readonly (Regex rx, string[] tools)[] Groups =
        {
            (new Regex("文件|目录|文件夹|路径|桌面上|\\.txt|\\.md|\\.json|\\.log|读一下|打开看"), new[] { "read_file", "list_directory" }),
            (new Regex("搜|查一下|查查|网上|网页|链接|https?://|新闻|百科|最新|官网"), new[] { "search_web", "read_webpage" }),
            (new Regex("图|截图|照片|画的|屏幕|看看这|长什么样"), new[] { "see_image" }),
            (new Regex("(?<![动漫])画(?![面质风])|[来整搞做]一?张.{0,8}图"), new[] { "draw_picture" }),
            (new Regex("花了|用量|token|多少钱|账单|费用|花费"), new[] { "get_token_usage" }),
            (new Regex("工作日志|干了什么|干了啥|做了哪些|今天都干"), new[] { "get_work_log" }),
            (new Regex("改一下|写个|写一个|脚本|命令|代码|安装|装一下|修一下|跑一下|工作台|配置"), new[] { "open_workbench" }),
            (new Regex("记下|收获"), new[] { "note_takeaway" }),
        };

        private readonly Dictionary<string, int> _sticky = new Dictionary<string, int>();   // 工具名 → 还挂几轮
        private readonly Dictionary<string, string[]> _extra = new Dictionary<string, string[]>();   // 别的 mod 登记的工具 → 关键词（他这句话里出现就挂上）

        /// <summary>工具撤回了：关键词和「还挂几轮」一起清掉（以后同名的新工具从头算，不接着挂）。</summary>
        public void Forget(string tool)
        {
            lock (_sync) { _extra.Remove(tool); _sticky.Remove(tool); }
        }

        /// <summary>别的 mod 登记工具时带的关键词；空的就只能靠 more_tools 挂。</summary>
        public void SetKeywords(string tool, string[] keywords)
        {
            var words = (keywords ?? Array.Empty<string>()).Select(k => k?.Trim()).Where(k => !string.IsNullOrEmpty(k)).ToArray();
            lock (_sync) { if (words.Length == 0) _extra.Remove(tool); else _extra[tool] = words; }
        }
        private readonly object _sync = new object();

        /// <summary>这一轮要挂的工具（常用 + 关键词命中 + 前几轮挂过还没到期的）。每轮开头调一次。</summary>
        public HashSet<string> Begin(string userText)
        {
            var set = new HashSet<string>(CoreTools);
            string t = userText ?? "";
            lock (_sync)
            {
                foreach (var k in _sticky.Keys.ToList())
                {
                    set.Add(k);
                    if (--_sticky[k] <= 0) _sticky.Remove(k);
                }
                foreach (var (rx, tools) in Groups)
                    if (rx.IsMatch(t)) foreach (var n in tools) { set.Add(n); _sticky[n] = StickyTurns; }
                foreach (var kv in _extra)
                    if (kv.Value.Any(w => t.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) { set.Add(kv.Key); _sticky[kv.Key] = StickyTurns; }
            }
            return set;
        }

        /// <summary>
        /// 别处已经知道接下来要用某个工具（打了 /5 → note_takeaway；刚画完 → see_image）：直接挂上，接下来 turns 轮都在。
        /// 不靠在他那句话里碰关键词（/5 那部分在进对话前就被拆走了）。
        /// </summary>
        public void Pin(string tool, int turns = StickyTurns)
        {
            if (string.IsNullOrWhiteSpace(tool)) return;
            lock (_sync) _sticky[tool] = Math.Max(turns, _sticky.TryGetValue(tool, out int t) ? t : 0);
        }

        /// <summary>她调了 more_tools：把要的工具挂上（这一轮剩下的步骤和之后几轮）。返回给她看的结果。</summary>
        public string Expand(JsonElement args, HashSet<string> active, IEnumerable<string> all)
        {
            var known = new HashSet<string>(all);
            string raw = ToolRegistry.Str(args, "names", "") ?? "";
            var want = raw.Split(new[] { ' ', ',', '，', '、', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(known.Contains).ToList();
            if (want.Count == 0) return "没认出要哪个工具。可挂的有：" + string.Join("、", known.Except(active).Where(x => x != MetaName));
            lock (_sync) foreach (var n in want) { active.Add(n); _sticky[n] = StickyTurns; }
            return "挂上了：" + string.Join("、", want) + "。现在可以直接调用。";
        }

        /// <summary>more_tools 的定义：列出平时没挂的工具和一句用途。</summary>
        public static JsonObject MetaDefinition(IEnumerable<ITool> tools)
        {
            var extra = tools.Where(t => !CoreTools.Contains(t.Name))
                .Select(t => t.Name + "（" + Short(t.Description) + "）");
            return new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = MetaName,
                    ["description"] = "这些工具平时没挂上，要用先调我填名字，挂上后这一轮就能用：" + string.Join("；", extra),
                    ["parameters"] = JsonNode.Parse(@"{""type"":""object"",""properties"":{""names"":{""type"":""string"",""description"":""要挂的工具名，空格分隔""}},""required"":[""names""]}"),
                },
            };
        }

        private static string Short(string d)
        {
            d = ModTool.StripSource(d).Split('。', '；', '（')[0].Trim();   // 别的 mod 的工具开头是来源括注，先去掉再取用途
            return d.Length > 14 ? d.Substring(0, 14) : d;
        }
    }
}
