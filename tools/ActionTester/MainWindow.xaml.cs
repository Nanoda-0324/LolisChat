using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LolisChat.Core;
using Microsoft.Win32;

namespace LolisChat.ActionTester
{
    /// <summary>左边挑动作，右边看画面；勾着「让她也做一遍」时，选中哪个 VPet 里的她就做哪个。</summary>
    public partial class MainWindow : Window
    {
        private const string Everything = "全部", Noted = "记了问题的";

        private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Render);
        private readonly Dictionary<string, string> _notes = Notes.Load();
        private readonly List<ActionRow> _rows = new List<ActionRow>();
        private IReadOnlyList<Frame> _frames = Array.Empty<Frame>();
        private BitmapSource[] _images = Array.Empty<BitmapSource>();
        private int _at;
        private CancellationTokenSource _playing = new CancellationTokenSource(), _queue;
        private bool _filling;

        public MainWindow(string folder)
        {
            InitializeComponent();
            _timer.Tick += (_, _) => Step();
            SourceBox.SelectionChanged += (_, _) => FillList();
            List.SelectionChanged += (_, _) => { if (!_filling && _queue == null) _ = PlayAsync(List.SelectedItem as ActionRow); };
            AgainButton.Click += (_, _) => _ = PlayAsync(List.SelectedItem as ActionRow);
            PrevButton.Click += (_, _) => Pause(_at - 1);
            NextButton.Click += (_, _) => Pause(_at + 1);
            AllButton.Click += (_, _) => _ = PlayAllAsync();
            StopButton.Click += (_, _) => _queue?.Cancel();
            FolderButton.Click += (_, _) => PickFolder();
            DarkBox.Click += (_, _) => Stage.Background = new SolidColorBrush(DarkBox.IsChecked == true ? Color.FromRgb(0x2B, 0x31, 0x3C) : Color.FromRgb(0xF1, 0xF4, 0xF9));
            NoteBox.TextChanged += (_, _) => SaveNote();
            Loaded += async (_, _) =>
            {
                if (folder != null) { OpenFolder(folder); return; }
                StatusText.Text = "正在找动画……";
                string vpet = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VPetDir").Value;
                Fill(await Task.Run(() => Clips.Installed(vpet)), previewOnly: false);
                StatusText.Text = $"找到 {_rows.Count(r => r.CanAct)} 个动作。点一个看看；上下方向键可以挨个换。";
            };
        }

        /// <summary>动作表里登记的 + 动作包里有、没登记的（官方那几百个不列）。同名动画后装的动作包优先。</summary>
        private void Fill(IReadOnlyList<Clip> clips, bool previewOnly)
        {
            _rows.Clear();
            var byName = clips.OrderBy(c => c.Source == Clips.Official ? 1 : 0).ToLookup(c => c.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var action in MoodActions.All)
            {
                var clip = action.Graphs.SelectMany(g => byName[g]).FirstOrDefault();
                if (clip != null || !previewOnly) _rows.Add(new ActionRow { Action = action, Clip = clip, PreviewOnly = previewOnly });
            }
            var known = MoodActions.All.SelectMany(a => a.Graphs).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var packs = _rows.Where(r => r.Clip != null).Select(r => r.Source).ToHashSet();
            _rows.AddRange(clips.Where(c => c.Source != Clips.Official && (previewOnly || packs.Contains(c.Source)) && !known.Contains(c.Name))
                .Select(c => new ActionRow { Clip = c, PreviewOnly = previewOnly }));
            foreach (var row in _rows) row.Note = _notes.GetValueOrDefault(row.Title, "");

            var sources = _rows.GroupBy(r => r.Source).OrderBy(g => g.Key == Clips.Official ? 1 : 0).ThenByDescending(g => g.Count()).Select(g => g.Key);
            SourceBox.ItemsSource = sources.Append(Everything).Append(Noted).ToList();
            SourceBox.SelectedIndex = 0;
        }

        private void FillList()
        {
            if (SourceBox.SelectedItem is not string which) return;
            _filling = true;
            List.ItemsSource = _rows.Where(r => which == Everything || (which == Noted ? r.Note.Length > 0 : r.Source == which)).ToList();
            _filling = false;
        }

        private void PickFolder()
        {
            var dialog = new OpenFolderDialog { Title = "选动作包的文件夹（里面有 pet\\vup，或者直接放着动画文件夹）" };
            if (dialog.ShowDialog(this) == true) OpenFolder(dialog.FolderName);
        }

