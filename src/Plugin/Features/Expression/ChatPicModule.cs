#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 聊天里的表情图：隔几句给她几张挑（写进那一轮的实况），她写了 [发图：名字]，图就跟在聊天页里那句话的后面。
    /// 他没看着聊天页时：开了桌面表情就摆在她头边（<see cref="DeskPicModule"/>），没开就不主动给。
    /// 图是 VPet 照片图库里他解锁了的，加上他自己放进工作区「表情」文件夹的（<see cref="MyPics"/>），都只读；图库里哪张什么意思在 mod\lolischat\chatpics.json。规矩在 <see cref="ChatPics"/>。
    /// </summary>
    internal sealed class ChatPicModule : ILolisModule
    {
        private const string TableFile = "chatpics.json";
        /// <summary>摆多大，长的那边算。</summary>
        public const double Size = 110;
        /// <summary>解成多宽：屏幕放大两倍也清楚。桌面上那张能摆得更大些。</summary>
        private const int Pixels = 220, DeskPixels = 360;
        private const int KeepDecoded = 40;
        /// <summary>没拿到的过这么久再试（可能是相册包正在更新）。</summary>
        private const long RetryMs = 5 * 60_000, TableRetryMs = 5_000;

        private readonly object _sync = new object();
        private readonly Random _rng = new Random();
        private readonly Dictionary<string, (Task<BitmapSource?> image, long at)> _decoded = new Dictionary<string, (Task<BitmapSource?>, long)>();
        private LolisChatPlugin _host = null!;
        private ChatPicTable? _table;
        private long _tableAt = -TableRetryMs;   // 上回去读是什么时候
        private StateFile<PicFaves>? _faves;

        public string Name => "表情图";

        private BubbleConfig Cfg => _host.Settings.Bubble.Value;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            if (host.Kernel is { } k) _faves = new StateFile<PicFaves>(k.Layout.State("picfaves.json"), JsonOptions.Data, m => Log.Write("表情收藏：" + m), PicFaves.Fix, keepBackup: true);
            host.Pics = this;
            host.Agent.Pics = true;
            host.State.AddReply(Offer);
            host.Kernel?.Console.Register("表情图", "表情图：重读一遍说明表，列出现在能发哪几张、还锁着多少", Command);
        }

        /// <summary>这一轮要不要给她几张挑；不给是 null。his：他这几句，她自己开口的回合是 null。</summary>
        private string? Offer(string? his)
        {
            bool sent = HisPic.In(his);   // 他先发了一张：多半想跟她斗图，每次都给她几张挑
            string? Say(string? line) => !sent ? line : line == null ? ChatPics.HeSent : ChatPics.HeSent + "。" + line;
            bool seen = MainPanel.ChatInView, desk = !seen && Cfg.DeskPics && _host.DeskPics != null && (his != null || _host.Kernel?.World.Current.CanSee != false);
            if (!Cfg.ChatPics && !desk) return Say(null);
            try
            {
                var mood = Mood();
                if (mood == PicMood.Asleep && his == null) return null;   // 睡着时自己嘟囔的梦话
                var (recent, gap) = ChatPics.Sent(_host.History.Messages);
                var cue = PicCues.Read(sent ? HisPic.Words(his) : his, just: sent || gap == 0 || _host.DeskPics?.Just == true, said => HeardCues.Of(said).Name);
                bool asked = cue.Asked;
                if (!asked && !sent && (!(seen || desk) || gap < Cfg.ChatPicGap || Cfg.ChatPicChance <= 0)) return null;
                var usable = Usable();
                bool fits = ChatPics.Fits(usable, his, cue);
                if (!asked && !sent && _rng.NextDouble() * 100 >= (his == null ? Cfg.ChatPicChance : PicCues.Chance(Cfg.ChatPicChance, fits))) return null;   // 她自己开口的没有话可对，照设的来
                var pics = ChatPics.Choose(usable, his, mood, _host.Now, recent, _rng, cue);
                Log.Write($"表情图：给她 {pics.Count} 张挑（{(asked ? "他要的" : sent ? "他发来一张" : fits ? "对得上他的话" : "随手")}{(cue.Named.Count > 0 ? "，指名 " + string.Join(" ", cue.Named) : cue.Felt.Count > 0 ? "，配 " + string.Join(" ", cue.Felt) : "")}，她{mood}）");
                return Say(pics.Count > 0 ? ChatPics.Line(pics, asked) + (seen || desk ? "" : ChatPics.Elsewhere) : asked ? ChatPics.None : null);
            }
            catch (Exception ex) { Log.Write("表情图：这一轮没给 " + ex.Message); return Say(null); }
        }

        /// <summary>她现在怎么样：先看心气，心气还行再看 VPet 的状态。任意线程。</summary>
        public PicMood Mood() => ChatPics.Feel(Spirit(), _host.Kernel?.World.Current.Mode);

        private PicMood Spirit()
        {
            if (_host.Kernel?.World.Current.Activity == PetActivity.Sleeping) return PicMood.Asleep;
            if (_host.Morale is not { } m || !_host.ProactiveConfig.Morale.Enabled) return PicMood.Fine;
            return m.IsHurt ? PicMood.Hurt : m.Value < MoraleBand.NormalFrom ? PicMood.Low : PicMood.Fine;
        }

        // ---------------- 图库 ----------------

        /// <summary>说明表读成了没有。</summary>
        public bool Ready => Table() != null;

        /// <summary>现在能发的：图库里的，后面是他自己加的。任意线程。</summary>
        public List<ChatPic> Usable() => Usable(Open());

        /// <summary>说明表读不成，图库里的就一张都不用：光看图库的标签，会把表里写着「不要用」的也发出去。他自己加的不看那张表。</summary>
        private List<ChatPic> Usable(List<(OpenPhoto photo, string pack, string entry)> open)
        {
            var table = Table();
            var list = table != null ? ChatPics.Usable(table, open.Select(p => p.photo)) : new List<ChatPic>();
            list.AddRange(MyPics.Read(MyPics.Scan(MineDir), list.Select(p => p.Name).Concat(table?.Pics.Select(r => r.Name) ?? Array.Empty<string>())));
            return list;
        }

        /// <summary>他自己加图的文件夹。</summary>
        private static string MineDir => Path.Combine(LolisChatPlugin.WorkspaceDir(), MyPics.Folder);

        /// <summary>他自己加了几张。</summary>
        public static int MineCount => MyPics.Scan(MineDir).Count;

        /// <summary>打开那个文件夹；头一回先把几个心情的小文件夹建好。</summary>
        public static void OpenMine()
        {
            if (!Directory.Exists(MineDir)) foreach (string mood in MyPics.Starters) Directory.CreateDirectory(Path.Combine(MineDir, mood));
            SettingsBlocks.OpenFolder(MineDir);
        }

        /// <summary>输入栏的表情里摆哪些：和她能发的是同一套，他自己加的在前，再按心情排。</summary>
        public List<(ChatPic pic, ShelfPhoto photo)> Shelf()
        {
            var all = Open();
            var open = all.GroupBy(p => ChatPics.Key(p.photo.Photo), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            return Usable(all).Where(p => p.Mine || open.ContainsKey(p.Photo)).OrderByDescending(p => p.Mine).ThenBy(p => Array.IndexOf(ChatPics.Moods, p.Mood))
                .Select(p => (p, MyPics.FileOf(p.Photo) is { } mine ? new ShelfPhoto(p.Name, p.Use, Path.Combine(MineDir, mine), "", null, true) : new ShelfPhoto(p.Name, p.Use, open[p.Photo].pack, open[p.Photo].entry, null, true))).ToList();
        }

        /// <summary>这些里他收藏了的，最前的在前。</summary>
        public List<ChatPic> Faves(IEnumerable<ChatPic> pics) { lock (_sync) return _faves is { } f && f.TryReload() ? f.Value.Among(pics) : new List<ChatPic>(); }

        /// <summary>收藏一张（收藏过的挪到最前），或者不收藏了。没存上是 false。</summary>
        public bool Fave(ChatPic pic, bool on)
        {
            lock (_sync)
            {
                if (_faves is not { } f || !f.TryReload()) return false;
                if (on) f.Value.Front(pic); else f.Value.Drop(pic);
                return f.Save();
            }
        }

        private List<(OpenPhoto photo, string pack, string entry)> Open() => _host.MW.Dispatcher.Invoke(() => new PhotoAlbum(_host.MW).Open());

        private ChatPicTable? Table(bool again = false)
        {
            lock (_sync)
            {
                long now = Environment.TickCount64;
                if (!again && (_table != null || now - _tableAt < TableRetryMs)) return _table;   // 没读成的过一会儿再试
                (_tableAt, _table) = (now, null);
                try { return _table = ChatPicTable.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(LolisChatPlugin.PluginDir) ?? "", PackModule.Folder, TableFile))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Log.Write("表情图：说明表 " + TableFile + " 没读成，先不发：" + ex.Message); return null; }
            }
        }

        /// <summary>解这张图（后台）；图不在了、又锁上了是 null。同一张只解一回，太多了丢最早的。</summary>
        public Task<BitmapSource?> Load(string name)
        {
            lock (_sync)
            {
                long now = Environment.TickCount64;
                if (_decoded.TryGetValue(name, out var had) && !(had.image is { IsCompletedSuccessfully: true, Result: null } && now - had.at > RetryMs)) return had.image;
                if (_decoded.Count >= KeepDecoded) _decoded.Remove(_decoded.MinBy(d => d.Value.at).Key);
                var image = Task.Run(() => Decode(name));
                _decoded[name] = (image, now);
                return image;
            }
        }

        private BitmapSource? Decode(string name)
        {
            try { return Raw(name) is { } raw ? PhotoThumbs.Small(new MemoryStream(raw), Pixels) : null; }
            catch (Exception ex) { Log.Write("表情图：「" + name + "」没解出来 " + ex.Message); return null; }
        }

        /// <summary>桌面上摆的那张：大一些，GIF 会动。不留着，摆完就放。图不在了是 null。</summary>
        public Task<PicArt?> Art(string name) => Task.Run(() => Raw(name) is { } raw ? PicArt.Read(raw, DeskPixels) : null);

        /// <summary>这张图的原样数据；图不在了、又锁上了是 null。</summary>
        private byte[]? Raw(string name)
        {
            var open = Open();
            string? photo = ChatPics.Photo(Table() ?? new ChatPicTable(), Usable(open), name);
            var (pack, entry) = photo == null ? (null, "") : MyPics.FileOf(photo) is { } mine ? (Path.Combine(MineDir, mine), "")
                : open.Where(p => ChatPics.Key(p.photo.Photo).Equals(photo, StringComparison.OrdinalIgnoreCase)).Select(p => ((string?)p.pack, p.entry)).FirstOrDefault();
            var raw = pack == null ? null : PhotoThumbs.Bytes(pack, entry);
            if (raw == null) Log.Write("表情图：「" + name + "」现在拿不到");
            return raw;
        }

        /// <summary>摆在聊天记录里：先占好位置，解出来再贴上，免得滚到底以后又被顶下去。UI 线程。</summary>
        /// <param name="right">他发的：靠右摆。</param>
        public FrameworkElement Frame(string name, bool right = false)
        {
            var box = new Border { Width = Size, Height = Size, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            var image = Load(name);
            if (image.IsCompletedSuccessfully) Fill(box, image.Result, name);
            else image.ContinueWith(t => box.Dispatcher.InvokeAsync(() => Fill(box, t.Result, name)), TaskScheduler.Default);
            return box;
        }

        private static void Fill(Border box, BitmapSource? image, string name)
        {
            if (image != null) { var shown = Rounded(image, name); shown.HorizontalAlignment = box.HorizontalAlignment; box.Child = shown; return; }
            box.Width = box.Height = double.NaN;
            box.Child = SettingsTheme.Small("［表情图：" + name + "］");
        }

        /// <summary>圆角的一张，靠左上摆。UI 线程。</summary>
        private static FrameworkElement Rounded(BitmapSource image, string name)
        {
            double scale = Size / Math.Max(1, Math.Max(image.PixelWidth, image.PixelHeight));
            return new Border
            {
                Width = image.PixelWidth * scale, Height = image.PixelHeight * scale, CornerRadius = new CornerRadius(10), ToolTip = name,
                Background = new ImageBrush(image), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
        }

        // ---------------- 调试 ----------------

        private string Command(string[] _)
        {
            if (Table(again: true) is not { } all) return "说明表没读成，图库里的先不发，原因在日志里";
            lock (_sync) _decoded.Clear();
            var open = Usable();
            var table = all.Pics.Where(p => !p.Skip).ToList();
            int locked = table.Count(r => open.All(p => p.Name != r.Name));
            return $"能发 {open.Count} 张（自己加的 {open.Count(p => p.Mine)} 张），表里还有 {locked} 张没解锁；每句 {Cfg.ChatPicChance:0}% 的机会给她挑，发过一张至少隔 {Cfg.ChatPicGap} 句{(Cfg.ChatPics ? "" : "（设置里关着）")}\n"
                + string.Join("\n", open.GroupBy(p => p.Mood).Select(g => g.Key + "：" + string.Join("、", g.Select(p => p.Name))));
        }

        public void Dispose() { }
    }
}
