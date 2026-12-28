using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Features.Memory;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;

/// <summary>她的名字跟着 VPet 设置里的宠物名字走：提示词、署名、人设兜底都从 Who.Name 取。</summary>
internal static partial class Program
{
    private static void NameTests()
    {
        Console.WriteLine("[名字] 跟着 VPet 里起的名字走；人设里的名字对不上时以 VPet 的为准");
        var old = Who.NameSource;
        try
        {
            Who.NameSource = () => null;
            Check(Who.Name == "萝莉斯" && Who.Identity == "你是萝莉斯，他桌面上的桌宠。", "没接上 VPet：默认叫萝莉斯");
            Who.NameSource = () => "   ";
            Check(Who.Name == "萝莉斯", "VPet 里名字是空的：也用默认的");
            Who.NameSource = () => throw new InvalidOperationException("存档还没载好");
            Check(Who.Name == "萝莉斯", "读名字出错：用默认的，不抛");

            Who.NameSource = () => " ABC ";
            Check(Who.Name == "ABC" && Who.Identity == "你是ABC，他桌面上的桌宠。", "改了名：用 VPet 里的（去掉首尾空白）");
            string persona = "你是萝莉斯，住在他桌面上。";
            string sent = Who.Persona(persona);
            Check(sent.StartsWith("（你叫「ABC」") && sent.EndsWith(persona) && sent.Contains("以这个为准"), "人设还写着原来的名字：前面补一句以 VPet 里的为准，人设原文不动");
            Check(Who.Persona("你是ABC，住在他桌面上。") == "你是ABC，住在他桌面上。", "人设里已经是这个名字：原样，不多一句（缓存不受影响）");
            Check(Who.Persona("  ") == Who.Identity && Who.Persona(null) == Who.Identity, "人设是空的：顶一句带名字的身份");

            var oldHost = Who.HostSource;
            try
            {
                Who.HostSource = () => " 小\n明「」 ";
                string called = Who.Persona("你是ABC。");
                Check(called.StartsWith("（他在 VPet 设置里填的称呼是「小 明」") && called.EndsWith("\n你是ABC。") && Who.Persona(null).EndsWith(Who.Identity), "打开「告诉她你的称呼」：人设前面补一句，换行和引号去掉");
                Check(Who.Persona(persona).StartsWith("（你叫「ABC」") && Who.Persona(persona).Contains("「小 明」"), "名字对不上时两句都在");
                Who.HostSource = () => new string('长', 50);
                Check(Who.Persona("你是ABC。").Contains("「" + new string('长', 20) + "」"), "称呼太长：只留 20 个字");
                Who.HostSource = () => "主人";
                bool same = Who.Persona("你是ABC。") == "你是ABC。";
                Who.HostSource = () => throw new InvalidOperationException("存档还没载好");
                Check(same && Who.Persona("你是ABC。") == "你是ABC。" && !new AddressConfig().TellHost, "填的就是「主人」、读出错：不多一句；默认是关的");
            }
            finally { Who.HostSource = oldHost; }

            // 不走人设、直接写着名字的提示词
            var now = new DateTime(2026, 12, 17, 12, 30, 0);
            Check(SelfCareLogic.SilentSystem(new List<ActOption>(), 1).StartsWith("你是桌宠ABC，"), "挑活：用现在的名字");
            Check(PaintLogic.IdeaSystem("小动物").StartsWith("你是ABC，") && PaintLogic.CopyIdea("窗边的猫").Contains("ABC's own version"), "学画画想画什么、临摹：用现在的名字");
            Check(PaintLogic.BuildPrompt(PaintLogic.DefaultPrompt, "窗边的猫", now).Contains("made by ABC,") && !PaintLogic.BuildPrompt("by {name}: {idea}", "猫", now).Contains("{name}"),
                "绘画提示词：{name} 换成她的名字");
            Check(PaintLogic.StyleWriterUser(new[] { "soft" }).Contains("{name}") && !PaintTopics.Defaults.Any(t => t.Contains("萝莉斯")), "写风格模板让它留 {name}；默认题材不写死名字");
            Check(Research.NoteAsk(new ResearchJob { Topic = "彩虹" }, now, false).Contains("—— ABC · 12-17"), "研究笔记署名：用现在的名字");
            Check(Who.Persona(null).StartsWith("你是ABC，") && Who.Persona(" ").StartsWith("你是ABC，"), "没人设时的那句用现在的名字");

            // 灵感服务：身份那句由宿主给，内核不写名字
            var clock = new ManualClock(now);
            var ctx = new MuseContext { Identity = Who.Identity };
            var muse = new MuseService(new KModel(), new BudgetBook(null, clock, () => new BudgetSettings()), _ => ctx);
            Check(muse.Build(new MuseRequest("t", "说一句") { WithPersona = false }, ctx)[0].Content.StartsWith("你是ABC，") && !MuseService.DefaultPersona.Contains("萝莉斯"),
                "灵感服务：不带人设时用宿主给的身份；内核自己的兜底不带名字");
        }
        finally { Who.NameSource = old; }
    }
}
