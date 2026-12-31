#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// MCP 的几个 server 什么时候开、什么时候关：用到才开，<see cref="Idle"/> 没人用就关掉（一个常要占几十到几百 MB，平时根本用不上）。
    /// 开着的照常用；中途退出了再用会重连一次，30 秒内不反复试。配置里写了 keepRunning 的一直开着。
    /// </summary>
    public sealed class McpPool : IDisposable
    {
        /// <summary>这么久没人用就关掉。</summary>
        public static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(120), RetryGap = TimeSpan.FromSeconds(30);

        private sealed class Slot
        {
            public Task<McpClient?>? Client;
            public DateTime Used, Retried;
            public string? Status;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>();
        private readonly Func<string, McpServerConfig?> _config;
        private readonly Func<string, McpClient, string?> _started;
        private readonly Func<DateTime> _now;
        private bool _closed;
        private CancellationTokenSource? _starting;

        /// <param name="config">这个 server 的配置；没有、停用了是 null。</param>
        /// <param name="started">开好了：核对它的工具清单，要跟他说的话（比如「工具有变化」）返回出来，跟在状态后面。</param>
        public McpPool(Func<string, McpServerConfig?> config, Func<string, McpClient, string?> started, Func<DateTime> now)
        { _config = config; _started = started; _now = now; }

        /// <summary>拿来用：没开就开、正在开就等。开不起来是 null。</summary>
        public async Task<McpClient?> Get(string server)
        {
            Task<McpClient?>? t;
            lock (_sync) t = Take(server);
            return t == null ? null : await t.ConfigureAwait(false);
        }

        /// <summary>先开着，不等它（第一次加的要连上才知道有哪些工具；他点了「重新连接」）。</summary>
        public void Open(string server) { lock (_sync) Take(server); }

        private Task<McpClient?>? Take(string server)
        {
            if (_closed || _config(server) is not { } cfg) return null;
            if (!_slots.TryGetValue(server, out var slot)) _slots[server] = slot = new Slot();
            slot.Used = _now();
            if (slot.Client is { } had)
            {
                if (!had.IsCompleted || had.Result is { Running: true }) return had;
                if ((_now() - slot.Retried).Duration() < RetryGap) return null;
                slot.Retried = _now();
                Log.Write($"MCP「{server}」不在了，重新连");
                had.Result?.Dispose();
            }
            slot.Status = "启动中…";
            var token = (_starting ??= new CancellationTokenSource()).Token;
            return slot.Client = Task.Run(() => Launch(server, cfg, slot, token));
        }

        private async Task<McpClient?> Launch(string server, McpServerConfig cfg, Slot slot, CancellationToken ct)
        {
            var c = new McpClient(server, cfg);
            string status;
            bool ok = false;
            try
            {
                ct.ThrowIfCancellationRequested();
                await c.StartAsync(StartTimeout, ct).ConfigureAwait(false);
                lock (_sync) if (_closed || !_slots.TryGetValue(server, out var mine) || mine != slot) throw new OperationCanceledException("开着的时候改主意了：全部关掉、重新连接过");   // 别拿旧的清单盖掉新的
                status = $"运行中（{c.ServerName ?? "?"}，{c.Tools.Count} 个工具）" + _started(server, c);
                ok = true;
                Log.Write($"MCP「{server}」：运行中（{c.Tools.Count} 个工具）");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                c.Dispose();
                return null;
            }
            catch (Exception ex)
            {
                string tail = c.StderrTail.Trim();
                status = "失败：" + ex.Message + (tail.Length > 0 ? "\n" + tail.Split('\n').Last().Trim() : "");
                Log.Write($"MCP「{server}」启动失败，详情见设置页");
                c.Dispose();
            }
            lock (_sync)
            {
                slot.Status = status;
                slot.Used = _now();   // 开起来要十几秒的，从开好了起算
                if (!ok) slot.Retried = _now();   // 没开起来：过一会儿再试，别每次用都干等两分钟
            }
            return ok ? c : null;
        }

        /// <summary>关掉闲着的；返回关了哪几个。</summary>
        public List<string> Rest()
        {
            var stop = new List<(string name, McpClient client)>();
            lock (_sync)
                foreach (var (name, slot) in _slots)
                {
                    if (slot.Client is not { IsCompleted: true, Result: { Running: true, Busy: false } c } || (_now() - slot.Used).Duration() < Idle || _config(name)?.KeepRunning == true) continue;
                    (slot.Client, slot.Status) = (null, null);
                    stop.Add((name, c));
                }
            foreach (var (_, c) in stop) c.Dispose();   // 杀整棵进程树，慢，放在锁外面
            return stop.ConvertAll(s => s.name);
        }

        /// <summary>设置页看的状态；没开过、关掉了是 null，开过又自己退出的照实说。</summary>
        public string? StatusOf(string server)
        {
            lock (_sync)
            {
                if (!_slots.TryGetValue(server, out var slot)) return null;
                return slot.Client is { IsCompletedSuccessfully: true, Result: { Running: false } } ? "退出了，下次用到时会自动重新连接" : slot.Status;
            }
        }

        /// <summary>全部关掉（之后再用照样会开）。开好的当场关，还在握手的也叫停。</summary>
        public void StopAll()
        {
            List<Task<McpClient?>> all;
            CancellationTokenSource? starting;
            lock (_sync)
            {
                starting = _starting;
                _starting = null;
                all = _slots.Values.Where(s => s.Client != null).Select(s => s.Client!).ToList();
                _slots.Clear();
            }
            starting?.Cancel();
            starting?.Dispose();
            foreach (var t in all)
            {
                if (t.IsCompleted) t.Result?.Dispose();
                else _ = t.ContinueWith(x => x.Result?.Dispose(), TaskScheduler.Default);
            }
        }

        /// <summary>退出 VPet：不留孤儿进程，也不再开新的。</summary>
        public void Dispose() { lock (_sync) _closed = true; StopAll(); }
    }
}
