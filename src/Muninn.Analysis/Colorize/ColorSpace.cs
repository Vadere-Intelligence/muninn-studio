namespace Muninn.Analysis.Colorize;

/// <summary>sRGB (8 bit) to and from CIE Lab (D65, L 0..100, a and b about -128..127: the scale the colourising model was trained on).</summary>
public static class ColorSpace
{
    private const double Xn = 0.95047;
    private const double Zn = 1.08883;
    private const double Epsilon = 216.0 / 24389.0;
    private const double Kappa = 24389.0 / 27.0;
    private const int EncodeSteps = 4096;

    private static readonly float[] Decode = BuildDecode();
    private static readonly float[] Encode = BuildEncode();

    private static float[] BuildDecode()
    {
        var table = new float[256];
        for (var i = 0; i < 256; i++)
        {
            var c = i / 255.0;
            table[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
        }

        return table;
    }

    private static float[] BuildEncode()
    {
        var table = new float[EncodeSteps + 1];
        for (var i = 0; i <= EncodeSteps; i++)
        {
            var c = i / (double)EncodeSteps;
            table[i] = (float)(c <= 0.0031308 ? c * 12.92 : (1.055 * Math.Pow(c, 1 / 2.4)) - 0.055);
        }

        return table;
    }

    /// <summary>Linear light of an 8 bit sRGB value.</summary>
    public static float ToLinear(byte value)
    {
        return Decode[value];
    }

    /// <summary>sRGB 0..1 (gamma encoded) of a linear value, clamped, from a 4096 step table with interpolation.</summary>
    public static float FromLinear(float linear)
    {
        var x = Math.Clamp(linear, 0f, 1f) * EncodeSteps;
        var i = (int)x;
        if (i >= EncodeSteps)
        {
            return Encode[EncodeSteps];
        }

        var f = x - i;
        return Encode[i] + ((Encode[i + 1] - Encode[i]) * f);
    }

    private static double F(double t)
    {
        return t > Epsilon ? Math.Cbrt(t) : ((Kappa * t) + 16) / 116;
    }

    private static double FInverse(double f)
    {
        var cube = f * f * f;
        return cube > Epsilon ? cube : ((116 * f) - 16) / Kappa;
    }

    /// <summary>The lightness of an sRGB colour.</summary>
    public static float Lightness(byte r, byte g, byte b)
    {
        var y = (0.2126729 * Decode[r]) + (0.7151522 * Decode[g]) + (0.0721750 * Decode[b]);
        return (float)((116 * F(y)) - 16);
    }

    public static (double L, double A, double B) ToLab(byte r, byte g, byte b)
    {
        double lr = Decode[r], lg = Decode[g], lb = Decode[b];
        var x = ((0.4124564 * lr) + (0.3575761 * lg) + (0.1804375 * lb)) / Xn;
        var y = (0.2126729 * lr) + (0.7151522 * lg) + (0.0721750 * lb);
        var z = ((0.0193339 * lr) + (0.1191920 * lg) + (0.9503041 * lb)) / Zn;
        var fx = F(x);
        var fy = F(y);
        var fz = F(z);
        return ((116 * fy) - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    /// <summary>Linear RGB of a Lab colour (not clamped).</summary>
    public static (double R, double G, double B) ToLinearRgb(double l, double a, double b)
    {
        var fy = (l + 16) / 116;
        var x = FInverse(fy + (a / 500)) * Xn;
        var y = FInverse(fy);
        var z = FInverse(fy - (b / 200)) * Zn;
        return (
            (3.2404542 * x) - (1.5371385 * y) - (0.4985314 * z),
            (-0.9692660 * x) + (1.8760108 * y) + (0.0415560 * z),
            (0.0556434 * x) - (0.2040259 * y) + (1.0572252 * z));
    }

    /// <summary>
    /// sRGB bytes of a Lab colour. A colour outside the sRGB gamut keeps its lightness and hue and loses saturation (a and b are scaled down)
    /// instead of being clipped channel by channel, which would shift the hue.
    /// </summary>
    public static void ToRgb(double l, double a, double b, Span<byte> rgb)
    {
        const double tolerance = 0.002;
        var scale = 1.0;
        for (var step = 0; step < 8; step++)
        {
            var (r, g, bl) = ToLinearRgb(l, a * scale, b * scale);
            if (step == 7 || (r >= -tolerance && r <= 1 + tolerance && g >= -tolerance && g <= 1 + tolerance && bl >= -tolerance && bl <= 1 + tolerance))
            {
                rgb[0] = ToByte(r);
                rgb[1] = ToByte(g);
                rgb[2] = ToByte(bl);
                return;
            }

            scale *= 0.85;
        }
    }

    private static byte ToByte(double linear)
    {
        return (byte)Math.Clamp((int)Math.Round(FromLinear((float)linear) * 255), 0, 255);
    }

    /// <summary>The grey picture the model takes: the lightness L with no colour, as an sRGB value 0..1.</summary>
    public static float GrayOfLightness(double l)
    {
        return FromLinear((float)FInverse((l + 16) / 116));
    }
}
