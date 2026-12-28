#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    // CoreTest 不装 WPF。只认下面的 1×1 PNG 样本，真实解码另用 Windows 台架验证。
    internal static class PaintImage
    {
        internal static void Decode(byte[] data)
        {
            if (Convert.ToBase64String(data) != "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
                throw new InvalidDataException("离线样本不是图片");
        }
    }

    /// <summary>只接内存请求。第一张可停在接口里，供测试改设置、模拟进程中断。</summary>
    internal sealed class OfflineImages : HttpMessageHandler
    {
        internal readonly List<string> Prompts = new();
        internal readonly List<string> Paths = new();
        internal readonly TaskCompletionSource<bool> Sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<HttpStatusCode> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string ErrorBody = "{}";
        internal string Result = """{"data":[{"b64_json":"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="}]}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>error</html>") };
            if (request.Content is MultipartFormDataContent form)
            {
                foreach (var field in form)
                    if (field.Headers.ContentDisposition?.Name?.Trim('"') == "prompt") Prompts.Add(await field.ReadAsStringAsync(ct));
            }
            else Prompts.Add(System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!["prompt"]!.ToString());
            Paths.Add(request.RequestUri!.AbsolutePath);
            Sent.TrySetResult(true);
            var status = Paths.Count == 1 ? await Reply.Task.WaitAsync(ct) : HttpStatusCode.OK;
            return new HttpResponseMessage(status) { Content = new StringContent(status == HttpStatusCode.OK ? Result : ErrorBody) };
        }
    }

    /// <summary>替代宿主、设置、提示和展台，沿用生产的绘画分部类、手艺台和花费账房。</summary>
    internal sealed partial class PaintModule : ICraft, IDisposable
    {
        internal PaintModule(string dir, Heartbeat beat, ISpeaker speaker)
        {
            _dir = dir;
            Clock = beat.Clock;
            Crafts = new CraftBench(beat, Path.Combine(dir, "crafts.json"));
            Crafts.Add(this);
            Budget = new BudgetBook(null, Clock, () => new BudgetSettings { ImagePerDay = 5 });
            _state = PaintState.Open(Path.Combine(dir, "paint_state.json"));
            _http = new HttpClient(Api);
            Voice = new VoiceArbiter(speaker, Clock, () => new VoiceRules());
        }

        public string Name => "画画";
        internal readonly OfflineImages Api = new();
        internal readonly CraftBench Crafts;
        internal readonly BudgetBook Budget;
        internal PaintConfig Cfg = new() { Endpoint = "https://paint.invalid", AskIdea = false, Source = "api", Stages = true };
        internal Task<string> DrawForTest(string idea = "画一朵花", string? reference = null) => GenerateAsync(Cfg, idea, reference: reference);
        internal int Charged, Shown, Stocked;
        internal readonly List<string> Notices = new();
        internal string? Failure;
        internal readonly SemaphoreSlim _brush = new(1, 1);
        private readonly HttpClient _http;
        private readonly StateFile<PaintState> _state;
        private readonly object _sync = new();
        private readonly Random _rng = new(1);
        private readonly string _dir;
        private readonly string _promptPath = "";
        private const string TurnTag = "paint";
        private string? _lastSkipReason, _stage, _asked, _done;
        private DateTime _doneUntil;
        private PaintModule _host => this;
        private PaintModule _k => this;
        private PaintModule Ledger => this;
        private PaintModule World => this;
        private WorldSnapshot Current => new() { Now = Clock.Now };
        private readonly IClock Clock;
        private readonly VoiceArbiter Voice;
        private readonly LolisConfig Config = new();
        private ModelProfiles Models() => new();
        private Func<(Skill paint, Skill other)>? Skills => null;
        private Func<string, bool>? HasHeart => null;
        private IReadOnlyList<PaintTopic> TodayTopics() => Array.Empty<PaintTopic>();
        private bool MayUse(PaintTopicKind kind, string text, PaintConfig cfg) => true;
        private MuseService Muse => throw new InvalidOperationException("离线测试不调用对话模型");
        private string[] RecentChat(int n, int max) => Array.Empty<string>();
        private void RecordCost(string model, int input, int output, double cost, string currency, string tag) => Charged++;
        private void Note(string kind, string text, string? path = null) => Notices.Add(text);
        private string OutDir(PaintConfig cfg) => _dir;
        private int CountToday(PaintConfig cfg, DateTime now) => PaintLogic.CountToday(_dir, now);
        internal string? FindOutput(string file) => File.Exists(file) ? file : null;
        private string RefDir(PaintConfig cfg) => Path.Combine(_dir, "refs");
        private static PaintRoute Route(PaintModule host, PaintConfig cfg, string? typedKey = null) => new(PaintLogic.Endpoint(cfg, ""), "", "offline", null);
        private PaintRoute Route(PaintConfig cfg) => Route(this, cfg);
        /// <summary>隐私防护不让传图。</summary>
        internal bool Blocked;
        private bool NoUpload(PaintConfig cfg) => Blocked;
        private (string?, string?) TakeFromStock(PaintConfig cfg, bool doodle) { Stocked++; return (null, null); }
        private void Present(PaintConfig cfg, string title, string path, string? how, bool asked) => Shown++;
        private void NotifyFirstFailure(Exception err) => Failure = err.GetType().Name;
        public void Dispose() { _http.Dispose(); _brush.Dispose(); }
    }
}
