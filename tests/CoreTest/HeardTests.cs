using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;

/// <summary>他一说话她先有个反应：哪种话认得出、认不准的不动。</summary>
internal static partial class Program
{
    private static void HeardTests()
    {
        Console.WriteLine("[听见他说话] 打招呼、夸她、说累了……当场做什么；问事的、反着说的不动");
        string Kind(string said) => HeardCues.Of(said).Name;
        void All(string kind, params string[] said)
        {
            var wrong = said.Where(s => Kind(s) != kind).Select(s => $"「{s}」认成「{Kind(s)}」").ToList();
            Check(wrong.Count == 0, (kind.Length == 0 ? "不动" : kind) + "：" + (wrong.Count == 0 ? string.Join("、", said) : string.Join("、", wrong)));
        }

        Check(HeardCues.Tags.All(MoodTag.IsAction) && HeardCues.Tags.All(t => !MoodActions.Find(t).LowOnly), "表里的动作都真的有，都不是低落专用的");
        All("他回来了", "我回来了", "回来啦", "终于下班了", "主人回来了！");
        All("打招呼", "早", "早上好呀", "晚上好，今天冷不冷", "在吗", "在吗？", "嗨", "你好喵", "hello");
        All("道别", "晚安", "我去睡觉了", "我先睡了", "去睡了", "拜拜", "明天见");
        All("凶她", "你好笨", "讨厌你", "不喜欢你", "笨蛋", "闭嘴");
        All("要抱", "抱抱", "能抱抱吗", "过来贴贴");
        All("说喜欢她", "喜欢你", "我想你了", "最喜欢你了", "爱你❤");
        All("谢她", "谢谢你", "辛苦了", "太感谢啦");
        All("夸她", "你真可爱", "真棒", "乖", "哈哈，你画得真好", "Lolis好厉害".Replace("Lolis", "你"));
        All("有好事", "搞定了", "写完代码了", "考过了！", "太好了");
        All("他累了", "今天好累", "累死我了", "有点难过", "想哭");
        All("交代她事", "帮我查下天气", "记一下明天开会", "提醒我喝水");
        All("逗乐了", "哈哈哈", "笑死");
        All("约定", "说好了哦", "一言为定", "拉钩", "答应我早点睡");
        All("求好运", "明天考试", "祝我好运", "快面试了", "保佑我抽到");
        All("卖关子", "你猜", "给你看这个", "有好消息");

        All("", "搞定了吗", "早饭吃了吗", "你累了吗", "你怎么不理我", "你最喜欢你的哪张画？");
        All("", "不累", "我积累了不少经验", "没搞定", "别抱", "你好累", "辛苦你帮我把这个文件夹里的图都改成小写的名字再打包发我一份");
        All("", "今天天气真好", "这个游戏真厉害", "好可爱的猫", "我爱吃鱼", "我喜欢你的画", "电脑坏了", "你坏掉了", "早起好难", "嗯", "没事");
        All("", "/晚安", "", "  ", null, "早\n今天有什么安排");
    }
}
