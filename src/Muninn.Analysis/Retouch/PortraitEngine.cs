using Muninn.Analysis.Colorize;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Model;

namespace Muninn.Analysis.Retouch;

/// <summary>The places of a face that matter to retouching, in pixels, worked out from the 5 landmarks of YuNet (eyes, nose, mouth corners).</summary>
public sealed class FaceGeometry
{
    private FaceGeometry()
    {
    }

    /// <summary>Eye centres: <see cref="EyeA"/> is on the side of <see cref="U"/>'s start.</summary>
    public (double X, double Y) EyeA { get; private init; }

    public (double X, double Y) EyeB { get; private init; }

    /// <summary>Middle of the eyes.</summary>
    public (double X, double Y) Mid { get; private init; }

    /// <summary>Middle of the mouth corners.</summary>
    public (double X, double Y) Mouth { get; private init; }

    /// <summary>Unit vector along the line of the eyes, and the one across it that points from the eyes to the mouth ("down" for the face, whatever the roll).</summary>
    public (double X, double Y) U { get; private init; }

    public (double X, double Y) V { get; private init; }

    /// <summary>Distance between the eyes: the unit every other size is a fraction of.</summary>
    public double D { get; private init; }

    public double MouthWidth { get; private init; }

    /// <summary>The geometry of a face, or null when its landmarks make no sense (eyes too close, mouth not below the eyes).</summary>
    public static FaceGeometry? From(DetectedFace face, int width, int height)
    {
        var lm = face.Landmarks;
        if (lm.Length < 10)
        {
            return null;
        }

        (double X, double Y) a = (lm[0] * width, lm[1] * height);
        (double X, double Y) b = (lm[2] * width, lm[3] * height);
        (double X, double Y) m0 = (lm[6] * width, lm[7] * height);
        (double X, double Y) m1 = (lm[8] * width, lm[9] * height);
        var d = Dist(a, b);
        if (d < 6)
        {
            return null;
        }

        var u = ((b.X - a.X) / d, (b.Y - a.Y) / d);
        var v = (-u.Item2, u.Item1);
        var mid = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var mouth = ((m0.X + m1.X) / 2, (m0.Y + m1.Y) / 2);
        var below = ((mouth.Item1 - mid.Item1) * v.Item1) + ((mouth.Item2 - mid.Item2) * v.Item2);
        if (below < 0)
        {
            // The two eyes came the other way round: turn the frame so that v points to the mouth.
            u = (-u.Item1, -u.Item2);
            v = (-v.Item1, -v.Item2);
            (a, b) = (b, a);
            below = -below;
        }

        if (below < 0.45 * d || below > 2.2 * d)
        {
            return null;
        }

        return new FaceGeometry { EyeA = a, EyeB = b, Mid = mid, Mouth = mouth, U = u, V = v, D = d, MouthWidth = Math.Max(0.3 * d, Dist(m0, m1)) };
    }

    private static double Dist((double X, double Y) p, (double X, double Y) q) => Math.Sqrt(((p.X - q.X) * (p.X - q.X)) + ((p.Y - q.Y) * (p.Y - q.Y)));

    /// <summary>Coordinates of a point in the face's own frame, in units of <see cref="D"/>: x along the eyes from their middle, y towards the mouth.</summary>
    public (double X, double Y) ToFace(double px, double py)
    {
        var dx = px - Mid.X;
        var dy = py - Mid.Y;
        return (((dx * U.X) + (dy * U.Y)) / D, ((dx * V.X) + (dy * V.Y)) / D);
    }

    /// <summary>Soft ellipse (1 inside, 0 outside, a smooth edge over <paramref name="soft"/> of the radius) centred at the face coordinates <c>(cx, cy)</c> with half sizes in units of <see cref="D"/>.</summary>
    public double Ellipse(double px, double py, double cx, double cy, double halfX, double halfY, double soft = 0.3)
    {
        var (fx, fy) = ToFace(px, py);
        var r = Math.Sqrt((((fx - cx) / halfX) * ((fx - cx) / halfX)) + (((fy - cy) / halfY) * ((fy - cy) / halfY)));
        return 1 - PortraitMasks.Smooth((r - (1 - soft)) / soft);
    }

    /// <summary>Same as <see cref="Ellipse"/> with the centre on a landmark and sizes in pixels.</summary>
    public double EllipseAt((double X, double Y) centre, double halfU, double halfV, double px, double py, double soft = 0.4)
    {
        var dx = px - centre.X;
        var dy = py - centre.Y;
        var fu = ((dx * U.X) + (dy * U.Y)) / halfU;
        var fv = ((dx * V.X) + (dy * V.Y)) / halfV;
        var r = Math.Sqrt((fu * fu) + (fv * fv));
        return 1 - PortraitMasks.Smooth((r - (1 - soft)) / soft);
    }
}

