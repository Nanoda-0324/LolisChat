using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 他框一块屏幕给她看。图本身不进对话，进的是看图模型写的画面说明（见 LookNote）。两个入口，框和看是同一套：
    ///   · 「/看」（<see cref="LookAsync"/>）：看完当他说的一句发给她，图留在截图文件夹；
    ///   · 聊天里说「看看这个」，她用 look_screen（<see cref="LookNowAsync"/>）：说明交回正在说的这一轮，图看完就删。
    /// </summary>
    public partial class LolisChatPlugin
    {
        /// <summary>她请他框的，这么久没动手就收起来。</summary>
        private const double PickSeconds = 60;
        private static string LookTemp => Path.Combine(Path.GetTempPath(), "LolisChat", "look");

        private SeeImageTool _see;
        private int _looking;

        /// <param name="words">指令后面跟的那句话，可以是空的。</param>
        /// <param name="dir">图存哪。</param>
        internal async Task LookAsync(string words, string dir)
        {
            if (Interlocked.Exchange(ref _looking, 1) == 1) return;   // 上一块还没框完或没看完
            try
            {
                if (_see.WhyNot() is { } why) { Say("（无法看图：" + Txt.Brief(why, 80) + "）"); return; }
                await Task.Delay(250).ConfigureAwait(false);   // 等菜单收起来，免得截进去
                string path = await MW.Dispatcher.InvokeAsync(() => RegionPicker.Pick(dir)).Task.ConfigureAwait(false);
                if (path == null) { Log.Write("框屏幕：他取消了"); return; }
                await SeeFileAsync(path, words).ConfigureAwait(false);
            }
            catch (Exception ex) { Log.Write("框屏幕没成：" + Diagnosis.TurnFailure(ex)); Say("（没能看图：" + LineGuard.Reason(ex) + "）"); }
            finally { Interlocked.Exchange(ref _looking, 0); }
        }

        /// <summary>把一张已经存好的图给她看（截图卡片上的「给她看」也走这里）：看图模型写画面说明，她接话。</summary>
        internal async Task SeeFileAsync(string path, string words)
        {
            Say(LolisTalkBox.HintLook);
            var (ok, seen) = await _see.SeeAsync(path, LookNote.Ask(words), CancellationToken.None).ConfigureAwait(false);
            if (!ok) { Log.Write("给她看图：失败"); Say("（没能看图：" + Txt.Brief(seen, 80) + "）"); return; }
            string file = Path.GetRelativePath(WorkDir(), path);
            if (file.StartsWith("..")) file = path;
            bool silent = string.IsNullOrWhiteSpace(words);
            TalkBox.Chat(silent ? LookNote.Silent : words.Trim(), LookNote.Compose(seen, ChatTools.Errands ? file : null), silent ? LineSource.System : LineSource.Slash);
        }

        /// <summary>请他现在框一块，看完把画面说明交回来。没看成时 seen 是 null，why 是原因。图不留。</summary>
        internal async Task<(string seen, string why)> LookNowAsync(string words, CancellationToken ct)
        {
            if (_see.WhyNot() is { } not) return (null, not);
            if (Desktop.IsFullscreen()) return (null, "他正全屏着，没弹框选，等他退出来再看");
            if (Interlocked.Exchange(ref _looking, 1) == 1) return (null, "上一块还没看完");
            string path = null;
            try
            {
                path = await MW.Dispatcher.InvokeAsync(() => RegionPicker.Pick(LookTemp, tip: "拖动鼠标，框选一块给她看　只发送框里的内容，看完就删除　按 Esc 取消", seconds: PickSeconds, ct: ct)).Task.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();   // 框好的那一刻叫停了：图不发出去
                if (path == null) return (null, "他没框（按了取消，或者过了一分钟）");
                Say(LolisTalkBox.HintLook);
                var (ok, seen) = await _see.SeeAsync(path, LookNote.Ask(words), ct).ConfigureAwait(false);
                return ok ? (seen, null) : (null, seen);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { Log.Write("框屏幕没成：" + Diagnosis.TurnFailure(ex)); return (null, LineGuard.Reason(ex)); }
            finally
            {
                ClearLookTemp();
                Interlocked.Exchange(ref _looking, 0);
            }
        }

        /// <summary>删掉框给她看的图。上次没来得及删的（中途退出）下次启动时删。</summary>
        internal static void ClearLookTemp()
        {
            try { if (Directory.Exists(LookTemp)) foreach (string f in Directory.GetFiles(LookTemp, "看_*.png")) File.Delete(f); }
            catch (Exception ex) { Log.Write("框给她看的图没删掉：" + ex.Message); }
        }
    }
}
