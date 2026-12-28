#nullable enable
using System.Windows;

namespace LolisChat.Plugin
{
    /// <summary>主面板里的滚动条：一根细细的圆条，没有箭头，鼠标停上去深一点。半透明的灰，配哪身皮肤都行。</summary>
    internal static class SlimScroll
    {
        private static Style? _style;

        public static Style Style => _style ??= SettingsTheme.Parse<Style>(
            "<Style TargetType='ScrollBar' xmlns:sys='clr-namespace:System;assembly=System.Runtime'><Setter Property='Background' Value='Transparent'/><Style.Triggers>"
            + Way("Vertical", "Width", "PageUp", "PageDown", "IsDirectionReversed='True'", "3,2")
            + Way("Horizontal", "Height", "PageLeft", "PageRight", "", "2,3")
            + "</Style.Triggers></Style>");

        private static string Way(string way, string thick, string back, string on, string track, string gap) =>
            $"<Trigger Property='Orientation' Value='{way}'><Setter Property='{thick}' Value='10'/><Setter Property='Min{thick}' Value='10'/><Setter Property='Template'><Setter.Value>"
            + $"<ControlTemplate TargetType='ScrollBar'><Border Background='Transparent'><Track x:Name='PART_Track' {track}>"
            + "<Track.Resources><sys:Double x:Key='{x:Static SystemParameters.VerticalScrollBarButtonHeightKey}'>64</sys:Double><sys:Double x:Key='{x:Static SystemParameters.HorizontalScrollBarButtonWidthKey}'>64</sys:Double></Track.Resources>"
            + $"<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.{back}Command' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>"
            + $"<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.{on}Command' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>"
            + "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='Transparent'>"
            + $"<Border x:Name='Bar' Margin='{gap}' CornerRadius='2' Background='#33404858'/></Border>"
            + "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bar' Property='Background' Value='#66404858'/></Trigger></ControlTemplate.Triggers>"
            + "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Border></ControlTemplate></Setter.Value></Setter></Trigger>";
    }
}
