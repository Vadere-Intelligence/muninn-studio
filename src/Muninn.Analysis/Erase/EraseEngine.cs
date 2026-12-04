using Muninn.Analysis.Imaging;

namespace Muninn.Analysis.Erase;

/// <summary>Tuning of <see cref="EraseEngine"/>.</summary>
public sealed record EraseSettings
{
    /// <summary>Window around the hole as a multiple of the hole's long side.</summary>
    public double Context { get; init; } = 2.5;

    /// <summary>Smallest window in photo pixels: small holes are filled at the photo's own resolution.</summary>
    public int MinSide { get; init; } = 512;

    /// <summary>Width in pixels of the soft edge inside the mask; 0 or less picks 0.75 of <see cref="GrowPixels"/> (at least 2).</summary>
    public double Feather { get; init; }

    /// <summary>How far the mask was grown, in photo pixels (only used to pick the feather width).</summary>
    public double GrowPixels { get; init; } = 6;

    /// <summary>A hole at least this many times longer than wide is filled piece by piece.</summary>
    public double SplitRatio { get; init; } = 3;

    /// <summary>Shift the filled colours so they meet the colours just outside the hole.</summary>
    public bool MatchColour { get; init; } = true;

    /// <summary>Copy the fine texture of the surroundings into the filled area (see <see cref="TextureTransfer"/>): crisp brick, stucco and pavement instead of a soft fill.</summary>
    public bool TransferTexture { get; init; } = true;

    /// <summary>Add noise to the filled area so its grain matches the photo's.</summary>
    public bool MatchGrain { get; init; } = true;
}

/// <summary>
/// Removes the masked area of a photo: crops a window around each hole, lets the <see cref="IInpainter"/> fill it at its own resolution, scales the
/// answer back, matches colour and grain to the surroundings and pastes it over the full-resolution photo through a feathered mask, so no pixel
/// outside the mask is ever touched.
/// </summary>
public static class EraseEngine
{
    /// <summary>Returns the photo with every masked pixel filled. <paramref name="mask"/> is the final (already grown) mask, one byte per pixel.</summary>
    public static RgbImage Fill(RgbImage image, byte[] mask, IInpainter inpainter, EraseSettings settings, CancellationToken ct = default, Action<int, int>? onWindow = null)
    {
        var w = image.Width;
        var h = image.Height;
        var work = (byte[])image.Data.Clone();
        var pending = (byte[])mask.Clone();
        var minPixels = Math.Max(4, (int)(w * (long)h / 200000));
        var windows = new List<CropWindow>();
        foreach (var component in MaskOps.Components(mask, w, h, minPixels))
        {
            if (MaskOps.Bounds(component, w, h) is not { } box)
            {
                continue;
            }

            foreach (var piece in Pieces(box, settings, w, h))
            {
                windows.Add(CropWindow.Around(piece.X0, piece.Y0, piece.X1, piece.Y1, w, h, settings.Context, settings.MinSide));
            }
        }

        for (var i = 0; i < windows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            onWindow?.Invoke(i, windows.Count);
            FillWindow(work, w, h, pending, windows[i], inpainter, settings, ct);
        }

        return new RgbImage(w, h, work) { OriginalWidth = image.OriginalWidth, OriginalHeight = image.OriginalHeight };
    }

    /// <summary>
    /// A long thin hole (a pole, a wire) would need a window as long as the hole, shrunk to the model's size and soft. It is cut into short pieces
    /// along its length instead, each filled in a window of its own at the photo's resolution, one after the other.
    /// </summary>
    public static List<(int X0, int Y0, int X1, int Y1)> Pieces((int X0, int Y0, int X1, int Y1) box, EraseSettings settings, int width, int height)
    {
        var bw = box.X1 - box.X0 + 1;
        var bh = box.Y1 - box.Y0 + 1;
        var longSide = Math.Max(bw, bh);
        var shortSide = Math.Min(bw, bh);
        if (longSide < settings.MinSide * 0.9 || longSide < shortSide * settings.SplitRatio)
        {
            return new List<(int, int, int, int)> { box };
        }

        var piece = Math.Max((int)(shortSide * 3), (int)(settings.MinSide * 0.45));
        var count = (int)Math.Ceiling(longSide / (double)piece);
        var pieces = new List<(int, int, int, int)>();
        for (var i = 0; i < count; i++)
        {
            var from = i * longSide / count;
            var to = ((i + 1) * longSide / count) - 1;
            pieces.Add(bw >= bh ? (box.X0 + from, box.Y0, box.X0 + to, box.Y1) : (box.X0, box.Y0 + from, box.X1, box.Y0 + to));
        }

        return pieces;
    }

