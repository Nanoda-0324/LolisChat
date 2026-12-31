using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using System.Windows;
using HarmonyLib;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 里程碑：装上时补齐只弹一张卡；正好那天，实况里只提一次；存不进去时什么都不报，存上了再报；重启以后不报第二遍。规矩本身在 CoreTest 里测。
///   PluginRig marks &lt;dll 文件夹&gt; &lt;工作文件夹&gt;       同一个工作文件夹再开一次 = 重启。
///   设 LOLIS_RIG_SHOTS=文件夹：顺手把回忆册、她的一天的样例存成 PNG（全是编的）
/// </summary>
internal static partial class Program
{
    private static readonly List<string> _cards = new List<string>();

    private static bool OnMark(object card)
    {
        lock (_cards) _cards.Add(card.GetType().GetField("Key").GetValue(card) + "｜" + card.GetType().GetField("Head").GetValue(card));
        return false;
    }

    private static void HookMarks() => new Harmony("lolischat.rig.marks").Patch(T("LolisChat.Plugin.CornerCards").GetMethods(Any).First(m => m.Name == "Show"), new HarmonyMethod(typeof(Program).GetMethod(nameof(OnMark), Any)));

    /// <summary>五天前认识的（今天第 6 天），歌听了十一个小时。</summary>
    private static void SeedMarks()
    {
        object layout = T("LolisChat.Plugin.LolisChatPlugin").GetField("Layout", Any).GetValue(null);
        string journal = Directory.CreateDirectory((string)Get(layout, "JournalDir")).FullName, state = (string)Call(layout, "State", "songs.json");
        File.WriteAllText(Path.Combine(journal, "2026-12.jsonl"), """{"at":"2026-12-17T21:00:00","kind":"life.start","text":"开始学习 · 虚构"}""" + "\n");
        Directory.CreateDirectory(Path.GetDirectoryName(state));
        File.WriteAllText(state, """{"Songs":[{"Title":"虚构歌","Minutes":660,"Times":9,"FirstAt":"2026-12-17T21:00:00","LastAt":"2026-12-20T21:00:00"}]}""");
    }

    /// <summary>学画画挑题材：今天的事理得出来；歌名、书名里带「聊」字也不把聊天带出去；关掉「先问她想画什么」一次请求都不发。</summary>
    private static async Task Topics(object mod, Action<bool, string, string> ok)
    {
        object paint = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "PaintModule");
        object cfg = Get(Get(Get(mod, "Settings"), "Paint"), "Value");
        void Set(object o, string name, object value) => o.GetType().GetProperty(name, Any).SetValue(o, value);
        string List() => string.Join("｜", ((System.Collections.IEnumerable)Call(paint, "TodayTopics")).Cast<object>().Select(t => (string)Get(t, "Text")).Where(t => !t.StartsWith("你现在")));
        async Task<string> Idea()   // 开工：抽题材、问她；返回问她的那次请求，没问是空的
        {
            int before = Count();
            object job = Activator.CreateInstance(T("LolisChat.Features.Life.CraftJob"));
            Set(job, "Work", "学画画"); Set(job, "Minutes", 30.0);
            Call(paint, "Plan", job);
            await (Task)Call(paint, "BeginAsync", job);
            lock (Bodies) return Bodies.Count == before ? "" : string.Join("\n", JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"]));
        }

        ok((string)Get(cfg, "Source") == "none" && !(bool)Call(paint, "Wants", "学画画") && await Idea() == "", "默认不产出：学画画只是学，不问也不画", null);
        Set(cfg, "Source", "api");
        ok(List() == "", "今天什么都没干：没有今天的题材", List());
        foreach (string note in new[] { "完成 · 跳绳", "完成 · 学画画", "读书 · 《聊斋》第 3 页" }) Call(mod, "Note", "life", note, null);
        Set(mod, "CurrentBook", (Func<(string, int)>)(() => ("聊斋.txt", 2)));
        ok(List() == "你今天做的「跳绳」｜今天读的《聊斋》里的场景", "今天的事：干的活（画画本身不算）、读的书；没开的听歌、天气不算", List());

        // 今天的事一样画一张（心气那一样有没有看当时），画完了才轮到固定方向
        Set(cfg, "Themes", new List<string>());
        int n = ((System.Collections.IEnumerable)Call(paint, "TodayTopics")).Cast<object>().Count();
        var ideas = new List<string>();
        for (int i = 0; i < n; i++) ideas.Add(await Idea());
        string all = string.Join("\n", ideas);
        ok(ideas.Count(x => x.Contains("《聊斋》")) == 1 && ideas.Count(x => x.Contains("「跳绳」")) == 1 && !all.Contains("最近几句") && !all.Contains("第七天"), "几张不重样；书名里带「聊」字，照样不带聊天", all);
        // 抽中书名以后、问她以前，读书关掉了（重启接着画的那张最容易碰上）：不再拿它去问
        object shelf = Get(Get(Get(mod, "Settings"), "Bookshelf"), "Value"), left = Activator.CreateInstance(T("LolisChat.Features.Life.CraftJob"));
        foreach (var (key, value) in new[] { ("theme", "今天读的《聊斋》里的场景"), ("topicKind", "Book") }) Call(left, "Set", key, value);
        Set(shelf, "Enabled", false);
        await (Task)Call(paint, "BeginAsync", left);
        lock (Bodies) ok(!Bodies[^1].Contains("聊斋"), "抽中的题材来源关掉了：不再用它", Bodies[^1]);
        Set(shelf, "Enabled", true);
        Set(cfg, "Themes", new List<string> { "和他聊过的事" });
        string c = await Idea();
        ok(c.Contains("聊过的事") && c.Contains("最近几句") && c.Contains("第七天"), "抽到「聊过的事」：才带最近几句", c);
        Set(cfg, "Source", "own");
        ok(await Idea() == "", "用仓库里的：不问她想画什么，不花钱", null);
        await Stock(mod, paint, cfg, ok);
        Set(cfg, "Source", "api");
        Set(cfg, "AskIdea", false);
        ok(await Idea() == "" && List() == "", "关掉「先问她想画什么」：一次请求都不发", null);
    }

