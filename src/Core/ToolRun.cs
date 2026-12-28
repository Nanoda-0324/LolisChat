#nullable enable
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Core
{
    /// <summary>
    /// 一次工具调用走到哪一步了：对话循环开头开一个，工具自己报（沿着 await 往下传，不用多带参数；直接调工具、没人开的时候报了也没事）。
    ///   · 还在等他点头、等外来工具起来（<see cref="Wait"/>）时叫停：确定没做；动手以后（<see cref="Work"/>，不报就算动手了）叫停：做没做成不知道。
    ///   · 花钱的请求从 <see cref="SendAsync"/> 走：压根没发出去的，记上的次数要退。
    /// </summary>
    public sealed class ToolRun
    {
        private static readonly AsyncLocal<ToolRun?> Now = new AsyncLocal<ToolRun?>();

        /// <summary>还没动手。</summary>
        public bool Waiting { get; private set; }
        /// <summary>花钱的请求发出去过。</summary>
        public bool Sent { get; private set; }

        internal static ToolRun Begin() => Now.Value = new ToolRun();
        internal static void End() => Now.Value = null;

        /// <summary>接下来只是等着，什么都还没做。</summary>
        public static void Wait() { if (Now.Value is { } r) r.Waiting = true; }
        /// <summary>开始动手了。</summary>
        public static void Work() { if (Now.Value is { } r) r.Waiting = false; }

        /// <summary>发一个要花钱的请求。只有确定没连上的才算没发。</summary>
        public static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage req, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            bool sent = true;
            try { return await http.SendAsync(req, ct).ConfigureAwait(false); }
            catch (Exception ex) when (DeepSeekClient.NeverSent(ex)) { sent = false; throw; }
            finally { if (sent && Now.Value is { } r) r.Sent = true; }
        }
    }

    /// <summary>调工具之前的检查结果。Refused 不为空：不调，把这句给她看。Refund：放行时记了一次花费，请求压根没发出去就调它退掉。</summary>
    public readonly record struct ToolPass(string? Refused, Action? Refund = null);
}
