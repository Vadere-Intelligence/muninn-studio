using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;

namespace Muninn.Analysis.Select;

/// <summary>Shared helpers of the AI selections: scaling a coverage map and snapping its edge to the picture's own edges.</summary>
public static class SelectionTools
{
    /// <summary>Bilinear resize of a float plane.</summary>
    public static float[] Resize(float[] plane, int w, int h, int newW, int newH)
    {
        var result = new float[newW * newH];
        var sx = (double)w / newW;
        var sy = (double)h / newH;
        for (var y = 0; y < newH; y++)
        {
            var fy = Math.Clamp(((y + 0.5) * sy) - 0.5, 0, h - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(h - 1, y0 + 1);
            var ty = (float)(fy - y0);
            for (var x = 0; x < newW; x++)
            {
                var fx = Math.Clamp(((x + 0.5) * sx) - 0.5, 0, w - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(w - 1, x0 + 1);
                var tx = (float)(fx - x0);
                var top = (plane[(y0 * w) + x0] * (1 - tx)) + (plane[(y0 * w) + x1] * tx);
                var bottom = (plane[(y1 * w) + x0] * (1 - tx)) + (plane[(y1 * w) + x1] * tx);
                result[(y * newW) + x] = (top * (1 - ty)) + (bottom * ty);
            }
        }

        return result;
    }

    /// <summary>
    /// Snaps a soft coverage map (0..1) to the edges of the picture with a guided filter and turns the soft ramp into a crisper one: the edge of a
    /// subject follows hair and outlines instead of the model's coarse output.
    /// </summary>
    public static byte[] Refine(float[] coverage, RgbImage picture, int radius, float eps, double lo = 0.12, double hi = 0.88)
    {
        var luma = picture.ToGray();
        var guide = new GuidedFilter.Guide(luma, picture.Width, picture.Height, radius, eps);
        var scaled = new float[coverage.Length];
        for (var i = 0; i < scaled.Length; i++)
        {
            scaled[i] = coverage[i] * 255f;
        }

        var q = guide.Filter(scaled);
        var result = new byte[q.Length];
        for (var i = 0; i < q.Length; i++)
        {
            var v = PortraitMasks.Smooth((q[i] / 255.0 - lo) / (hi - lo));
            result[i] = (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
        }

        return result;
    }
}
