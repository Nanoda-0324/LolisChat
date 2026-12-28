#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;

namespace LolisChat.Kernel.Showcase
{
    /// <summary>
    /// 一件要拿给他看的作品：画、研究笔记、小纸条、过程图……
    /// Caption 是她举起来时说的那句（短、她的口吻）；File 是作品文件；Preview 是卡片上的预览文字（文字作品才有）。
    /// </summary>
    public sealed class Exhibit
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 10);
        /// <summary>picture / note / research / stage……</summary>
        public string Kind { get; set; } = "picture";
        /// <summary>哪个功能放上来的（画画、研究……）：举出来以后各自认领自己的。</summary>
        public string Source { get; set; } = "";
        public string Title { get; set; } = "";
        public string Caption { get; set; } = "";
        public string? File { get; set; }
        public string? Preview { get; set; }
        public string? Mood { get; set; }
        /// <summary>他要的（点名让画的、他开的活做出来的），不是她自己做着玩的。</summary>
        public bool Asked { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>等到这个时间他还没回来看，就不举了（作品本身照样在回忆册里）。</summary>
        public DateTime ExpiresAt { get; set; }
        /// <summary>图片类用气泡里的缩略图；文字类用卡片。</summary>
        public bool IsPicture => Kind == "picture" || Kind == "stage";
    }

    /// <summary>
    /// 展台：做好的作品排队，等他看得见的时候一件一件拿出来（通过开口仲裁，和别的话一起排时机）。
    /// 队列存盘（state\showcase.json）：以前等着举的画只在内存里，VPet 一重启就丢。
    /// 每件默认等 6 小时，过期了就不举了。线程安全。
    /// </summary>
    public sealed class ShowcaseQueue
    {
        public static readonly TimeSpan DefaultWait = TimeSpan.FromHours(6);

        private readonly object _sync = new object();
        private readonly string? _path;
        private readonly IClock _clock;
        private readonly ILog _log;
        private List<Exhibit> _waiting;
        /// <summary>启动时队列文件暂时读不到：存盘前再读一次、合进来，读到之前不存（存了就把等着举的盖掉）。</summary>
        private bool _unread;
        private readonly SaveRetry _save;
        private readonly HashSet<string> _offered = new HashSet<string>();

        public ShowcaseQueue(string? statePath, IClock clock, ILog? log = null)
        {
            _path = statePath;
            _clock = clock;
            _log = log ?? NullLog.Instance;
            _waiting = Load();
            _save = new SaveRetry(Write, clock);
            if (_unread) _save.Mark();
        }

        /// <summary>举出来了（在说出口的那个线程上触发）。</summary>
        public event Action<Exhibit>? Shown;

        public IReadOnlyList<Exhibit> Waiting { get { lock (_sync) return _waiting.ToList(); } }

        /// <summary>放一件作品上展台（ExpiresAt 没填就按默认等 6 小时）。</summary>
        public void Add(Exhibit e)
        {
            if (e.CreatedAt == default) e.CreatedAt = _clock.Now;
            if (e.ExpiresAt == default) e.ExpiresAt = e.CreatedAt + DefaultWait;
            lock (_sync) { _waiting.Add(e); Save(); }
            _log.Write("展台", $"等着给他看：{e.Title}");
        }

        /// <summary>
        /// 每拍调：把还没交给仲裁的作品交过去（优先级高、要他看得见、过期就作废）。
        /// toLine 决定举起来时说什么、带图还是带卡片（宿主按作品类型写）。
        /// </summary>
        public void OfferTo(VoiceArbiter voice, Func<Exhibit, SpokenLine> toLine)
        {
            List<Exhibit> fresh;
            List<Exhibit> expired;
            lock (_sync)
            {
                var now = _clock.Now;
                _save.Flush();
                expired = _waiting.Where(e => now > e.ExpiresAt).ToList();
                if (expired.Count > 0) { _waiting.RemoveAll(expired.Contains); Save(); }
                fresh = _waiting.Where(e => !_offered.Contains(e.Id)).ToList();
                foreach (var e in fresh) _offered.Add(e.Id);
            }
            foreach (var e in expired) _log.Write("展台", $"「{e.Title}」等了太久他没回来，不举了（作品还在）");
            foreach (var e in fresh)
            {
                var exhibit = e;
                voice.Offer(new Utterance("展台", _ => System.Threading.Tasks.Task.FromResult<SpokenLine?>(toLine(exhibit)))
                {
                    Key = "exhibit:" + exhibit.Id,
                    Priority = VoicePriority.High,
                    Expires = exhibit.ExpiresAt,
                    NeedsPresence = true,
                    Asked = exhibit.Asked,
                    AllowInQuiet = true,   // 作品是等着他看的：安静时段也举（不然夜里画好的会等到过期）
                    Spoken = _ => MarkShown(exhibit.Id),
                    Dropped = _ => { lock (_sync) _offered.Remove(exhibit.Id); },   // 没举成：下一拍再交
                });
            }
        }

        /// <summary>举出来了：从队列里拿掉。</summary>
        public void MarkShown(string id)
        {
            Exhibit? e;
            lock (_sync)
            {
                e = _waiting.FirstOrDefault(x => x.Id == id);
                if (e == null) return;
                _waiting.Remove(e);
                _offered.Remove(id);
                Save();
            }
            _log.Write("展台", $"举给他看了：{e.Title}");
            try { Shown?.Invoke(e); } catch (Exception ex) { _log.Write("展台", "通知出错：" + ex.Message); }
        }

        private List<Exhibit> Load()
        {
            if (_path == null) return new List<Exhibit>();
            var r = AtomicFile.ReadJson<List<Exhibit>>(_path, KernelJson.State);
            _unread = !r.CanOverwrite;
            if (r.Error != null) _log.Write("展台", $"队列读不出来（{r.State}）" + (_unread ? "，先不存盘" : "，从空的开始") + "：" + r.Error);
            return (r.Value ?? new List<Exhibit>()).Where(e => e != null).ToList();
        }

        /// <summary>开机时没读到的那份再读一次，读到了合进来（在 _sync 里调）。</summary>
        private bool Reread()
        {
            var r = AtomicFile.ReadJson<List<Exhibit>>(_path!, KernelJson.State);
            if (!r.CanOverwrite) return false;
            foreach (var e in r.Value ?? new List<Exhibit>())
                if (e != null && !_waiting.Any(x => x.Id == e.Id)) _waiting.Add(e);
            _unread = false;
            _log.Write("展台", $"队列这次读到了，合进来了，现在排着 {_waiting.Count} 件");
            return true;
        }

        // 在 _sync 里调
        private void Save() { _save.Mark(); _save.Flush(now: true); }

        internal void Flush() { lock (_sync) _save.Flush(now: true); }

        private bool Write()
        {
            if (_path == null) return true;
            if (_unread && !Reread()) { _log.Write("展台", "队列文件还是读不到，这次先不存"); return false; }
            if (AtomicFile.TryWrite(_path, JsonSerializer.Serialize(_waiting, KernelJson.State), false, out var error)) return true;
            _log.Write("展台", "队列保存失败：" + error);
            return false;
        }
    }
}
