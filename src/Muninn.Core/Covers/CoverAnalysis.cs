using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>A place for the title, as fractions of a panel.</summary>
public sealed record TitleZone(string Id, double X, double Y, double W, double H)
{
    public NRect ToRect() => new(X, Y, W, H);
}

/// <summary>What the covers need to know about a picture: where the important things are, how bright it is, which colours it has.</summary>
public static class CoverAnalysis
{
    public const int Grid = 32;

    /// <summary>A small grey copy (long side 64) used for the measures below.</summary>
    private static (float[] Luma, int W, int H) Gray(SKBitmap bitmap, int side)
    {
        var scale = (double)side / Math.Max(bitmap.Width, bitmap.Height);
        var w = Math.Max(2, (int)Math.Round(bitmap.Width * scale));
        var h = Math.Max(2, (int)Math.Round(bitmap.Height * scale));
        using var small = bitmap.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) ?? throw new InvalidOperationException("resize failed");
        var luma = new float[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var c = small.GetPixel(x, y);
                luma[(y * w) + x] = ((0.2126f * c.Red) + (0.7152f * c.Green) + (0.0722f * c.Blue)) / 255f;
            }
        }

        return (luma, w, h);
    }

    /// <summary>
    /// How much each cell of a Grid x Grid map of the picture matters, 0..1 (row-major): detail (edges) up to 0.45, the subject up to 0.85 and faces 1.0.
    /// A title goes where the sum is low.
    /// </summary>
    public static float[] Importance(SKBitmap bitmap, CoverImage info)
    {
        var map = new float[Grid * Grid];
        var (luma, w, h) = Gray(bitmap, 96);
        var energy = new float[Grid * Grid];
        var count = new int[Grid * Grid];
        for (var y = 1; y < h - 1; y++)
        {
            for (var x = 1; x < w - 1; x++)
            {
                var gx = luma[(y * w) + x + 1] - luma[(y * w) + x - 1];
                var gy = luma[((y + 1) * w) + x] - luma[((y - 1) * w) + x];
                var cell = (Math.Min(Grid - 1, y * Grid / h) * Grid) + Math.Min(Grid - 1, x * Grid / w);
                energy[cell] += MathF.Sqrt((gx * gx) + (gy * gy));
                count[cell]++;
            }
        }

        var values = new List<float>();
        for (var i = 0; i < energy.Length; i++)
        {
            energy[i] = count[i] > 0 ? energy[i] / count[i] : 0;
            values.Add(energy[i]);
        }

        values.Sort();
        var p95 = Math.Max(0.02f, values[(int)(values.Count * 0.95)]);
        for (var i = 0; i < map.Length; i++)
        {
            map[i] = Math.Min(0.45f, energy[i] / p95 * 0.45f);
        }

        if (info.SubjectMask is { Count: > 0 } rows)
        {
            for (var gy = 0; gy < Grid; gy++)
            {
                var row = rows[Math.Min(rows.Count - 1, gy * rows.Count / Grid)];
                if (string.IsNullOrEmpty(row))
                {
                    // a damaged mask from a saved cover: an empty row adds nothing
                    continue;
                }

                for (var gx = 0; gx < Grid; gx++)
                {
                    var ch = row[Math.Min(row.Length - 1, gx * row.Length / Grid)];
                    var v = Math.Clamp(ch - '0', 0, 9) / 9f * 0.85f;
                    map[(gy * Grid) + gx] = Math.Max(map[(gy * Grid) + gx], v);
                }
            }
        }
        else if (info.Subject is { } subject)
        {
            Paint(map, subject, 0.85f, ellipse: true);
        }

        foreach (var face in info.Faces)
        {
            Paint(map, face.Grow(0.35), 1f, ellipse: true);
        }

        return map;
    }

    private static void Paint(float[] map, NRect box, float value, bool ellipse)
    {
        for (var gy = 0; gy < Grid; gy++)
        {
            for (var gx = 0; gx < Grid; gx++)
            {
                var cx = (gx + 0.5) / Grid;
                var cy = (gy + 0.5) / Grid;
                var inside = cx >= box.X && cx <= box.Right && cy >= box.Y && cy <= box.Bottom;
                if (inside && ellipse && box.W > 0 && box.H > 0)
                {
                    var dx = (cx - box.CenterX) / (box.W / 2);
                    var dy = (cy - box.CenterY) / (box.H / 2);
                    inside = (dx * dx) + (dy * dy) <= 1.15;
                }

                if (inside)
                {
                    map[(gy * Grid) + gx] = Math.Max(map[(gy * Grid) + gx], value);
                }
            }
        }
    }

    /// <summary>Mean importance of an area given as fractions of the picture.</summary>
    public static double MeanImportance(float[] map, NRect area)
    {
        double sum = 0;
        var n = 0;
        for (var gy = 0; gy < Grid; gy++)
        {
            for (var gx = 0; gx < Grid; gx++)
            {
                var cx = (gx + 0.5) / Grid;
                var cy = (gy + 0.5) / Grid;
                if (cx >= area.X && cx <= area.Right && cy >= area.Y && cy <= area.Bottom)
                {
                    sum += map[(gy * Grid) + gx];
                    n++;
                }
            }
        }

        return n == 0 ? 0 : sum / n;
    }

    /// <summary>The part of the picture a frame of this shape shows with this crop, as fractions of the picture.</summary>
    public static NRect Visible(CoverImage image, double frameAspect)
    {
        var w = Math.Max(1, image.Width);
        var h = Math.Max(1, image.Height);
        var imageAspect = (double)w / h;
        double vw;
        double vh;
        if (imageAspect > frameAspect)
        {
            vh = 1;
            vw = frameAspect / imageAspect;
        }
        else
        {
            vw = 1;
            vh = imageAspect / frameAspect;
        }

        var zoom = Math.Max(1, image.Crop.Zoom);
        vw /= zoom;
        vh /= zoom;
        var x = Math.Clamp(image.Crop.X - (vw / 2), 0, 1 - vw);
        var y = Math.Clamp(image.Crop.Y - (vh / 2), 0, 1 - vh);
        return new NRect(x, y, vw, vh);
    }

    /// <summary>The zone chosen for a title, what it costs, and whether it is clear: no face under it, no busy subject.</summary>
    public sealed record ZoneChoice(TitleZone Zone, double Cost, bool Clear);

    /// <summary>
    /// Picks the zone of the panel where a title disturbs the picture least. The cost of a zone is its mean importance, plus a heavy price in proportion to
    /// how much of a face it covers; the order of the list breaks ties (the first zone is the style's preferred one). A zone is <c>Clear</c> when no face
    /// (with a margin for hair and chin) is under it and the subject does not fill it: only then may the title be drawn over the picture.
    /// </summary>
    public static ZoneChoice ChooseZone(IReadOnlyList<TitleZone> zones, float[] importance, CoverImage image, double frameAspect)
    {
        var visible = Visible(image, frameAspect);
        ZoneChoice? best = null;
        for (var i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            var inImage = new NRect(visible.X + (z.X * visible.W), visible.Y + (z.Y * visible.H), z.W * visible.W, z.H * visible.H);
            var mean = MeanImportance(importance, inImage);
            var cost = mean + (i * 0.015);
            var faceHit = false;
            foreach (var face in image.Faces)
            {
                var grown = face.Grow(0.12);
                var overlap = grown.Overlap(inImage);
                if (overlap > 0)
                {
                    faceHit = true;
                    cost += 4 * overlap / Math.Max(1e-6, grown.W * grown.H);
                }
            }

            var subjectShare = image.Subject is { } subject ? subject.Overlap(inImage) / Math.Max(1e-6, inImage.W * inImage.H) : 0;
            if (subjectShare > 0.3)
            {
                cost += subjectShare;
            }

            var clear = !faceHit && mean <= 0.5 && subjectShare <= 0.3;
            if (best is null || cost < best.Cost)
            {
                best = new ZoneChoice(z, cost, clear);
            }
        }

        return best ?? new ZoneChoice(zones[0], double.MaxValue, false);
    }

    // ---------------- colour ----------------

    public static double Luminance(SKColor c)
    {
        static double Lin(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Lin(c.Red)) + (0.7152 * Lin(c.Green)) + (0.0722 * Lin(c.Blue));
    }

    /// <summary>WCAG contrast ratio, 1..21.</summary>
    public static double Contrast(SKColor a, SKColor b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var hi = Math.Max(la, lb);
        var lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>The minimum contrast ratio a title must reach (WCAG AA for normal text).</summary>
    public const double MinContrast = 4.5;

    /// <summary>
    /// The text colour and the veil that make a title readable on a background: the preferred colour when it already has the contrast, else white or
    /// near-black, else the preferred colour with a veil of the opposite tone darkened step by step until the ratio is reached. <paramref name="background"/> is
    /// the worst case of the area behind the text (see <see cref="WorstCase"/>).
    /// </summary>
    public static (SKColor Text, SKColor Veil, double VeilAlpha) ReadableOn(SKColor background, SKColor preferred)
    {
        var dark = new SKColor(17, 17, 17);
        var light = new SKColor(250, 250, 250);
        foreach (var candidate in new[] { preferred, light, dark })
        {
            if (Contrast(candidate, background) >= MinContrast)
            {
                return (candidate, SKColors.Black, 0);
            }
        }

        // No colour reaches it: keep the preferred one when light (or white) and darken the area with a veil.
        var text = Luminance(preferred) > 0.4 ? preferred : light;
        var veil = SKColors.Black;
        if (Luminance(text) < 0.4)
        {
            text = dark;
            veil = SKColors.White;
        }

        for (var alpha = 0.05; alpha <= 0.95; alpha += 0.05)
        {
            var mixed = Mix(background, veil, alpha);
            if (Contrast(text, mixed) >= MinContrast)
            {
                return (text, veil, alpha);
            }
        }

        return (text, veil, 0.95);
    }

    /// <summary>The strength of a black veil that makes <paramref name="text"/> reach the contrast rule on <paramref name="background"/> (0 when it already does, 0.9 at most).</summary>
    public static double VeilFor(SKColor background, SKColor text)
    {
        for (var alpha = 0.0; alpha <= 0.9; alpha += 0.05)
        {
            if (Contrast(text, Mix(background, SKColors.Black, alpha)) >= MinContrast)
            {
                return alpha;
            }
        }

        return 0.9;
    }

    public static SKColor Mix(SKColor a, SKColor b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + ((y - x) * t)), 0, 255);
        return new SKColor(M(a.Red, b.Red), M(a.Green, b.Green), M(a.Blue, b.Blue));
    }

    /// <summary>
    /// The colour of the area that is hardest for the given kind of text: the 85th percentile of brightness for light text (bright spots hurt),
    /// the 15th for dark text. The area is in fractions of the picture.
    /// </summary>
    public static SKColor WorstCase(SKBitmap bitmap, NRect area, bool lightText)
    {
        var x0 = Math.Clamp((int)(area.X * bitmap.Width), 0, bitmap.Width - 1);
        var x1 = Math.Clamp((int)(area.Right * bitmap.Width), x0 + 1, bitmap.Width);
        var y0 = Math.Clamp((int)(area.Y * bitmap.Height), 0, bitmap.Height - 1);
        var y1 = Math.Clamp((int)(area.Bottom * bitmap.Height), y0 + 1, bitmap.Height);
        var stepX = Math.Max(1, (x1 - x0) / 24);
        var stepY = Math.Max(1, (y1 - y0) / 24);
        var samples = new List<(double L, SKColor C)>();
        for (var y = y0; y < y1; y += stepY)
        {
            for (var x = x0; x < x1; x += stepX)
            {
                var c = bitmap.GetPixel(x, y);
                samples.Add((Luminance(c), c));
            }
        }

        samples.Sort((a, b) => a.L.CompareTo(b.L));
        var index = (int)Math.Clamp((lightText ? 0.85 : 0.15) * (samples.Count - 1), 0, samples.Count - 1);
        return samples[index].C;
    }

    public static SKColor Parse(string hex)
    {
        return SKColor.TryParse(hex, out var c) ? c : SKColors.Black;
    }

    public static string Hex(SKColor c) => $"#{c.Red:x2}{c.Green:x2}{c.Blue:x2}";

    // ---------------- palette ----------------

    /// <summary>Five palettes drawn from the picture (three from its own colours, a neutral one with its vivid colour, and the Muninn carmine), the first being the best match.</summary>
    public static List<CoverPalette> PaletteVariants(SKBitmap bitmap)
    {
        var clusters = Clusters(bitmap, 5);
        var list = new List<CoverPalette>();
        foreach (var c in clusters.Take(3))
        {
            list.Add(PaletteFor(c.Color, Vivid(clusters, c.Color)));
        }

        var vivid = Vivid(clusters, clusters[0].Color);
        list.Add(new CoverPalette { Bg = "#121212", Ink = "#f5f5f5", Accent = Hex(vivid), Paper = "#f4f4f2", PaperInk = "#161616" });
        list.Add(new CoverPalette());
        return list;
    }

    private static CoverPalette PaletteFor(SKColor dominant, SKColor accent)
    {
        dominant.ToHsl(out var h, out var s, out _);
        var bg = SKColor.FromHsl(h, Math.Clamp(s * 0.8f, 8, 45), 9f);
        var paper = SKColor.FromHsl(h, Math.Clamp(s * 0.7f, 6, 30), 93f);
        var inkHsl = SKColor.FromHsl(h, Math.Clamp(s * 0.3f, 0, 12), 96f);
        var paperInk = SKColor.FromHsl(h, Math.Clamp(s * 0.5f, 0, 25), 10f);
        return new CoverPalette { Bg = Hex(bg), Ink = Hex(inkHsl), Accent = Hex(accent), Paper = Hex(paper), PaperInk = Hex(paperInk) };
    }

    /// <summary>The most vivid colour among the clusters, brought to a mid lightness so it works on both backgrounds.</summary>
    private static SKColor Vivid(List<(SKColor Color, double Weight)> clusters, SKColor fallback)
    {
        SKColor best = fallback;
        var bestScore = -1.0;
        foreach (var (color, weight) in clusters)
        {
            color.ToHsl(out _, out var s, out var l);
            var score = (s / 100.0) * (1 - (Math.Abs(l - 55) / 55.0)) * (0.5 + Math.Sqrt(weight));
            if (score > bestScore)
            {
                bestScore = score;
                best = color;
            }
        }

        best.ToHsl(out var bh, out var bs, out _);
        return SKColor.FromHsl(bh, Math.Clamp(bs, 55, 95), 58f);
    }

    /// <summary>K-means on a small copy, started from the most distant colours so the result does not change from run to run. Heaviest cluster first.</summary>
    public static List<(SKColor Color, double Weight)> Clusters(SKBitmap bitmap, int k)
    {
        var scale = 48.0 / Math.Max(bitmap.Width, bitmap.Height);
        var w = Math.Max(2, (int)Math.Round(bitmap.Width * scale));
        var h = Math.Max(2, (int)Math.Round(bitmap.Height * scale));
        using var small = bitmap.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) ?? throw new InvalidOperationException("resize failed");
        var pixels = new List<(double R, double G, double B)>();
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var c = small.GetPixel(x, y);
                pixels.Add((c.Red, c.Green, c.Blue));
            }
        }

        var centres = new List<(double R, double G, double B)> { pixels[pixels.Count / 2] };
        while (centres.Count < k)
        {
            var far = pixels.OrderByDescending(p => centres.Min(c => Dist(p, c))).First();
            centres.Add(far);
        }

        var assign = new int[pixels.Count];
        for (var iteration = 0; iteration < 8; iteration++)
        {
            for (var i = 0; i < pixels.Count; i++)
            {
                var best = 0;
                var bd = double.MaxValue;
                for (var c = 0; c < centres.Count; c++)
                {
                    var d = Dist(pixels[i], centres[c]);
                    if (d < bd)
                    {
                        bd = d;
                        best = c;
                    }
                }

                assign[i] = best;
            }

            for (var c = 0; c < centres.Count; c++)
            {
                var members = Enumerable.Range(0, pixels.Count).Where(i => assign[i] == c).ToList();
                if (members.Count > 0)
                {
                    centres[c] = (members.Average(i => pixels[i].R), members.Average(i => pixels[i].G), members.Average(i => pixels[i].B));
                }
            }
        }

        return centres.Select((c, i) => (Color: new SKColor((byte)c.R, (byte)c.G, (byte)c.B), Weight: assign.Count(a => a == i) / (double)pixels.Count))
            .Where(c => c.Weight > 0).OrderByDescending(c => c.Weight).ToList();
    }

    private static double Dist((double R, double G, double B) a, (double R, double G, double B) b)
    {
        return ((a.R - b.R) * (a.R - b.R)) + ((a.G - b.G) * (a.G - b.G)) + ((a.B - b.B) * (a.B - b.B));
    }

    // ---------------- simple quality (when the analysis models are not there) ----------------

    /// <summary>Sharpness 0..1: variance of the Laplacian on a 256 px copy, log scaled.</summary>
    public static double Sharpness(SKBitmap bitmap)
    {
        var (luma, w, h) = Gray(bitmap, 256);
        double sum = 0;
        double sum2 = 0;
        var n = 0;
        for (var y = 1; y < h - 1; y++)
        {
            for (var x = 1; x < w - 1; x++)
            {
                var l = (4 * luma[(y * w) + x]) - luma[(y * w) + x - 1] - luma[(y * w) + x + 1] - luma[((y - 1) * w) + x] - luma[((y + 1) * w) + x];
                sum += l;
                sum2 += l * l;
                n++;
            }
        }

        var variance = n == 0 ? 0 : (sum2 / n) - ((sum / n) * (sum / n));
        return Math.Clamp((Math.Log10((variance * 1000) + 1) / 3.0), 0, 1);
    }

    /// <summary>A rough 0..1 score of how well a frame or a photo suits a cover: sharp, well exposed, colourful, not flat. The fallback when no aesthetic score exists.</summary>
    public static double QualityScore(SKBitmap bitmap)
    {
        var (luma, _, _) = Gray(bitmap, 64);
        var mean = luma.Average();
        var variance = luma.Average(l => (l - mean) * (l - mean));
        var exposure = 1 - Math.Min(1, Math.Abs(mean - 0.5) * 2);
        var contrast = Math.Min(1, Math.Sqrt(variance) / 0.25);
        var colour = Clusters(bitmap, 3).Select(c =>
        {
            c.Color.ToHsl(out _, out var s, out _);
            return s / 100.0 * c.Weight;
        }).Sum();
        return Math.Clamp((0.4 * Sharpness(bitmap)) + (0.25 * exposure) + (0.2 * contrast) + (0.15 * Math.Min(1, colour * 1.6)), 0, 1);
    }
}
