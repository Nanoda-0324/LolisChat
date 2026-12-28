using System.ComponentModel;
using LolisChat.Core;

namespace LolisChat.ActionTester
{
    /// <summary>列表里的一行：一个登记过的动作，或者动作包里有、动作表里没登记的动画。</summary>
    internal sealed class ActionRow : INotifyPropertyChanged
    {
        private string _note = "", _result = "";

        /// <summary>null = 动作表里没登记，LolisChat 叫不到。</summary>
        public MoodAction Action { get; init; }
        /// <summary>null = 登记了，但没找到动画。</summary>
        public Clip Clip { get; init; }
        /// <summary>从「看别的文件夹」来的，不一定装进了 VPet，只看预览。</summary>
        public bool PreviewOnly { get; init; }

        public string Title => Action?.Tag ?? Clip.Name;
        public string Source => Clip?.Source ?? "没找到动画";
        public string Detail => Action == null ? "动作表里没登记" : Clip == null ? string.Join("、", Action.Graphs) : Action.Meaning;
        public bool CanAct => Action != null && Clip != null && !PreviewOnly;

        /// <summary>他写的「哪里不顺」。</summary>
        public string Note { get => _note; set { _note = value ?? ""; Changed(nameof(Note)); Changed(nameof(Mark)); } }
        /// <summary>这次让她做的结果：做了 / 没做。</summary>
        public string Result { get => _result; set { _result = value ?? ""; Changed(nameof(Mark)); } }
        public string Mark => _note.Length > 0 ? "有记录" : _result;

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
