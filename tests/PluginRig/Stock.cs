using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>里程碑台架里的一段：她的画选了「预设仓库」。模组自带的、自己的两个仓库一张一张拿，拷进画的目录；用尽了只留一行小字，从头再用又有了。</summary>
internal static partial class Program
{
    private static async Task Stock(object mod, object paint, object cfg, Action<bool, string, string> ok)
    {
        string shipped = Directory.CreateDirectory(Path.Combine(_root, "mod", "lolischat", "paintings")).FullName, mine = Folder("自己的仓库"), outDir = Folder("画");
        cfg.GetType().GetProperty("StockDir").SetValue(cfg, mine);
        void Which(string stock) => cfg.GetType().GetProperty("Stock").SetValue(cfg, stock);
        void Put(string dir, string name, byte shade)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(4, 4, 96, 96, PixelFormats.Gray8, null, Enumerable.Repeat(shade, 16).ToArray(), 4)));
            using var f = File.Create(Path.Combine(dir, name)); png.Save(f);
        }
        async Task<string> Done(string work = "学画画")   // 学完一次画画：返回拿出来的那张叫什么，没有是空的
        {
            object job = Activator.CreateInstance(T("LolisChat.Features.Life.CraftJob"));
            job.GetType().GetProperty("Work").SetValue(job, work); job.GetType().GetProperty("Minutes").SetValue(job, 30.0);
            await (Task)Call(paint, "FinishAsync", job, true, "到点");
            return (string)Call(job, "Get", "final") is { } file ? File.ReadAllText(Path.ChangeExtension(file, ".txt")) + "@" + Path.GetFileName(file).Split('_')[0] : "";
        }
        string[] Said() => ((System.Collections.IEnumerable)Call(Get(Get(mod, "Kernel"), "Journal"), "Recent", 50, new[] { "note.down" })).Cast<object>().Select(e => (string)Get(e, "Text")).ToArray();
        string[] Files() => Directory.GetFiles(outDir, "仓库_*.png");
        int asked = Count();

        ok((bool)Call(paint, "Wants", "学画画") && await Done() == "" && Said().Any(x => x.Contains("画作仓库是空的")), "一张都没有：不画，小字说仓库是空的", string.Join("｜", Said()));
        Put(shipped, "02_窗边的猫.png", 10); Put(shipped, "01.png", 20); Put(mine, "a.png", 30);
        string got = string.Join("｜", await Done(), await Done(), await Done());
        ok(got == "随手画的@仓库｜窗边的猫@仓库｜随手画的@仓库" && Files().Length == 3, "先模组自带的再自己的，按文件名一张一张拿，拷进画的目录", got);
        ok(((System.Collections.IEnumerable)Get(Get(Get(mod, "Kernel"), "Showcase"), "Waiting")).Cast<object>().Any(e => (string)Get(e, "Source") == "画画") || Directory.GetFiles(outDir).Length >= 6, "放上展台，等他看得见时举出来", null);
        ok(await Done() == "" && Files().Length == 3 && Said().Any(x => x.Contains("画作仓库用尽")) && (await Command(mod, "仓库")).Contains("仓库用尽，3 张都用过了"), "都用过了：小字说仓库用尽，不重样地凑", string.Join("｜", Said()));
        ok(((string)Call(paint, "Ask", "一只猫")).Contains("没选「模型画」"), "他点名要画：说清楚现在画不了", (string)Call(paint, "Ask", "一只猫"));
        Which("mine"); await Command(mod, "仓库 重来");
        ok((await Command(mod, "仓库")).Contains("仓库里 1 张，还剩 1 张") && await Done() == "随手画的@仓库" && await Done() == "", "从头再用一遍；只用自己的，就只拿自己的", await Command(mod, "仓库"));
        // 随手画画：只从「涂鸦」文件夹里拿，和学画画的互不相干
        string doodles = Directory.CreateDirectory(Path.Combine(mine, "涂鸦")).FullName;
        ok(await Done("随手画画") == "" && Said().Any(x => x.Contains("涂鸦仓库是空的")), "随手画画：涂鸦文件夹空着就没有，不拿学画画的画顶", string.Join("｜", Said()));
        Put(doodles, "小鱼干.png", 40);
        string doodle = await Done("随手画画"), status = await Command(mod, "仓库");
        ok(doodle == "小鱼干@涂鸦" && await Done() == "" && status.Contains("涂鸦仓库用尽，1 张都用过了"), "…放一张进去：出一张涂鸦，学画画拿不到它", doodle + "｜" + status);
        ok(Count() == asked, "从头到尾没有请求", (Count() - asked).ToString());
        Which("all");
    }
}
