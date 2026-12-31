using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 活的成果（outputs.json）：她干「研究」这类活时真的研究一个题目，分三步——
    ///   开工选题（书架上在读的书 / 他最近提过的事 / 她自己好奇的，三处轮着来）→
    ///   干到一半查资料、记几条要点（书就读接下来几页，别的题目能上网搜一下）→
    ///   收工把要点写成一份研究笔记（她的口吻），存进「萝莉斯的笔记」，气泡里举给他看。
    /// 默认关：每次研究要调三次对话模型（不开思考），查资料时多一次搜索。
    /// 「翻资料」（<see cref="Hobbies"/>）简单得多：选题 → 收工时查一下，直接记两三句的小记，两次就够。
    /// </summary>
    [SettingsSection("research", "她的生活", "研究", Summary = "研究写成一篇笔记，翻资料记几句小记。", Order = 3)]
    public sealed class OutputsConfig
    {
        [Setting("研究时真的研究", Hint = "研究消耗三次小请求，翻资料消耗两次", Costs = true, Switch = true)]
        public bool Enabled { get; set; } = false;
        /// <summary>哪些活有研究成果（活动显示名包含其中一个就算）。</summary>
        [Setting("算作研究的活动", Hint = "一行一个", Rows = 2, Level = SettingLevel.Tune, Keywords = "算研究的活")]
        public List<string> Works { get; set; } = new List<string> { "研究" };
        /// <summary>查资料时能上网搜（书架的题目不搜，直接读书）。</summary>
        [Setting("能上网查资料", Costs = true)]
        public bool Web { get; set; } = true;
        /// <summary>选题从哪来，按顺序轮着：book 书架上在读的书 / chat 他最近提过的事 / curious 她自己好奇的。轮到的那处没东西就跳到下一处。</summary>
        [Setting("选题从哪来", Hint = "一行一个：book 在读的书、chat 你提过的事、curious 她好奇的", Rows = 3, Level = SettingLevel.Tune)]
        public List<string> Sources { get; set; } = new List<string> { "book", "chat", "curious" };
        /// <summary>笔记存哪；空 = 数据目录的 作品\笔记（见 <see cref="OutputFolders"/>）。</summary>
        [Setting("笔记保存位置", Hint = "不填时为数据目录里的 作品\\笔记", Level = SettingLevel.Tune, Keywords = "笔记存在哪")]
        public string OutputDir { get; set; } = "";
        /// <summary>研究完后实况里挂「刚研究完」多久（分钟）。</summary>
        [Setting("刚研究完的她记多久", Unit = "分钟", Min = 1, Max = 1440, Level = SettingLevel.Tune)]
        public int AnnounceMinutes { get; set; } = 90;
        /// <summary>中途停了也把已经记下的要点写成半份笔记（默认不写）。</summary>
        [Setting("中途停止时，也写出半份笔记", Level = SettingLevel.Tune, Keywords = "中途停了也写半份")]
        public bool WriteWhenStopped { get; set; } = false;
    }

    /// <summary>这一次研究：题目、从哪来、记下的要点。</summary>
    public sealed class ResearchJob
    {
        /// <summary>笔记已经写成的文件：重启后接着收工时看到它在就不再写一遍（不重复花钱、不重复展示）。</summary>
        public string NoteFile { get; set; }
        public string Work { get; set; }
        public string Topic { get; set; }
        public string Why { get; set; }
        /// <summary>题目里最要紧的那样东西，一个词（「企鹅」）：以后他说到它，她想得起来研究过。</summary>
        public string Subject { get; set; }
        /// <summary>book / chat / curious。</summary>
        public string Source { get; set; }
        /// <summary>书的题目：哪本、从第几页起（0 起）。</summary>
        public string BookFile { get; set; }
        public int BookPage { get; set; } = -1;
        public DateTime StartedAt { get; set; }
        public double ExpectedMinutes { get; set; }
        public List<string> Points { get; set; } = new List<string>();
        /// <summary>资料从哪来的（写在笔记末尾）：「书《…》第 3~6 页」「网上搜了「…」」「凭她自己知道的」。</summary>
        public string MaterialFrom { get; set; }
        public bool Stage2Done { get; set; }
    }

    /// <summary>research_state.json：下一次轮到哪处选题、最近研究过的题目。</summary>
    public sealed class ResearchState : IMigrationReceipt
    {
        public string ImportedSource { get; set; }
        public int NextSource { get; set; }
        public List<string> RecentTopics { get; set; } = new List<string>();
        /// <summary>选过的题目留多少个：选了没写成笔记的也算，免得隔几天又选一样的。</summary>
        public const int KeepTopics = 40;

        /// <summary>打开 research_state.json（读写规矩见 <see cref="StateFile{T}"/>）。</summary>
        public static StateFile<ResearchState> Open(string path) =>
            new StateFile<ResearchState>(path, JsonOptions.Data, Log.Write, Fix);

        /// <summary>合并两个状态：下一次选题来源取更新的那份；最近题目新的在前、去重。</summary>
        public static ResearchState Merge(ResearchState newer, ResearchState older)
        {
            newer ??= new ResearchState();
            older ??= new ResearchState();
            return new ResearchState
            {
                NextSource = newer.NextSource,
                RecentTopics = PaintLogic.MergeRecent(newer.RecentTopics, older.RecentTopics, KeepTopics),
            };
        }

        /// <summary>一次性迁移：把写错位置的 research_state.Value.json 合并进 targetPath，并改名留底。</summary>
        public static bool MigrateStray(string strayPath, string targetPath) =>
            StateFile<ResearchState>.MergeStrayFile(strayPath, targetPath, JsonOptions.Data, Merge, Log.Write, Fix);

        private static void Fix(ResearchState s) => s.RecentTopics ??= new List<string>();
    }

    public static class Research
    {
        public const string TurnTag = "research";

        public static bool IsResearchWork(OutputsConfig c, string workName) =>
            c != null && !string.IsNullOrWhiteSpace(workName)
            && (workName == Hobbies.Study || (c.Works ?? new List<string>()).Any(w => !string.IsNullOrWhiteSpace(w) && workName.Contains(w.Trim())));

        public static string SourceWord(string source) => source switch
        {
            "book" => "书架上的书",
            "chat" => "你提过的事",
            "curious" => "她自己好奇的",
            _ => source,
        };

        /// <summary>
        /// 这次从哪处选题：从 next 开始按顺序找第一处「有东西」的（available 判断）。返回（来源，下一次从哪开始）；都没有返回 (null, next)。
        /// </summary>
        public static (string source, int next) PickSource(IList<string> sources, int next, Func<string, bool> available)
        {
            var list = (sources ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim().ToLowerInvariant()).ToList();
            if (list.Count == 0) return (null, next);
            for (int i = 0; i < list.Count; i++)
            {
                int idx = ((next + i) % list.Count + list.Count) % list.Count;
                if (available == null || available(list[idx])) return (list[idx], idx + 1);
            }
            return (null, next);
        }

        /// <summary>书的资料：从 page 起往后几页，拼到 maxChars 为止。返回（文字，最后一页的页号）。</summary>
        public static (string text, int lastPage) BookMaterial(IList<string> pages, int page, int maxChars = 1500)
        {
            if (pages == null || pages.Count == 0) return (null, -1);
            int p = Math.Clamp(page, 0, pages.Count - 1);
            var sb = new StringBuilder();
            int last = p;
            for (int i = p; i < pages.Count && sb.Length < maxChars; i++) { if (sb.Length > 0) sb.Append('\n'); sb.Append(pages[i]); last = i; }
            return (Txt.Cut(sb.ToString(), maxChars), last);
        }

        public const string Task = "\n\n【这一次】你在给自己干的「研究」这件活做功课，不是在对他说话。按要求的格式输出，不加解释、不加客套。";

        /// <summary>第一步选题的说明：一次要三个，在本机挑第一个没研究过的。material：书的那几页 / 最近的聊天；recent：研究过的题目。</summary>
        public static string TopicAsk(string source, string material, IEnumerable<string> recent)
        {
            var r = (recent ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Take(12).ToList();
            string avoid = r.Count > 0 ? "最近研究过：" + string.Join("、", r) + "，别重复。" : "";
            string head = source switch
            {
                "book" => "你在读书架上的书，读到这里：\n" + material + "\n\n从这几页里找你想弄明白的小问题。",
                "chat" => "你们最近聊过这些：\n" + material + "\n\n从他提过的事里找你想研究的题目（他在意的、你没搞懂的都行）。",
                _ => "找你自己好奇、想研究的小题目（日常小事、自然、天文、历史、动物、某样东西是怎么做出来的……都行）。",
            };
            return "【这次】" + head + avoid + "\n给三个不一样的题目，一行一个，写成「题目｜为什么想研究它｜主角」：题目 20 字以内；为什么一句话；主角是题目里最要紧的那样东西，两到四个字的词。只输出这三行。";
        }

        /// <summary>拆选题的回答，一行一个：（题目，为什么，主角）；没照格式写的按「第一行题目、第二行为什么」读。读不出来是空的。</summary>
        public static List<(string topic, string why, string subject)> ParseTopics(string reply)
        {
            var res = new List<(string, string, string)>();
            foreach (var line in (reply ?? "").Replace("\r", "").Split('\n'))
            {
                var p = line.Trim().TrimStart('-', '•', '·', '*', ' ', '1', '2', '3', '.', '、').Split('｜', '|');
                if (p.Length < 2) continue;
                var (topic, why) = ParseTopic(p[0] + "\n" + p[1]);
                string subject = p.Length > 2 ? StripLabel(p[2].Trim(), "主角").Trim('"', '“', '”', '「', '」', ' ') : "";
                if (topic != null) res.Add((topic, why, subject.Length is >= 1 and <= 8 ? subject : null));
            }
            if (res.Count == 0 && ParseTopic(reply) is { topic: not null } one) res.Add((one.topic, one.why, null));
            return res;
        }

        /// <summary>拆一个题目：（题目，为什么）。题目空或太长返回 (null, null)。</summary>
        public static (string topic, string why) ParseTopic(string reply)
        {
            var lines = (reply ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return (null, null);
            string t = StripLabel(lines[0], "题目").Trim('"', '“', '”', '「', '」', '《', '》', '*', ' ');
            if (t.Length == 0 || t.Length > 30) return (null, null);
            string why = lines.Count > 1 ? StripLabel(string.Join("", lines.Skip(1)), "为什么", "原因", "理由") : null;
            return (t, string.IsNullOrWhiteSpace(why) ? null : Txt.Cut(why, 80));
        }

        private static string StripLabel(string s, params string[] labels)
        {
            foreach (var l in labels)
                foreach (var sep in new[] { "：", ":" })
                    if (s.StartsWith(l + sep)) return s.Substring(l.Length + sep.Length).Trim();
            return s;
        }

        /// <summary>search_web 的结果能不能当资料：成功的以「搜索：」开头、有内容；失败、超时、没结果的不算。</summary>
        public static bool SearchUsable(string r)
        {
            if (string.IsNullOrWhiteSpace(r)) return false;
            string t = r.Trim();
            if (t.StartsWith("搜索失败") || t.StartsWith("搜索超时") || t.StartsWith("缺少")) return false;
            if (t.Contains("（没有结果）")) return false;
            return t.StartsWith("搜索：") && t.Length > 40;
        }

        /// <summary>第二步记要点的说明。</summary>
        public static string PointsAsk(string topic, string material, string materialFrom) =>
            $"【这次】你在研究「{topic}」。"
            + (string.IsNullOrWhiteSpace(material) ? "手边没有资料，凭你自己知道的来。" : $"资料（{materialFrom}）：\n{material}\n\n")
            + "记 3 到 5 条要点，每条一行、以「- 」开头、30 字以内，写你真正弄明白的东西；资料里没有、你也不确定的别编。";

        /// <summary>拆要点：以 - • · 数字. 开头的行。最多 6 条。</summary>
        public static List<string> ParsePoints(string reply)
        {
            var res = new List<string>();
            foreach (var raw in (reply ?? "").Replace("\r", "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0) continue;
                string body = null;
                if (l.StartsWith("- ") || l.StartsWith("-") || l.StartsWith("•") || l.StartsWith("·") || l.StartsWith("*")) body = l.TrimStart('-', '•', '·', '*', ' ');
                else
                {
                    int dot = l.IndexOfAny(new[] { '.', '、', '）', ')' });
                    if (dot > 0 && dot <= 2 && l.Substring(0, dot).All(char.IsDigit)) body = l.Substring(dot + 1).Trim();
                }
                if (!string.IsNullOrWhiteSpace(body)) res.Add(Txt.Cut(body, 60));
                if (res.Count >= 6) break;
            }
            return res;
        }

        /// <summary>第三步写笔记的说明。</summary>
        /// <param name="level">她研究做到第几档（<see cref="Proficiency.ResearchLevels"/>），越熟写得越讲究；半份笔记不讲究。</param>
        public static string NoteAsk(ResearchJob j, DateTime now, bool partial, int level = 0) =>
            $"【这次】你{(partial ? "研究「" + j.Topic + "」研究到一半停下了" : "研究完了「" + j.Topic + "」")}，把要点写成一份{(partial ? "半份" : "")}研究笔记给他看。"
            + (string.IsNullOrWhiteSpace(j.Why) ? "" : $"当初想研究它是因为：{j.Why}。")
            + "\n要点：\n" + string.Join("\n", j.Points.Select(p => "- " + p))
            + $"\n\n格式：第一行「# 」加标题；正文{(partial ? "一百五到二百五十字" : "三到五百字")}，用你自己的口吻（像写给他看的小报告，可以有一点自己的感想），分两三段，只展开上面的要点；" + (partial ? "" : Craft(level))
            + $"最后一行写「—— {Who.Name} · {now:MM-dd}」。";

        /// <summary>翻资料收工时的说明：不先列要点，照着资料直接记两三句。</summary>
        public static string JotAsk(ResearchJob j, string material, DateTime now) =>
            $"【这次】你刚随手翻了会儿资料，翻到「{j.Topic}」。"
            + (string.IsNullOrWhiteSpace(material) ? "手边没有资料，凭你自己知道的来。" : $"资料（{j.MaterialFrom}）：\n{material}\n\n")
            + "记一条小记给他看，格式：第一行「# 」加标题；正文两三句、六十到一百二十字，用你自己的口吻，只写最有意思的那一点；资料里没有、你也不确定的别编。"
            + $"最后一行写「—— {Who.Name} · {now:MM-dd}」。";

        private static string Craft(int level) => level switch
        {
            <= 0 => "",
            1 => "还有没弄明白的，落款前写一句；",
            _ => "先一句话说清弄明白了什么，再讲来由；不确定的别写成定论，还有没弄明白的，落款前写一句；",
        };

        /// <summary>笔记文件名：研究_yyyyMMdd_HHmm_题目.md（题目里不能进文件名的字去掉，太长截断）；同名加 _2。翻资料的叫「小记_…」。</summary>
        public static string NotePath(string dir, DateTime now, string topic, bool jot = false)
        {
            string safe = new string((topic ?? "").Where(ch => !Path.GetInvalidFileNameChars().Contains(ch) && !char.IsWhiteSpace(ch)).ToArray());
            if (safe.Length > 16) safe = safe.Substring(0, 16);
            string stem = (jot ? Hobbies.Jot : "研究") + "_" + now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + (safe.Length > 0 ? "_" + safe : "");
            string p = Path.Combine(dir, stem + ".md");
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, $"{stem}_{i}.md");
            return p;
        }

        /// <summary>写进文件的全文：她的笔记 + 末尾几行（资料来源；题目和弄明白的，见 <see cref="Lores"/>）。去掉代码块围栏；一次写了两份的只留第一份。</summary>
        public static string NoteFile(string note, ResearchJob j)
        {
            string t = string.Join("\n", (note ?? "").Replace("\r", "").Split('\n').Where(l => !l.TrimStart().StartsWith("```"))).Trim();
            if (!t.StartsWith("#")) t = "# " + j.Topic + "\n\n" + t;
            int second = t.IndexOf("\n# ", StringComparison.Ordinal);
            if (second > 200) t = t.Substring(0, second).TrimEnd();
            return t + "\n\n> 选题：" + SourceWord(j.Source) + (string.IsNullOrWhiteSpace(j.MaterialFrom) ? "" : "；资料：" + j.MaterialFrom) + "\n" + Lores.Footer(j) + "\n";
        }

        /// <summary>笔记标题（第一行 # 后面）；没有就用题目。</summary>
        public static string NoteTitle(string note, string topic)
        {
            var first = (note ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("#"));
            string t = first?.TrimStart('#', ' ');
            return string.IsNullOrWhiteSpace(t) ? topic : t;
        }

        /// <summary>笔记正文的开头一段（卡片预览用）：跳过标题和空行。</summary>
        public static string Preview(string note, int max = 90)
        {
            var body = (note ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#") && !l.StartsWith(">")).FirstOrDefault();
            return Txt.Cut(body ?? "", max);
        }
    }
}
