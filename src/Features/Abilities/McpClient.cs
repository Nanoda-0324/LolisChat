using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>mcp.json 里的一个 server（和 Claude Desktop 的 mcpServers 写法一样，配置可以直接贴过来）。</summary>
    public sealed class McpServerConfig
    {
        public string Command { get; set; }
        public List<string> Args { get; set; } = new List<string>();
        public Dictionary<string, string> Env { get; set; } = new Dictionary<string, string>();
        public string Cwd { get; set; }
        public bool Disabled { get; set; }
        /// <summary>一直开着，不等用到、闲着也不关。</summary>
        public bool KeepRunning { get; set; }
        /// <summary>这些工具的参数当命令看，危险的、看不懂的才弹窗，如 windows-mcp 的 PowerShell。</summary>
        public List<string> GuardedTools { get; set; } = new List<string>();
        /// <summary>这些工具每次调用都先弹窗问他，如改注册表。</summary>
        public List<string> ConfirmTools { get; set; } = new List<string>();
    }

    public sealed class McpConfig
    {
        public Dictionary<string, McpServerConfig> McpServers { get; set; } = new Dictionary<string, McpServerConfig>();

        public static McpConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<McpConfig>(path, c =>
        {
            c.McpServers ??= new Dictionary<string, McpServerConfig>();
            // 正在手填的空项只在这次读取时当停用，别连累其他服务。
            foreach (var name in c.McpServers.Where(x => x.Value == null).Select(x => x.Key).ToList())
                c.McpServers[name] = new McpServerConfig { Disabled = true };
        });
    }

    /// <summary>server 给的一个工具。</summary>
    public sealed class McpToolInfo
    {
        public string Name { get; set; }
        public string Description { get; set; }
        /// <summary>inputSchema 原样（JSON 字符串）。</summary>
        public string InputSchema { get; set; }
    }

    /// <summary>
    /// MCP 客户端（stdio 传输）：起一个子进程，一行一个 JSON-RPC 消息。
    /// 只用到 initialize / tools/list / tools/call；server 主动发来的通知和请求忽略（请求回一个"不支持"）。
    /// </summary>
    public sealed class McpClient : IDisposable
    {
        public const string ProtocolVersion = "2025-06-18";
        private readonly string _name;
        private readonly McpServerConfig _cfg;
        private Process _proc;
        private int _nextId;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode>> _pending = new ConcurrentDictionary<int, TaskCompletionSource<JsonNode>>();
        private readonly SemaphoreSlim _write = new SemaphoreSlim(1, 1);
        private readonly StringBuilder _stderr = new StringBuilder();

        public string Name => _name;
        /// <summary>有调用还没回来。</summary>
        public bool Busy => !_pending.IsEmpty;

        public bool Running
        {
            get { try { return _proc != null && !_proc.HasExited; } catch { return false; } }
        }
        public string ServerName { get; private set; }
        public List<McpToolInfo> Tools { get; private set; } = new List<McpToolInfo>();
        /// <summary>stderr 最后几行（排错用）。</summary>
        public string StderrTail { get { lock (_stderr) { var s = _stderr.ToString(); return s.Length > 1500 ? s.Substring(s.Length - 1500) : s; } } }

        public McpClient(string name, McpServerConfig cfg) { _name = name; _cfg = cfg; }

        /// <summary>起进程 → initialize → tools/list。</summary>
        public async Task StartAsync(TimeSpan timeout, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = string.IsNullOrWhiteSpace(_cfg.Cwd) ? Environment.CurrentDirectory : Environment.ExpandEnvironmentVariables(_cfg.Cwd),
            };
            // npx / uvx 这类在 Windows 上是 .cmd，得经 cmd 起；.exe 直接起
            string cmd = Environment.ExpandEnvironmentVariables(_cfg.Command ?? "");
            if (OperatingSystem.IsWindows() && !cmd.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                psi.FileName = "cmd.exe";
                psi.ArgumentList.Add("/d"); psi.ArgumentList.Add("/c"); psi.ArgumentList.Add(cmd);
            }
            else psi.FileName = cmd;
            foreach (var a in _cfg.Args ?? new List<string>()) psi.ArgumentList.Add(Environment.ExpandEnvironmentVariables(a));
            foreach (var kv in _cfg.Env ?? new Dictionary<string, string>()) psi.Environment[kv.Key] = Environment.ExpandEnvironmentVariables(kv.Value ?? "");

            _proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_stderr) { _stderr.AppendLine(e.Data); if (_stderr.Length > 20000) _stderr.Remove(0, 10000); } };
            _proc.Exited += (_, __) => Disconnected();
            _proc.Start();
            _proc.BeginErrorReadLine();
            _ = Task.Run(ReadLoop);

            // 握手和整份清单共用一次时限，不让每一页都重新等两分钟。
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            try { await InitializeAsync(timeout, limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new TimeoutException($"MCP「{_name}」启动超时（{timeout.TotalSeconds:0} 秒）");
            }
        }

        private async Task InitializeAsync(TimeSpan timeout, CancellationToken ct)
        {
            var init = await RequestAsync("initialize", new JsonObject
            {
                ["protocolVersion"] = ProtocolVersion,
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "LolisChat", ["version"] = "0.3" },
            }, timeout, ct).ConfigureAwait(false);
            ServerName = init?["serverInfo"]?["name"]?.GetValue<string>();
            await NotifyAsync("notifications/initialized", null).WaitAsync(ct).ConfigureAwait(false);

            var tools = new List<McpToolInfo>();
            var pages = new HashSet<string>(StringComparer.Ordinal);
            string cursor = null;
            do
            {
                var p = new JsonObject();
                if (cursor != null)
                {
                    if (!pages.Add(cursor)) throw new InvalidDataException("工具清单分页重复");
                    p["cursor"] = cursor;
                }
                var r = await RequestAsync("tools/list", p, timeout, ct).ConfigureAwait(false);
                if (r?["tools"] is JsonArray arr)
                    foreach (var t in arr)
                        tools.Add(new McpToolInfo
                        {
                            Name = t?["name"]?.GetValue<string>(),
                            Description = t?["description"]?.GetValue<string>() ?? "",
                            InputSchema = t?["inputSchema"]?.ToJsonString() ?? "{\"type\":\"object\",\"properties\":{}}",
                        });
                cursor = r?["nextCursor"]?.GetValue<string>();
            } while (!string.IsNullOrEmpty(cursor));
            Tools = tools.Where(t => !string.IsNullOrEmpty(t.Name)).ToList();
        }

        /// <summary>调一个工具，返回拼好的文字结果（图片等非文字内容给个占位说明）。</summary>
        /// <param name="sending">请求马上要写出去了：在这之前叫停就是没做，之后就说不准了。</param>
        public async Task<string> CallToolAsync(string tool, JsonNode arguments, TimeSpan timeout, CancellationToken ct, Action sending = null)
        {
            if (!Running) throw new IOException("MCP server「" + _name + "」没在运行");
            var r = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? new JsonObject() }, timeout, ct, sending).ConfigureAwait(false);
            return FormatResult(r);
        }

        public static string FormatResult(JsonNode r)
        {
            var sb = new StringBuilder();
            if (r?["content"] is JsonArray content)
                foreach (var c in content)
                {
                    string type = c?["type"]?.GetValue<string>();
                    if (type == "text") sb.AppendLine(c["text"]?.GetValue<string>());
                    else if (type == "image") sb.AppendLine("[图片 " + (c["mimeType"]?.GetValue<string>() ?? "") + "，没法直接看；需要的话存成文件再用 see_image]");
                    else if (type == "resource") sb.AppendLine(c["resource"]?["text"]?.GetValue<string>() ?? "[资源 " + c["resource"]?["uri"]?.GetValue<string>() + "]");
                    else if (type != null) sb.AppendLine("[" + type + "]");
                }
            if (sb.Length == 0 && r?["structuredContent"] != null) sb.Append(r["structuredContent"].ToJsonString());
            string text = sb.ToString().TrimEnd();
            bool isError = r?["isError"]?.GetValueKind() == JsonValueKind.True;
            return isError ? "错误：" + (text.Length == 0 ? "（server 没给原因）" : text) : (text.Length == 0 ? "（空结果）" : text);
        }

        private async Task<JsonNode> RequestAsync(string method, JsonNode @params, TimeSpan timeout, CancellationToken ct, Action sending = null)
        {
            int id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            bool sent = false;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                var msg = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
                if (@params != null) msg["params"] = @params;
                // 对方不收、写卡住了也能停下：不干等着写完
                await SendAsync(msg, cts.Token, () => { sent = true; sending?.Invoke(); }).WaitAsync(cts.Token).ConfigureAwait(false);
                return await tcs.Task.WaitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                if (sent) _ = TellCancelled(id);
                ct.ThrowIfCancellationRequested();
                throw new TimeoutException($"MCP「{_name}」{method} 超时（{timeout.TotalSeconds:0} 秒）");
            }
            finally { _pending.TryRemove(id, out _); }
        }

        /// <summary>已经发出去的不等了：告诉它一声，会停的就停下。</summary>
        private async Task TellCancelled(int id)
        {
            try { await NotifyAsync("notifications/cancelled", new JsonObject { ["requestId"] = id }).ConfigureAwait(false); } catch { }
        }

        private Task NotifyAsync(string method, JsonNode @params)
        {
            var msg = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
            if (@params != null) msg["params"] = @params;
            return SendAsync(msg);
        }

        /// <param name="sending">轮到它写、马上要写了；在这之前取消就一个字都不写。</param>
        private async Task SendAsync(JsonObject msg, CancellationToken ct = default, Action sending = null)
        {
            await _write.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                // 重连会在写入和刷新之间清走进程。只用本次拿到的管道，关闭按断线处理。
                var process = Volatile.Read(ref _proc) ?? throw new IOException("MCP server「" + _name + "」退出了");
                var input = process.StandardInput;
                sending?.Invoke();
                if (!ReferenceEquals(process, Volatile.Read(ref _proc))) throw new IOException("MCP server「" + _name + "」退出了");
                await input.WriteLineAsync(msg.ToJsonString()).ConfigureAwait(false);
                await input.FlushAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException ex) when (Volatile.Read(ref _proc) == null)
            {
                throw new IOException("MCP server「" + _name + "」退出了", ex);
            }
            finally { _write.Release(); }
        }

        private async Task ReadLoop()
        {
            try
            {
                string line;
                while ((line = await _proc.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                {
                    if (string.IsNullOrWhiteSpace(line) || line[0] != '{') continue;   // 有的 server 往 stdout 打日志
                    JsonNode node;
                    try { node = JsonNode.Parse(line); } catch { continue; }
                    var idNode = node?["id"];
                    bool isResponse = idNode != null && (node["result"] != null || node["error"] != null) && node["method"] == null;
                    if (isResponse)
                    {
                        if (idNode.GetValueKind() == JsonValueKind.Number && _pending.TryGetValue(idNode.GetValue<int>(), out var tcs))
                        {
                            if (node["error"] != null) tcs.TrySetException(new InvalidOperationException("MCP 错误：" + (node["error"]?["message"]?.GetValue<string>() ?? node["error"].ToJsonString())));
                            else tcs.TrySetResult(node["result"]);
                        }
                    }
                    else if (idNode != null && node["method"] != null)
                    {
                        // server 发来的请求（如 ping / sampling）：ping 回空结果，其余说不支持
                        string m = node["method"].GetValue<string>();
                        var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = idNode.DeepClone() };
                        if (m == "ping") reply["result"] = new JsonObject();
                        else reply["error"] = new JsonObject { ["code"] = -32601, ["message"] = "LolisChat 不支持 " + m };
                        try { await SendAsync(reply).ConfigureAwait(false); } catch { }
                    }
                }
            }
            catch { }
        }

        private void Disconnected()
        {
            foreach (var pending in _pending.Values)
                pending.TrySetException(new IOException("MCP server「" + _name + "」退出了"));
        }

        public void Dispose()
        {
            var p = Interlocked.Exchange(ref _proc, null);
            Disconnected();   // 主动关时进程对象也会释放，不能只等 Exited
            try { if (p != null && !p.HasExited) p.Kill(entireProcessTree: true); } catch { }
            p?.Dispose();
        }

        /// <summary>DeepSeek 的工具名只能是字母数字下划线横线、最长 64：server__tool。</summary>
        public static string ToolId(string server, string tool)
        {
            string s = Regex.Replace(server ?? "", @"[^A-Za-z0-9_-]", "_") + "__" + Regex.Replace(tool ?? "", @"[^A-Za-z0-9_-]", "_");
            return s.Length <= 64 ? s : s.Substring(0, 64);
        }
    }

    /// <summary>
    /// 把一个 MCP 工具包成 ITool。工具清单在启动时按缓存定下（保缓存），真正调用时才去开对应的 server（<see cref="McpPool"/>）；
    /// 开不起来就报错给她。
    /// </summary>
    public sealed class McpTool : ITool
    {
        private readonly string _server;
        private readonly McpToolInfo _info;
        private readonly Func<string, Task<McpClient>> _getClient;
        private readonly TimeSpan _timeout;
        private readonly Func<string, string, CancellationToken, Task<string>> _guard;

        /// <param name="guard">(工具名, 参数 JSON) → null 放行；否则是拒绝的说明（他没同意等）。</param>
        public McpTool(string server, McpToolInfo info, Func<string, Task<McpClient>> getClient, TimeSpan timeout, Func<string, string, CancellationToken, Task<string>> guard = null)
        { _server = server; _info = info; _getClient = getClient; _timeout = timeout; _guard = guard; }

        public string Name => McpClient.ToolId(_server, _info.Name);
        public string Description => $"[MCP·{_server}] " + Txt.Cut(_info.Description, 900);
        public string ParametersSchema
        {
            get
            {
                try
                {
                    var o = JsonNode.Parse(_info.InputSchema) as JsonObject ?? new JsonObject();
                    if (o["type"] == null) o["type"] = "object";
                    if (o["properties"] == null) o["properties"] = new JsonObject();
                    o.Remove("$schema");
                    return o.ToJsonString();
                }
                catch { return "{\"type\":\"object\",\"properties\":{}}"; }
            }
        }

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            if (_guard != null)
            {
                string deny = await _guard(_info.Name, args.ValueKind == JsonValueKind.Object ? args.GetRawText() : "{}", ct).ConfigureAwait(false);
                if (deny != null) return deny;
            }
            ToolRun.Wait();   // 等它起来、排队写：这时叫停，确定没做
            var client = await _getClient(_server).WaitAsync(ct).ConfigureAwait(false);
            if (client == null || !client.Running) return $"错误：MCP server「{_server}」没起来，这一轮别再调它的工具。原因在设置「能力与安全 · 工作台」里，可以告诉他。";
            JsonNode a = args.ValueKind == JsonValueKind.Object ? JsonNode.Parse(args.GetRawText()) : new JsonObject();
            bool sent = false;
            try { return await client.CallToolAsync(_info.Name, a, _timeout, ct, () => { sent = true; ToolRun.Work(); }).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { return "错误：" + ex.Message + (sent && ex is TimeoutException or IOException ? "。已经交给它了，做没做成不知道，先看一眼再决定要不要重来" : ""); }
        }
    }
}
