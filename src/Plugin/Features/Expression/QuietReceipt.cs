#nullable enable
using System;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Voice;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 过了那会儿就没意思的一句（陪写代码、叫他玩）：要播起手时、要出第一个字时各再看一眼还该不该说；
    /// 他没理会也不回头补给他看；真画出来了才补进历史、才记账。
    /// </summary>
    internal sealed class QuietReceipt : IShowReceipt
    {
        private readonly LolisChatPlugin _host;
        private readonly string _source, _text;
        private readonly Func<bool, string?> _whyNot;
        private readonly Action _shown;

        /// <param name="source">日志里写是谁要说的。</param>
        /// <param name="whyNot">现在为什么不该说了，还能说是 null。参数同 <see cref="IShowReceipt.Before"/>。界面线程上问。</param>
        /// <param name="shown">第一个字画出来了：记账。在后台线程上做，免得写文件卡着界面。</param>
        public QuietReceipt(LolisChatPlugin host, string source, string text, Func<bool, string?> whyNot, Action shown)
        {
            _host = host; _source = source; _text = text; _whyNot = whyNot; _shown = shown;
        }

        public bool Before(bool last)
        {
            if (_whyNot(last) is string why) { SpeakLog.Write($"{_source}：「{Txt.Brief(_text, 40)}」没冒出来（{why}）"); return false; }
            _host.Replay?.Skip(_text);
            return true;
        }

        public bool After(bool shown)
        {
            if (!shown) { SpeakLog.Write($"{_source}：「{Txt.Brief(_text, 40)}」气泡没画出来，不记"); return false; }
            _host.Codemate?.Talked();
            Task.Run(() =>
            {
                try { _shown(); }
                catch (Exception ex) { Log.Write($"{_source}：说完没记上 " + ex.Message); }
            });
            return true;
        }
    }
}
