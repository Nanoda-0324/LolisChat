#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;

namespace LolisChat.Plugin
{
    /// <summary>两头圆的框：圆角总是高度的一半（写死一个大数的话，矮的按钮会变成椭圆）；多行的高框只圆到 17。</summary>
    internal sealed class Pill : Border
    {
        protected override Size ArrangeOverride(Size room)
        {
            CornerRadius = new CornerRadius(Math.Min(17, room.Height / 2));
            return base.ArrangeOverride(room);
        }

        /// <summary>按钮的样子：一枚这样的框，里头居中放内容。</summary>
        public static ControlTemplate Template()
        {
            var box = new FrameworkElementFactory(typeof(Pill));
            box.SetValue(BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            box.SetValue(BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            box.SetValue(BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            box.SetValue(PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            box.AppendChild(content);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = box };
            template.Seal();
            return template;
        }
    }
}
