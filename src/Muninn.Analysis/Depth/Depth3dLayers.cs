using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;

namespace Muninn.Analysis.Depth;

/// <summary>The two baked images of a 3D photo, as RGBA bytes, with how the uncovered background was filled.</summary>
/// <param name="Layered">True when the photo has a foreground that gets its own layer; false when the depth is smooth and the whole photo is displaced as one.</param>
public sealed record Depth3dLayerImages(int Width, int Height, byte[] Depth, int BackgroundWidth, int BackgroundHeight, byte[] Background, string Fill, bool Layered, Depth3dFacts Facts);

/// <summary>
/// From a photo and its depth map to the layers the renderer draws. When the depth splits in a near and a far group, the near group becomes a foreground layer (the
/// photo itself, with an opacity) and the band behind its edge, the part the camera can uncover, is filled with background (LaMa, or a plain edge stretch without the
/// model) so there is something to show there instead of a smear. When it does not split, the depth stays smooth and the photo moves as a whole.
/// </summary>
public static class Depth3dLayers
{
    /// <summary>How the uncovered band was filled: with the inpainting model.</summary>
    public const string FillLama = "lama";

    public const string FillStretch = "stretch";

    /// <summary>Opacity ramp of the foreground around the split, in depth units.</summary>
    private const float EdgeWidth = 0.08f;

    /// <summary>The split is moved this much toward the near side so the fringe of the foreground (pixels that mix both) stays with the background.</summary>
    private const float FringeBias = 0.02f;

    /// <summary>The photo has a foreground worth a layer of its own.</summary>
    public static bool Layered(Depth3dFacts facts)
    {
        return facts.Separation >= 0.8 && facts.Gap >= 0.3 && facts.ForegroundShare is >= 0.03 and <= 0.8;
    }

    /// <summary>Refines the stretched depth with the photo and measures it: the depth at the photo's size, the facts and Otsu's threshold.</summary>
    public static (float[] Depth, Depth3dFacts Facts, float Threshold) Refine(RgbImage image, float[] depth, int depthWidth, int depthHeight, double contrast)
    {
        var w = image.Width;
        var h = image.Height;
        var sized = DepthMaps.Resize(depth, depthWidth, depthHeight, w, h);
        var luma = image.ToGray();
        for (var i = 0; i < luma.Length; i++)
        {
            luma[i] /= 255f;
        }

        var radius = Math.Max(2, (int)Math.Round(0.006 * Math.Max(w, h)));
        var refined = DepthMaps.GuidedFilter(sized, luma, w, h, radius, 0.0025f);
        var facts = DepthMaps.Analyse(refined, w, h, contrast, out var threshold);
        return (refined, facts, threshold);
    }

