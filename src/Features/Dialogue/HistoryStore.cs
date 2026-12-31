using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Dialogue
{
    /// <summary>
    /// 对话历史。规则：只追加、不回改；超预算时一次性从前面砍一大段，切口落在 user 消息上。
    /// 她在后台一轮轮往里加，设置页、日记、那天卡同时在读：<see cref="Messages"/> 给的是抄好的一份，改只能走这里的方法。
    /// </summary>
    public sealed class HistoryStore
    {
        private string _path;
        private readonly object _sync = new object();
        private readonly object _saving = new object();   // 存盘排队：后存的一定是更新的那份
        private List<Msg> _list = new List<Msg>();
        private Msg[] _copy;                              // 抄好的一份；有改动就作废，没改动时大家共用

        /// <summary>这一刻的全部消息（抄一份，读的时候别处照样能加）。</summary>
        public IReadOnlyList<Msg> Messages { get { lock (_sync) return _copy ??= _list.ToArray(); } }

        private void Change(Action<List<Msg>> act) { lock (_sync) { act(_list); _copy = null; } }

        private void Set(List<Msg> list) { lock (_sync) { _list = list; _copy = null; } }
        /// <summary>
        /// 记录文件在但这次没读到（被别的程序占着）：先别覆盖它。存盘前再读一次，读到了就把这次新说的接在后面；还读不到就不存。
        /// </summary>
        private bool _unread;
        private HashSet<Msg> _provisional;   // 用了备份但主文件尚未恢复，补读时只替换这部分

        public HistoryStore(string path) { _path = path; }

        /// <summary>读进来的每一条先过一遍（启动时读、之后补读、从备份恢复都算），改了的返回 true。升级后要整理旧记录时用。</summary>
        public Func<Msg, bool> Reading { get; init; }

        // 老记录也有小写开头的 role、content，读时兼容，写出的键名不变。
        private static readonly JsonSerializerOptions HistoryOptions = new JsonSerializerOptions(JsonOptions.Data) { PropertyNameCaseInsensitive = true };

        private ReadResult<List<Msg>> ReadHistory()
        {
            List<Msg> usable = null;
            var result = AtomicFile.ReadChecked(_path, text =>
            {
                var list = AtomicFile.Parse<List<Msg>>(text, HistoryOptions);
                list.RemoveAll(m => m == null);
                // 在恢复备份之前检查嵌套调用。主备都坏时，保留还能读的消息。
                bool bad = false;
                foreach (var m in list)
                    if (m.ToolCalls?.RemoveAll(c => c == null || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Name)) > 0)
                        bad = true;
                if (list.RemoveAll(m => string.IsNullOrWhiteSpace(m.Role)
                    || bad && m.Role == "assistant" && m.ToolCalls?.Count == 0 && string.IsNullOrEmpty(m.Content)) > 0)
                    bad = true;
                if (!bad) return list;
                if (list.Count > 0) usable ??= list;
                throw new JsonException("历史消息或工具调用缺少必要字段");
            });
            return result.State == ReadState.Damaged && usable?.Count > 0
                ? new ReadResult<List<Msg>> { State = ReadState.Damaged, Value = usable, Error = result.Error }
                : result;
        }

        private List<Msg> Read(List<Msg> read)
        {
            var list = read ?? new List<Msg>();
            list.RemoveAll(m => m == null);
            int n = Reading == null ? 0 : list.Count(Reading);
            if (n > 0) Log.Write($"历史 {System.IO.Path.GetFileName(_path)}：早先的 {n} 句整理过了");
            return list;
        }

        /// <summary>启动时没读到原来的记录（存盘前会补读）。</summary>
        public bool Unread => _unread;

        /// <summary>现在这份记录文件的位置（工作台用来核对切没切对）。</summary>
        public string Path => _path;

        /// <summary>换一份记录文件（工作台切项目）：先存当前的（存不上就抛，不换），再读新的。调用方保证没在跑。</summary>
        public void SwitchTo(string path)
        {
            Save();
            _path = path;
            Set(new List<Msg>());
            _unread = false;
            _provisional = null;
            LoadOrEmpty();
        }

        /// <summary>
        /// 读历史。坏了、备份也用不了：坏文件另存一份、从空的开始（不能因为聊天记录坏了就整个起不来；记忆不这样，那个丢不起）。
        /// 暂时读不到：也从空的开始，但记着「没读到」，存盘前会再读一次，不会把原文件盖掉。
        /// </summary>
        /// <returns>读的结果是哪一种（Ok / FromBackup 才是真读到了东西）。</returns>
        public ReadState LoadOrEmpty()
        {
            if (_path == null) return ReadState.Missing;
            var r = ReadHistory();
            string name = System.IO.Path.GetFileName(_path);
            switch (r.State)
            {
                case ReadState.Unavailable:
                    _unread = true;
                    Log.Write($"{name} 暂时读不到（{r.Error}），先从空的开始；存盘前再读一次，不会盖掉原文件");
                    return r.State;
                case ReadState.Damaged:
                    _unread = true;
                    Log.Write($"{name} 坏了、备份也用不了，坏文件另存了一份，保留能读的记录：{r.Error}");
                    break;
                case ReadState.FromBackup:
                    Log.Write($"{name} 坏了，改用上一版备份（.bak）：{r.Error}");
                    break;
            }
            Set(Read(r.Value));
            int n = Repair();
            if (AtomicFile.PendingRecovery(_path))
                _provisional = Messages.ToHashSet();
            if (n > 0) Log.Write($"历史 {name}：修了 {n} 处（没回答的系统消息、没跑完的工具调用）");
            return r.State;
        }

        /// <summary>
        /// 读进来后修一遍（上次退出时正跑到一半，或者旧版留下的）：
        ///   · 工具调用没有结果的补一条「被中断」，不然接口会拒收整段历史；找不到调用的结果去掉；
        ///   · 系统发起的轮（［系统…）没有回答的去掉：那次请求没成，留着只会让她看到一串空的「你自己开了口」。
        /// 他打的字一律不动。返回改了几处。
        /// </summary>
        public int Repair()
        {
            int n = 0;
            var all = Messages;
            var res = new List<Msg>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                var m = all[i];
                // 有主的工具结果在下面跟着调用一起收走，走到这里的都是没主的
                if (m == null || m.Role == "tool") { n++; continue; }
                if (m.Role == "user" && ChatLog.IsSystemStub(ChatLog.StripState(m.Content))
                    && (i + 1 == all.Count || all[i + 1]?.Role == "user")) { n++; continue; }
                res.Add(m);
                if (!m.HasToolCalls) continue;
                var open = m.ToolCalls.Select(c => c.Id).ToList();
                while (i + 1 < all.Count && all[i + 1]?.Role == "tool")
                {
                    var t = all[++i];
                    if (open.Remove(t.ToolCallId)) res.Add(t); else n++;
                }
                foreach (var id in open)
                {
                    var t = Msg.Tool(id, "（被中断，没跑完）");
                    t.At = m.At;
                    res.Add(t);
                    n++;
                }
            }
            if (n > 0) Set(res);
            return n;
        }

        /// <summary>存盘；存不上抛异常（调用方记日志）。启动时没读到原文件的，先补读、把原来的接在前面再存。</summary>
        public void Save()
        {
            if (_path == null) return;
            lock (_saving) SaveLocked();
        }

        private void SaveLocked()
        {
            if (_unread || _provisional != null)
            {
                var r = ReadHistory();
                if (!r.CanOverwrite) throw new IOException($"{System.IO.Path.GetFileName(_path)} 仍然无法读取（{r.Error}），先不保存，避免覆盖原来的记录");
                var earlier = Read(r.Value);
                if (_provisional == null || r.State is ReadState.Ok or ReadState.FromBackup)
                {
                    Change(l =>
                    {
                        if (_provisional != null) l.RemoveAll(_provisional.Contains);
                        l.InsertRange(0, earlier);
                    });
                    _provisional = null;
                }
                _unread = r.State == ReadState.Damaged;
                Repair();   // 启动时没修成的（上次退出时正跑到一半），补读到了一样要修，不然接口一直拒收
                if (AtomicFile.PendingRecovery(_path))
                    _provisional ??= earlier.ToHashSet();
                Log.Write($"{System.IO.Path.GetFileName(_path)} 补读到了 {earlier.Count} 条，这次新说的接在后面");
            }
            AtomicFile.Write(_path, JsonSerializer.Serialize(Messages, JsonOptions.Data), keepBackup: true);
            _unread = false;
            _provisional = null;
        }

        public void Add(Msg m) => Change(l => l.Add(m));

        /// <summary>全清掉（调用方先归档）；不存盘。</summary>
        public void Clear() => Change(l => l.Clear());

        /// <summary>把第 index 条换掉。</summary>
        public void Replace(int index, Msg m) => Change(l => l[index] = m);

        /// <summary>从第 index 条起全拿出来（历史里不再有）。</summary>
        public List<Msg> TakeFrom(int index)
        {
            List<Msg> taken = null;
            Change(l => { taken = l.GetRange(index, l.Count - index); l.RemoveRange(index, taken.Count); });
            return taken;
        }

        /// <summary>
        /// 裁剪前被砍掉的那段（归档用），返回存没存上。没存上（返回 false 或抛异常）这次就不裁：宁可历史长一点，也不能把他的话删了又没地方找回来。
        /// </summary>
        public Func<List<Msg>, bool> Trimmed { get; set; }

        public int TotalChars => Messages.Sum(m => m.CharCount);

        public int LastUserIndex()
        {
            var all = Messages;
            for (int i = all.Count - 1; i >= 0; i--)
                if (all[i].Role == "user") return i;
            return -1;
        }

        /// <summary>超过 budget 才动手，砍到 budget*keepRatio 以下，并保证开头是 user。返回是否裁过。</summary>
        public bool TrimIfNeeded(int budget, double keepRatio)
        {
            if (budget <= 0 || TotalChars <= budget) return false;
            int target = (int)(budget * Math.Clamp(keepRatio, 0.1, 0.95));
            var all = Messages;
            int total = all.Sum(m => m.CharCount);
            int cut = 0;
            while (cut < all.Count && total > target)
            {
                total -= all[cut].CharCount;
                cut++;
            }
            // 切口往后挪到下一条 user，避免留下孤立的 tool / assistant
            while (cut < all.Count && all[cut].Role != "user") cut++;
            // 至少留下最后一轮
            int lastUser = LastUserIndex();
            if (cut > lastUser && lastUser >= 0) cut = lastUser;
            if (cut <= 0) return false;
            bool archived;
            try { archived = Trimmed?.Invoke(all.Take(cut).ToList()) ?? true; }
            catch (Exception ex) { Log.Write("归档被裁掉的历史失败：" + ex.Message); archived = false; }
            if (!archived) { Log.Write($"历史超长，但要裁掉的 {cut} 条没归档上，这次先不裁"); return false; }
            Change(l => l.RemoveRange(0, cut));
            return true;
        }

        /// <summary>丢掉 index 之后的全部消息（本轮出错时回滚用）。</summary>
        public void TruncateAfter(int index) => Change(l => { if (index + 1 < l.Count) l.RemoveRange(index + 1, l.Count - index - 1); });

        public void StripReasoning()
        {
            foreach (var m in Messages) m.Reasoning = null;
        }
    }
}