    private static void FillWindow(byte[] work, int w, int h, byte[] pending, CropWindow window, IInpainter inpainter, EraseSettings settings, CancellationToken ct)
    {
        var side = window.Side;
        var n = inpainter.InputSize;
        var hole = new byte[side * side];
        var any = false;
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var v = pending[((window.Y + y) * w) + window.X + x];
                hole[(y * side) + x] = v;
                any |= v != 0;
            }
        }

        if (!any)
        {
            return;
        }

        var original = new float[side * side * 3];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var s = (((window.Y + y) * w) + window.X + x) * 3;
                var d = ((y * side) + x) * 3;
                original[d] = work[s];
                original[d + 1] = work[s + 1];
                original[d + 2] = work[s + 2];
            }
        }

        // What the model sees: the window at its input size, the hole grown by one pixel so the shrinking never leaves a rim of the object.
        var input = ToImage(Resize(original, side, side, n, n), n, n);
        var inputMask = MaskOps.Dilate(MaskOps.Resize(hole, side, side, n, n), n, n, 1);
        var answer = inpainter.Inpaint(input, inputMask, ct);
        var fill = Resize(ToFloat(answer), n, n, side, side);

        var insideDistance = MaskOps.Distance(hole, side, side, false);
        var outsideDistance = MaskOps.Distance(hole, side, side, true);
        if (settings.MatchColour)
        {
            MatchColour(original, fill, hole, insideDistance, outsideDistance, side);
        }

        if (settings.TransferTexture)
        {
            TextureTransfer.Apply(original, fill, hole, side, n, (window.X * 31) + window.Y + 5, ct);
        }

        if (settings.MatchGrain)
        {
            MatchGrain(original, fill, insideDistance, outsideDistance, side, window.X * 31 + window.Y);
        }

        var feather = settings.Feather > 0 ? settings.Feather : Math.Max(2, settings.GrowPixels * 0.75);
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var i = (y * side) + x;
                if (hole[i] == 0)
                {
                    continue;
                }

                var t = feather <= 0 ? 1f : Math.Clamp((insideDistance[i] - 0.5f) / (float)feather, 0f, 1f);
                var alpha = t * t * (3f - (2f * t));
                if (alpha <= 0)
                {
                    continue;
                }

                var d = i * 3;
                var s = (((window.Y + y) * w) + window.X + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    work[s + c] = (byte)Math.Clamp((int)MathF.Round(original[d + c] + (alpha * (fill[d + c] - original[d + c]))), 0, 255);
                }

                pending[((window.Y + y) * w) + window.X + x] = 0;
            }
        }
    }

    /// <summary>
    /// Compares the filled colours just inside the hole with the photo's colours just outside it and removes the difference, spread over the
    /// hole smoothly (local near the edge, wider towards the middle), so the fill meets its surroundings without a step.
    /// </summary>
    private static void MatchColour(float[] original, float[] fill, byte[] hole, float[] insideDistance, float[] outsideDistance, int side)
    {
        var g = Math.Min(side, 96);
        var scale = (double)side / g;
        var origLow = Resize(original, side, side, g, g);
        var fillLow = Resize(fill, side, side, g, g);
        var holeLow = MaskOps.Resize(hole, side, side, g, g);
        var inLow = MaskOps.Distance(holeLow, g, g, false);
        var outLow = MaskOps.Distance(holeLow, g, g, true);
        var band = 1.5f;
        var outerValue = new float[g * g * 3];
        var outerWeight = new float[g * g];
        var innerValue = new float[g * g * 3];
        var innerWeight = new float[g * g];
        for (var i = 0; i < g * g; i++)
        {
            if (holeLow[i] == 0 && outLow[i] <= band)
            {
                outerWeight[i] = 1;
                for (var c = 0; c < 3; c++)
                {
                    outerValue[(i * 3) + c] = origLow[(i * 3) + c];
                }
            }
            else if (holeLow[i] != 0 && inLow[i] <= band + 1)
            {
                innerWeight[i] = 1;
                for (var c = 0; c < 3; c++)
                {
                    innerValue[(i * 3) + c] = fillLow[(i * 3) + c];
                }
            }
        }

        var sigmas = new[] { 3f, 10f, 40f };
        var outer = Spread(outerValue, outerWeight, g, sigmas);
        var inner = Spread(innerValue, innerWeight, g, sigmas);
        var shift = new float[g * g * 3];
        for (var i = 0; i < shift.Length; i++)
        {
            shift[i] = outer[i] - inner[i];
        }

        var shiftFull = Resize(shift, g, g, side, side);
        _ = scale;
        for (var i = 0; i < side * side; i++)
        {
            if (hole[i] == 0)
            {
                continue;
            }

            for (var c = 0; c < 3; c++)
            {
                fill[(i * 3) + c] = Math.Clamp(fill[(i * 3) + c] + shiftFull[(i * 3) + c], 0f, 255f);
            }
        }
    }

    /// <summary>Smooth field through the weighted samples: the finest blur where there are samples nearby, wider ones further away.</summary>
    private static float[] Spread(float[] values, float[] weights, int g, float[] sigmas)
    {
        float[]? result = null;
        for (var k = sigmas.Length - 1; k >= 0; k--)
        {
            var blurredWeight = Blur(weights, g, g, 1, sigmas[k]);
            var blurredValue = Blur(values, g, g, 3, sigmas[k]);
            var level = new float[g * g * 3];
            var confidence = new float[g * g];
            for (var i = 0; i < g * g; i++)
            {
                var wt = blurredWeight[i];
                confidence[i] = Math.Clamp(wt / 0.08f, 0f, 1f);
                for (var c = 0; c < 3; c++)
                {
                    level[(i * 3) + c] = wt > 1e-6f ? blurredValue[(i * 3) + c] / wt : 0f;
                }
            }

            if (result is null)
            {
                result = level;
                continue;
            }

            for (var i = 0; i < g * g; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    result[(i * 3) + c] = (result[(i * 3) + c] * (1 - confidence[i])) + (level[(i * 3) + c] * confidence[i]);
                }
            }
        }

        return result!;
    }

    /// <summary>
    /// Adds noise to the filled area so its fine grain matches the photo around the hole: the noise level of each (median of the absolute high-pass,
    /// robust to edges) is measured in a ring outside the hole and inside the fill; the missing difference is added as lightly smoothed noise.
    /// </summary>
    private static void MatchGrain(float[] original, float[] fill, float[] insideDistance, float[] outsideDistance, int side, int seed)
    {
        var ringStart = 4f;
        var ringEnd = ringStart + Math.Clamp(side * 0.1f, 16f, 64f);
        var originalLuma = Luma(original, side);
        var fillLuma = Luma(fill, side);
        var originalHigh = HighPass(originalLuma, side);
        var fillHigh = HighPass(fillLuma, side);
        var ring = new List<float>();
        var inside = new List<float>();
        for (var i = 0; i < side * side; i++)
        {
            if (outsideDistance[i] is >= 4f and <= 1e6f && outsideDistance[i] >= ringStart && outsideDistance[i] <= ringEnd && insideDistance[i] == 0)
            {
                ring.Add(MathF.Abs(originalHigh[i]));
            }
            else if (insideDistance[i] >= 3f && insideDistance[i] < 1e6f)
            {
                inside.Add(MathF.Abs(fillHigh[i]));
            }
        }

        if (ring.Count < 64 || inside.Count < 16)
        {
            return;
        }

        var sigmaOriginal = 1.4826f * Median(ring);
        var sigmaFill = 1.4826f * Median(inside);
        var add = MathF.Sqrt(Math.Max(0f, (sigmaOriginal * sigmaOriginal) - (sigmaFill * sigmaFill)));
        add = Math.Min(add, 14f);
        if (add < 0.15f)
        {
            return;
        }

        var random = new Random(seed);
        var luma = new float[side * side];
        var chroma = new float[side * side * 3];
        for (var i = 0; i < luma.Length; i++)
        {
            luma[i] = Gaussian(random);
        }

        for (var i = 0; i < chroma.Length; i++)
        {
            chroma[i] = Gaussian(random);
        }

        luma = Normalise(Blur(luma, side, side, 1, 0.6f));
        for (var i = 0; i < side * side; i++)
        {
            if (insideDistance[i] <= 0f)
            {
                continue;
            }

            for (var c = 0; c < 3; c++)
            {
                var noise = add * ((0.8f * luma[i]) + (0.45f * chroma[(i * 3) + c]));
                fill[(i * 3) + c] = Math.Clamp(fill[(i * 3) + c] + noise, 0f, 255f);
            }
        }
    }

    private static float[] Luma(float[] rgb, int side)
    {
        var luma = new float[side * side];
        for (var i = 0; i < luma.Length; i++)
        {
            luma[i] = (0.299f * rgb[i * 3]) + (0.587f * rgb[(i * 3) + 1]) + (0.114f * rgb[(i * 3) + 2]);
        }

        return luma;
    }

    private static float[] HighPass(float[] luma, int side)
    {
        var blurred = Blur(luma, side, side, 1, 1.5f);
        var high = new float[luma.Length];
        for (var i = 0; i < high.Length; i++)
        {
            high[i] = luma[i] - blurred[i];
        }

        return high;
    }

    private static float Median(List<float> values)
    {
        var array = values.ToArray();
        Array.Sort(array);
        return array[array.Length / 2];
    }

    private static float Gaussian(Random random)
    {
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
    }

    private static float[] Normalise(float[] data)
    {
        double sum = 0, sum2 = 0;
        foreach (var v in data)
        {
            sum += v;
            sum2 += v * (double)v;
        }

        var mean = sum / data.Length;
        var std = Math.Sqrt(Math.Max(1e-9, (sum2 / data.Length) - (mean * mean)));
        var result = new float[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            result[i] = (float)((data[i] - mean) / std);
        }

        return result;
    }

    /// <summary>Separable Gaussian blur of an interleaved float picture (<paramref name="channels"/> values per pixel), edges clamped.</summary>
    public static float[] Blur(float[] data, int width, int height, int channels, float sigma)
    {
        var radius = Math.Max(1, (int)MathF.Ceiling(sigma * 3));
        var kernel = new float[(2 * radius) + 1];
        var total = 0f;
        for (var i = -radius; i <= radius; i++)
        {
            kernel[i + radius] = MathF.Exp(-(i * i) / (2 * sigma * sigma));
            total += kernel[i + radius];
        }

        for (var i = 0; i < kernel.Length; i++)
        {
            kernel[i] /= total;
        }

        var temp = new float[data.Length];
        var result = new float[data.Length];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                for (var c = 0; c < channels; c++)
                {
                    var sum = 0f;
                    for (var k = -radius; k <= radius; k++)
                    {
                        var xx = Math.Clamp(x + k, 0, width - 1);
                        sum += data[((((y * width) + xx) * channels) + c)] * kernel[k + radius];
                    }

                    temp[(((y * width) + x) * channels) + c] = sum;
                }
            }
        }

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                for (var c = 0; c < channels; c++)
                {
                    var sum = 0f;
                    for (var k = -radius; k <= radius; k++)
                    {
                        var yy = Math.Clamp(y + k, 0, height - 1);
                        sum += temp[((((yy * width) + x) * channels) + c)] * kernel[k + radius];
                    }

                    result[(((y * width) + x) * channels) + c] = sum;
                }
            }
        }

        return result;
    }

    /// <summary>Resizes an interleaved RGB float picture: box average when shrinking, bilinear when enlarging.</summary>
    public static float[] Resize(float[] src, int sw, int sh, int dw, int dh)
    {
        if (sw == dw && sh == dh)
        {
            return (float[])src.Clone();
        }

        var dst = new float[dw * dh * 3];
        if (dw < sw || dh < sh)
        {
            var sx = (double)sw / dw;
            var sy = (double)sh / dh;
            for (var y = 0; y < dh; y++)
            {
                var y0 = (int)Math.Floor(y * sy);
                var y1 = Math.Clamp((int)Math.Ceiling((y + 1) * sy), y0 + 1, sh);
                for (var x = 0; x < dw; x++)
                {
                    var x0 = (int)Math.Floor(x * sx);
                    var x1 = Math.Clamp((int)Math.Ceiling((x + 1) * sx), x0 + 1, sw);
                    float r = 0, g = 0, b = 0;
                    for (var yy = y0; yy < y1; yy++)
                    {
                        for (var xx = x0; xx < x1; xx++)
                        {
                            var s = ((yy * sw) + xx) * 3;
                            r += src[s];
                            g += src[s + 1];
                            b += src[s + 2];
                        }
                    }

                    var count = (y1 - y0) * (x1 - x0);
                    var d = ((y * dw) + x) * 3;
                    dst[d] = r / count;
                    dst[d + 1] = g / count;
                    dst[d + 2] = b / count;
                }
            }

            return dst;
        }

        var fx = (float)sw / dw;
        var fy = (float)sh / dh;
        for (var y = 0; y < dh; y++)
        {
            var py = Math.Clamp(((y + 0.5f) * fy) - 0.5f, 0, sh - 1);
            var ya = (int)py;
            var yb = Math.Min(ya + 1, sh - 1);
            var wy = py - ya;
            for (var x = 0; x < dw; x++)
            {
                var px = Math.Clamp(((x + 0.5f) * fx) - 0.5f, 0, sw - 1);
                var xa = (int)px;
                var xb = Math.Min(xa + 1, sw - 1);
                var wx = px - xa;
                for (var c = 0; c < 3; c++)
                {
                    var top = (src[(((ya * sw) + xa) * 3) + c] * (1 - wx)) + (src[(((ya * sw) + xb) * 3) + c] * wx);
                    var bottom = (src[(((yb * sw) + xa) * 3) + c] * (1 - wx)) + (src[(((yb * sw) + xb) * 3) + c] * wx);
                    dst[(((y * dw) + x) * 3) + c] = (top * (1 - wy)) + (bottom * wy);
                }
            }
        }

        return dst;
    }

    private static RgbImage ToImage(float[] data, int width, int height)
    {
        var bytes = new byte[data.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)Math.Clamp((int)MathF.Round(data[i]), 0, 255);
        }

        return new RgbImage(width, height, bytes);
    }

    private static float[] ToFloat(RgbImage image)
    {
        var data = new float[image.Data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = image.Data[i];
        }

        return data;
    }
}
