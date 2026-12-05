namespace Muninn.Analysis.Erase.Video;

/// <summary>
/// Puts the filled picture (made at working size) back into a full-size frame, only inside the mask. Outside the mask not one pixel changes, so the
/// rest of the frame keeps the original's full quality; inside, the fill is scaled up and faded in through a soft edge.
/// </summary>
public static class VideoPasteBack
{
    /// <summary>The soft-edge weights for a working-size mask (see <see cref="MaskOps.FeatherAlpha"/>), ready to be reused for the whole frame.</summary>
    public sealed record Prepared(int Width, int Height, float[] Alpha, int X0, int Y0, int X1, int Y1);

    public static Prepared? Prepare(byte[] mask, int width, int height, double feather)
    {
        if (MaskOps.Bounds(mask, width, height) is not { } box)
        {
            return null;
        }

        return new Prepared(width, height, MaskOps.FeatherAlpha(mask, width, height, feather), box.X0, box.Y0, box.X1, box.Y1);
    }

    /// <summary>
    /// Blends <paramref name="filled"/> (RGB, <c>prepared.Width x prepared.Height</c>) into <paramref name="frame"/> (RGB, <paramref name="fullWidth"/> x
    /// <paramref name="fullHeight"/>) in place. Returns how many pixels changed.
    /// </summary>
    public static int Blend(byte[] frame, int fullWidth, int fullHeight, byte[] filled, Prepared p)
    {
        var sx = fullWidth / (double)p.Width;
        var sy = fullHeight / (double)p.Height;
        var x0 = Math.Max(0, (int)Math.Floor(p.X0 * sx) - 1);
        var y0 = Math.Max(0, (int)Math.Floor(p.Y0 * sy) - 1);
        var x1 = Math.Min(fullWidth - 1, (int)Math.Ceiling((p.X1 + 1) * sx));
        var y1 = Math.Min(fullHeight - 1, (int)Math.Ceiling((p.Y1 + 1) * sy));
        var changed = 0;
        for (var y = y0; y <= y1; y++)
        {
            var fy = Math.Clamp(((y + 0.5) / sy) - 0.5, 0, p.Height - 1);
            var iy = (int)fy;
            var ty = (float)(fy - iy);
            var iy2 = Math.Min(p.Height - 1, iy + 1);
            for (var x = x0; x <= x1; x++)
            {
                var fx = Math.Clamp(((x + 0.5) / sx) - 0.5, 0, p.Width - 1);
                var ix = (int)fx;
                var tx = (float)(fx - ix);
                var ix2 = Math.Min(p.Width - 1, ix + 1);
                var a = Bilinear(p.Alpha, p.Width, ix, ix2, iy, iy2, tx, ty);
                if (a <= 0.003f)
                {
                    continue;
                }

                var o = ((y * fullWidth) + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    var v = Bilinear(filled, p.Width, ix, ix2, iy, iy2, tx, ty, c);
                    frame[o + c] = (byte)Math.Clamp((int)Math.Round((frame[o + c] * (1 - a)) + (v * a)), 0, 255);
                }

                changed++;
            }
        }

        return changed;
    }

    private static float Bilinear(float[] plane, int width, int x0, int x1, int y0, int y1, float tx, float ty)
    {
        var top = (plane[(y0 * width) + x0] * (1 - tx)) + (plane[(y0 * width) + x1] * tx);
        var bottom = (plane[(y1 * width) + x0] * (1 - tx)) + (plane[(y1 * width) + x1] * tx);
        return (top * (1 - ty)) + (bottom * ty);
    }

    private static float Bilinear(byte[] rgb, int width, int x0, int x1, int y0, int y1, float tx, float ty, int c)
    {
        var top = (rgb[(((y0 * width) + x0) * 3) + c] * (1 - tx)) + (rgb[(((y0 * width) + x1) * 3) + c] * tx);
        var bottom = (rgb[(((y1 * width) + x0) * 3) + c] * (1 - tx)) + (rgb[(((y1 * width) + x1) * 3) + c] * tx);
        return (top * (1 - ty)) + (bottom * ty);
    }
}
