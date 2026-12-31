#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

/// <summary>设置页离开前问一声（UnsavedWork），密钥只自动发给说得准的地址，存档案时以盘上最新的为准。</summary>
internal static partial class Program
{
    private static void UnsavedWorkTests()
    {
        Console.WriteLine("[没存就要走]");
        {
            var w = new UnsavedWork();
            string text = "旧", saved = "旧";
            string? broken = null;
            int asked = 0, went = 0, stayed = 0;
            w.Changed += () => { if (w.Asking) asked++; };
            // 真的编辑框存完会自己叫 Recheck（和 SettingsBlocks.TextFile 一样）
            var persona = w.Add("人设", () => text != saved, () => { if (broken != null) return broken; saved = text; w.Recheck(); return null; });
            void Go() => went++;
            void Stay() => stayed++;

            w.Leave(Go, Stay);
            Check(went == 1 && asked == 0 && !w.Asking, "都存着：直接走，不问");

            text = "新";
            w.Leave(Go, Stay);
            Check(went == 1 && w.Asking && w.Question == "「人设」有修改还没有保存。" && w.Trouble == null, "改了没存：停下来问，还没走");
            w.Stay();
            Check(went == 1 && stayed == 1 && !w.Asking && text == "新", "留在这里：不走，字还在，界面拨回来");

            w.Leave(Go, Stay);
            w.Save();
            Check(saved == "新" && went == 2 && stayed == 1 && !w.Asking, "保存：存上了再走，不当成他选了留下");

            text = "再改";
            w.Leave(Go, Stay);
            w.Discard();
            Check(saved == "新" && went == 3 && !w.Asking, "不要了：不存，走");

            broken = "磁盘满了";
            w.Leave(Go, Stay);
            w.Save();
            Check(went == 3 && w.Asking && w.Trouble == "磁盘满了", "没存成：留在原地，说明原因");
            broken = null;
            w.Save();
            Check(went == 4 && saved == "再改" && w.Trouble == null, "修好了再点保存：走");

            text = "又改";
            w.Leave(Go, Stay);
            saved = text;   // 他没理那一条，自己点了编辑框的「保存」
            w.Recheck();
            Check(went == 4 && stayed == 2 && !w.Asking, "自己存好了：那一条收起来，留在原地");

            text = "还没存";
            int other = 0;
            w.Leave(Go, Stay);
            w.Leave(() => other++, null);
            w.Discard();
            Check(went == 4 && other == 1, "问着的时候又点了别的：按后点的那次走");

            // 关窗口：没有没存的就返回 false，不替它再关一次
            text = saved;
            Check(!w.MustAsk(Go) && went == 4, "关窗口、都存着：不问，也不代劳");
            text = "关之前改的";
            Check(w.MustAsk(Go) && went == 4 && w.Asking, "关窗口、有没存的：先别关");
            w.Stay();

            // 只看一处：同一页里别的没存不影响在记忆里换一条
            bool memory = false;
            var mem = w.Add("记忆", () => memory, () => { memory = false; return null; });
            w.Leave(Go, null, mem);
            Check(went == 5, "换一条记忆只看记忆那一处");
            memory = true;
            w.Leave(Go);
            Check(w.Question == "「人设」「记忆」有修改还没有保存。", "两处没存：一起问");
            w.Save();
            Check(went == 6 && !memory && saved == "关之前改的", "两处一起存");

            memory = true;
            w.Clear();
            w.Leave(Go);
            w.Leave(Go, null, mem);
            Check(went == 8 && !w.Asking, "这一页拆掉了：登记的都作废，迟来的（等她写完草稿）不会把人拦在别的页上");
        }
        {
            // 模型档案：先悄悄替他存，存不成才问
            var w = new UnsavedWork();
            bool dirty = true;
            string? why = null;
            int saves = 0, went = 0;
            w.Add("模型档案", () => dirty, () => { if (why != null) return why; saves++; dirty = false; w.Recheck(); return null; }, quiet: () => true);
            w.Leave(() => went++);
            Check(saves == 1 && went == 1 && !w.Asking, "模型档案：替他存上就走，不打扰");
            dirty = true;
            why = "价格要填数字";
            w.Leave(() => went++);
            Check(went == 1 && w.Asking && w.Trouble == why, "模型档案：存不成才问，带着原因");
            w.Discard();
            Check(went == 2, "模型档案：不要了也能走");

            // 存的时候出错、判断出错都不把人卡住
            var bad = new UnsavedWork();
            bad.Add("坏的", () => throw new InvalidOperationException("拆掉了"), () => null);
            int ok = 0;
            bad.Leave(() => ok++);
            bad.Add("存时出错", () => true, () => throw new IOException("被占用"));
            bad.Leave(() => ok++);
            bad.Save();
            Check(ok == 1 && bad.Trouble == "被占用", "判断出错当没改；存的时候抛异常当没存成");
        }

        Console.WriteLine("[密钥自动发给谁]");
        {
            var qwen = ModelPresets.All.First(p => p.Name == "阿里云百炼");
            const string old = "https://api.deepseek.com";
            Check(ModelPresets.MayAutoSend(old, typing: false, typedKey: false, null, old), "存着的密钥、存着的地址：自动抓");
            Check(!ModelPresets.MayAutoSend("https://relay.example/v1", false, false, null, old), "换了地址：存着的密钥不自动发过去");
            Check(!ModelPresets.MayAutoSend("http://api.deepseek.com", false, false, null, old), "https 改成 http：不自动发");
            Check(!ModelPresets.MayAutoSend(old, false, typedKey: true, null, old), "刚填的密钥配没动过的旧地址：不自动发（可能是别家的密钥）");
            Check(ModelPresets.MayAutoSend(qwen.BaseUrl, false, true, qwen, old), "选了预设、填了密钥：自动抓");
            Check(!ModelPresets.MayAutoSend("https://relay.example/v1", false, true, qwen, old), "选了预设又改了地址：不自动发");
            Check(!ModelPresets.MayAutoSend(qwen.BaseUrl, typing: true, true, qwen, old) && !ModelPresets.MayAutoSend("api.deepseek", false, false, null, "api.deepseek"), "地址还在打字、不完整：不发");
        }

        Console.WriteLine("[存档案以盘上最新的为准]");
        {
            using var temp = new PaintSandbox();
            string path = Path.Combine(temp.Next(), "models.json");
            var list = new ModelProfiles { Current = "甲", Items = new List<ModelProfile> { new ModelProfile { Name = "甲", Model = "a" }, new ModelProfile { Name = "乙", Model = "b" } } };
            list.Save(path);
            var page = ModelProfiles.Load(path, new LolisConfig());      // 设置页打开着
            var elsewhere = ModelProfiles.Load(path, new LolisConfig());
            elsewhere.SaveChange(path, m => { m.Current = "乙"; m.Items.Add(new ModelProfile { Name = "丙", Model = "c" }); });
            page.SaveChange(path, m => m.Items[0].Model = "a2");
            var now = ModelProfiles.Load(path, new LolisConfig());
            Check(now.Current == "乙" && now.Find("丙")?.Model == "c" && now.Find("甲")?.Model == "a2" && page.Find("丙") != null, "别处加的档案、切的线路都还在，只改了要改的那处");
            string before = File.ReadAllText(path);
            bool threw = false;
            try { page.SaveChange(path, m => { m.Items.Clear(); throw new InvalidOperationException("在别处改了名"); }); } catch (InvalidOperationException) { threw = true; }
            Check(threw && File.ReadAllText(path) == before && page.Items.Count == 3, "改到一半说不行：盘上和手上都没变");
        }
    }
}