    // ---------------- 商店：买进背包不算喂 ----------------

    /// <summary>装着的那份 VPet 里，补丁要挂的方法还在不在、参数名对不对（只读文件，不加载：它是给更新的 .NET 编的）。</summary>
    private static string RealShop()
    {
        string file = Path.Combine(typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VPetDir").Value, "VPet-Simulator.Windows.dll");
        using var pe = new PEReader(File.OpenRead(file));
        var md = pe.GetMetadataReader();
        var shop = md.TypeDefinitions.Select(md.GetTypeDefinition).First(t => md.GetString(t.Name) == "winBetterBuy" && md.GetString(t.Namespace) == "VPet_Simulator.Windows");
        return string.Join("｜", shop.GetMethods().Select(md.GetMethodDefinition).Where(m => md.GetString(m.Name) == "PurchaseItem")
            .Select(m => string.Join(",", m.GetParameters().Select(md.GetParameter).Where(p => p.SequenceNumber > 0).OrderBy(p => p.SequenceNumber).Select(p => md.GetString(p.Name)))));
    }

    private static readonly List<string> _took = new List<string>();
    private static void OnTook<TInfo>(TInfo f) => _took.Add((string)GetField(f, "Source"));

    private static void Shop(object mod, Action<bool, string, string> ok)
    {
        object pet = Get(mod, "Pet");
        var took = pet.GetType().GetEvent("TookItemFrom", Any);
        took.AddEventHandler(pet, Delegate.CreateDelegate(took.EventHandlerType, typeof(Program).GetMethod(nameof(OnTook), Any).MakeGenericMethod(took.EventHandlerType.GetGenericArguments())));
        ok(RealShop() == "item,buyTimes,useImmediately", "装着的 VPet：商店付钱那个方法还在、参数名没变", RealShop());
        var shop = new VPet_Simulator.Windows.winBetterBuy();
        void Buy(Food f, bool eat) => shop.PurchaseItem(f, 1, eat);
        void Report(Food f, string from) => FakeWindow.Of(((MainPlugin)mod).MW).TookItem(f, 1, from);
        string Took() { string s = string.Join("、", _took); _took.Clear(); return s; }

        Food cake = new Food { Name = "虚构蛋糕" }, tea = new Food { Name = "虚构茶" };
        Buy(cake, false); Report(cake, "betterbuy");
        string bag = Took();
        Report(cake, "betterbuy");
        ok(bag == "" && Took() == "betterbuy", "商店里买进背包：不算喂，只拦这一次", bag);
        Buy(cake, false); Buy(cake, true); Report(cake, "betterbuy");
        ok(Took() == "betterbuy", "买了就吃：照样算", null);
        Buy(cake, false); Report(tea, "friend"); Report(tea, "betterbuy");
        ok(Took() == "friend、betterbuy", "别的来源、别的东西：一概不拦", null);
    }

    private static async Task Marks(object mod, bool again)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object kernel = Get(mod, "Kernel"), module = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "MilestoneModule");
        string file = (string)Call(Get(kernel, "Layout"), "State", "milestones.json");
        // 拨了钟，心跳自己也可能先跳一拍：收的是上次收过以后弹的全部
        async Task<string> Tick()
        {
            Call(module, "Tick");
            await Ui(() => { });
            await Task.Delay(100);
            lock (_cards) { string all = string.Join("、", _cards.Where(c => !c.StartsWith("note:"))); _cards.Clear(); return all; }   // 纪念的小纸条另有一张卡，不算
        }
        // 状态里少了最后那一枚
        void Forget() { var reached = (System.Collections.IList)Get(Get(GetField(module, "_state"), "Value"), "Reached"); reached.RemoveAt(reached.Count - 1); }
        string Journal() => string.Join("、", ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 50, new[] { "bond.milestone" })).Cast<object>().Select(e => (string)Get(e, "Text")));
        async Task<string> Ask(string text)
        {
            int before = Count();
            Call(Get(mod, "TalkBox"), "Responded", text);
            await Until(() => Count() > before && !(bool)Get(Get(mod, "Agent"), "Busy"));
            lock (Bodies) return (string)JsonNode.Parse(Bodies[before])["messages"].AsArray().Last(m => (string)m["role"] == "user")["content"];
        }

        // 写了的、排着要写的小纸条（委托簿里），和现在的心气
        string Notes() => string.Join("、", ((System.Collections.IEnumerable)Get(Get(Get(mod, "Quests"), "State"), "Notes")).Cast<object>().Select(n => (string)Get(n, "Reason"))
            .Concat(((System.Collections.IEnumerable)Get(Get(Get(mod, "Quests"), "State"), "PendingNotes")).Cast<string>()));
        double Heart() => (double)Get(Get(mod, "Morale"), "Value");
        double heart = 0;
        object quests = Get(Get(Get(mod, "Settings"), "Quests"), "Value");
        void Quests(bool on) => quests.GetType().GetProperty("Enabled").SetValue(quests, on);   // 台架里平时关着，免得她自己出题
        const string line = "今天是你和他认识的第 7 天";
        if (again)
        {
            _skew = TimeSpan.FromHours(25);   // 每次开都从同一刻起，得比上次关的时候晚
            Ok(await Tick() == "" && !(await Ask("我又开了一次。")).Contains(line), "重启以后：不再弹卡，也不再提今天是第几天");
            Ok(Journal() == "补上了 1 枚里程碑、里程碑 · 认识 7 天、里程碑 · 一起听歌 50 小时、里程碑 · 一起听歌 100 小时、里程碑 · 陪伴 100 小时", "…事件簿里一枚一条，没有多的", Journal());
            // 上次记进了事件簿、「报完了」没存上就退出了：还欠着一张卡
            object state = Get(GetField(module, "_state"), "Value"), debt = Activator.CreateInstance(T("LolisChat.Features.Bond.MilestoneOwed"));
            ((System.Collections.IList)Get(debt, "Hits")).Add(((System.Collections.IList)Get(state, "Reached")).Cast<object>().Single(h => (string)Get(h, "Key") == "songs" && (int)Get(h, "At") == 100));
            state.GetType().GetProperty("Owed").SetValue(state, debt);
            string owed = await Tick();
            Ok(owed == "milestone:songs:100｜到了一个里程碑" && Journal().Split("一起听歌 100 小时").Length == 2, "上次记了一枚、没来得及弹：这次补弹，事件簿不多记", owed + "；" + Journal());
        }
        else
        {
            Ok(!File.Exists(file) && !(await Ask("还没数过。")).Contains("认识"), "还没数过：什么都不提");
            Quests(true); heart = Heart();
            string first = await Tick();
            Ok(first == "milestone:songs:10｜补上了 1 枚里程碑" && Journal() == "补上了 1 枚里程碑" && Notes() == "" && Heart() == heart, "装上时早就到了的：补齐，只弹一张，没有奖励", first + "；" + Journal() + "；" + Notes());
            Ok(await Tick() == "" && !(await Ask("第六天。")).Contains("认识"), "没有新的：不弹；没到那天：不提");

            heart = Heart();   // 时间一拨快，心跳可能抢在下面那次 Tick 之前就把奖励发了：先记下
            _skew = TimeSpan.FromDays(1);
            string said = await Ask("第七天了。"), next = await Ask("再说一句。");
            Ok(said.Contains(line) && !next.Contains(line), "正好第 7 天：实况里提一句，只新加一次", said + "\n" + next);
            string seven = await Tick();
            Ok(seven == "milestone:days:7｜到了一个里程碑" && Journal().EndsWith("里程碑 · 认识 7 天"), "…弹一张卡，记进事件簿", seven + "；" + Journal());
            Ok(Heart() > heart + 5 && Notes() == "你们到了一个里程碑：认识 7 天", "…给一点心气，她要写张小纸条留作纪念", $"{heart} → {Heart()}；{Notes()}");

            // 存不进去：状态文件被别的程序占着
            string november = Path.Combine((string)Get(Get(kernel, "Layout"), "JournalDir"), "2026-11.jsonl");
            File.WriteAllText(november, "{\"at\":\"2026-11-02T10:00:00\",\"kind\":null,\"text\":\"虚构\"}\n");   // 种类是空的一行：跳过，不卡住
            mod.GetType().GetProperty("SongMinutes", Any).SetValue(mod, (Func<double>)(() => 3000));
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) Ok(await Tick() == "" && !Journal().Contains("一起听歌 50 小时"), "到了一枚、状态存不进去：先不记也不弹", Journal());
            string fifty = await Tick();
            Ok(fifty == "milestone:songs:50｜到了一个里程碑" && Journal().Split("一起听歌 50 小时").Length == 2, "…存得上了再弹，事件簿里只有一条", fifty + "；" + Journal());

            // 事件簿写不进去：先不弹，写得进了再来
            mod.GetType().GetProperty("SongMinutes", Any).SetValue(mod, (Func<double>)(() => 6000));
            string book = Path.Combine((string)Get(Get(kernel, "Layout"), "JournalDir"), "2026-12.jsonl");
            using (new FileStream(book, FileMode.Open, FileAccess.Read, FileShare.Read)) Ok(await Tick() == "", "事件簿写不进去：先不弹", null);
            using (new FileStream(november, FileMode.Open, FileAccess.Read, FileShare.None)) Ok(await Tick() == "" && !Journal().Contains("一起听歌 100 小时"), "有一个月的事件簿读不到：说不准以前记没记过，先不记也不弹", Journal());
            string hundred = await Tick();
            Ok(hundred == "milestone:songs:100｜到了一个里程碑" && Journal().Split("一起听歌 100 小时").Length == 2, "…写得进了再报", hundred + "；" + Journal());

            // 状态文件从更早的备份恢复：事件簿里记过的不再弹
            Quests(false);
            string notes = Notes(); double had = Heart();
            Ok(notes.Split("一起听歌 50 小时").Length == 2 && notes.Split("一起听歌 100 小时").Length == 2, "中间存不进去、写不进去过：纸条还是一枚一张", notes);
            Forget();
            Ok(await Tick() == "" && Journal().Split("一起听歌 100 小时").Length == 2 && Notes() == notes && Heart() <= had, "状态是更早的备份：记过的不再报一遍，奖励也不再给", Journal() + "；" + Notes());
            // 日期往回调过又调回来：第 7 天那枚收回去、又数出来，卡不再弹
            string sum = Journal();
            _skew = TimeSpan.Zero; string rolled = await Tick() + ((System.Collections.IList)Get(Get(GetField(module, "_state"), "Value"), "Reached")).Count;
            _skew = TimeSpan.FromDays(1); string forth = await Tick();
            Ok(rolled == "3" && forth == "" && Journal() == sum, "日期往回调过又调回来：收回、再数出来，不弹第二张", $"{rolled}；{forth}；{Journal()}");
            string rows = await (Task<string>)Call(Get(kernel, "Console"), "RunAsync", "里程碑");
            Ok(rows.Contains("✓ 认识 7 天：2026-12-23 达成") && rows.Contains("○ 认识 30 天：将在 2027-01-15 达成，还有 23 天"), "调试命令「里程碑」列得出来", rows);

            // 陪伴多少小时：从 Steam 的记录里看
            async Task<string> Row() => ((string)await (Task<string>)Call(Get(kernel, "Console"), "RunAsync", "里程碑")).Split('\n').FirstOrDefault(l => l.Contains("陪伴"));
            void Played(int minutes, int stamp)
            {
                File.WriteAllText(SteamConfig, $"\"UserLocalConfigStore\"\n{{ \"Software\" {{ \"Valve\" {{ \"Steam\" {{ \"apps\" {{ \"1920960\" {{ \"Playtime\" \"{minutes}\" }} }} }} }} }} }}");
                File.SetLastWriteTime(SteamConfig, Fixed.AddMinutes(stamp));
            }
            Ok(await Row() == null, "还没读到多久：不列", await Row());
            Played(5400, 1);
            Ok(await Tick() == "" && await Row() == "○ 陪伴 100 小时：还差 10 小时", "读到 90 小时：列着", await Row());
            Played(6060, 2);
            using (new FileStream(SteamConfig, FileMode.Open, FileAccess.Read, FileShare.None)) Ok(await Tick() == "" && await Row() == "○ 陪伴 100 小时：还差 10 小时", "Steam 正写着：照上次的", await Row());
            string company = await Tick();
            Ok(company == "milestone:company:100｜到了一个里程碑" && Journal().EndsWith("里程碑 · 陪伴 100 小时"), "到了 100 小时：弹一张卡", company);

            Shop(mod, Ok);
            await Topics(mod, Ok);

            // 知识库：文件放进文件夹，他说到了才跟着这一轮发出去
            string shelf = Directory.CreateDirectory(Path.Combine((string)Get(Get(kernel, "Layout"), "PersonaDir"), "knowledge")).FullName;
            File.WriteAllText(Path.Combine(shelf, "虚构的店.md"), "# 猫尾巴咖啡馆几点开门\n虚构的猫尾巴咖啡馆早上十点开门，周二休息，招牌是焦糖布丁。\n\n# 停车\n门口能停三辆车。");
            Call(((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "KnowledgeModule"), "RescanIfChanged");
            string asked = await Ask("猫尾巴咖啡馆周二开门吗"), idle = await Ask("今天好累啊，什么都不想干");
            Ok(asked.Contains("知识库里按") && asked.Contains("「猫尾巴咖啡馆几点开门」虚构的猫尾巴咖啡馆早上十点开门，周二休息") && !asked.Contains("三辆车"), "知识库：说到了就翻出那一段发出去，别的段不带", asked);
            Ok(!idle.Contains("知识库里按") && !idle.Contains("猫尾巴"), "…闲聊不带", idle);

            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is string shots && shots.Length > 0)
                await await Ui(() => (Task)T("LolisChat.Plugin.MainPanel").GetMethod("RenderSamples", Any).Invoke(null, new object[] { mod, Path.GetFullPath(shots) }));
        }
        string log = ReadShared((string)T("LolisChat.Plugin.LolisChatPlugin").GetMethod("DataFile", Any).Invoke(null, new object[] { "log.txt" }));
        Ok(!log.Contains("里程碑出错"), "日志里没有报错");
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("里程碑有不对的");
    }
}

namespace VPet_Simulator.Windows
{
    /// <summary>假的 VPet 商店：补丁按全名找它。</summary>
    public class winBetterBuy
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public int PurchaseItem(Food item, int buyTimes, bool useImmediately) => buyTimes;
    }
}
