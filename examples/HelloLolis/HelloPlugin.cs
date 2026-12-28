using System;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace HelloLolis
{
    /// <summary>
    /// 示例 mod：一个喝水计数器。插件协议里的每一样都用了一次，照着改就行。
    /// 他没装 LolisChat 时，菜单和计数照常能用，只是她不会帮着说。
    /// </summary>
    public class HelloPlugin : MainPlugin
    {
        private const string Me = "喝水计数器";
        private int _cups;

        public HelloPlugin(IMainWindow mainwin) : base(mainwin) { }
        public override string PluginName => "HelloLolis";

        public override void LoadPlugin()
        {
            // 登记类的：LolisChat 还没启动也没关系，它会先记着
            LolisLink.SetKnowledge(Me, "# 喝水计数器怎么用\n喝完一杯，点菜单栏「自定 → 喝了一杯水」记一笔。每天的目标是八杯。");
            LolisLink.SetStateLine(Me, () => _cups == 0 ? null : $"他今天喝了 {_cups} 杯水");
            LolisLink.RegisterTool(Me, "add_water", "他说喝了水，就替他记几杯，返回今天一共几杯",
                "{\"type\":\"object\",\"properties\":{\"cups\":{\"type\":\"integer\",\"description\":\"几杯，默认 1\"}}}", AddWater, "喝水,喝了一杯,一杯水");
            LolisLink.Listen(Me, (kind, text) => { if (kind == "life.focus") LolisLink.Suggest(Me, "他刚专心完一轮，劝他起来喝口水"); });
        }

        /// <summary>菜单栏「自定」里加一项。</summary>
        public override void LoadDIY() => MW.Main.ToolBar.AddMenuButton(ToolBar.MenuType.DIY, "喝了一杯水", () => Drink(1));

        /// <summary>她调工具时给的是一段 JSON，返回给她看的一句话。</summary>
        private string AddWater(string json)
        {
            using var args = System.Text.Json.JsonDocument.Parse(json);
            _cups += args.RootElement.TryGetProperty("cups", out var n) && n.TryGetInt32(out int cups) ? Math.Clamp(cups, 1, 10) : 1;
            return $"记好了，今天一共 {_cups} 杯，目标八杯";
        }

        public void Drink(int cups)
        {
            _cups += cups;
            // 照原话说一句，顺便做个动作；她睡着、他在全屏时先不说
            LolisLink.Say(Me, _cups < 8 ? $"第 {_cups} 杯，记下啦。" : "八杯喝满了，真棒！", _cups < 8 ? "点头" : "鼓掌");
        }
    }
}