        private void OpenFolder(string folder)
        {
            var clips = System.IO.Directory.Exists(folder) ? Clips.Scan(folder) : new List<Clip>();
            if (clips.Count == 0) { StatusText.Text = "这个文件夹里没找到动画（要有放着 png 的子文件夹）。"; return; }
            Fill(clips, previewOnly: true);
            StatusText.Text = $"找到 {clips.Count} 个动画，只看预览。重新打开小程序就回到装好的动作。";
        }

        /// <summary>播一个：先放预览，勾着的话同时让她做。返回等多久她才做完（毫秒）。</summary>
        private async Task<int> PlayAsync(ActionRow row)
        {
            _playing.Cancel();
            _playing = new CancellationTokenSource();
            var cancel = _playing.Token;
            _timer.Stop();
            NoteBox.Text = row?.Note ?? "";
            NoteBox.IsEnabled = row != null;
            if (row?.Clip == null)
            {
                Picture.Source = null;
                FrameText.Text = "";
                StatusText.Text = row == null ? "" : $"「{row.Title}」没找到动画（{row.Detail}）：没装动作包，或者文件夹名对不上。";
                return 0;
            }
            var clip = row.Clip;
            StatusText.Text = $"{row.Title}：{clip.Name}，{clip.Type}，{clip.Frames.Count} 帧，{clip.TotalMs / 1000.0:0.0} 秒"
                + (row.Action == null ? "。动作表里没登记，LolisChat 叫不到。" : "");
            try
            {
                // 两边一起走：预览马上放，她那边最多晚两秒
                var acting = ActBox.IsChecked == true && row.CanAct ? PetLink.ActAsync(row.Title, cancel) : null;
                var images = await Task.Run(() => clip.Frames.Select(f => { cancel.ThrowIfCancellationRequested(); return Load(f.File); }).ToArray(), cancel);
                cancel.ThrowIfCancellationRequested();
                (_frames, _images) = (clip.Frames, images);
                Show(0);
                _timer.Start();
                if (acting == null) return clip.TotalMs;
                string reply = await acting;
                row.Result = reply.StartsWith("做了", StringComparison.Ordinal) ? "做了" : "没做";
                StatusText.Text += "\n她那边：" + reply;
                return clip.TotalMs;
            }
            catch (OperationCanceledException) { return 0; }
        }

        private async Task PlayAllAsync()
        {
            if (_queue != null) return;
            _queue = new CancellationTokenSource();
            var stop = _queue.Token;
            (AllButton.IsEnabled, StopButton.IsEnabled) = (false, true);
            try
            {
                for (int i = Math.Max(0, List.SelectedIndex); i < List.Items.Count && !stop.IsCancellationRequested; i = List.SelectedIndex + 1)   // 中途点了别的就从那个往下
                {
                    List.SelectedIndex = i;
                    List.ScrollIntoView(List.SelectedItem);
                    int ms = await PlayAsync(List.SelectedItem as ActionRow);
                    await Task.Delay(ms + 700, stop);   // 留一点看收尾接得顺不顺
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                _queue = null;
                (AllButton.IsEnabled, StopButton.IsEnabled) = (true, false);
            }
        }

        private void Step()
        {
            if (_at + 1 < _images.Length) Show(_at + 1);
            else if (LoopBox.IsChecked == true) Show(0);
            else _timer.Stop();
        }

        private void Pause(int at)
        {
            _timer.Stop();
            if (_images.Length > 0) Show((at + _images.Length) % _images.Length);
        }

        private void Show(int at)
        {
            _at = at;
            Picture.Source = _images[at];
            double slow = double.Parse((string)((ComboBoxItem)SpeedBox.SelectedItem).Tag, CultureInfo.InvariantCulture);
            _timer.Interval = TimeSpan.FromMilliseconds(_frames[at].Ms * slow);
            FrameText.Text = $"第 {at + 1} / {_images.Length} 帧，停 {_frames[at].Ms} 毫秒　{System.IO.Path.GetFileName(_frames[at].File)}";
        }

        private static BitmapSource Load(string file)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;   // 读完就放开文件，改图不用关小程序
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 500;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }

        private void SaveNote()
        {
            if (List.SelectedItem is not ActionRow row || row.Note == NoteBox.Text) return;
            row.Note = _notes[row.Title] = NoteBox.Text;
            Notes.Save(_notes);
        }
    }
}
