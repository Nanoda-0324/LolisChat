#nullable enable
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Abilities
{
    /// <summary>小助手的设置（settings.json 的「errand」节）。</summary>
    [SettingsSection("errand", "能力与安全", "小助手", Order = 2.2,
        Summary = "开启后，聊天时也能让她看文件、上网查找、打开东西、定提醒。修改文件和执行命令仍在工作台里完成。")]
    public sealed class ErrandConfig
    {
        [Setting("小助手", Switch = true, Keywords = "跑腿 打开 启动 程序 提醒 闹钟 计时 定时 叫我 搜索 上网 网页 文件 看图 工具",
            Hint = "关闭后，她只陪你聊天")]
        public bool Enabled { get; set; } = false;

        [Setting("收藏", Rows = 4, Level = SettingLevel.Tune, Keywords = "别名 路径 快捷",
            Hint = @"一行一个：名字、别名 = 路径或网址，比如「歌单、音乐 = D:\音乐」「B站 = bilibili.com」，Steam 游戏写「steam://rungameid/编号」。写了收藏就先按收藏找；她替你记下的网站也在这里")]
        public List<string> Favorites { get; set; } = new List<string>();

        [Setting("没找到时上网搜索", Hint = "搜索到的网站会先询问你，确认后再打开", Level = SettingLevel.Tune, Keywords = "搜索 网站 网址 没找到就上网查一下", Costs = true)]
        public bool LookUp { get; set; } = true;

        [Setting("能打开开始菜单里的程序", Hint = "命令行和系统工具不算", Level = SettingLevel.Tune)]
        public bool StartMenu { get; set; } = true;

        [Setting("直接打开的游戏", Rows = 2, Level = SettingLevel.Tune, Hint = "一行一个，删掉就会重新问你")]
        public List<string> DirectGames { get; set; } = new List<string>();

        /// <summary>读进来以后的修正，要能反复调。</summary>
        public static void Normalize(ErrandConfig c)
        {
            static List<string> Lines(List<string>? l) => (l ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList();
            c.Favorites = Lines(c.Favorites);
            c.DirectGames = Lines(c.DirectGames);
        }

        /// <summary>开着时接在说话规矩后面的那段。能不能直接开由代码判断，这里只教她怎么用、怎么说。</summary>
        public const string Rule = "\n【替他办事】在他电脑上打开东西用 open_thing（没听过的名字也照填），到点叫他用 set_timer，看他屏幕上的东西用 look_screen。"
            + "要不要他点头由系统判断，照常调就行。按工具的结果说话：结果说等他点，就请他点右下角的卡片；没办成就说为什么。你还是你，办完说一句就好。";
    }
}
