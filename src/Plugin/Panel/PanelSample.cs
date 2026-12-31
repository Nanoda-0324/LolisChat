using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 截图用的样例：全是编的一个周六（她学画画、读书、跳绳，出了两个委托，跟着歌应援，晚上写了日记），不读他的任何数据。
    /// 主面板的三栏收到它就只画它：不订事件、不读聊天历史和事件簿。调试命令「渲染 样例」用它出 docs/images 里的图，
    /// 谁改了界面都能重新出一套，不用担心带出自己的聊天和记忆。
    /// </summary>
    internal sealed class PanelSample
    {
        public DateTime Day { get; private set; }
        public List<JournalEntry> Journal { get; } = new List<JournalEntry>();
        public string Diary { get; private set; }
        public int Chats { get; private set; }
        public List<ChatLine> Chat { get; } = new List<ChatLine>();
        public string Status { get; private set; }
        public double Morale { get; private set; }
        public string MoraleLevel { get; private set; }
        public IReadOnlyList<TodayRow> Quests { get; private set; }
        public TodayRow Wish { get; private set; }
        /// <summary>话框穿哪一身（样子的 Id）；null = 原来的。</summary>
        public string ChatLook { get; set; }
        public string PaintingsDir { get; private set; }
        public string NotesDir { get; private set; }
        public List<ShelfPhoto> Photos { get; } = new List<ShelfPhoto>();
        public List<SongEntry> Songs { get; } = new List<SongEntry>();
        public (Skill paint, Skill research) Skills { get; private set; }
        public HashSet<string> Hearts { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public QuestBook Book { get; private set; }
        public IReadOnlyList<Milestone> Milestones { get; private set; }
        public GrowthView Growth { get; private set; }
        /// <summary>装扮：攒了 12 枚，换上了奶油色的气泡。</summary>
        public IReadOnlyList<LookRow> Looks { get; } = Features.Bond.Looks.BySticker.Select(l => new LookRow(l, l.At <= 12, l.Id == "cream", Math.Max(0, l.At - 12))).ToList();
        /// <summary>小铺：86 颗，今天做了两个委托；平时能换的都在架上，还有没到的节日。</summary>
        public ShopFace Shop => new ShopFace(86, 14, "今日委托 10、小委托 4",
            Features.Bond.Looks.All.Where(l => l.At == 0 && l.Days.Length == 0 && l.Pack.Length == 0).Select(l => new ShopRow(l, l.Price > 86 ? BuyResult.Short : BuyResult.Ok, Math.Max(0, l.Price - 86), false)).ToList(), true, Looks,
            LookGuide.Rows(Features.Bond.Looks.All.Where(l => l.Pack.Length == 0 && l.Days.Length == 0), Looks.Where(r => r.Unlocked).Select(r => r.Look.Id).ToList(), Array.Empty<StarBuy>(), 12, Now, (_, _) => null, _ => null));
        public (LookItem look, int left)? NextLook => Looks.Where(r => !r.Unlocked).Select(r => ((LookItem, int)?)(r.Look, r.Left)).FirstOrDefault();
        /// <summary>存着的两套日程、哪天用哪套、今天走到哪；能选的几样活。</summary>
        public TimetableState Timetable { get; private set; }
        public List<ActOption> Activities { get; private set; }
        /// <summary>截图里的「现在」。</summary>
        public DateTime Now => Day.AddHours(22);
        /// <summary>认识的第一天。</summary>
        public DateTime FirstDay => Day.AddDays(-40);

        /// <summary>平日一套、周末一套，排满一个月；样例那天走到晚上十点。</summary>
        private static TimetableState Plans(DateTime day)
        {
            static TimetableItem Do(string at, string what) => new TimetableItem { At = at, Do = what };
            static TimetableItem Say(string at, string what) => new TimetableItem { At = at, Say = what };
            var t = new TimetableState
            {
                Moved = true,
                Plans =
                {
                    new TimetablePlan { Id = 1, Name = "工作日", Color = 0, Items = { Do("09:30", "学书法"), Say("12:30", "该吃午饭了，别又拖到两点"), Do("15:00", Hobbies.Paint), Do("20:00", Hobbies.Study) } },
                    new TimetablePlan { Id = 2, Name = "周末", Color = 1, Items = { Do("10:30", "跳绳"), Do("15:00", Hobbies.Paint) } },
                },
            };
            t.Days.AddRange(TimetableBook.Span("month-work", day).Select(d => new TimetableDay { Date = Features.Life.Timetable.DateKey(d), Plan = 1 }));
            t.Days.AddRange(TimetableBook.Span("month-rest", day).Select(d => new TimetableDay { Date = Features.Life.Timetable.DateKey(d), Plan = 2 }));
            var today = t.Days.First(d => d.Date == Features.Life.Timetable.DateKey(day));
            today.Extra.Add(Say("21:30", "把明天要带的东西收好"));
            foreach (var x in Features.Life.Timetable.Of(t, day))
                Features.Life.Timetable.Mark(t, x, x.Item.Do == Hobbies.Study ? RowState.Missed : RowState.Done, x.Item.Do == Hobbies.Study ? "她在忙「写代码」" : null, day);
            return t;
        }

        /// <summary>某一天的心气区间：样例那天按上面的心气来，前面的几周编成慢慢起伏的样子，空几天没开 VPet。</summary>
        public MoraleRange RangeOf(DateTime day)
        {
            int ago = (Day - day).Days;
            if (ago < 0 || ago is 6 or 13 or 14 || ago > 26) return null;
            double mid = ago == 0 ? Morale - 3 : 62 + 9 * Math.Sin(ago * 0.7) - ago * 0.3;
            return new MoraleRange { Min = mid - 11 - ago % 4, Typical = mid, Max = mid + 9 + ago % 3, Minutes = 460 };
        }

        /// <summary>搭一份样例；画和笔记写进 dir 下的两个文件夹（要在界面线程上调：画是现画的）。</summary>
        public static PanelSample Create(string dir)
        {
            var s = new PanelSample { Day = DayOf(DateTime.Now).AddDays(-1) };
            DateTime T(int h, int m) => s.Day.AddHours(h).AddMinutes(m);

            void J(int h, int m, string kind, string text, params (string k, string v)[] data) =>
                s.Journal.Add(new JournalEntry { At = T(h, m), Kind = kind, Text = text, Data = data.Length == 0 ? null : data.ToDictionary(d => d.k, d => d.v) });
            J(9, 12, JournalKinds.MoraleBand, "心气 · 平常");
            J(9, 40, "note.life", "开始学习 · 学画画");
            J(10, 31, "note.paint", "画作完成 · 窗台上的晚霞", ("image", ""));
            J(10, 35, JournalKinds.HerInitiative, "画好啦！今天的晚霞颜色调了好久，主人快看一眼喵");
            J(11, 2, "note.up", "摸摸头 · 心气 +2");
            J(11, 20, "note.up", "委托完成 · 陪她听两首歌");
            J(12, 48, JournalKinds.Monologue, "午饭吃什么好呢……要不偷偷点个甜的。");
            J(14, 5, "note.life", "开始玩耍 · 跳绳");
            J(14, 15, "note.life", "完成 · 跳绳");
            J(14, 40, "note.life", "读书 · 《小王子》第 3 页");
            J(15, 30, JournalKinds.Music, "跟着音乐应援 · 12 分钟", ("minutes", "12"));
            J(16, 10, "note.ok", "研究笔记 · 为什么猫喜欢纸箱");
            J(17, 2, JournalKinds.MoraleBand, "心气 · 有点开心（被夸了）");
            J(18, 45, JournalKinds.HerInitiative, "傍晚啦，今天坐了好久，起来走两步吧？人家陪你数步数。");
            J(19, 30, "note.down", "委托过期 · 喝杯水");
            J(21, 10, JournalKinds.Monologue, "今天画的晚霞，明天还想再画一张。");
            J(22, 40, "note.life", "完成 · 学画画");
            s.Chats = 9;
            s.Diary = "今天画了窗台上的晚霞，调颜色调了一上午。主人中午陪人家听了两首歌，下午还摸了摸头。他说想去海边，那下次就画海吧。";

            void Say(int h, int m, bool user, string text, bool proactive = false, bool mutter = false) =>
                s.Chat.Add(new ChatLine { At = T(h, m), IsUser = user, Text = text, IsProactive = proactive, IsMonologue = mutter });
            void Note(int h, int m, string kind, string text) => s.Chat.Add(new ChatLine { At = T(h, m), IsNote = true, Kind = kind, Text = text });
            Say(10, 35, false, "画好啦！今天的晚霞颜色调了好久，主人快看一眼喵", proactive: true);
            Say(10, 37, true, "好看，橘色和紫色接得很自然");
            Say(10, 37, false, "嘿嘿，那是人家试了三遍才调出来的。");
            Note(11, 2, "up", "摸摸头 · 心气 +2");
            Say(11, 5, true, "中午想吃什么？");
            Say(11, 5, false, "甜的！草莓蛋糕喵……不对，先吃饭再吃蛋糕。");
            Note(11, 20, "up", "委托完成 · 陪她听两首歌");
            Say(12, 48, false, "午饭吃什么好呢……要不偷偷点个甜的。", mutter: true);
            Say(18, 45, false, "傍晚啦，今天坐了好久，起来走两步吧？人家陪你数步数。", proactive: true);
            Say(18, 50, true, "好，走一圈回来");
            Say(18, 50, false, "那人家在这儿等你，回来要汇报走了几步。");
            s.Chat.Add(new ChatLine { At = T(19, 5), IsLetter = true, Text = "今天那两首歌，我后来又哼了一下午。\n晚霞的颜色也是边哼边调的，所以橘色多了一点。\n——" + Who.Name });
            s.Status = "开口欲 24（每分钟 0.8%）· 心气 72 有点开心 · 心情 88% · 他在";
            s.Morale = double.TryParse(Environment.GetEnvironmentVariable("LOLIS_SAMPLE_MORALE"), out double set) ? set : 72;
            s.MoraleLevel = "有点开心";
            // 晚上 18:40 点开「今日委托」：今日委托做到一半，小委托一件还能做、一件完成、一件没赶上
            Quest Ask(QuestKind kind, int h, int m, int target, double progress, int minutes, string param = null, bool daily = false, int? done = null) => new Quest
            {
                Kind = kind, Daily = daily, Target = target, Progress = progress, Param = param, Announced = true, IssuedAt = T(h, m),
                Deadline = daily ? QuestGen.DayEnd(T(h, m)) : T(h, m + minutes), DoneAt = done is int after ? T(h, m + after) : null, Expired = done == null && !daily && h < 18,
            };
            var book = new QuestBook(null);
            foreach (var q in new[] { Ask(QuestKind.Music, 10, 20, 20, 8, 0, daily: true), Ask(QuestKind.Pat, 11, 0, 3, 3, 10, done: 2), Ask(QuestKind.Water, 15, 10, 1, 0, 20), Ask(QuestKind.Chat, 18, 25, 3, 1, 30) }) book.Issue(q);
            var cfg = new QuestConfig();
            s.Quests = TodayBoard.Quests(book.Today(T(18, 40)), 5, T(18, 40), cfg, null);
            s.Wish = TodayBoard.Wish(new Wishlist.State { Name = "草莓蛋糕", Type = "Snack", Price = 128, Since = T(9, 0) }, T(18, 40), 560, 0.35, 15, 12, cfg.Shop);

            s.PaintingsDir = Path.Combine(dir, "萝莉斯的画");
            s.NotesDir = Path.Combine(dir, "萝莉斯的笔记");
            Directory.CreateDirectory(s.PaintingsDir);
            Directory.CreateDirectory(s.NotesDir);
            var paintings = new (string title, int daysAgo, Action<DrawingContext> draw)[]
            {
                ("窗台上的晚霞", 1, Sunset), ("夜里的星星", 4, Night), ("雨后的街灯", 9, Rain), ("一杯热可可", 17, Cocoa),
            };
            foreach (var (title, ago, draw) in paintings)
            {
                var at = T(10, 31).AddDays(-ago + 1);
                string file = Path.Combine(s.PaintingsDir, $"{(ago == 17 ? Hobbies.Doodle : "画")}_{at:yyyyMMdd_HHmm}.png");   // 最早那张是随手涂的
                SavePainting(file, draw);
                File.WriteAllText(Path.ChangeExtension(file, ".txt"), title, new UTF8Encoding(false));
                if (ago == 1) { s.Hearts.Add(file); s.Journal.First(e => e.Kind == "note.paint").Data["image"] = file; }
            }
            // VPet 照片图库：现做一个相册包，几张分在三天解锁
            string pack = Path.Combine(dir, "样例相册.zlps");
            using (var zip = new System.IO.Compression.ZipArchive(File.Create(pack), System.IO.Compression.ZipArchiveMode.Create))
                foreach (var (title, _, draw) in paintings)
                    using (var to = zip.CreateEntry(title + ".png").Open()) { var ms = new MemoryStream(); SavePainting(ms, draw); ms.WriteTo(to); }
            foreach (var (n, ago) in new[] { (5, 0), (9, 6), (3, 15) })
                for (int i = 0; i < n; i++)
                    s.Photos.Add(new ShelfPhoto($"样例照片 {s.Photos.Count + 1}", "", pack, paintings[(s.Photos.Count * 3 + ago) % 4].title + ".png", T(9 + i, 5).AddDays(-ago), false));
            File.WriteAllText(Path.Combine(s.NotesDir, $"{T(16, 10):yyyyMMdd_HHmm}_为什么猫喜欢纸箱.md"),
                "# 为什么猫喜欢纸箱\n\n查了一下午：纸箱四面挡着，猫待在里面觉得安全；纸板保温，比地板暖和。\n人家觉得还有一条：纸箱是自己挑的地方，不是主人给的窝。\n", new UTF8Encoding(false));
            // 游记（她的日记里「他说想去海边」——三天前她自己先去了一趟）
            string travelDir = Path.Combine(s.NotesDir, "游记");
            Directory.CreateDirectory(travelDir);
            var trip = new TravelTrip { Destination = "海边", End = T(16, 40).AddDays(-3), Minutes = 95 };
            File.WriteAllText(Path.Combine(travelDir, TravelNote.FileName(trip, "海边的风")),
                TravelNote.Markdown(trip, "海边的风", "海风比想象中大，帽子差点被吹跑。沙子是暖的，踩上去软软的。\n捡了一块圆圆的白石头，想带回来给你看。下次……要不要一起去？"), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(s.NotesDir, $"{Hobbies.Jot}_{T(15, 0).AddDays(-6):yyyyMMdd_HHmm}_彩虹为什么是弯的.md"),
                "# 彩虹为什么是弯的\n\n阳光进了雨滴要拐两次弯，每种颜色拐的角度差不多都是 42 度左右，所以看起来是一圈。\n", new UTF8Encoding(false));

            s.Songs.Add(new SongEntry { Title = "晴天", FirstAt = T(15, 30).AddDays(-8), LastAt = T(15, 30), Minutes = 46, Times = 6 });
            s.Songs.Add(new SongEntry { Title = "小幸运", FirstAt = T(21, 0).AddDays(-5), LastAt = T(21, 0).AddDays(-1), Minutes = 19, Times = 3 });
            s.Songs.Add(new SongEntry { Title = "夜空中最亮的星", FirstAt = T(20, 0).AddDays(-12), LastAt = T(20, 0).AddDays(-3), Minutes = 12, Times = 2 });
            s.Activities = new List<ActOption>
            {
                new ActOption { Kind = ActKind.Play, Name = Hobbies.Paint, Minutes = 30 }, new ActOption { Kind = ActKind.Play, Name = Hobbies.Study, Minutes = 25 },
                new ActOption { Kind = ActKind.Study, Name = "学书法", Minutes = 60 }, new ActOption { Kind = ActKind.Play, Name = "跳绳", Minutes = 30 },
            };
            s.Timetable = Plans(s.Day);
            s.Skills = (Proficiency.Of("画画", 4, 1, Proficiency.PaintLevels), Proficiency.Of("研究", 2, 0, Proficiency.ResearchLevels));
            s.Book = QuestBookParts.Demo();
            // 认识 41 天、听了十来个小时
            var counts = new MilestoneCounts { FirstDay = s.FirstDay, SongMinutes = 13 * 60, Paintings = 4, Research = 2, Replies = 5 };
            s.Milestones = Features.Bond.Milestones.Rows(Features.Bond.Milestones.Check(new MilestoneState(), counts, s.Day).state, counts, s.Day);
            // 四十天里常做的几样活
            IEnumerable<PracticeRound> Rounds(string name, int perDay, int every, int from) =>
                Enumerable.Range(0, 41 - from).Where(d => d % every == 0).SelectMany(d => Enumerable.Repeat(new PracticeRound(s.FirstDay.AddDays(from + d), name, name), perDay));
            var done = Practices.From(Rounds("写代码", 3, 1, 4).Concat(Rounds("学书法", 2, 2, 0)).Concat(Rounds("烧烤", 2, 3, 6)).Concat(Rounds("跳绳", 1, 5, 9)), s.Day);
            s.Growth = new GrowthView(done, Array.Empty<string>(), Features.Life.Growth.Steps(done), false)
            {
                Seen = new[] { "弄明白了 2 个问题", "和你一起听过 3 首歌" },
                Words = new[] { new Features.Bond.SharedWord { Say = "猫饼侦探", Mean = "帮你找文件时起的外号", Days = { s.Day.AddDays(-20), s.Day.AddDays(-3) } } },
            };
            return s;
        }

        private static DateTime DayOf(DateTime t) => LolisChat.Features.Expression.DayTimeline.DayOf(t);

        // ---------------- 四张「她的画」：几笔淡彩，现画的 ----------------

        private const int W = 640, H = 480;

        private static void SavePainting(string file, Action<DrawingContext> draw)
        {
            using var fs = File.Create(file);
            SavePainting(fs, draw);
        }

        private static void SavePainting(Stream to, Action<DrawingContext> draw)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) draw(dc);
            var bmp = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            enc.Save(to);
        }

        private static Brush V(params string[] colors)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            for (int i = 0; i < colors.Length; i++) g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]), i / (double)Math.Max(1, colors.Length - 1)));
            return g;
        }

        private static Brush C(string color, byte alpha = 255)
        {
            var c = (Color)ColorConverter.ConvertFromString(color);
            c.A = alpha;
            return new SolidColorBrush(c);
        }

        private static void Sunset(DrawingContext dc)
        {
            dc.DrawRectangle(V("#F6C9A8", "#F2A7B5", "#B9A6D8"), null, new Rect(0, 0, W, H));
            dc.DrawEllipse(C("#FFE3B0", 230), null, new Point(420, 250), 70, 70);
            dc.DrawRectangle(C("#8E7FA8", 200), null, new Rect(0, 330, W, H - 330));
            dc.DrawRectangle(C("#F7EDE4"), null, new Rect(0, 400, W, 80));
            dc.DrawRectangle(C("#D9C2B0"), null, new Rect(0, 400, W, 8));
        }

        private static void Night(DrawingContext dc)
        {
            dc.DrawRectangle(V("#2E3557", "#5A4E7C", "#8E7AA6"), null, new Rect(0, 0, W, H));
            var rng = new Random(7);
            for (int i = 0; i < 60; i++) dc.DrawEllipse(C("#FFF8E6", (byte)rng.Next(120, 255)), null, new Point(rng.Next(W), rng.Next(H - 140)), 1.6, 1.6);
            dc.DrawEllipse(C("#FFF3C8"), null, new Point(150, 110), 42, 42);
            dc.DrawEllipse(V("#2E3557", "#3A3E64"), null, new Point(170, 98), 40, 40);
            dc.DrawRectangle(C("#3B3456"), null, new Rect(0, 380, W, 100));
        }

        private static void Rain(DrawingContext dc)
        {
            dc.DrawRectangle(V("#A9B8C9", "#C7CFDA", "#E3E1E6"), null, new Rect(0, 0, W, H));
            dc.DrawEllipse(new RadialGradientBrush((Color)ColorConverter.ConvertFromString("#FFE6A8"), Colors.Transparent), null, new Point(320, 150), 120, 120);
            dc.DrawRectangle(C("#5E6676"), null, new Rect(314, 150, 12, 280));
            dc.DrawEllipse(C("#FFF1C4"), null, new Point(320, 150), 18, 18);
            var pen = new Pen(C("#FFFFFF", 110), 1.4);
            var rng = new Random(3);
            for (int i = 0; i < 70; i++) { double x = rng.Next(W), y = rng.Next(H); dc.DrawLine(pen, new Point(x, y), new Point(x - 6, y + 22)); }
            dc.DrawRectangle(C("#9AA3B2", 160), null, new Rect(0, 430, W, 50));
        }

        private static void Cocoa(DrawingContext dc)
        {
            dc.DrawRectangle(V("#FBF1E4", "#F3E0CC"), null, new Rect(0, 0, W, H));
            dc.DrawEllipse(C("#E9D3BC"), null, new Point(320, 380), 170, 30);
            dc.DrawRoundedRectangle(C("#C98B6B"), null, new Rect(240, 220, 160, 150), 24, 24);
            dc.DrawEllipse(null, new Pen(C("#C98B6B"), 16), new Point(410, 290), 34, 40);
            dc.DrawEllipse(C("#8C5A44"), null, new Point(320, 226), 78, 14);
            var steam = new Pen(C("#FFFFFF", 170), 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            foreach (double x in new[] { 290.0, 320, 350 })
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(x, 200), false, false);
                    c.BezierTo(new Point(x - 14, 180), new Point(x + 14, 160), new Point(x, 140), true, true);
                }
                dc.DrawGeometry(null, steam, g);
            }
        }
    }
}
