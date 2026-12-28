#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 给气泡换样子（目录见 <see cref="LolisChat.Features.Bond.Looks"/>）。只在 UI 线程用。
    /// VPet 原版气泡的颜色是从主题里按名字取的：在它那层边框上盖一份同名的，它就用我们的；拿掉，它自己变回当前主题的颜色
    /// （中间换过主题也对）。不去改它的属性，就没有「原来是多少」要记。
    /// 自己的气泡（<see cref="PetBubble"/>）每次弹出来时看一眼 <see cref="Now"/>。
    /// 有哪几种、什么颜色在 <see cref="Wardrobe"/>。底色要淡，正文是黑字（读包时把过关）。
    /// </summary>
    internal sealed class BubbleSkin
    {
        /// <summary>VPet 的气泡用的主题色名：底、边、名字。</summary>
        private const string Fill = "Primary", Edge = "DARKPrimaryDark", Name = "PrimaryText";

        private Border? _on;     // 盖着我们颜色的那层边框
        private Image? _mark;
        private static MessageBar? _bar;   // VPet 现在的气泡

        /// <summary>现在这一身；null = 原来的。</summary>
        public static BubbleDress? Now { get; private set; }

        /// <summary>换上（null 或认不出的 = 换回原来的）。返回 VPet 的气泡换上了没有：别的 mod 换掉了它就换不了，自己的气泡照样换。</summary>
        public bool Wear(string? id, IMassageBar? bar)
        {
            TakeOff();
            _bar = bar as MessageBar;
            Now = Wardrobe.Bubble(id);
            if (Now is not { } dress) return true;
            if (_bar?.FindName("BorderMain") is not Border border) return false;
            border.Resources[Fill] = dress.Fill;
            border.Resources[Edge] = dress.Edge;
            border.Resources[Name] = dress.Name;
            _on = border;
            if (border.Child is not StackPanel inside || dress.Mark == null) return true;
            // 名字、正文是从上往下排的：排在最前面、底下收回同样高，就贴在右上角又不占地方
            _mark = Mark(dress.Mark, 22);
            _mark.Margin = new Thickness(0, 0, 0, -_mark.Height);
            inside.Children.Insert(0, _mark);
            return true;
        }

        /// <summary>VPet 的气泡换了一个（别的 mod 中途换的）：要重新穿。</summary>
        public static bool Replaced(IMassageBar? bar) => !ReferenceEquals(bar as MessageBar, _bar);

        /// <summary>原来那身的底色、边色：现在主题里的（气泡自带一份主题，不跟着整个程序的）。还没见过它的气泡是 null。</summary>
        public static (Brush? fill, Brush? edge) Plain => (_bar?.TryFindResource(Fill) as Brush, _bar?.TryFindResource(Edge) as Brush);

        /// <summary>角上那一枚；这一身没有图案就别叫。</summary>
        public static Image Mark(Drawing shape, double size)
        {
            var mark = Wardrobe.Icon(shape, size);
            mark.HorizontalAlignment = HorizontalAlignment.Right;
            mark.VerticalAlignment = VerticalAlignment.Top;
            return mark;
        }

        /// <summary>VPet 的气泡变回原样。</summary>
        public void TakeOff()
        {
            if (_on != null) foreach (string key in new[] { Fill, Edge, Name }) _on.Resources.Remove(key);
            if (_mark?.Parent is Panel p) p.Children.Remove(_mark);
            _on = null;
            _mark = null;
            Now = null;
        }
    }
}
