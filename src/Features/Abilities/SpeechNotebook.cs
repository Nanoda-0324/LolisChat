using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    public sealed class ScoreRow
    {
        public string Date;
        public int? Score;
        public string Text;
        public string Note;
    }

    public sealed class OpinionRow
    {
        public string Date, Quote, Opinion, Lesion;
    }

    /// <summary>
    /// 发言蒸馏本.md 的读写（纯文本处理，不碰文件以外的东西）。本子是唯一的数据源：
    ///   二、打分记录：| 日期 | 分数 | 原话 | 备注 |
    ///   三、蒸馏出来的味道：### 味道X：…
    ///   四、意见本：| 日期 | 我的原话（片段） | 他的意见 | 病灶 |
    /// 他手改过的内容原样保留；新行只插进对应表格的末尾。
    /// </summary>
    public static class SpeechNotebook
    {
        public const string ScoreSection = "## 二、打分记录";
        public const string OpinionSection = "## 四、意见本";

        // ---------------- 读 ----------------

        public static List<ScoreRow> ParseScores(string md)
        {
            var list = new List<ScoreRow>();
            foreach (var cells in TableRows(md, ScoreSection))
            {
                if (cells.Count < 4) continue;
                list.Add(new ScoreRow
                {
                    Date = cells[0], Score = int.TryParse(cells[1], out int s) ? s : (int?)null, Text = cells[2], Note = cells[3],
                });
            }
            return list;
        }

        public static List<OpinionRow> ParseOpinions(string md) =>
            TableRows(md, OpinionSection).Where(c => c.Count >= 4)
                .Select(c => new OpinionRow { Date = c[0], Quote = c[1], Opinion = c[2], Lesion = c[3] }).ToList();

        /// <summary>「味道一：从确定的地方开口」这样的标题（三节下的 ### 行）。</summary>
        public static List<string> ParseFlavors(string md)
        {
            var list = new List<string>();
            bool inSection = false;
            foreach (string raw in Lines(md))
            {
                string line = raw.Trim();
                if (line.StartsWith("## ")) inSection = line.Contains("味道");
                else if (inSection && line.StartsWith("### 味道")) list.Add(line.Substring(4).Trim());
            }
            return list;
        }

        /// <summary>某一节（## 标题以它开头）里第一张表的数据行，按 | 拆好、去掉表头和分隔行。</summary>
        private static IEnumerable<List<string>> TableRows(string md, string section)
        {
            bool inSection = false, header = false;
            foreach (string raw in Lines(md))
            {
                string line = raw.Trim();
                if (line.StartsWith("## ")) { inSection = line.StartsWith(section); header = false; continue; }
                if (!inSection || !line.StartsWith("|")) continue;
                if (!header) { header = true; continue; }                 // 表头
                if (Regex.IsMatch(line, @"^\|[\s\-:|]+\|$")) continue;     // 分隔行
                yield return line.Trim('|').Split('|').Select(c => c.Trim()).ToList();
            }
        }

        private static string[] Lines(string md) => (md ?? "").Replace("\r\n", "\n").Split('\n');

        // ---------------- 写 ----------------

        /// <summary>表格单元里不能有竖线和换行。</summary>
        public static string Cell(string s) => Regex.Replace((s ?? "").Replace("|", "｜").Replace("\r", " ").Replace("\n", " "), @"\s{2,}", " ").Trim();

        public static string InsertScore(string md, DateTime date, int score, string text, string note) =>
            InsertRow(md, ScoreSection, "| 日期 | 分数 | 原话 | 备注 |",
                $"| {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} | {score} | {Cell(text)} | {Cell(note)} |");

        /// <summary>插到该节第一张表的最后一行后面；没有这一节就在文末新建（带表头）。</summary>
        private static string InsertRow(string md, string section, string headerRow, string row)
        {
            string nl = (md ?? "").Contains("\r\n") ? "\r\n" : "\n";
            var lines = Lines(md).ToList();
            int sec = lines.FindIndex(l => l.Trim().StartsWith(section));
            if (sec < 0)
            {
                string tail = (md ?? "").TrimEnd() + nl + nl + section + nl + nl + headerRow + nl
                    + "| " + string.Join(" | ", Enumerable.Repeat("---", headerRow.Count(c => c == '|') - 1)) + " |" + nl + row + nl;
                return tail.TrimStart();
            }
            int end = lines.FindIndex(sec + 1, l => l.Trim().StartsWith("## "));
            if (end < 0) end = lines.Count;
            int lastRow = -1;
            for (int i = sec + 1; i < end; i++)
            {
                if (lines[i].Trim().StartsWith("|")) lastRow = i;
                else if (lastRow >= 0) break;   // 第一张表结束
            }
            if (lastRow < 0)
            {
                // 有标题没表：在标题下面补一张
                lines.Insert(sec + 1, "");
                lines.Insert(sec + 2, headerRow);
                lines.Insert(sec + 3, "| " + string.Join(" | ", Enumerable.Repeat("---", headerRow.Count(c => c == '|') - 1)) + " |");
                lines.Insert(sec + 4, row);
            }
            else lines.Insert(lastRow + 1, row);
            return string.Join(nl, lines);
        }

        // ---------------- 给主动搭话的提醒 ----------------

        /// <summary>
        /// 主动开口那一轮附在提示词后面的提醒：只给"病灶"（一句话说哪里不好），不给原句——
        /// 原句放在提示词末尾，等于又在教她抄。没有就返回空。
        /// recentOpenings 只取每句开头那几个字（「主人刚才」「文案总算」）提醒换个开头，不给原句。
        /// </summary>
        public static string Guidance(string md, IReadOnlyList<string> recentOpenings, int lowMax = 3, int opinionMax = 3)
        {
            var items = new List<string>();
            foreach (var o in ParseOpinions(md).Where(o => !string.IsNullOrWhiteSpace(o.Lesion) || !string.IsNullOrWhiteSpace(o.Opinion)).Reverse().Take(opinionMax))
                items.Add(Txt.Brief(string.IsNullOrWhiteSpace(o.Lesion) ? o.Opinion : o.Lesion, 60));
            foreach (var r in ParseScores(md).Where(r => r.Score is int s && s <= 5 && !string.IsNullOrWhiteSpace(r.Note) && !ScoredLine.IsSituation(r.Note)).Reverse().Take(lowMax))
                items.Add(Txt.Brief(r.Note, 60));
            items = items.Distinct().Take(Math.Max(lowMax, opinionMax)).ToList();
            var parts = new List<string>();
            if (items.Count > 0) parts.Add("他嫌过的地方：" + string.Join("；", items) + "。");
            var openers = (recentOpenings ?? Array.Empty<string>()).Select(Speech.Opener).Where(x => x != null).Distinct().ToList();
            if (openers.Count > 0) parts.Add("最近几次主动开口是用" + string.Join("", openers.Select(x => "「" + x + "」")) + "开头的，这次换个开头。");
            return string.Join("\n", parts);
        }

        public const string TakeawaySection = "## 五、我自己的收获";

        /// <summary>在「五、我自己的收获」末尾加一行「- 12-01 内容」；没有这一节就建在文末。</summary>
        public static string InsertTakeaway(string md, DateTime date, string text)
        {
            md ??= "";
            string nl = md.Contains("\r\n") ? "\r\n" : "\n";
            string line = "- " + date.ToString("MM-dd", CultureInfo.InvariantCulture) + " " + Regex.Replace(text ?? "", @"\s+", " ").Trim();
            var lines = md.Replace("\r\n", "\n").Split('\n').ToList();
            int sec = lines.FindIndex(l => l.Trim().StartsWith(TakeawaySection));
            if (sec < 0)
            {
                while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.Add(""); lines.Add(TakeawaySection); lines.Add(""); lines.Add(line); lines.Add("");
                return string.Join(nl, lines);
            }
            int end = lines.FindIndex(sec + 1, l => l.Trim().StartsWith("## "));
            if (end < 0) end = lines.Count;
            int at = end;
            while (at > sec + 1 && lines[at - 1].Trim().Length == 0) at--;
            lines.Insert(at, line);
            return string.Join(nl, lines);
        }
    }
}
