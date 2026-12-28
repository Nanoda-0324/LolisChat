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
    /// 聊天里的表情图：隔几句给她几张挑（写进那一轮的实况），她写了 [发图：名字]，图就跟在聊天页里那句话的后面；桌面的气泡里不摆，所以他没看着聊天页时也不主动给。
    /// 图是 VPet 照片图库里他解锁了的，只读；哪张什么意思在 mod\lolischat\chatpics.json。规矩在 <see cref="ChatPics"/>。
    /// </summary>
    internal sealed class ChatPicModule : ILolisModule
    {
        private const string TableFile = "chatpics.json";
        /// <summary>摆多大，长的那边算。</summary>
        public const double Size = 110;
        /// <summary>解成多宽：屏幕放大两倍也清楚。</summary>
        private const int Pixels = 220;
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
            if (!Cfg.ChatPics) return Say(null);
            try
            {
                bool asked = ChatPics.Asked(sent ? HisPic.Words(his) : his);
                var mood = Mood();
                if (mood == PicMood.Asleep && his == null) return null;   // 睡着时自己嘟囔的梦话
                var (recent, gap) = ChatPics.Sent(_host.History.Messages);
                bool seen = MainPanel.ChatInView;
                if (!asked && !sent && (!seen || gap < Cfg.ChatPicGap || _rng.NextDouble() * 100 >= Cfg.ChatPicChance)) return null;
                var pics = ChatPics.Choose(Usable(), his, mood, _host.Now, recent, _rng, asked);
                return Say(pics.Count > 0 ? ChatPics.Line(pics, asked) + (seen ? "" : ChatPics.Elsewhere) : asked ? ChatPics.None : null);
            }
            catch (Exception ex) { Log.Write("表情图：这一轮没给 " + ex.Message); return Say(null); }
        }

        private PicMood Mood()
        {
            if (_host.Kernel?.World.Current.Activity == PetActivity.Sleeping) return PicMood.Asleep;
            if (_host.Morale is not { } m || !_host.ProactiveConfig.Morale.Enabled) return PicMood.Fine;
            return m.IsHurt ? PicMood.Hurt : m.Value < MoraleBand.NormalFrom ? PicMood.Low : PicMood.Fine;
        }

        // ---------------- 图库 ----------------

        /// <summary>说明表读成了没有。</summary>
        public bool Ready => Table() != null;

        /// <summary>说明表读不成就一张都没有：光看图库的标签，会把表里写着「不要用」的也发出去。</summary>
        private List<ChatPic> Usable() => Usable(Open());
        private List<ChatPic> Usable(List<(OpenPhoto photo, string pack, string entry)> open) => Table() is { } table ? ChatPics.Usable(table, open.Select(p => p.photo)) : new List<ChatPic>();

        /// <summary>输入栏的表情里摆哪些：和她能发的是同一套，按心情排。</summary>
        public List<(ChatPic pic, ShelfPhoto photo)> Shelf()
        {
            var all = Open();
            var open = all.GroupBy(p => ChatPics.Key(p.photo.Photo), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            return Usable(all).Where(p => open.ContainsKey(p.Photo)).OrderBy(p => Array.IndexOf(ChatPics.Moods, p.Mood))
                .Select(p => (p, new ShelfPhoto(p.Name, p.Use, open[p.Photo].pack, open[p.Photo].entry, null, true))).ToList();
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
            try
            {
                var open = Open();
                if (Table() is { } table && ChatPics.Photo(table, Usable(open), name) is { } photo && open.FirstOrDefault(p => ChatPics.Key(p.photo.Photo).Equals(photo, StringComparison.OrdinalIgnoreCase)) is { pack: not null } found
                    && PhotoThumbs.One(found.pack, found.entry, Pixels) is { } image) return image;
                Log.Write("表情图：「" + name + "」现在拿不到");
            }
            catch (Exception ex) { Log.Write("表情图：「" + name + "」没解出来 " + ex.Message); }
            return null;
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
            if (Table(again: true) is not { } all) return "说明表没读成，先不发，原因在日志里";
            lock (_sync) _decoded.Clear();
            var open = Usable();
            var table = all.Pics.Where(p => !p.Skip).ToList();
            int locked = table.Count(r => open.All(p => p.Name != r.Name));
            return $"能发 {open.Count} 张，表里还有 {locked} 张没解锁；每句 {Cfg.ChatPicChance:0}% 的机会给她挑，发过一张至少隔 {Cfg.ChatPicGap} 句{(Cfg.ChatPics ? "" : "（设置里关着）")}\n"
                + string.Join("\n", open.GroupBy(p => p.Mood).Select(g => g.Key + "：" + string.Join("、", g.Select(p => p.Name))));
        }

        public void Dispose() { }
    }
}
