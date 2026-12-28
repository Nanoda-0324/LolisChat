using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 小助手：看他的屏幕（<see cref="LookScreenTool"/>）。他在聊天里说了要她看，才弹框选；看哪块由他自己框，她从不自己截屏。
    /// 他没说清楚就先问一句，十分钟内他答应了再弹。一轮只弹一次。
    /// </summary>
    internal sealed partial class ErrandModule
    {
        private void StartLook()
        {
            LolisChatPlugin.ClearLookTemp();
            _host.ChatTools.Add(new LookScreenTool(this));
            _host.Agent?.ToolGate?.SetKeywords(LookScreenTool.ToolName, new[] { "看看", "看一下", "看下", "看一眼", "看这", "看我", "帮我看", "给你看", "你看", "瞧", "瞅", "屏幕", "报错", "弹窗", "界面", "截图", "这张图" });
        }

        internal async Task<string> LookAsync(CancellationToken ct)
        {
            var turn = _host.Agent.Turn;
            if (!On || turn == null || !turn.FromUser) return "没有看：只有他自己开口让你看的时候才行。";
            if (_memo.Looked(turn)) return "没有看：这一轮已经请他框过一次了，照刚才的结果说。";
            var now = _k.Clock.Now;
            string words = turn.Own.LastOrDefault(ErrandIntent.WantsLook) ?? (turn.Own.Any(ErrandIntent.SaysYes) ? _memo.AskedLook(now) : null);
            if (words == null)
            {
                _memo.SetAskedLook(now, turn.Own.Last());
                _host.Agent.ToolGate?.Pin(LookScreenTool.ToolName);
                return "没有看：他这次没说要你看屏幕。先问一句要不要框一块给你看，他答应了再用。";
            }
            int batch = _memo.Batch;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, _memo.Token);   // 关掉时：框着的收起来，还没发出去的图不发，正在看的停下
            _memo.SetLooked(turn);
            string seen = null, why = JustOff;
            if (_memo.Current(batch))
                try { (seen, why) = await _host.LookNowAsync(words, stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            if (!_memo.Current(batch)) (seen, why) = (null, JustOff);
            Log.Write(seen != null ? "小助手：看了他框的一块屏幕" : "小助手：没看屏幕");
            return seen != null ? LookNote.Seen(seen) : $"没有看到：{why}。直说没看到就好，别追着要，也别编画面。";
        }
    }
}
