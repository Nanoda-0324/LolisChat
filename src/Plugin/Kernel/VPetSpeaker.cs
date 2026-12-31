#nullable enable
using LolisChat.Kernel.Voice;

namespace LolisChat.Plugin
{
    /// <summary>说出来：仲裁挑中的一句 → VPet 气泡，并补进对话历史。要知道气泡画没画出来的（有回执），画出来了才补。</summary>
    internal sealed class VPetSpeaker : ISpeaker
    {
        private readonly LolisChatPlugin _host;
        public VPetSpeaker(LolisChatPlugin host) { _host = host; }

        public SpeakResult Speak(SpokenLine line)
        {
            string? state = line.HistoryStub == null ? null : line.HistoryState ?? _host.State.Line(foreground: false, side: true);
            if (line.HistoryStub != null && line.Receipt == null)
            {
                bool kept = _host.Agent.AppendTurn(line.HistoryStub, state, line.Text, line.Tag ?? "voice", line.Mood);
                if (!kept && line.RequireHistory) return SpeakResult.Skip("他正在说话，补不进历史，不冒气泡");
            }
            if (line.ImagePath != null) _host.SayWithImage(line.Text, line.ImagePath, line.Mood);
            else if (line.Card is var (title, preview, file)) _host.SayWithCard(line.Text, title, preview, file, line.Mood);
            else _host.Speech.Say(line.Text, line.Mood, line.Receipt == null ? _host.DeskPics?.Follow(line.Pic) : new Kept(_host, line, state), line.Murmur, line.Again);
            return SpeakResult.Ok;
        }

        /// <summary>来路给的回执外面再包一层：第一个字画出来了，来路也说要，就补进历史。</summary>
        private sealed class Kept : IShowReceipt
        {
            private readonly LolisChatPlugin _host;
            private readonly SpokenLine _line;
            private readonly string? _state;
            public Kept(LolisChatPlugin host, SpokenLine line, string? state) { _host = host; _line = line; _state = state; }

            public bool Before(bool last) => _line.Receipt!.Before(last);

            public bool After(bool shown)
            {
                bool keep = _line.Receipt!.After(shown) && shown && _line.HistoryStub != null;
                if (keep) _host.Agent.AppendShown(_line.HistoryStub, _state, _line.Text, _line.Tag ?? "voice", _line.Mood);
                return keep;
            }
        }
    }
}
