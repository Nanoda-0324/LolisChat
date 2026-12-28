namespace LolisChat.Core
{
    /// <summary>
    /// 认 VPet 自己说的那些固定句子。陪伴（记活动结算）和表现（补看时跳过结算）都要用，放在共用件里，两个领域不互相引用。
    /// </summary>
    public static class VPetText
    {
        /// <summary>VPet 的活动结算气泡（「学习完成啦！累计获得 …」）：同时有「完成词」和「结算词」才算，别误伤正常聊天。</summary>
        public static bool IsActivityResult(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            bool done = text.Contains("完成啦") || text.Contains("完成了") || text.Contains("做完了") || text.Contains("搞定啦");
            bool settle = text.Contains("累计获得") || text.Contains("累计赚了") || text.Contains("共计花费");
            return done && settle;
        }
    }
}
