using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Model;

namespace Muninn.Analysis.Erase;

/// <summary>
/// SAM 2 (Meta, Apache-2.0), Hiera-small image encoder and mask decoder as exported to ONNX by vietanhdev/segment-anything-2-onnx-models:
/// click on an object (positive and negative points, optionally a box) and get its mask. The image is encoded once and the embedding kept, so each
/// further click only runs the small decoder.
/// </summary>
public sealed class Sam2Segmenter : IIdleReleasable
{
    public const string EncoderFile = "sam2_small_encoder.onnx";
    public const string DecoderFile = "sam2_small_decoder.onnx";
    private const int ImageSize = 1024;
    private const int MaskSize = 256;
    private const int MaxCached = 3;
    private const float IouSlack = 0.12f;
    private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
    private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };

    private readonly OnnxRuntimeFactory _factory;
    private readonly object _gate = new();
    private readonly List<(string Key, Embedding Value)> _cache = new();
    private InferenceSession? _encoder;
    private InferenceSession? _decoder;
    private long _lastUsed = Environment.TickCount64;

    public Sam2Segmenter(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        IdleModels.Register(this);
    }

    public static bool ModelsInstalled => ModelLocator.HasModel(EncoderFile) && ModelLocator.HasModel(DecoderFile);

    /// <summary>The encoder's answer for one picture (and the size of the picture it was made from).</summary>
    public sealed record Embedding(int Width, int Height, float[] HighRes0, float[] HighRes1, float[] Image);

    private OrtValue[] RunEncoder(RunOptions run, OrtValue input)
    {
        var result = _encoder!.Run(run, new[] { "image" }, new[] { input }, new[] { "high_res_feats_0", "high_res_feats_1", "image_embed" });
        return result.ToArray();
    }

    /// <summary>Encodes the picture (cached by file version) so that clicks on it are answered quickly.</summary>
    public Embedding Embed(string path)
    {
        var info = new FileInfo(path);
        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        lock (_gate)
        {
            var hit = _cache.FindIndex(c => c.Key == key);
            if (hit >= 0)
            {
                var found = _cache[hit];
                _cache.RemoveAt(hit);
                _cache.Add(found);
                return found.Value;
            }
        }

        var image = ImageLoader.Load(path, ImageSize);
        var squashed = image.Width == ImageSize && image.Height == ImageSize ? image : image.Resize(ImageSize, ImageSize);
        var plane = ImageSize * ImageSize;
        var pixels = new float[3 * plane];
        for (var i = 0; i < plane; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                pixels[(c * plane) + i] = ((squashed.Data[(i * 3) + c] / 255f) - Mean[c]) / Std[c];
            }
        }

        Embedding embedding;
        lock (_gate)
        {
            _encoder ??= _factory.Create(ModelLocator.Model(EncoderFile));
            _lastUsed = Environment.TickCount64;
            using var input = OrtValue.CreateTensorValueFromMemory(pixels, new long[] { 1, 3, ImageSize, ImageSize });
            using var run = new RunOptions();
            OrtValue[]? outputs = null;
            try
            {
                outputs = RunEncoder(run, input);
            }
            catch (OnnxRuntimeException)
            {
                // Out of graphics memory (another program is using the card): run the encoder on the processor.
                _encoder.Dispose();
                _encoder = _factory.Create(ModelLocator.Model(EncoderFile), allowGpu: false);
                outputs = RunEncoder(run, input);
            }

            try
            {
                embedding = new Embedding(image.Width, image.Height, outputs[0].GetTensorDataAsSpan<float>().ToArray(), outputs[1].GetTensorDataAsSpan<float>().ToArray(), outputs[2].GetTensorDataAsSpan<float>().ToArray());
            }
            finally
            {
                foreach (var o in outputs)
                {
                    o.Dispose();
                }
            }

            _cache.Add((key, embedding));
            while (_cache.Count > MaxCached)
            {
                _cache.RemoveAt(0);
            }
        }

        return embedding;
    }

    /// <summary>
    /// The mask for the given prompts (points and/or a box in 0..1 picture coordinates) at the embedding's size: 1 inside the selected object.
    /// Of the three candidates the decoder offers, the one it is most sure about wins.
    /// </summary>
    public byte[] Segment(Embedding embedding, IReadOnlyList<ErasePoint> points, Rect? box)
    {
        var coords = new List<float>();
        var labels = new List<float>();
        foreach (var p in points)
        {
            coords.Add((float)Math.Clamp(p.X, 0, 1) * ImageSize);
            coords.Add((float)Math.Clamp(p.Y, 0, 1) * ImageSize);
            labels.Add(p.Add ? 1f : 0f);
        }

        if (box is { } b)
        {
            coords.Add((float)Math.Clamp(b.X, 0, 1) * ImageSize);
            coords.Add((float)Math.Clamp(b.Y, 0, 1) * ImageSize);
            labels.Add(2f);
            coords.Add((float)Math.Clamp(b.X + b.W, 0, 1) * ImageSize);
            coords.Add((float)Math.Clamp(b.Y + b.H, 0, 1) * ImageSize);
            labels.Add(3f);
        }

        if (labels.Count == 0)
        {
            return new byte[embedding.Width * embedding.Height];
        }

        var coordArray = coords.ToArray();
        var labelArray = labels.ToArray();
        var wholeObject = labels.Count == 1;
        var maskInput = new float[MaskSize * MaskSize];
        var hasMask = new float[] { 0f };
        float[] logits;
        lock (_gate)
        {
            _decoder ??= _factory.Create(ModelLocator.Model(DecoderFile), allowGpu: false);
            _lastUsed = Environment.TickCount64;
            var high0 = (float[])embedding.HighRes0.Clone();
            var high1 = (float[])embedding.HighRes1.Clone();
            var image = (float[])embedding.Image.Clone();
            using var vImage = OrtValue.CreateTensorValueFromMemory(image, new long[] { 1, 256, 64, 64 });
            using var vHigh0 = OrtValue.CreateTensorValueFromMemory(high0, new long[] { 1, 32, 256, 256 });
            using var vHigh1 = OrtValue.CreateTensorValueFromMemory(high1, new long[] { 1, 64, 128, 128 });
            using var vCoords = OrtValue.CreateTensorValueFromMemory(coordArray, new long[] { 1, labels.Count, 2 });
            using var vLabels = OrtValue.CreateTensorValueFromMemory(labelArray, new long[] { 1, labels.Count });
            using var vMask = OrtValue.CreateTensorValueFromMemory(maskInput, new long[] { 1, 1, MaskSize, MaskSize });
            using var vHas = OrtValue.CreateTensorValueFromMemory(hasMask, new long[] { 1 });
            using var run = new RunOptions();
            using var result = _decoder.Run(
                run,
                new[] { "image_embed", "high_res_feats_0", "high_res_feats_1", "point_coords", "point_labels", "mask_input", "has_mask_input" },
                new[] { vImage, vHigh0, vHigh1, vCoords, vLabels, vMask, vHas },
                new[] { "masks", "iou_predictions" });
            var all = result[0].GetTensorDataAsSpan<float>();
            var iou = result[1].GetTensorDataAsSpan<float>();
            var candidates = iou.Length;
            // Of the candidates the decoder is almost as sure about as of its favourite, the biggest is the whole object rather than a part of it.
            var top = 0f;
            for (var i = 0; i < candidates; i++)
            {
                top = Math.Max(top, iou[i]);
            }

            var best = 0;
            var bestArea = -1;
            for (var i = 0; i < candidates; i++)
            {
                // With a single click the answer is ambiguous (button, jacket, person): lean to the biggest plausible one. More prompts say what is wanted: trust the best score.
                if (iou[i] < (wholeObject ? top - IouSlack : top))
                {
                    continue;
                }

                var area = 0;
                var slice = all.Slice(i * MaskSize * MaskSize, MaskSize * MaskSize);
                foreach (var v in slice)
                {
                    area += v > 0f ? 1 : 0;
                }

                if (area > bestArea)
                {
                    bestArea = area;
                    best = i;
                }
            }

            logits = all.Slice(best * MaskSize * MaskSize, MaskSize * MaskSize).ToArray();
        }

        var mask = Threshold(logits, embedding.Width, embedding.Height);
        DropIslands(mask, embedding.Width, embedding.Height);
        return mask;
    }

    /// <summary>Removes the specks SAM leaves around the object (islands under 2% of the biggest piece, or under 24 pixels).</summary>
    public static void DropIslands(byte[] mask, int width, int height)
    {
        var parts = MaskOps.Components(mask, width, height);
        if (parts.Count <= 1)
        {
            return;
        }

        var biggest = MaskOps.Count(parts[0]);
        Array.Clear(mask);
        foreach (var part in parts)
        {
            if (MaskOps.Count(part) < Math.Max(24, biggest / 50))
            {
                continue;
            }

            for (var i = 0; i < mask.Length; i++)
            {
                mask[i] |= part[i];
            }
        }
    }

    /// <summary>The 256x256 logits enlarged smoothly to the picture's size and cut at 0.</summary>
    private static byte[] Threshold(float[] logits, int width, int height)
    {
        var mask = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var fy = Math.Clamp((((y + 0.5f) / height) * MaskSize) - 0.5f, 0, MaskSize - 1);
            var ya = (int)fy;
            var yb = Math.Min(ya + 1, MaskSize - 1);
            var wy = fy - ya;
            for (var x = 0; x < width; x++)
            {
                var fx = Math.Clamp((((x + 0.5f) / width) * MaskSize) - 0.5f, 0, MaskSize - 1);
                var xa = (int)fx;
                var xb = Math.Min(xa + 1, MaskSize - 1);
                var wx = fx - xa;
                var top = (logits[(ya * MaskSize) + xa] * (1 - wx)) + (logits[(ya * MaskSize) + xb] * wx);
                var bottom = (logits[(yb * MaskSize) + xa] * (1 - wx)) + (logits[(yb * MaskSize) + xb] * wx);
                mask[(y * width) + x] = ((top * (1 - wy)) + (bottom * wy)) > 0f ? (byte)1 : (byte)0;
            }
        }

        return mask;
    }

    /// <summary>
    /// The selection the editor shows: SAM's mask for the clicks and box (when there are any) with the brush strokes applied in order
    /// (add paints in, erase paints out). Radii are fractions of the long side.
    /// </summary>
    /// <remarks><paramref name="people"/> (the "Personas" tool) adds whole people: each one segmented from its own prompt and clipped to its box (see <see cref="PersonFinder"/>).</remarks>
    public (byte[] Mask, int Width, int Height) Select(string path, IReadOnlyList<ErasePoint>? points, Rect? box, IReadOnlyList<EraseStroke>? strokes, IReadOnlyList<PersonPrompt>? people = null)
    {
        var embedding = Embed(path);
        var mask = points is { Count: > 0 } || box is not null ? Segment(embedding, points ?? Array.Empty<ErasePoint>(), box) : new byte[embedding.Width * embedding.Height];
        if (people is { Count: > 0 })
        {
            PersonFinder.AddPeople(mask, embedding.Width, embedding.Height, people, p => Segment(embedding, p.Points, p.Box));
        }

        ApplyStrokes(mask, embedding.Width, embedding.Height, strokes);
        return (mask, embedding.Width, embedding.Height);
    }

    public static void ApplyStrokes(byte[] mask, int width, int height, IReadOnlyList<EraseStroke>? strokes)
    {
        if (strokes is null)
        {
            return;
        }

        var longSide = Math.Max(width, height);
        foreach (var s in strokes)
        {
            var pts = s.Points.Where(p => p.Length >= 2).Select(p => (p[0] * width, p[1] * height)).ToList();
            MaskOps.Stroke(mask, width, height, pts, s.Radius * longSide, s.Add ? (byte)1 : (byte)0);
        }
    }

    /// <summary>Frees the models after <paramref name="idle"/> without a click (every use holds the same lock, so none is running now).</summary>
    public bool ReleaseIfIdle(TimeSpan idle)
    {
        // Never waits (see IdleModel.ReleaseIfIdle): a segmenter busy encoding is not idle.
        if (!Monitor.TryEnter(_gate))
        {
            return false;
        }

        try
        {
            if ((_encoder is null && _decoder is null) || Environment.TickCount64 - _lastUsed < idle.TotalMilliseconds)
            {
                return false;
            }

            Release();
            return true;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    /// <summary>Frees the models and the cached embeddings (and their graphics memory); the next use loads them again. For jobs that need the card for something else, like the video fill.</summary>
    public void Release()
    {
        lock (_gate)
        {
            _encoder?.Dispose();
            _decoder?.Dispose();
            _encoder = null;
            _decoder = null;
            _cache.Clear();
        }
    }
}
