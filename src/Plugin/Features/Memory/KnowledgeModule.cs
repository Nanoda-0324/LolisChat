using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Core;
using LolisChat.Features.Memory;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 知识库（规矩在 <see cref="Knowledge"/>，设置「记忆与记录 · 知识库」）：读 persona\knowledge 里的 .txt / .md（每分钟看一眼有没有改动），
    /// 别的 mod 通过 LolisChatApi 登记的也放在同一个书架上（<see cref="LolisChatPlugin.Knowledge"/>）。
    /// 他每发一句话，在本机翻出最像的几段，附进这一轮实况（原文挂 raw，不换称呼）。
    /// </summary>
    internal sealed class KnowledgeModule : ILolisModule
    {
        /// <summary>文件夹里的文件在书架上的来源名前缀（别的 mod 登记的不带它，重读文件夹时不会被删）。</summary>
        public const string FilePrefix = "文件:";
        private const long MaxFileBytes = 2 * 1024 * 1024;

        private readonly object _sync = new object();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _dir, _stamp;
        // 这一轮要附的段：他连发几句、聊天那边并成一轮发时，几句各自翻到的都留着（取用时才清）
        private readonly List<(KnowledgeChunk chunk, double score)> _pending = new List<(KnowledgeChunk, double)>();

        public string Name => "知识库";

        private KnowledgeConfig Cfg => _host.Settings.Knowledge.Value;

        /// <summary>知识库文件夹：数据目录的 persona\knowledge。</summary>
        internal static string Folder => Path.Combine(LolisChatPlugin.Layout.PersonaDir, "knowledge");

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，知识库不启动");
            host.Knowledge.Resize(Cfg.ChunkChars);
            _dir = Folder;
            try { Directory.CreateDirectory(_dir); } catch (Exception ex) { Log.Write("知识库：文件夹建不起来：" + ex.Message); }
            RescanIfChanged();
            _k.Heartbeat.Every("知识库：看文件夹", TimeSpan.FromMinutes(1), _ => RescanIfChanged(), TimeSpan.FromMinutes(1));
            host.Events.UserSpoke += OnUserSpoke;
            host.Settings.Knowledge.Changed += OnChanged;
            host.State.AddOneShot(() =>
            {
                lock (_sync)
                {
                    if (_pending.Count == 0) return null;
                    var cfg = Cfg;
                    if (!cfg.Enabled) { _pending.Clear(); return null; }
                    var hits = _pending.Where(h => h.score >= cfg.MinScore && host.Knowledge.Current(h.chunk))
                        .OrderByDescending(h => h.score).Take(Math.Clamp(cfg.MaxHits, 1, 8)).ToList();
                    _pending.Clear();
                    return Knowledge.Fragment(hits, cfg.ChunkChars);
                }
            }, raw: true);
            _k.Console.Register("知识库", "知识库 [一句话]：不带话列出书架上有什么；带话 = 他这么说会翻出哪几段（只看）", args =>
            {
                if (args.Length == 0)
                {
                    var src = host.Knowledge.Sources();
                    return src.Count == 0 ? $"书架是空的（文件夹 {_dir}）" : string.Join("\n", src.Select(s => $"{s.source}：{s.chunks} 段"));
                }
                var cfg = Cfg;
                var hits = host.Knowledge.Search(string.Join(" ", args), cfg.MaxHits, cfg.MinScore);
                return hits.Count == 0 ? "翻不到够像的" : string.Join("\n", hits.Select(h => $"{h.score:0.00} {h.chunk.Source} 「{h.chunk.Title}」{Txt.Brief(h.chunk.Text, 60)}"));
            });
            var n = host.Knowledge.Sources();
            Log.Write($"知识库就绪：{n.Count} 个来源、{n.Sum(s => s.chunks)} 段，enabled={Cfg.Enabled}");
        }

        /// <summary>文件夹里的文件（名字、大小、修改时间）变了才重读。</summary>
        private void RescanIfChanged()
        {
            try
            {
                // 文件夹没了：文件来源全清掉（别的 mod 登记的不动）
                if (!Directory.Exists(_dir)) { if (_stamp != "") { _host.Knowledge.Keep(FilePrefix, new HashSet<string>()); _stamp = ""; } return; }
                var files = Directory.EnumerateFiles(_dir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.Ordinal).ToList();
                string stamp = "|" + string.Join("|", files.Select(f => { var i = new FileInfo(f); return $"{f}:{i.Length}:{i.LastWriteTimeUtc.Ticks}"; }));
                if (stamp == _stamp) return;
                // 先全读进来，全读成了才换上、才记下这一版；中途有文件被占着就整轮作罢，下一分钟再来（不然旧内容会一直留着）
                var fresh = new List<(string source, string title, string text)>();
                foreach (var f in files)
                {
                    string rel = Path.GetRelativePath(_dir, f);
                    if (new FileInfo(f).Length > MaxFileBytes) { Log.Write($"知识库：{rel} 超过 2MB，不读"); continue; }
                    string source = FilePrefix + rel;
                    fresh.Add((source, Path.GetFileNameWithoutExtension(f), File.ReadAllText(f, Encoding.UTF8)));
                }
                var keep = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (source, title, text) in fresh) { _host.Knowledge.SetText(source, title, text); keep.Add(source); }
                _host.Knowledge.Keep(FilePrefix, keep);
                _stamp = stamp;
                int total = _host.Knowledge.Sources().Where(s => keep.Contains(s.source)).Sum(s => s.chunks);
                Log.Write($"知识库：读了文件夹，{keep.Count} 个文件、{total} 段");
            }
            catch (Exception ex) { Log.Write("知识库：读文件夹出错：" + ex.Message); }
        }

        private void OnChanged(KnowledgeConfig before, KnowledgeConfig after)
        {
            _host.Knowledge.Resize(after.ChunkChars);
            if (!after.Enabled) lock (_sync) _pending.Clear();
        }

        private void OnUserSpoke(string text)
        {
            try
            {
                var cfg = Cfg;
                if (!cfg.Enabled) return;
                var hits = _host.Knowledge.Search(text, cfg.MaxHits, cfg.MinScore);
                if (hits.Count == 0) return;
                lock (_sync)
                {
                    if (!ReferenceEquals(cfg, Cfg)) return;   // 查询期间改过设置，旧查询不再入队
                    foreach (var h in hits) if (!_pending.Any(x => ReferenceEquals(x.chunk, h.chunk))) _pending.Add(h);
                }
                Log.Write("知识库：翻到 " + string.Join("、", hits.Select(h => $"「{h.chunk.Title}」{h.score:0.00}")));
            }
            catch (Exception ex) { Log.Write("知识库翻资料出错：" + ex.Message); }
        }

        public void Dispose()
        {
            if (_host == null) return;
            _host.Events.UserSpoke -= OnUserSpoke;
            _host.Settings.Knowledge.Changed -= OnChanged;
            lock (_sync) _pending.Clear();
        }
    }
}
