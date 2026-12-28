#nullable enable
namespace LolisChat.Features.Life
{
    /// <summary>
    /// LolisChat 给 VPet 添的两样玩耍（写在 mod\pet\vup.lps，和别的 mod 添活动一样，VPet 的菜单和日程表里也有）。
    /// VPet 不许 mod 让她没套餐就自己去学习，「学画画」「研究」都算学习；这两样是玩耍，她闲了自己就能去。
    /// 时间短、东西也简单：随手画画出一张涂鸦，翻资料记几句小记；正经画一张、写一篇笔记的是「学画画」「研究」。
    /// </summary>
    public static class Hobbies
    {
        public const string Paint = "随手画画";
        public const string Study = "翻资料";

        /// <summary>随手画画画出来的叫这个：文件名「涂鸦_…」，仓库里也单放一个「涂鸦」文件夹。</summary>
        public const string Doodle = "涂鸦";
        /// <summary>翻资料记下来的叫这个：文件名「小记_…」。</summary>
        public const string Jot = "小记";

        public static bool Is(string? name) => name is Paint or Study;
    }
}