/// <summary>The masks of portrait retouching, built from the landmarks of a face (geometry) and the colour of the skin (hair and background are not skin).</summary>
public static class PortraitMasks
{
    public static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    public static double Smooth(double v, double lo, double hi) => Smooth((v - lo) / (hi - lo));

    /// <summary>Where skin smoothing may act: the face oval minus eyes, brows and lips, in proportion to how much each pixel looks like this person's skin.</summary>
    public static float[] Skin(RgbImage image, FaceGeometry g, int x0, int y0, int w, int h, bool useColour = true)
    {
        var mask = new float[w * h];
        var stats = useColour ? SkinStatistics(image, g) : null;
        var browHalf = (0.46 * g.D, 0.15 * g.D);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                double px = x0 + x + 0.5;
                double py = y0 + y + 0.5;
                var face = g.Ellipse(px, py, 0, 0.42, 1.12, 1.45, 0.28);
                if (face <= 0.001)
                {
                    continue;
                }

                var eyes = Math.Max(g.EllipseAt(g.EyeA, 0.36 * g.D, 0.2 * g.D, px, py), g.EllipseAt(g.EyeB, 0.36 * g.D, 0.2 * g.D, px, py));
                var brows = Math.Max(
                    g.EllipseAt((g.EyeA.X - (g.V.X * 0.34 * g.D), g.EyeA.Y - (g.V.Y * 0.34 * g.D)), browHalf.Item1, browHalf.Item2, px, py),
                    g.EllipseAt((g.EyeB.X - (g.V.X * 0.34 * g.D), g.EyeB.Y - (g.V.Y * 0.34 * g.D)), browHalf.Item1, browHalf.Item2, px, py));
                var lips = g.EllipseAt(g.Mouth, 0.74 * g.MouthWidth, 0.5 * g.MouthWidth, px, py, 0.45);
                var value = face * (1 - eyes) * (1 - brows) * (1 - lips);
                if (stats is not null && value > 0.001)
                {
                    var i = (((int)py * image.Width) + (int)px) * 3;
                    value *= stats.Probability(image.Data[i], image.Data[i + 1], image.Data[i + 2]);
                }

                mask[(y * w) + x] = (float)value;
            }
        }

        return mask;
    }

    /// <summary>Where the whites and the iris of one eye can be brightened (a soft ellipse on the eye).</summary>
    public static double EyeWeight(FaceGeometry g, (double X, double Y) eye, double px, double py) => g.EllipseAt(eye, 0.31 * g.D, 0.15 * g.D, px, py, 0.45);

    /// <summary>Where teeth can be (a soft ellipse on the mouth; the pixels inside are told apart from lips by their colour).</summary>
    public static double MouthWeight(FaceGeometry g, double px, double py) => g.EllipseAt(g.Mouth, 0.56 * g.MouthWidth, 0.42 * g.MouthWidth, px, py, 0.5);

    /// <summary>This person's skin colour (Lab mean and spread) measured on the cheeks and the nose bridge, so any skin tone works and hair does not.</summary>
    public static SkinColour? SkinStatistics(RgbImage image, FaceGeometry g)
    {
        var points = new List<(double X, double Y)>
        {
            (g.EyeA.X + (g.V.X * 0.78 * g.D) - (g.U.X * 0.08 * g.D), g.EyeA.Y + (g.V.Y * 0.78 * g.D) - (g.U.Y * 0.08 * g.D)),
            (g.EyeB.X + (g.V.X * 0.78 * g.D) + (g.U.X * 0.08 * g.D), g.EyeB.Y + (g.V.Y * 0.78 * g.D) + (g.U.Y * 0.08 * g.D)),
            (g.Mid.X + (g.V.X * 0.25 * g.D), g.Mid.Y + (g.V.Y * 0.25 * g.D)),
            (g.Mid.X - (g.V.X * 0.55 * g.D), g.Mid.Y - (g.V.Y * 0.55 * g.D)),
        };
        double sl = 0, sa = 0, sb = 0, ql = 0, qa = 0, qb = 0;
        var n = 0;
        var radius = Math.Max(2, 0.1 * g.D);
        foreach (var (cx, cy) in points)
        {
            for (var y = (int)(cy - radius); y <= (int)(cy + radius); y++)
            {
                for (var x = (int)(cx - radius); x <= (int)(cx + radius); x++)
                {
                    if (x < 0 || y < 0 || x >= image.Width || y >= image.Height || ((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) > radius * radius)
                    {
                        continue;
                    }

                    var i = ((y * image.Width) + x) * 3;
                    var (l, a, b) = ColorSpace.ToLab(image.Data[i], image.Data[i + 1], image.Data[i + 2]);
                    sl += l;
                    sa += a;
                    sb += b;
                    ql += l * l;
                    qa += a * a;
                    qb += b * b;
                    n++;
                }
            }
        }

        if (n < 16)
        {
            return null;
        }

        double Std(double s, double q) => Math.Sqrt(Math.Max(0, (q / n) - ((s / n) * (s / n))));
        return new SkinColour(sl / n, sa / n, sb / n, Math.Max(7, Std(sl, ql)), Math.Max(3.5, Math.Max(Std(sa, qa), Std(sb, qb))));
    }

    /// <summary>Colour of the skin of one face: how far a pixel is from it decides if it is skin (a blemish is close; hair, a hat or the wall are not).</summary>
    public sealed record SkinColour(double L, double A, double B, double SigmaL, double SigmaAb)
    {
        public double Probability(byte r, byte g, byte b)
        {
            var (l, a, bb) = ColorSpace.ToLab(r, g, b);
            var dl = (l - L) / (SigmaL * 3);
            var dab = Math.Sqrt(((a - A) * (a - A)) + ((bb - B) * (bb - B))) / (SigmaAb * 3);
            var p = Math.Exp(-0.5 * ((dl * dl) + (dab * dab)));
            return Smooth(p, 0.12, 0.55);
        }
    }
}

