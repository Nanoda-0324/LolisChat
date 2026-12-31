using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// MCP（只给工作台用）。配置 mcp.json，写法同 Claude Desktop 的 mcpServers，可直接贴。
    /// 工作台的工具清单要整场固定（保缓存），server 又占内存、起得慢，所以：
    ///   · 启动时按 mcp_tools_cache.json（上次拿到的工具清单）登记工具，server 先不开；从没连上过的才在后台开一次，拿它的清单；
    ///   · 调到它的工具才开（最多等 2 分钟），半小时没人用就关掉（<see cref="McpPool"/>）；
    ///   · server 开起来后工具清单和缓存不一样（新加了 server、server 升级了），更新缓存，重启 VPet 后工作台生效。
    /// </summary>
    internal sealed class McpModule : ILolisModule
    {
        private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(120);
        private static string CfgPath => LolisChatPlugin.DataFile("mcp.json");
        private static string CachePath => LolisChatPlugin.DataFile("mcp_tools_cache.json");

        private readonly McpPool _pool;
        private Dictionary<string, List<McpToolInfo>> _registered = new Dictionary<string, List<McpToolInfo>>();
        private LolisChatPlugin _host;

        public McpModule() { _pool = new McpPool(n => LoadConfig().McpServers.TryGetValue(n, out var c) && !c.Disabled ? c : null, Started, () => DateTime.Now); }

        public string Name => "MCP";

        internal IReadOnlyDictionary<string, List<McpToolInfo>> Registered => _registered;
        internal bool NeedsRestart { get; private set; }

        public void RegisterWorkTools(ToolRegistry tools)
        {
            var cfg = LoadConfig();
            var cache = LoadCache(out _);
            foreach (var kv in cfg.McpServers.Where(s => !s.Value.Disabled))
            {
                if (!cache.TryGetValue(kv.Key, out var list)) continue;
                var added = new List<McpToolInfo>();
                var scfg = kv.Value;
                foreach (var info in list)
                {
                    var t = new McpTool(kv.Key, info, _pool.Get, CallTimeout, (tool, args, ct) => Guard(kv.Key, scfg, tool, args, ct));
                    if (tools.Tools.Any(x => x.Name == t.Name)) continue;
                    tools.Add(t);
                    added.Add(info);
                }
                _registered[kv.Key] = added;
            }
        }

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.Mcp = this;
            var on = LoadConfig().McpServers.Where(s => !s.Value.Disabled).ToList();
            foreach (var (name, cfg) in on) if (cfg.KeepRunning || !_registered.ContainsKey(name)) _pool.Open(name);
            host.Kernel?.Heartbeat.EveryAsync("MCP：关掉闲着的", TimeSpan.FromMinutes(1), _ => Task.Run(() =>
            {
                var rested = _pool.Rest();
                if (rested.Count > 0) Log.Write("MCP：半小时没用到，先关掉 " + string.Join("、", rested));
            }));
            host.Kernel?.Console.Register("MCP", "MCP：各个 server 的状态", _ => LoadConfig().McpServers is { Count: > 0 } all ? string.Join("\n", all.Keys.OrderBy(n => n).Select(n => n + "：" + StatusOf(n))) : "没有配 MCP server");
            Log.Write($"MCP 就绪：{on.Count} 个 server，用到才开；工作台已登记 {_registered.Sum(r => r.Value.Count)} 个 MCP 工具（{CfgPath}）");
        }

        /// <summary>开好了：清单和上次不一样就更新，重启 VPet 后工作台才换。</summary>
        private string Started(string name, McpClient c)
        {
            if (!UpdateCache(name, c.Tools)) return null;
            NeedsRestart = true;
            return _registered.ContainsKey(name) ? "；工具有变化，重启 VPet 后生效" : "；首次连接成功，重启 VPet 后就能在工作台里使用";
        }

        /// <summary>设置页看的状态。</summary>
        internal string StatusOf(string name) =>
            _pool.StatusOf(name) ?? (!LoadConfig().McpServers.TryGetValue(name, out var c) ? null : c.Disabled ? "已停用" : "没有启动（她用到时会自动启动，闲置 30 分钟后自动关闭）");

        /// <summary>
        /// 动手前把关：ConfirmTools 每次都问；GuardedTools 的参数当命令看，危险、看不懂的才问；从聊天带来的活，不管哪个工具都问。
        /// 返回 null 放行，否则返回给她的拒绝说明。server 自己标的「只读」不算数。
        /// </summary>
        private async Task<string> Guard(string server, McpServerConfig cfg, string tool, string argsJson, CancellationToken ct)
        {
            bool always = cfg.ConfirmTools?.Contains(tool) == true;
            bool guarded = cfg.GuardedTools?.Contains(tool) == true;
            var confirm = _host.Settings.Confirm.Value;
            var act = new WorkAct
            {
                Kind = WorkActKind.Outside, Target = server + " · " + tool, Detail = Pretty(argsJson),
                Look = guarded ? confirm.Look(ArgsText(argsJson), CommandShell.Any) : CommandLook.Plain,
                MustAsk = always ? "这个工具已设为每次都要确认" : guarded && !confirm.Enabled ? ConfirmConfig.AskEvery : null,
            };
            if (await _host.WorkGate.Ask(act, ct).ConfigureAwait(false)) return null;
            return Who.T($"他没同意用 {tool}。别换个工具绕过去，问他怎么办。");
        }

        /// <summary>参数原文，排整齐给他看。</summary>
        private static string Pretty(string json)
        {
            try { using var doc = JsonDocument.Parse(json); return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }); }
            catch (JsonException) { return json; }
        }

        /// <summary>把参数里的字符串值拼起来（当命令看危不危险）。</summary>
        private static string ArgsText(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var parts = new List<string>();
                void Walk(JsonElement e)
                {
                    if (e.ValueKind == JsonValueKind.String) parts.Add(e.GetString());
                    else if (e.ValueKind == JsonValueKind.Object) foreach (var p in e.EnumerateObject()) Walk(p.Value);
                    else if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Walk(x);
                    else if (e.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) parts.Add(e.ToString());
                }
                Walk(doc.RootElement);
                return string.Join("\n", parts);
            }
            catch { return json; }
        }

        /// <summary>设置页「重新连接」：全部关掉，按 mcp.json 重新开。</summary>
        internal void Reconnect()
        {
            _pool.StopAll();
            foreach (var (name, cfg) in LoadConfig().McpServers) if (!cfg.Disabled) _pool.Open(name);
            Log.Write("MCP：重新连接");
        }

        internal static McpConfig LoadConfig()
        {
            try { return McpConfig.LoadOrCreate(CfgPath); }
            catch (Exception ex) { Log.Write("mcp.json 解析失败：" + ex.Message); return new McpConfig(); }
        }

        /// <summary>各 server 上次报的工具清单。canWrite：读到了（或者确实没有、坏了）；暂时读不到时为 false，这时别写回去（会把别的 server 的清单盖掉）。</summary>
        private static Dictionary<string, List<McpToolInfo>> LoadCache(out bool canWrite)
        {
            var r = AtomicFile.ReadJson<Dictionary<string, List<McpToolInfo>>>(CachePath, JsonOptions.Data);
            if (r.Error != null) Log.Write($"MCP：工具清单缓存读不出来（{r.State}）" + r.Error);
            canWrite = r.CanOverwrite;
            return r.Value ?? new Dictionary<string, List<McpToolInfo>>();
        }

        private static readonly object CacheLock = new object();

        /// <summary>写回这个 server 的工具清单；返回和缓存比是否有变化。</summary>
        private static bool UpdateCache(string server, List<McpToolInfo> tools)
        {
            lock (CacheLock)
            {
                var cache = LoadCache(out bool canWrite);
                string Sig(IEnumerable<McpToolInfo> l) => string.Join("\n", l.Select(t => t.Name + "|" + t.Description + "|" + t.InputSchema));
                bool changed = !cache.TryGetValue(server, out var old) || Sig(old) != Sig(tools);
                if (changed && canWrite)
                {
                    cache[server] = tools;
                    AtomicFile.Write(CachePath, JsonSerializer.Serialize(cache, JsonOptions.Data));
                }
                return changed;
            }
        }

        public void Dispose() => _pool.Dispose();
    }
}
