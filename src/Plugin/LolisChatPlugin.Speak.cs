using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>说话的几个入口：转给 <see cref="PetSpeech"/>（插件里到处在用，留着这几个短名字）。</summary>
    public partial class LolisChatPlugin
    {
        private PetSpeech _speech;
        internal PetSpeech Speech => _speech ??= new PetSpeech(this);

        /// <summary>气泡说一句（任意线程可调）。</summary>
        internal void Say(string text, string mood = null) => Speech.Say(text, mood);
        /// <summary>气泡里带一张图。</summary>
        internal void SayWithImage(string text, string imagePath, string mood = null) => Speech.SayWithImage(text, imagePath, mood);
        /// <summary>气泡里带一张卡片（研究笔记）。</summary>
        internal void SayWithCard(string text, string title, string preview, string filePath, string mood = null) => Speech.SayWithCard(text, title, preview, filePath, mood);
        /// <summary>不说话、只做个动作。</summary>
        internal void PlayMood(string mood) => Speech.PlayMood(mood);
        /// <summary>启动时先查有哪些说话动作。</summary>
        internal void ProbeMoodGraphs() => Speech.ProbeMoodGraphs();
        /// <summary>报喜用的动作：装了比心心就比心，没装用 fallback。</summary>
        internal static string HeartOr(string fallback) => PetSpeech.HeartOr(fallback);
    }
}
