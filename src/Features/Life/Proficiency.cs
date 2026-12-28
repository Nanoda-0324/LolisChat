#nullable enable
using System;
using System.Linq;

namespace LolisChat.Features.Life
{
    /// <summary>一门手艺现在的熟练度。</summary>
    public sealed class Skill
    {
        public string Craft { get; init; } = "";
        public int Works { get; init; }
        /// <summary>Works 里有几件是随手做的（涂鸦、小记）：两件算一件。</summary>
        public int Light { get; init; }
        public int Hearts { get; init; }
        public int Score => Proficiency.Score(Works - Light + Light / 2, Hearts);
        /// <summary>第几档（0 起）。</summary>
        public int Level { get; init; }
        /// <summary>这一档叫什么（「还在学」「画得挺好」）。</summary>
        public string Word { get; init; } = "";
        /// <summary>到下一档还差几分；已经是最高档是 0。</summary>
        public int ToNext { get; init; }
        public string? NextWord { get; init; }
    }

    /// <summary>
    /// 熟练度：画画、研究这些手艺越做越熟——做一件算 1 分（随手的涂鸦、小记两件算一件），他在回忆册里点的 ♥ 一个算 2 分。
    /// 分数到了就升一档：她的画从「还在学」慢慢变成「画得挺好」（画画提示词跟着变），研究从「刚开始学着查」到「很会研究」。纯逻辑。
    /// </summary>
    public static class Proficiency
    {
        public static readonly (int at, string word)[] PaintLevels = { (0, "还在学"), (6, "有点样子了"), (16, "画得挺好"), (36, "很拿手") };
        public static readonly (int at, string word)[] ResearchLevels = { (0, "刚开始学着查"), (5, "查得有模有样"), (15, "很会研究") };

        public static int Score(int works, int hearts) => Math.Max(0, works) + Math.Max(0, hearts) * 2;

        public static Skill Of(string craft, int works, int hearts, (int at, string word)[] levels, int light = 0)
        {
            int score = Score(works - light + light / 2, hearts);
            int level = 0;
            for (int i = 0; i < levels.Length; i++) if (score >= levels[i].at) level = i;
            bool top = level == levels.Length - 1;
            return new Skill
            {
                Craft = craft, Works = works, Light = light, Hearts = hearts, Level = level, Word = levels[level].word,
                ToNext = top ? 0 : levels[level + 1].at - score, NextWord = top ? null : levels[level + 1].word,
            };
        }

        /// <summary>画画提示词里「她画得怎么样」那半句（英文，发给绘画模型）。</summary>
        public static string PaintPhrase(int level) => level switch
        {
            <= 0 => "who is still learning to draw",
            1 => "who has been practicing drawing for a while",
            2 => "who draws quite well now",
            _ => "who is really good at drawing",
        };

        public static string PaintFeel(int level) => level switch
        {
            <= 0 => "a little clumsy but sincere",
            1 => "getting steadier, sincere",
            2 => "confident and sincere",
            _ => "skilled, confident and sincere",
        };

        /// <summary>她画到哪一步的细说：构图、细节、完成度。默认模板不带，想要的在「绘画提示词」里写 {craft}。</summary>
        public static string PaintCraft(int level) => level switch
        {
            <= 0 => "One simple subject placed in the middle, few details, some areas left unfinished.",
            1 => "A clear subject with a simple background, a few careful details, mostly finished.",
            2 => "A balanced composition with foreground and background, considered details, neatly finished.",
            _ => "A confident composition with depth, rich but selective details, polished finish.",
        };

        /// <summary>
        /// 把熟练度带进画画提示词：模板里写了 {skill} / {feel} 就填进去；用的是默认那份（写着「still learning to draw」「a little clumsy but sincere」）就换掉那两处。
        /// 第 0 档原样不动。
        /// </summary>
        public static string ApplyToPaintPrompt(string prompt, int level)
        {
            string p = prompt.Replace("{skill}", PaintPhrase(level)).Replace("{feel}", PaintFeel(level)).Replace("{craft}", PaintCraft(level));
            if (level <= 0) return p;
            return p.Replace("who is still learning to draw", PaintPhrase(level)).Replace("a little clumsy but sincere", PaintFeel(level));
        }

        /// <summary>实况里那一句：「你画画现在算「有点样子了」（画了 7 张，他点过 3 个 ♥）；研究算「查得有模有样」（写了 5 篇）」。都没做过返回 null。</summary>
        public static string? Fragment(Skill paint, Skill research)
        {
            var parts = new[]
            {
                paint.Works > 0 ? $"画画现在算「{paint.Word}」（画了 {paint.Works} 张" + (paint.Hearts > 0 ? $"，他点过 {paint.Hearts} 个 ♥" : "") + "）" : null,
                research.Works > 0 ? $"研究算「{research.Word}」（写了 {research.Works} 篇" + (research.Hearts > 0 ? $"，他点过 {research.Hearts} 个 ♥" : "") + "）" : null,
            }.Where(x => x != null).ToList();
            return parts.Count == 0 ? null : "你的手艺：" + string.Join("；", parts);
        }
    }
}
