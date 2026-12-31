#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Play;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她在游戏里说的话：该写了就在后台请她照人设写一份存着（<see cref="PlayLines"/>），平时从里面挑。任意线程可调。
    /// </summary>
    internal sealed class PlayTalk
    {
        private readonly object _sync = new object();
        private readonly LolisChatPlugin _host;
        private readonly KernelHost _k;
        private readonly StateFile<PlayLinesState> _file;
        private readonly Dictionary<PlayCue, string> _last = new Dictionary<PlayCue, string>();
        private bool _writing;

        public PlayTalk(LolisChatPlugin host, KernelHost k)
        {
            _host = host;
            _k = k;
            _file = new StateFile<PlayLinesState>(k.Layout.State("play_lines.json"), JsonOptions.Data, m => Log.Write("小游戏：" + m), PlayLinesState.Fix);
        }

        /// <summary>人设的指纹。人设正被别的程序占着、读不出来是 null：这会儿先不说、不写，别当成人设变了去重写。</summary>
        private static string? Print()
        {
            string path = LolisChatPlugin.DataFile("persona.txt");
            try { return PlayLines.Print(File.Exists(path) ? File.ReadAllText(path) : ""); }
            catch (Exception ex) { Log.Write("小游戏：人设这会儿读不出来 " + ex.Message); return null; }
        }

        private string? Pick(PlayCue cue, string? last, Func<int, int> pick) =>
            _file.TryReload() && Print() is string print ? PlayLines.Pick(_file.Value, print, cue, last, pick) : null;

        /// <summary>这种场合挑一句，不和上次的一样；还没写好是 null。</summary>
        public string? Take(PlayCue cue)
        {
            lock (_sync)
            {
                string? s = Pick(cue, _last.GetValueOrDefault(cue), RandomNumberGenerator.GetInt32);
                if (s != null) _last[cue] = s;
                return s;
            }
        }

        /// <summary>有没有写好的。</summary>
        public bool Has(PlayCue cue)
        {
            lock (_sync) return Pick(cue, null, _ => 0) != null;
        }

        /// <summary>没写过、人设变了、满 30 天了：在后台写一份。只在他真的开了一局时调，不玩的人一次请求也不发。</summary>
        public void Prepare()
        {
            if (Print() is not string print) return;
            lock (_sync)
            {
                if (_writing || !_file.TryReload() || !PlayLines.Due(_file.Value, print, _k.Clock.Now)) return;
                _writing = true;
            }
            Task.Run(async () =>
            {
                try
                {
                    _host.ReloadConfig();
                    var r = await _k.Muse.AskAsync(new MuseRequest(PlayLines.Purpose, PlayLines.Instruction()) { Shape = MuseShape.Formatted, WithState = false, AllowMood = false, MaxTokens = 1200, Matter = Matter.Always }).ConfigureAwait(false);
                    if (!r.Ok && (r.Skipped || r.OverBudget)) { Log.Write("小游戏：她那几句话先不写（" + r.Error + "）"); return; }
                    var got = r.Ok ? PlayLines.Parse(r.Text) : null;
                    lock (_sync)
                    {
                        if (got != null) _file.Replace(new PlayLinesState { Print = print, At = _k.Clock.Now, Lines = got });
                        else _file.Value.Failed = _k.Clock.Now;
                        _file.Save();
                    }
                    Log.Write(got != null ? "小游戏：她把玩的时候说的话写好了" : "小游戏：话没写成（" + (r.Error ?? "写回来的不合格式") + "），过两小时再玩时重写");
                }
                catch (Exception ex) { Log.Write("小游戏：写话出错 " + ex.Message); }
                finally { lock (_sync) _writing = false; }
            });
        }
    }
}