/// <summary>
/// Portrait retouching on every chosen face: skin smoothing that keeps the pores, eye brightening and teeth whitening. All masks come from the 5 landmarks
/// of YuNet and the colour of the face's own skin, so nothing outside the face is touched and the eyes, brows, lips and hair keep their detail.
/// </summary>
public static class PortraitEngine
{
    /// <summary>Faces with the eyes closer than this (pixels) are too small to retouch without it showing.</summary>
    public const double MinEyeDistance = 14;

    /// <summary>The faces from left to right (by the centre of the box) that are big enough to retouch; the order the <c>faces</c> choice counts.</summary>
    public static List<DetectedFace> OrderFaces(IReadOnlyList<DetectedFace> faces, int width, int height)
    {
        return faces.Where(f => f.Landmarks.Length >= 10 && Math.Max(f.W * width, f.H * height) >= 0.02 * Math.Max(width, height)).OrderBy(f => f.X + (f.W / 2)).ToList();
    }

    /// <summary>
    /// The faces the settings choose. Centres (the editor's choice) pick the nearest detected face each, one face per centre, and only when the centre lies
    /// within the face's own size; a centre that matches nobody retouches nobody. Without centres the old left-to-right indices apply; without either, every face.
    /// </summary>
    public static List<DetectedFace> ChooseFaces(IReadOnlyList<DetectedFace> ordered, PortraitRetouch settings, int width, int height)
    {
        if (settings.Centers is not { Count: > 0 } centers)
        {
            return settings.Faces is { Count: > 0 } list ? ordered.Where((_, i) => list.Contains(i)).ToList() : ordered.ToList();
        }

        var taken = new HashSet<int>();
        foreach (var c in centers)
        {
            var best = -1;
            var bestDistance = double.MaxValue;
            for (var i = 0; i < ordered.Count; i++)
            {
                var f = ordered[i];
                var dx = (c.X - (f.X + (f.W / 2.0))) * width;
                var dy = (c.Y - (f.Y + (f.H / 2.0))) * height;
                var distance = Math.Sqrt((dx * dx) + (dy * dy));
                var reach = 0.6 * Math.Max(f.W * width, f.H * height);
                if (distance <= reach && distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            if (best >= 0)
            {
                taken.Add(best);
            }
        }

        return ordered.Where((_, i) => taken.Contains(i)).ToList();
    }

    /// <summary>The photo retouched, or null when no face qualifies (so nothing changes).</summary>
    public static RgbImage? Apply(RgbImage image, IReadOnlyList<DetectedFace> detected, PortraitRetouch settings)
    {
        var skin = RetouchPolicy.SkinAmount(settings);
        var eyes = RetouchPolicy.EyesAmount(settings);
        var teeth = RetouchPolicy.TeethAmount(settings);
        var ordered = OrderFaces(detected, image.Width, image.Height);
        var chosen = ChooseFaces(ordered, settings, image.Width, image.Height);
        var work = (byte[])image.Data.Clone();
        var source = new RgbImage(image.Width, image.Height, (byte[])image.Data.Clone());
        var changed = false;
        foreach (var face in chosen)
        {
            if (FaceGeometry.From(face, image.Width, image.Height) is not { } g || g.D < MinEyeDistance)
            {
                continue;
            }

            if (skin > 0.001)
            {
                SmoothSkin(source, work, g, skin);
                changed = true;
            }

            if (eyes > 0.001)
            {
                BrightenEyes(work, image.Width, image.Height, g, eyes);
                changed = true;
            }

            if (teeth > 0.001)
            {
                WhitenTeeth(work, image.Width, image.Height, g, teeth);
                changed = true;
            }

            // Later faces read the pixels the earlier ones left, so overlapping faces do not undo each other.
            Buffer.BlockCopy(work, 0, source.Data, 0, work.Length);
        }

        if (!changed)
        {
            return null;
        }

        return new RgbImage(image.Width, image.Height, work);
    }

    private static (int X0, int Y0, int W, int H) FaceWindow(FaceGeometry g, int width, int height, int margin)
    {
        var cx = g.Mid.X + (g.V.X * 0.42 * g.D);
        var cy = g.Mid.Y + (g.V.Y * 0.42 * g.D);
        var radius = (1.5 * g.D) + margin;
        var x0 = Math.Max(0, (int)Math.Floor(cx - radius));
        var y0 = Math.Max(0, (int)Math.Floor(cy - radius));
        var x1 = Math.Min(width - 1, (int)Math.Ceiling(cx + radius));
        var y1 = Math.Min(height - 1, (int)Math.Ceiling(cy + radius));
        return (x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>
    /// Frequency separation with edge-preserving filters. The photo is split into coarse tone (a wide guided filter), the medium layer (blotches, redness,
    /// small blemishes) and the fine layer (pores and grain). The medium layer is turned down with the amount, the fine one is kept almost whole, and
    /// fine details that are far stronger than the skin's own texture (spots, not pores) are softened.
    /// </summary>
    public static void SmoothSkin(RgbImage source, byte[] target, FaceGeometry g, double amount)
    {
        var rBig = Math.Max(3, (int)Math.Round(0.1 * g.D));
        var rSmall = Math.Max(1, (int)Math.Round(0.02 * g.D));
        var (x0, y0, w, h) = FaceWindow(g, source.Width, source.Height, rBig + 2);
        var mask = PortraitMasks.Skin(source, g, x0, y0, w, h);
        var luma = new float[w * h];
        var channels = new float[3][];
        for (var c = 0; c < 3; c++)
        {
            channels[c] = new float[w * h];
        }

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (((y0 + y) * source.Width) + x0 + x) * 3;
                var o = (y * w) + x;
                channels[0][o] = source.Data[i];
                channels[1][o] = source.Data[i + 1];
                channels[2][o] = source.Data[i + 2];
                luma[o] = (0.299f * source.Data[i]) + (0.587f * source.Data[i + 1]) + (0.114f * source.Data[i + 2]);
            }
        }

        var guideFine = new GuidedFilter.Guide(luma, w, h, rSmall, 30f);
        var guideCoarse = new GuidedFilter.Guide(luma, w, h, rBig, 160f + (200f * (float)amount));
        var low1 = new float[3][];
        var low2 = new float[3][];
        for (var c = 0; c < 3; c++)
        {
            low1[c] = guideFine.Filter(channels[c]);
            low2[c] = guideCoarse.Filter(channels[c]);
        }

        // Typical strength of the fine layer around each pixel, to tell pores from spots.
        var fineLuma = new float[w * h];
        for (var o = 0; o < fineLuma.Length; o++)
        {
            var t = (0.299f * (channels[0][o] - low1[0][o])) + (0.587f * (channels[1][o] - low1[1][o])) + (0.114f * (channels[2][o] - low1[2][o]));
            fineLuma[o] = t * t;
        }

        var deviation = GuidedFilter.Box(fineLuma, w, h, Math.Max(2, rBig));
        var keepMedium = 1f - (0.92f * (float)amount);
        var keepFine = 1f - (0.28f * (float)amount);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var o = (y * w) + x;
                var m = mask[o];
                if (m <= 0.002f)
                {
                    continue;
                }

                var fine0 = channels[0][o] - low1[0][o];
                var fine1 = channels[1][o] - low1[1][o];
                var fine2 = channels[2][o] - low1[2][o];
                var strength = Math.Abs((0.299f * fine0) + (0.587f * fine1) + (0.114f * fine2));
                var sigma = MathF.Sqrt(deviation[o]);
                var excess = Math.Max(0f, (strength / ((2.2f * sigma) + 2f)) - 1f);
                var soften = 1f / (1f + (4f * (float)amount * excess * excess));
                var i = (((y0 + y) * source.Width) + x0 + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    var fine = channels[c][o] - low1[c][o];
                    var medium = low1[c][o] - low2[c][o];
                    var retouched = low2[c][o] + (medium * keepMedium) + (fine * keepFine * soften);
                    var value = channels[c][o] + ((retouched - channels[c][o]) * m);
                    target[i + c] = (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
                }
            }
        }
    }

    /// <summary>Whites of the eyes a little whiter and less yellow, the iris a touch lighter and richer; the pupil, lashes and lids keep their darkness.</summary>
    public static void BrightenEyes(byte[] pixels, int width, int height, FaceGeometry g, double amount)
    {
        foreach (var eye in new[] { g.EyeA, g.EyeB })
        {
            var r = (int)Math.Ceiling(0.45 * g.D);
            for (var y = Math.Max(0, (int)eye.Y - r); y <= Math.Min(height - 1, (int)eye.Y + r); y++)
            {
                for (var x = Math.Max(0, (int)eye.X - r); x <= Math.Min(width - 1, (int)eye.X + r); x++)
                {
                    var w = PortraitMasks.EyeWeight(g, eye, x + 0.5, y + 0.5);
                    if (w <= 0.002)
                    {
                        continue;
                    }

                    var i = ((y * width) + x) * 3;
                    var (l, a, b) = ColorSpace.ToLab(pixels[i], pixels[i + 1], pixels[i + 2]);
                    var chroma = Math.Sqrt((a * a) + (b * b));
                    var sclera = PortraitMasks.Smooth(l, 52, 78) * (1 - PortraitMasks.Smooth(chroma, 14, 36));
                    var iris = PortraitMasks.Smooth(l, 9, 24) * (1 - PortraitMasks.Smooth(l, 58, 74));
                    var k = amount * w;
                    var l2 = l + (k * ((13 * sclera * (1 - (l / 108))) + (8 * iris)));
                    var chromaScale = 1 - (0.4 * k * sclera) + (0.3 * k * iris);
                    Write(pixels, i, l2, a * chromaScale, b * chromaScale);
                }
            }
        }
    }

    /// <summary>Teeth whiter and less yellow: only the pixels inside the mouth that are bright and nearly colourless (so lips, gums and skin are not touched).</summary>
    public static void WhitenTeeth(byte[] pixels, int width, int height, FaceGeometry g, double amount)
    {
        var r = (int)Math.Ceiling(0.62 * g.MouthWidth);
        for (var y = Math.Max(0, (int)g.Mouth.Y - r); y <= Math.Min(height - 1, (int)g.Mouth.Y + r); y++)
        {
            for (var x = Math.Max(0, (int)g.Mouth.X - r); x <= Math.Min(width - 1, (int)g.Mouth.X + r); x++)
            {
                var w = PortraitMasks.MouthWeight(g, x + 0.5, y + 0.5);
                if (w <= 0.002)
                {
                    continue;
                }

                var i = ((y * width) + x) * 3;
                var (l, a, b) = ColorSpace.ToLab(pixels[i], pixels[i + 1], pixels[i + 2]);
                var chroma = Math.Sqrt((a * a) + (b * b));
                var tooth = PortraitMasks.Smooth(l, 46, 66) * (1 - PortraitMasks.Smooth(chroma, 17, 36)) * (1 - PortraitMasks.Smooth(a, 8, 17)) * w;
                if (tooth <= 0.002)
                {
                    continue;
                }

                var k = amount * tooth;
                Write(pixels, i, l + (9 * k * (1 - (l / 104))), a * (1 - (0.45 * k)), b * (1 - (0.8 * k)));
            }
        }
    }

    private static void Write(byte[] pixels, int i, double l, double a, double b)
    {
        Span<byte> rgb = stackalloc byte[3];
        ColorSpace.ToRgb(Math.Clamp(l, 0, 100), a, b, rgb);
        pixels[i] = rgb[0];
        pixels[i + 1] = rgb[1];
        pixels[i + 2] = rgb[2];
    }
}
