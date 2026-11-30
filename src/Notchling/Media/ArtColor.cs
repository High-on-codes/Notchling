using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Notchling.Media;

public static class ArtColor
{
    /// <summary>
    /// The album art's most vivid colour, pushed bright and saturated so it works as a glow.
    /// Weighted toward saturated pixels so a mostly-black cover with a red logo glows red.
    /// </summary>
    public static Color? GlowColor(BitmapSource src)
    {
        try
        {
            const int size = 24;
            var scaled = new TransformedBitmap(src, new ScaleTransform((double)size / src.PixelWidth, (double)size / src.PixelHeight));
            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var px = new byte[w * h * 4];
            bgra.CopyPixels(px, w * 4, 0);

            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double pb = px[i] / 255.0, pg = px[i + 1] / 255.0, pr = px[i + 2] / 255.0;
                double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                double sat = max <= 0 ? 0 : (max - min) / max;
                double weight = 0.05 + sat * sat * max * 4;
                r += pr * weight; g += pg * weight; b += pb * weight; total += weight;
            }
            if (total <= 0) return null;
            return Vivid(r / total, g / total, b / total);
        }
        catch
        {
            return null;
        }
    }

    public static Color Vivid(double r, double g, double b)
    {
        RgbToHsv(r, g, b, out double hue, out double s, out double v);
        s = s < 0.12 ? s : Math.Max(s, 0.6);   // keep near-greys grey (they glow white)
        v = Math.Max(v, 0.92);
        HsvToRgb(hue, s, v, out r, out g, out b);
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    public static Color Hue(double hue, double s = 0.75, double v = 1)
    {
        HsvToRgb(((hue % 1) + 1) % 1, s, v, out double r, out double g, out double b);
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    public static double HueOf(Color c)
    {
        RgbToHsv(c.R / 255.0, c.G / 255.0, c.B / 255.0, out double h, out _, out _);
        return h;
    }

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    private static void RgbToHsv(double r, double g, double b, out double h, out double s, out double v)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max;
        s = max <= 0 ? 0 : d / max;
        if (d <= 0) { h = 0; return; }
        if (max == r) h = ((g - b) / d) % 6;
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h /= 6;
        if (h < 0) h += 1;
    }

    private static void HsvToRgb(double h, double s, double v, out double r, out double g, out double b)
    {
        double c = v * s, x = c * (1 - Math.Abs((h * 6) % 2 - 1)), m = v - c;
        (r, g, b) = ((int)(h * 6) % 6) switch
        {
            0 => (c, x, 0d),
            1 => (x, c, 0d),
            2 => (0d, c, x),
            3 => (0d, x, c),
            4 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        r += m; g += m; b += m;
    }
}
