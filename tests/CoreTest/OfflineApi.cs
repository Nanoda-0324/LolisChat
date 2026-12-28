using System;
using System.IO;
using LolisChat.Core;
using LolisChat.Features.Memory;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    // 只接通资料、实况和事件。界面、模型、桌宠动作不参与测试。
    internal interface ILolisModule { }
    internal sealed class KernelHost
    {
        public ManualClock Clock = new(new DateTime(2026, 6, 1, 10, 0, 0));
        public Heartbeat Heartbeat;
        public JournalBook Journal;
        public KernelHost(string root)
        {
            Heartbeat = new Heartbeat(Clock);
            Journal = new JournalBook(Path.Combine(root, "events"), Clock);
        }
        public KernelHost Console => this;
        public void Register(string name, string tip, Func<string[], string> command) { }
        public KernelHost World => this;
        internal bool MayLead => Current.InCharge && !Current.OnlyAsked;
        public WorldSnapshot Current => WorldSnapshot.Empty(Clock.Now);
        public VoiceArbiter Voice => throw new NotSupportedException();
        public MuseService Muse => throw new NotSupportedException();
    }

    public partial class LolisChatPlugin
    {
        internal static (string PersonaDir, int _) Layout => (DataFile("persona"), 0);
        internal KernelHost Kernel;
        internal LolisSettings Settings;
        internal void StartReview(string root)
        {
            Root = root;
            Kernel = new KernelHost(root);
            Settings = new LolisSettings(root, new SettingsStore(DataFile("settings.json"), Kernel.Clock));
        }
        internal KnowledgeShelf Knowledge = new();
        internal LolisChatPlugin State => this;
        internal LolisChatPlugin Events => this;
        internal Action<string> UserSpoke;
        internal Func<string> One, Fragment;
        internal void AddOneShot(Func<string> f, bool raw) => One = f;
        internal void AddFragment(Func<string> f, bool raw) => Fragment = f;
        internal ToolRegistry ChatTools = new();
        internal LolisChatPlugin Agent => this;
        internal ToolGate ToolGate = new();
        internal bool ModelReady => false;
        internal LolisChatPlugin Speech => this;
        internal bool ActNow(string action) => false;
        internal bool CanAct(string action) => false;
        internal LolisChatPlugin Morale => this;
        internal string Level => "";
        internal bool IsHurt => false;
        internal LolisChatPlugin MW => this;
        internal LolisChatPlugin Dispatcher => this;
        internal bool CheckAccess() => false;
        internal UiCall<T> InvokeAsync<T>(Func<T> act) => throw new NotSupportedException();
    }

    internal sealed class UiCall<T>
    {
        internal System.Threading.Tasks.Task<T> Task => throw new NotSupportedException();
        internal T Result => throw new NotSupportedException();
        internal void Abort() { }
    }
    internal static class MainPanel
    {
        internal const string Workbench = "工作台";
        internal static bool Has(LolisChatPlugin host, string tab) => false;
        internal static void Open(LolisChatPlugin host, string tab) => throw new NotSupportedException();
    }
    internal static class WorkbenchView
    {
        internal static void Open(LolisChatPlugin host) => throw new NotSupportedException();
    }
}
