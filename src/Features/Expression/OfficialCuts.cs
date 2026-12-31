#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Expression
{
    /// <summary>从 VPet 自带的一段画里取几张。</summary>
    /// <param name="Folder">pet\vup 下面的哪个文件夹。</param>
    /// <param name="Whole">那里一共该有几张；对不上就是 VPet 改过画了，不取。</param>
    /// <param name="Order">取哪几张（从 0 数），照这个先后；不写是全取。</param>
    public sealed record CutPart(string Folder, int Whole, params int[] Order)
    {
        public T[]? Pick<T>(IReadOnlyList<T> files) => files.Count != Whole ? null : Order.Length == 0 ? files.ToArray() : Order.Select(i => files[i]).ToArray();
    }

    /// <summary>拿 VPet 自带的画拼成的一段动画。</summary>
    /// <param name="Graph">插进形象里用的动画名。</param>
    /// <param name="Mood">算哪种心情的画（VPet 的写法）。</param>
    /// <param name="Step">哪一段（VPet 的写法）；整段的是 Single。</param>
    public sealed record Cut(string Graph, string Mood, string Step, params CutPart[] Parts);

    /// <summary>
    /// 官方画好了的，直接放官方的：从 VPet 自己的文件夹里截一段，当成她的一个动作。动作包里不另存一份（官方的画不能拿去卖，也用不着抄一遍）。
    /// 截哪几张都是用户 12-30 逐个看过的；同一个动作只连着用官方的同一段，不东拼西凑。加一个：这里加几行，<see cref="LolisChat.Core.MoodActions"/> 里把动画名写在最前面，后面留一个截不到时用的。
    /// 怎么插进形象里在插件层（PetSpeech.Cuts）。换了别的形象、VPet 改过画的截不到，就当没有这一段。
    /// </summary>
    public static class OfficialCuts
    {
        /// <summary>有这段动画，就是装着动作包「LolisActions」。</summary>
        public const string PackMark = Poses.Sit;

        private const string Happy = "Happy", Nomal = "Nomal", Low = "PoorCondition", One = "Single", A = "A_Start", B = "B_Loop", C = "C_End";

        /// <summary>不管装没装动作包都用。</summary>
        public static readonly IReadOnlyList<Cut> Always = new[]
        {
            // 泄气：VPet 按「从哪一档往下掉」画了三份，照当前心情取会取错（高兴的是左右张望，低落的是发烧躺下），只认中间那份
            new Cut("letdown", Nomal, One, new CutPart(@"Switch\Down\Nomal", 14)),
            new Cut("letdown", Low, One, new CutPart(@"Switch\Down\Nomal", 14)),
            // 乐、捂脸：摸身体有 tb1、tb2 两套，按名字放会混着来
            new Cut("chuckle", Happy, One, new CutPart(@"Touch_Body\A_Happy\tb1", 15), new CutPart(@"Touch_Body\C_Happy\tb1", 3)),
            // 鼓脸：捏完脸松手以后的那半截
            new Cut("puff", Happy, One, new CutPart(@"Pinch\Happy\C", 21, Range(5, 16))),
            new Cut("puff", Nomal, One, new CutPart(@"Pinch\Nomal\C", 21, Range(5, 16))),
            new Cut("puff", Low, One, new CutPart(@"Pinch\PoorCondition\C", 22, Range(5, 17))),
            // 贴贴：收到礼物以后扑过来的那半截；礼物在另一层，这一层里没有
            new Cut("nestle", Happy, One, new CutPart(@"Gift\Happy\back", 44, Range(21, 22))),
        };

        /// <summary>装着动作包才用：以前是动作包自己画的，换成了官方的；没装的时候她会的和以前一样。</summary>
        public static readonly IReadOnlyList<Cut> WithPack = new[]
        {
            new Cut("heartdouble", Happy, One, new CutPart(@"IDEL\happy_like520", 31)),
            // 探头：画画之前先探身看看的那一下
            new Cut("peek", Happy, One, new CutPart(@"WORK\StudyPaint\Happy\A", 16, Range(0, 9))),
            new Cut("peek", Nomal, One, new CutPart(@"WORK\StudyPaint\Nomal\A", 16, Range(0, 9))),
            new Cut("peek", Low, One, new CutPart(@"WORK\StudyPaint\PoorCondition\A", 16, Range(0, 9))),
            new Cut("proud", Nomal, One, new CutPart(@"Switch\Up\Nomal", 13)),
            new Cut("blushhide", Happy, One, new CutPart(@"Touch_Body\A_Happy\tb2", 8), new CutPart(@"Touch_Body\B_Happy\tb2", 11), new CutPart(@"Touch_Body\C_Happy\tb2", 3)),
            Idea("B_1", 6), Idea("B_2", 7), Idea("B_3", 7),
            // 蹲着不走（Stays）
            new Cut("squatstay", Low, A, new CutPart(@"IDEL\Squat\A_PoorCondition", 7)),
            new Cut("squatstay", Low, B, new CutPart(@"IDEL\Squat\B_PoorCondition\1", 10)),
            new Cut("squatstay", Low, B, new CutPart(@"IDEL\Squat\B_PoorCondition\2", 10)),
            new Cut("squatstay", Low, C, new CutPart(@"IDEL\Squat\C_PoorCondition", 7)),
            // 高兴时坐着聊：官方高兴坐着的两张，只差一张嘴，来回放。停着时放官方坐着眨眼的那几张（第 6 张张着嘴，不要）
            new Cut(Poses.Sit, Happy, A, Shut),
            new Cut(Poses.Sit, Happy, B, Open(0), Shut, Open(0, 0), Shut),
            new Cut(Poses.Sit, Happy, C, Shut),
            new Cut(Poses.Hold(Poses.Sit), Happy, B, new CutPart(@"State\StateONE\B_Happy\1", 6, Range(0, 5))),
        };

        /// <summary>
        /// 每一段用的是 VPet 的哪个动作、怎么安排的，写给他看（动作库「原版改编」）。前半句照动作库里那个动作的名字写，好对着看。
        /// 上面加了一段，这里也加一行（测试里对）。
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> From = new Dictionary<string, string>
        {
            ["letdown"] = "「没精神了」整段",
            ["chuckle"] = "「摸身体」第一套，去掉中间",
            ["puff"] = "「被捏脸」松手后的后半截",
            ["nestle"] = "「收礼物」扑过来的后半截",
            ["heartdouble"] = "「凑凑的爱」整段",
            ["peek"] = "「学画画」动笔前探身的那一段",
            ["proud"] = "「精神来了」整段",
            ["blushhide"] = "「摸身体」第二套，放一遍",
            ["idea"] = "「闪亮地说」里的一小段",
            ["squatstay"] = "「蹲下」里蹲着的那一段，循环播放",
            [Poses.Sit] = "「发呆」高兴时的两张画，来回切换",
        };

        /// <summary>只换掉一种心情的画，别的心情还放动作包自己的。</summary>
        public static bool Blends(string graph) => graph == Poses.Sit || graph == Poses.Hold(Poses.Sit);

        private static CutPart Shut => new CutPart(@"State\StateONE\B_Happy\1", 6, 0);
        private static CutPart Open(params int[] order) => new CutPart(@"State\StateONE\B_Happy\2", 6, order);
        /// <summary>灵机一动：闪亮地说话那段，中间三种随便挑一种。</summary>
        private static Cut Idea(string loop, int whole) => new Cut("idea", Nomal, One, new CutPart(@"Say\Shining\A", 7), new CutPart(@"Say\Shining\" + loop, whole), new CutPart(@"Say\Shining\C", 4));
        private static int[] Range(int from, int count) => Enumerable.Range(from, count).ToArray();
    }
}
