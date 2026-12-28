using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 熟练度：数一数画了几张、写了几篇研究笔记（回忆册认的那些），加上他在回忆册里点的 ♥（一个算 2 分），算出每门手艺现在在哪一档。
    /// · 画画提示词跟着档位变（PaintModule 发图前调 <see cref="Proficiency.ApplyToPaintPrompt"/>）。
    /// · 实况里带一句「你的手艺」，她能聊自己的进步；升档时记进事件簿。
    /// ♥ 存在 state\hearts.json（点的是哪个文件），档位记在同一个文件里（看升没升档）。
    /// </summary>
    internal sealed class ProficiencyModule : ILolisModule
    {
        private sealed class Saved
        {
            public List<string> Hearts { get; set; } = new List<string>();
            public int PaintLevel { get; set; }
            public int ResearchLevel { get; set; }
        }

        private readonly object _sync = new object();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _path;
        private StateFile<Saved> _saved;
        private (Skill paint, Skill research) _cache;
        private DateTime _cachedAt = DateTime.MinValue;

        /// <summary>升档记进事件簿时的开头（成长那张卡靠它认出来）。</summary>
        internal const string NoteHead = "熟练度 · ";

        public string Name => "熟练度";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，熟练度不启动");
            _path = _k.Layout.State("hearts.json");
            bool first = !File.Exists(_path);
            _saved = new StateFile<Saved>(_path, JsonOptions.Data, m => Log.Write("熟练度：" + m), v => v.Hearts ??= new List<string>(), keepBackup: true);   // ♥ 是他点的，留一份上一版
            if (first)
            {
                // 第一次：以前画的、写的算起点，不当成「刚升档」记一笔
                var (p0, r0) = Skills(true);
                _saved.Value.PaintLevel = p0.Level;
                _saved.Value.ResearchLevel = r0.Level;
                lock (_sync) Save();
            }
            host.HasHeart = file => { lock (_sync) return Loved(file); };
            host.SetHeart = SetHeart;
            host.Skills = () => Skills(false);
            host.State.AddFragment(() => { var (p, r) = Skills(false); return Proficiency.Fragment(p, r); });
            _k.Heartbeat.Every("熟练度", TimeSpan.FromMinutes(10), _ => CheckLevelUp(), TimeSpan.FromMinutes(2));
            var (paint, research) = Skills(true);
            Log.Write($"熟练度就绪：画画「{paint.Word}」（{paint.Works} 张，♥ {paint.Hearts}），研究「{research.Word}」（{research.Works} 篇，♥ {research.Hearts}）");
        }

        /// <summary>两门手艺现在的熟练度（读文件夹，2 分钟内用缓存）。</summary>
        private (Skill paint, Skill research) Skills(bool fresh)
        {
            lock (_sync)
            {
                if (!fresh && Later.Within(_cachedAt, _k.Clock.Now, TimeSpan.FromMinutes(2)) && _cache.paint != null) return _cache;
                var paintings = Album.Paintings(LolisChatPlugin.Paintings(_host.Settings.Paint.Value));
                var notes = Album.ResearchNotes(LolisChatPlugin.Notes(_host.Settings.Outputs.Value));
                int Hearts(IEnumerable<AlbumItem> items) => items.Count(i => i.File != null && Loved(i.File));
                _cache = (Proficiency.Of("画画", paintings.Count, Hearts(paintings), Proficiency.PaintLevels, paintings.Count(i => i.Light)),
                          Proficiency.Of("研究", notes.Count, Hearts(notes), Proficiency.ResearchLevels, notes.Count(i => i.Light)));
                _cachedAt = _k.Clock.Now;
                return _cache;
            }
        }

        /// <summary>点过 ♥ 没有：认文件名，挪过地方也算。拿着锁叫。</summary>
        private bool Loved(string file) => _saved.Value.Hearts.Any(h => OutputFolders.Same(h, file));

        private void SetHeart(string file, bool on)
        {
            if (string.IsNullOrWhiteSpace(file)) return;
            lock (_sync)
            {
                if (!_saved.TryReload()) { Log.Write("熟练度：♥ 的记录暂时读不到，这次没点上"); return; }
                bool has = Loved(file);
                if (on == has) return;
                var before = _saved.Value.Hearts.ToList();
                if (on) _saved.Value.Hearts.Add(file);
                else _saved.Value.Hearts.RemoveAll(h => OutputFolders.Same(h, file));
                if (!_saved.Save())
                {
                    _saved.Value.Hearts = before;
                    return;   // 相册会重画，不把没保存的 ♥ 算进熟练度
                }
                _cachedAt = DateTime.MinValue;
            }
            Log.Write($"熟练度：{(on ? "点了" : "取消了")} ♥（{Path.GetFileName(file)}）");
            if (on) _host.Note("up", "你给「" + Path.GetFileNameWithoutExtension(file) + "」点了 ♥");
            CheckLevelUp();
        }

        /// <summary>升档了：记进事件簿（她的一天、聊天记录里看得到）。</summary>
        private void CheckLevelUp()
        {
            try
            {
                var (paint, research) = Skills(true);
                var ups = new List<string>();
                lock (_sync)
                {
                    if (!_saved.TryReload()) return;   // 上次到哪一档暂时读不到：先不判断升档（不然从 0 档算，会报一次假的升档）
                    if (paint.Level > _saved.Value.PaintLevel) ups.Add($"画画升到「{paint.Word}」");
                    if (research.Level > _saved.Value.ResearchLevel) ups.Add($"研究升到「{research.Word}」");
                    if (paint.Level != _saved.Value.PaintLevel || research.Level != _saved.Value.ResearchLevel)
                    {
                        _saved.Value.PaintLevel = paint.Level;
                        _saved.Value.ResearchLevel = research.Level;
                        Save();
                    }
                }
                foreach (string up in ups)
                {
                    Log.Write("熟练度：" + up);
                    _host.Note("ok", NoteHead + up);
                }
            }
            catch (Exception ex) { Log.Write("熟练度出错：" + ex.Message); }
        }

        private void Save() => _saved.Save();

        public void Dispose() { }
    }
}
