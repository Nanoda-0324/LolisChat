using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 小书架：书架文件夹里的 .txt / .md（他自己放的短文、诗、冷知识），按空行切成一页页。
    /// 她开始学习、或闲了好几个小时时翻一页；翻到的那页在实况里挂 90 分钟，给她一点不关他、不关手上活的真实素材。
    /// 不调接口。进度存 bookshelf.json。「书架说明」开头的文件不读。
    /// </summary>
    public sealed class Bookshelf
    {
        public sealed class State
        {
            public string File { get; set; }
            public int Page { get; set; } = -1;
            public string Text { get; set; }
            public DateTime TurnedAt { get; set; }
            /// <summary>这一页已经在对他说话的轮里出现过几次（最多 MaxShows 次）。</summary>
            public int Shown { get; set; }
        }

        public const int PageMax = 220;
        public const double ShowMinutes = 90;
        /// <summary>同一页最多跟着几轮对话发出去（每轮都背 220 字太费，也会把正常聊天带偏）。</summary>
        public const int MaxShows = 2;
        private readonly object _sync = new object();
        private readonly StateFile<State> _state;
        public State Now => _state.Value;

        public Bookshelf(string statePath)
        {
            _state = new StateFile<State>(statePath, JsonOptions.Data, Log.Write);
        }

        public static List<string> Books(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return new List<string>();
            return Directory.GetFiles(dir).Where(f => (f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    && !Path.GetFileName(f).StartsWith("书架说明"))
                .OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        /// <summary>按空行切页；太短的段落和下一段并起来（不到 40 字不单独成页），太长的截到 PageMax。去掉 Markdown 标题符号。</summary>
        public static List<string> Pages(string text)
        {
            var paras = Regex.Split((text ?? "").Replace("\r", ""), @"\n\s*\n")
                .Select(p => Regex.Replace(Regex.Replace(p, @"^#+\s*", "", RegexOptions.Multiline), @"\s+", " ").Trim())
                .Where(p => p.Length > 0).ToList();
            var pages = new List<string>();
            var cur = new StringBuilder();
            foreach (var p in paras)
            {
                if (cur.Length > 0) cur.Append(' ');
                cur.Append(p);
                if (cur.Length >= 40) { pages.Add(Txt.Cut(cur.ToString(), PageMax)); cur.Clear(); }
            }
            if (cur.Length > 0) pages.Add(Txt.Cut(cur.ToString(), PageMax));
            return pages;
        }

        /// <summary>翻下一页：当前这本往后翻，翻完换下一本（按文件名排，转一圈回到第一本）。书架空就返回 null。</summary>
        public string Turn(string dir, DateTime now)
        {
            var books = Books(dir);
            if (books.Count == 0) return null;
            lock (_sync)
            {
                if (!_state.TryReload()) return null;   // 读到哪了暂时读不到：先不翻（不然从第一本第一页重新来）
                int bi = Math.Max(0, books.FindIndex(b => Path.GetFileName(b) == Now.File));
                for (int tries = 0; tries <= books.Count; tries++)
                {
                    string book = books[bi];
                    List<string> pages;
                    try { pages = Pages(System.IO.File.ReadAllText(book, Encoding.UTF8)); } catch { pages = new List<string>(); }
                    int next = Path.GetFileName(book) == Now.File ? Now.Page + 1 : 0;
                    if (next < pages.Count)
                    {
                        _state.Replace(new State { File = Path.GetFileName(book), Page = next, Text = pages[next], TurnedAt = now });
                        Save();
                        return Now.Text;
                    }
                    bi = (bi + 1) % books.Count;
                    Now.File = null;      // 换本，从第一页开始
                }
                return null;
            }
        }

        /// <summary>对他说话的轮用：翻到后 90 分钟内、最多出现 MaxShows 次（出现一次记一次）。</summary>
        public string Fragment(DateTime now)
        {
            lock (_sync)
            {
                if (string.IsNullOrEmpty(Now.Text) || (now - Now.TurnedAt).TotalMinutes > ShowMinutes || Now.Shown >= MaxShows) return null;
                Now.Shown++;
                Save();
                return Text();
            }
        }

        /// <summary>嘀咕这类旁路用：90 分钟内都看得到，不计次数。</summary>
        public string Peek(DateTime now)
        {
            lock (_sync) return string.IsNullOrEmpty(Now.Text) || (now - Now.TurnedAt).TotalMinutes > ShowMinutes ? null : Text();
        }

        private string Text() =>
            $"你刚在书架上翻到《{Path.GetFileNameWithoutExtension(Now.File ?? "")}》里的一段：{Now.Text}（自己读过的，想分享就用自己的话说，别背原文）";

        public bool DueIdle(DateTime now, double hours) { lock (_sync) return (now - Now.TurnedAt).TotalHours >= hours; }

        private void Save() => _state.Save();
    }
}
