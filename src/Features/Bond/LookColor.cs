#nullable enable
using System;
using System.Globalization;

namespace LolisChat.Features.Bond
{
    /// <summary>内容包里的一个颜色（#RRGGBB）。算得出亮度和对比度：底色上要写黑字，太深的调淡。</summary>
    public readonly record struct LookColor(byte R, byte G, byte B)
    {
        /// <summary>黑字的底至少这么亮；主面板的底上还要写灰的小字，得更亮；底和字的对比至少这么大；按钮上的小号白字要更大；纸上灰的小字介于中间。</summary>
        public const double LightEnough = 0.7, PanelLight = 0.8, ReadsWell = 3, OnButton = 4.5, Grey = 3.2;

        public static readonly LookColor White = new LookColor(255, 255, 255), Black = new LookColor(0, 0, 0);

        public static LookColor? Parse(string? text)
        {
            string t = (text ?? "").Trim().TrimStart('#');
            if (t.Length == 3) t = $"{t[0]}{t[0]}{t[1]}{t[1]}{t[2]}{t[2]}";
            return t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n) ? new LookColor((byte)(n >> 16), (byte)(n >> 8), (byte)n) : null;
        }

        /// <summary>相对亮度，0（黑）~1（白）。</summary>
        public double Light
        {
            get
            {
                static double L(byte v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
                return 0.2126 * L(R) + 0.7152 * L(G) + 0.0722 * L(B);
            }
        }

        public static double Contrast(LookColor a, LookColor b)
        {
            double x = a.Light, y = b.Light;
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        /// <summary>往 to 那边挪几成。</summary>
        public LookColor Toward(LookColor to, double share)
        {
            byte M(byte a, byte b) => (byte)Math.Round(a + (b - a) * Math.Clamp(share, 0, 1));
            return new LookColor(M(R, to.R), M(G, to.G), M(B, to.B));
        }

        /// <summary>当底色用：不够亮就往白里调，刚好够为止。</summary>
        public LookColor AsPaper(double light = LightEnough) => Until(White, c => c.Light >= light);

        /// <summary>写在 paper 上的字：看不清就往黑里调，刚好看得清为止。</summary>
        public LookColor AsInk(LookColor paper, double enough = ReadsWell) => Until(Black, c => Contrast(c, paper) >= enough);

        /// <summary>同一个色相的深色，上面写白字刚好清楚：在白底、淡底上当字、当按钮的底。黄的比红的压得深一点，看着才一样重。灰的还是灰的。</summary>
        public LookColor Deep()
        {
            double r = R / 255.0, g = G / 255.0, b = B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            if (d < 1e-6) return new LookColor(0x66, 0x66, 0x66);
            double hue = max == r ? ((g - b) / d + 6) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            double much = Math.Min(0.4, d / (1 - Math.Abs(max + min - 1)));
            LookColor At(double light)
            {
                double chroma = (1 - Math.Abs(2 * light - 1)) * much, low = light - chroma / 2, mid = chroma * (1 - Math.Abs(hue % 2 - 1));
                var (x, y, z) = (int)hue switch { 0 => (chroma, mid, 0.0), 1 => (mid, chroma, 0.0), 2 => (0.0, chroma, mid), 3 => (0.0, mid, chroma), 4 => (mid, 0.0, chroma), _ => (chroma, 0.0, mid) };
                byte B255(double v) => (byte)Math.Round((v + low) * 255);
                return new LookColor(B255(x), B255(y), B255(z));
            }
            for (double light = 0.5; light > 0.3; light -= 0.01)
                if (At(light) is var c && Contrast(c, White) >= 5) return c;
            return At(0.3);
        }

        private LookColor Until(LookColor to, Func<LookColor, bool> ok)
        {
            for (double share = 0; share < 1; share += 0.05)
                if (Toward(to, share) is var c && ok(c)) return c;
            return to;
        }

        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
    }
}