    public static Depth3dLayerImages Build(RgbImage image, float[] depth, int depthWidth, int depthHeight, double contrast, IInpainter? inpainter, CancellationToken ct)
    {
        var w = image.Width;
        var h = image.Height;
        var (refined, facts, threshold) = Refine(image, depth, depthWidth, depthHeight, contrast);
        var radius = Math.Max(2, (int)Math.Round(0.006 * Math.Max(w, h)));
        var depthImage = new byte[w * h * 4];
        if (!Layered(facts))
        {
            // One smooth surface: the photo moves as a whole, there is no foreground to uncover anything behind.
            var smooth = DepthMaps.BoxBlur(refined, w, h, radius * 2);
            for (var i = 0; i < smooth.Length; i++)
            {
                var level = ToByte(smooth[i]);
                depthImage[i * 4] = level;
                depthImage[(i * 4) + 1] = level;
                depthImage[(i * 4) + 3] = 255;
            }

            return new Depth3dLayerImages(w, h, depthImage, 2, 2, new byte[2 * 2 * 4], FillStretch, false, facts);
        }

        var scale = Math.Max(w, h) / 768.0;
        var split = threshold + FringeBias;
        var foreground = new byte[w * h];
        for (var i = 0; i < foreground.Length; i++)
        {
            foreground[i] = refined[i] > split ? (byte)1 : (byte)0;
        }

        // specks of near depth are noise: only the pieces that are big enough count as a foreground
        var kept = new byte[w * h];
        foreach (var piece in MaskOps.Components(foreground, w, h, Math.Max(16, (int)(w * (long)h / 500))))
        {
            for (var i = 0; i < kept.Length; i++)
            {
                kept[i] |= piece[i];
            }
        }

        foreground = kept;
        var hole = MaskOps.Dilate(foreground, w, h, 3.5 * scale);

        // The band the camera can uncover: as wide as the foreground can move against the background at the largest amount, inside its edge, and the fringe outside it.
        var reach = 1.15 * Depth3dPolicy.MaxShift * w * Math.Clamp(facts.Gap, 0.3, 1.0);
        var inside = MaskOps.Distance(foreground, w, h, false);
        var band = new byte[w * h];
        for (var i = 0; i < band.Length; i++)
        {
            band[i] = foreground[i] != 0 ? (inside[i] <= reach ? (byte)1 : (byte)0) : hole[i];
        }

        ct.ThrowIfCancellationRequested();

        // The inside of the foreground that the camera can never uncover is first pulled out of the picture (the colours around it are stretched over it), so the model that
        // fills the band only ever sees background around it and never copies the foreground's colours into it.
        var stretched = StretchFill(image, hole);
        RgbImage filled;
        string fill;
        if (inpainter is not null)
        {
            var work = (byte[])image.Data.Clone();
            for (var i = 0; i < hole.Length; i++)
            {
                if (hole[i] != 0 && band[i] == 0)
                {
                    Buffer.BlockCopy(stretched.Data, i * 3, work, i * 3, 3);
                }
            }

            filled = FillInCells(new RgbImage(w, h, work), band, inpainter, 3.5 * scale, ct);
            fill = FillLama;
        }
        else
        {
            filled = stretched;
            fill = FillStretch;
        }

        // full opacity over the whole band, fading out only beyond it (where the filled picture is the photo itself), so no fringe of the foreground shows at its edge
        var opacity = MaskOps.FeatherAlpha(MaskOps.Dilate(band, w, h, 4.0 * scale), w, h, 4.0 * scale);
        var background = new byte[w * h * 4];
        for (var i = 0; i < opacity.Length; i++)
        {
            // the colours are kept where the layer is transparent too: a texture that blends a texel with its neighbour would otherwise show a dark fringe
            background[i * 4] = filled.Data[i * 3];
            background[(i * 4) + 1] = filled.Data[(i * 3) + 1];
            background[(i * 4) + 2] = filled.Data[(i * 3) + 2];
            background[(i * 4) + 3] = ToByte(opacity[i]);
        }

        // depth of the background layer: the depth of what is left when the foreground is taken out
        var known = new byte[w * h];
        for (var i = 0; i < known.Length; i++)
        {
            known[i] = hole[i] == 0 ? (byte)1 : (byte)0;
        }

        var behind = DepthMaps.BoxBlur(DepthMaps.PullPush(refined, known, w, h, 1), w, h, radius);

        // depth of the foreground layer: its own, carried on beyond the silhouette (the depth map ramps down toward the edge, and the renderer needs a surface that goes on
        // under whatever it moves over), so the foreground is a sheet with the shape of its opacity and not a column
        var outside = new byte[w * h];
        for (var i = 0; i < outside.Length; i++)
        {
            outside[i] = foreground[i] == 0 ? (byte)1 : (byte)0;
        }

        var nearEdge = MaskOps.Dilate(outside, w, h, 1.5 * scale);
        var core = new byte[w * h];
        for (var i = 0; i < core.Length; i++)
        {
            core[i] = foreground[i] != 0 && nearEdge[i] == 0 ? (byte)1 : (byte)0;
        }

        var front = MaskOps.Count(core) > 0 ? DepthMaps.PullPush(refined, core, w, h, 1) : refined;
        var cover = MaskOps.Dilate(foreground, w, h, 3.0 * scale);
        for (var i = 0; i < refined.Length; i++)
        {
            var opaque = cover[i] != 0 ? Math.Clamp(((refined[i] - split) / EdgeWidth) + 0.5f, 0f, 1f) : 0f;
            depthImage[i * 4] = ToByte(front[i]);
            depthImage[(i * 4) + 1] = ToByte(behind[i]);
            depthImage[(i * 4) + 2] = ToByte(opaque);
            depthImage[(i * 4) + 3] = 255;
        }

        return new Depth3dLayerImages(w, h, depthImage, w, h, background, fill, true, facts);
    }

    /// <summary>
    /// Fills the band with the inpainting model one cell of the picture at a time: the engine fills a hole inside one square window of the photo, and a band that goes round a big
    /// foreground does not fit in one. Every cell sees what the cells before it made.
    /// </summary>
    private static RgbImage FillInCells(RgbImage image, byte[] band, IInpainter inpainter, double growPixels, CancellationToken ct)
    {
        var w = image.Width;
        var h = image.Height;
        var cell = Math.Max(128, (int)(0.5 * Math.Min(w, h)));
        var settings = new EraseSettings { GrowPixels = growPixels };
        var current = image;
        for (var y0 = 0; y0 < h; y0 += cell)
        {
            for (var x0 = 0; x0 < w; x0 += cell)
            {
                var part = new byte[w * h];
                var any = false;
                for (var y = y0; y < Math.Min(h, y0 + cell); y++)
                {
                    for (var x = x0; x < Math.Min(w, x0 + cell); x++)
                    {
                        if (band[(y * w) + x] != 0)
                        {
                            part[(y * w) + x] = 1;
                            any = true;
                        }
                    }
                }

                if (any)
                {
                    ct.ThrowIfCancellationRequested();
                    current = EraseEngine.Fill(current, part, inpainter, settings, ct);
                }
            }
        }

        return current;
    }

    /// <summary>The fallback fill: the colours around the hole are pulled into it (smooth, no new detail, but never a ghost of the foreground).</summary>
    public static RgbImage StretchFill(RgbImage image, byte[] hole)
    {
        var w = image.Width;
        var h = image.Height;
        var values = new float[w * h * 3];
        var known = new byte[w * h];
        for (var i = 0; i < known.Length; i++)
        {
            known[i] = hole[i] == 0 ? (byte)1 : (byte)0;
            for (var c = 0; c < 3; c++)
            {
                values[(i * 3) + c] = image.Data[(i * 3) + c];
            }
        }

        var result = DepthMaps.PullPush(values, known, w, h, 3);
        var bytes = new byte[w * h * 3];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = ToByte(result[i] / 255f);
        }

        return new RgbImage(w, h, bytes);
    }

    private static byte ToByte(float v)
    {
        return (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
    }
}
