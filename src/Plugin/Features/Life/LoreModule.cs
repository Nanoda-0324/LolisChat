#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 见识：她研究过的，他说到时想得起来。底就是笔记文件夹，后台一分钟看一眼变没变；规矩在 <see cref="Lores"/>。
    /// 选题（不研究第二遍）、画画题材、回忆册也从这里拿。提过哪篇只记在内存里：重启以后再提一次不碍事。
    /// </summary>
    internal sealed class LoreModule : ILolisModule
    {
        private const long MaxFileBytes = 256 * 1024;
        private readonly object _sync = new object();
        private readonly Dictionary<string, DateTime> _told = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private IReadOnlyList<Lore> _all = Array.Empty<Lore>();
        private string? _stamp;
        private (LoreLine line, DateTime at)? _pending;

        public string Name => "见识";

        private bool On => _host.Settings.Growth.Value.Lore;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，见识不启动");
            _k.Heartbeat.Every("见识：看笔记文件夹", TimeSpan.FromMinutes(1), _ => Reread(), TimeSpan.FromSeconds(20));
            host.Events.UserSpoke += OnUserSpoke;
            host.State.AddOneShot(Take);
            host.Lore = All;
            _k.Console.Register("见识", "见识 [一句话]：她研究过哪些；带话 = 他这么说会让她想起哪篇（只看）", args =>
            {
                Reread();
                var all = All();
                if (args.Length > 0) return Lores.For(string.Join(" ", args), Who.Name, all, new Dictionary<string, DateTime>(), _k.Clock.Now)?.Text ?? "想不起什么";
                return all.Count == 0 ? "笔记文件夹里没有她的研究笔记" : string.Join("\n", Lores.Distinct(all).Select(l => $"{l.At:MM-dd} {l.Topic}：{Txt.Brief(l.Gist, 60)}"));
            });
            Log.Write($"见识就绪：enabled={On}");
        }

        private IReadOnlyList<Lore> All() { lock (_sync) return _all; }

        /// <summary>文件夹变了才重读；有文件被占着就整轮作罢，下一分钟再来。</summary>
        private void Reread()
        {
            try
            {
                var files = LolisChatPlugin.Notes(_host.Settings.Outputs.Value).Files("*.md").Select(f => new FileInfo(f)).Where(f => f.Length <= MaxFileBytes).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
                string stamp = string.Join("|", files.Select(f => $"{f.FullName}:{f.Length}:{f.LastWriteTimeUtc.Ticks}"));
                if (stamp == _stamp) return;
                var all = files.Select(f => Lores.Read(f.FullName, File.ReadAllText(f.FullName, Encoding.UTF8), f.LastWriteTime)).OfType<Lore>().ToList();
                lock (_sync) _all = all;
                _stamp = stamp;
                Log.Write($"见识：读了 {all.Count} 篇研究笔记");
            }
            catch (Exception ex) { Log.Write("见识：读笔记出错 " + ex.Message); }
        }

        private void OnUserSpoke(string text)
        {
            try
            {
                lock (_sync)
                {
                    _pending = null;   // 上一句没用上的作废：过时了再提就怪了
                    if (!On) return;
                    // 刚研究完的那篇，实况里本来就写着
                    var fresh = _k.Clock.Now.AddMinutes(-Math.Max(1, _host.Settings.Outputs.Value.AnnounceMinutes));
                    if (Lores.For(text, Who.Name, _all.Where(l => l.At < fresh).ToList(), _told, _k.Clock.Now) is { } line) _pending = (line, _k.Clock.Now);
                }
            }
            catch (Exception ex) { Log.Write("见识出错：" + ex.Message); }
        }

        /// <summary>放进这一轮的实况。他那句没进对话（斜杠指令这类）的，过两分钟就不算了。</summary>
        private string? Take()
        {
            lock (_sync)
            {
                if (_pending is not { } p) return null;
                _pending = null;
                if (!On || (_k.Clock.Now - p.at).TotalMinutes is < 0 or > 2) return null;
                foreach (string f in p.line.Files) _told[f] = _k.Clock.Now;
                Log.Write("见识：" + Txt.Brief(p.line.Text, 40));
                return p.line.Text;
            }
        }

        public void Dispose() { try { if (_host != null) _host.Events.UserSpoke -= OnUserSpoke; } catch { } }
    }
}
