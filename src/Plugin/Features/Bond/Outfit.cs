#nullable enable
using System;

namespace LolisChat.Plugin
{
    /// <summary>他现在穿着的皮肤和贴纸样式。主面板、右下角的卡片、她身边的小卡开出来时照它画，换了一起变。只在 UI 线程用。</summary>
    internal static class Outfit
    {
        private static PaperDress? _paper;

        public static PanelDress Panel { get; private set; } = PanelDress.Plain;

        /// <summary>写字的纸；没选贴纸样式是白纸，边跟着皮肤。</summary>
        public static PaperDress Paper { get; private set; } = Wardrobe.PlainPaper(PanelDress.Plain);

        public static event Action? Changed;

        public static void Put(PanelDress? panel, PaperDress? paper)
        {
            if (Equals(panel ?? PanelDress.Plain, Panel) && Equals(paper, _paper)) return;
            Panel = panel ?? PanelDress.Plain;
            _paper = paper;
            Paper = paper ?? Wardrobe.PlainPaper(Panel);
            Changed?.Invoke();
        }
    }
}
