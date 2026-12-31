#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Memory
{
    [SettingsSection("knowledge", "记忆与记录", "知识库", Summary = "把资料（.txt、.md）放进知识库，聊到相关的她会查阅。查找在本机，不产生费用。", Order = 0.8)]
    public sealed class KnowledgeConfig
    {
        [Setting("按你的话翻资料", Switch = true, Hint = "关闭后她无法看到知识库")]
        public bool Enabled { get; set; } = true;
        [Setting("一次最多附几段", Unit = "段", Min = 1, Max = 8, Level = SettingLevel.Tune, Hint = "段数越多，她了解得越全，费用越高")]
        public int MaxHits { get; set; } = 3;
        [Setting("相似度达到多少才附带", Min = 0.2, Max = 0.95, Level = SettingLevel.Tune, Hint = "调高后只附带更相关的片段", Keywords = "像到多少才附")]
        public double MinScore { get; set; } = 0.5;
        [Setting("每段最多几个字", Unit = "字", Min = 80, Max = 1200, Level = SettingLevel.Tune, Hint = "短的找得准，长的更完整")]
        public int ChunkChars { get; set; } = 300;
    }

    /// <summary>知识库里的一段：来源（文件名或 mod 名）、小标题、正文。</summary>
    public sealed class KnowledgeChunk
    {
        public string Source { get; init; } = "";
        public string Title { get; init; } = "";
        public string Text { get; init; } = "";
        /// <summary>他可能用的别的说法（资料里「也叫：」那一行）。只拿来找，不发给她。</summary>
        public string Also { get; init; } = "";
    }

    /// <summary>
    /// 知识库：一堆资料按来源分组放着，按他的一句话翻出最相关的几段。线程安全（文件夹那边在重读、别的 mod 在登记、聊天这边在翻，可以同时）。
    /// 相似度在本机算（<see cref="Knowledge.Score"/>），不调接口。
    /// </summary>
    public sealed class KnowledgeShelf
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, Source> _sources = new(StringComparer.Ordinal);
        private Knowledge.Index? _index;
        private int _chars = 300;

        // 原文和切好的段随来源一起替换、撤回。直接登记的段没有原文，调段长也不重切。
        private sealed class Source
        {
            public string Title = "";
            public string? Text;
            public List<KnowledgeChunk> Chunks = new();
            private int _size;

            public List<KnowledgeChunk> At(string key, int size)
            {
                if (Text != null && _size != size)
                {
                    Chunks = Knowledge.Split(key, Title, Text, size);
                    _size = size;
                }
                return Chunks;
            }
        }

        internal void SetText(string source, string title, string? text) =>
            Replace(source, new Source { Title = title, Text = text });

        /// <summary>换掉一个来源的全部内容（没有就新加）；空列表等于删掉。</summary>
        public void Set(string source, IEnumerable<KnowledgeChunk> chunks) =>
            Replace(source, new Source { Chunks = chunks.Where(c => !string.IsNullOrWhiteSpace(c.Text)).ToList() });

        private void Replace(string key, Source source)
        {
            lock (_sync)
            {
                if (source.At(key, _chars).Count == 0) _sources.Remove(key);
                else _sources[key] = source;
                _index = null;
            }
        }

        internal void Resize(int chars)
        {
            lock (_sync)
            {
                int size = Math.Clamp(chars, 80, 1200);
                if (_chars == size) return;
                _chars = size;
                _index = null;
            }
        }

        /// <summary>文件夹重读时，只在指定前缀下移除已删除的来源。</summary>
        public void Keep(string prefix, ISet<string> keep)
        {
            lock (_sync)
            {
                foreach (var k in _sources.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && !keep.Contains(k)).ToList())
                    _sources.Remove(k);
                _index = null;
            }
        }

        // 排队中的旧命中按对象核对，组装实况时另按当前段长截取。
        internal bool Current(KnowledgeChunk chunk)
        {
            lock (_sync) return _sources.TryGetValue(chunk.Source, out var doc) && doc.Chunks.Contains(chunk);
        }

        public IReadOnlyList<(string source, int chunks)> Sources()
        {
            lock (_sync) return _sources.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => (p.Key, p.Value.At(p.Key, _chars).Count)).ToList();
        }

        public List<(KnowledgeChunk chunk, double score)> Search(string query, int max, double minScore)
        {
            Knowledge.Index index;
            lock (_sync) index = _index ??= new Knowledge.Index(_sources.SelectMany(p => p.Value.At(p.Key, _chars)));
            return index.Search(query, max, minScore);
        }
    }

    /// <summary>知识库的规矩：怎么切段、怎么算像不像、附进实况长什么样。纯逻辑。</summary>
    public static class Knowledge
    {
        /// <summary>
        /// 一段话里的「词」：相邻两个汉字一组，加上英文和数字串（两个字符以上，转小写）。不分词、不查词典，够用来比像不像。
        /// </summary>
        public static HashSet<string> Terms(string? s)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(s)) return set;
            var han = new StringBuilder();
            var word = new StringBuilder();
            void FlushHan()
            {
                for (int i = 0; i + 1 < han.Length; i++) set.Add(han.ToString(i, 2));
                han.Clear();
            }
            void FlushWord()
            {
                if (word.Length >= 2) set.Add(word.ToString());
                word.Clear();
            }
            foreach (char ch in s!.ToLowerInvariant())
            {
                if (ch >= '一' && ch <= '鿿') { FlushWord(); han.Append(ch); }
                else if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') { FlushHan(); word.Append(ch); }
                else { FlushHan(); FlushWord(); }
            }
            FlushHan();
            FlushWord();
            return set;
        }

        // 沾上这些字的两字组（「是什」「你在」「不要」）和下面这些词，说什么话都会带，对得上也说明不了什么
        private const string Filler = "的了吗呢吧啊呀哦嘛么什怎这那哪就是都也很在我你他她它们去要不没把被给让";
        private static readonly HashSet<string> Common = new HashSet<string>(StringComparer.Ordinal)
        {
            "今天", "明天", "昨天", "现在", "刚刚", "时候", "一下", "一点", "一会", "会儿", "有点", "一个", "知道", "觉得", "可以", "还有", "因为", "所以", "但是", "如果", "东西", "事情",
            "分钟", "小时", "十分", "半小", "几点",
        };

        /// <summary>他这句话里说明得了问题的词：去掉虚词和到处都有的词。</summary>
        public static HashSet<string> Telling(string? s)
        {
            var set = Terms(s);
            set.RemoveWhere(t => Common.Contains(t) || t.Any(c => Filler.Contains(c)));
            return set;
        }

        /// <summary>
        /// 他这句话（<see cref="Telling"/>）和一段资料像不像：他这句里在资料库出现过的词，按少见程度（idf）加权，有多大比例能在这段里找到。
        /// 至少要重合两个词；只重合一个时，这个词得在小标题、「也叫」里，或者是四个字符以上的英文词（mod 名、软件名），而且他这句话差不多就在说它（「相册在哪」）。
        /// 资料库里没出现过的词不算进分母。
        /// </summary>
        public static double Score(HashSet<string> query, HashSet<string> chunk, Func<string, double> idf, HashSet<string>? title = null)
        {
            double all = 0, hit = 0;
            int shared = 0;
            string? only = null;
            foreach (var t in query)
            {
                double w = idf(t);
                if (w <= 0) continue;
                all += w;
                if (chunk.Contains(t)) { hit += w; shared++; only = t; }
            }
            if (all <= 0 || shared == 0) return 0;
            return shared == 1 && !Alone(only!, query.Count, title) ? 0 : hit / all;
        }

        /// <summary>只重合了这一个词，够不够说明问题。</summary>
        private static bool Alone(string word, int told, HashSet<string>? title)
        {
            bool latin = word.Any(c => c is >= 'a' and <= 'z'), named = title?.Contains(word) == true;
            return latin ? named && word.Length >= 3 || word.Length >= 4 && told <= 3 : named && told <= 5;
        }

        /// <summary>算好的索引：每段的词、每个词出现在几段里。建好以后只读。</summary>
        public sealed class Index
        {
            private readonly List<(KnowledgeChunk chunk, HashSet<string> terms, HashSet<string> title)> _items;
            private readonly Dictionary<string, int> _df = new Dictionary<string, int>(StringComparer.Ordinal);

            public Index(IEnumerable<KnowledgeChunk> chunks)
            {
                _items = chunks.Select(c => (c, Terms(c.Title + " " + c.Also + " " + c.Text), Terms(c.Title + " " + c.Also))).ToList();
                foreach (var (_, terms, _) in _items)
                    foreach (var t in terms) _df[t] = _df.TryGetValue(t, out int n) ? n + 1 : 1;
            }

            public int Count => _items.Count;

            /// <summary>资料库里没有的词是 0；出现得越少越重。</summary>
            public double Idf(string term) => _df.TryGetValue(term, out int df) ? Math.Log(1 + (double)_items.Count / df) : 0;

            /// <summary>这份资料里到处都有的词（比如说明书里的软件名、她的名字）：对上了说明不了是哪一段。</summary>
            private bool Everywhere(string term) => _df.TryGetValue(term, out int df) && df > 3 && df * 4 > _items.Count;

            public List<(KnowledgeChunk chunk, double score)> Search(string? query, int max, double minScore)
            {
                var q = Telling(query);
                q.RemoveWhere(Everywhere);
                if (q.Count == 0 || _items.Count == 0) return new List<(KnowledgeChunk, double)>();
                return _items.Select(i => (i.chunk, score: Score(q, i.terms, Idf, i.title)))
                    .Where(x => x.score >= minScore)
                    .OrderByDescending(x => x.score)
                    .Take(Math.Max(1, max))
                    .ToList();
            }
        }

        /// <summary>
        /// 切段：「#」开头的行是小标题（之后的段都挂在它下面），空行分段；短段往一起凑到 maxChars，太长的段按句号、换行切开。
        /// 没有小标题时用 title（通常是文件名）。「也叫：」开头的行是这个小标题的别的说法（<see cref="KnowledgeChunk.Also"/>），不进正文。
        /// </summary>
        public static List<KnowledgeChunk> Split(string source, string title, string? text, int maxChars = 300)
        {
            maxChars = Math.Max(40, maxChars);
            var res = new List<KnowledgeChunk>();
            string head = title, also = "";
            var buf = new StringBuilder();
            void Emit()
            {
                string t = buf.ToString().Trim();
                buf.Clear();
                if (t.Length > 0) res.Add(new KnowledgeChunk { Source = source, Title = head, Text = t, Also = also });
            }
            void AddPara(string para)
            {
                foreach (var piece in Cut(para, maxChars))
                {
                    if (buf.Length > 0 && buf.Length + piece.Length + 1 > maxChars) Emit();
                    if (buf.Length > 0) buf.Append('\n');
                    buf.Append(piece);
                }
            }
            var para = new StringBuilder();
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    if (para.Length > 0) { AddPara(para.ToString()); para.Clear(); }
                    Emit();
                    string h = line.TrimStart('#').Trim();
                    head = h.Length > 0 ? h : title;
                    also = "";
                    continue;
                }
                if (line.StartsWith("也叫：", StringComparison.Ordinal) || line.StartsWith("也叫:", StringComparison.Ordinal)) { also += " " + line.Substring(3); continue; }
                if (line.Length == 0) { if (para.Length > 0) { AddPara(para.ToString()); para.Clear(); } continue; }
                if (para.Length > 0) para.Append(' ');
                para.Append(line);
            }
            if (para.Length > 0) AddPara(para.ToString());
            Emit();
            return res;
        }

        /// <summary>太长的一段按句末标点切成不超过 max 的几块；一句就超了的硬切。</summary>
        private static IEnumerable<string> Cut(string para, int max)
        {
            if (para.Length <= max) { yield return para; yield break; }
            var cur = new StringBuilder();
            foreach (char ch in para)
            {
                if (char.IsHighSurrogate(ch) && cur.Length == max - 1) { yield return cur.ToString().Trim(); cur.Clear(); }
                cur.Append(ch);
                bool end = ch is '。' or '！' or '？' or '；' or '.' or '!' or '?';
                if (cur.Length >= max || (end && cur.Length >= max * 2 / 3)) { yield return cur.ToString().Trim(); cur.Clear(); }
            }
            if (cur.ToString().Trim().Length > 0) yield return cur.ToString().Trim();
        }

        /// <summary>
        /// 附进这一轮实况的样子。说明那句里的「他」按称呼换（<see cref="Who.T"/>），资料原文不换（别人写的东西）。挂实况时用 raw。
        /// </summary>
        public static string? Fragment(IReadOnlyList<(KnowledgeChunk chunk, double score)> hits) => Fragment(hits, 300);

        internal static string? Fragment(IReadOnlyList<(KnowledgeChunk chunk, double score)> hits, int maxChars)
        {
            if (hits.Count == 0) return null;
            var sb = new StringBuilder(Who.T("知识库里按他这句话翻到的资料（用得上就自然地用，别照念，也别说是翻资料看到的；用不上就当没看见）："));
            int limit = Math.Clamp(maxChars, 80, 1200);
            var shown = new HashSet<(string, string)>();
            foreach (var (c, _) in hits.Take(8))
            {
                int start = sb.Length;
                sb.Append("\n- ");
                if (shown.Add((c.Source, c.Title)))
                    sb.Append('「').Append(Fit(c.Title, limit / 3)).Append('」');
                sb.Append(Fit(c.Text, limit - (sb.Length - start)).Replace("\n", " "));
            }
            return sb.ToString();
        }

        private static string Fit(string text, int limit)
        {
            if (text.Length <= limit) return text;
            int end = limit - 1;
            if (char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(0, end) + "…";
        }
    }
}
