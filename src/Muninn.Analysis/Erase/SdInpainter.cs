using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Search;

namespace Muninn.Analysis.Erase;

/// <summary>
/// "Calidad alta": Stable Diffusion 1.5 inpainting (CreativeML OpenRAIL-M, fp16 ONNX conversion by RanaLLC) through ONNX Runtime CUDA. Slower than LaMa
/// (about 10 s per variant on an RTX 4060 laptop) but it invents believable content for big holes where LaMa smears. The models are an optional
/// download in <c>sd15-inpaint/</c> of the models folder; the CLIP tokeniser files are shared with the search feature.
/// </summary>
public sealed class SdInpainter : IIdleReleasable
{
    public const string Folder = "sd15-inpaint";
    public static readonly string[] Files =
    {
        Folder + "/unet/model.onnx",
        Folder + "/text_encoder/model.onnx",
        Folder + "/vae_encoder/model.onnx",
        Folder + "/vae_decoder/model.onnx",
        "clip_vocab.json",
        "clip_merges.txt",
    };

    private const int Size = 512;
    private const int Latent = 64;
    private const float Scale = 0.18215f;
    private const string Positive = "a clean natural photograph, empty background, sharp details, high quality";
    private const string Negative = "person, people, object, text, watermark, logo, blurry, distorted, deformed, low quality";

    private readonly OnnxRuntimeFactory _factory;
    private readonly object _gate = new();
    private InferenceSession? _unet;
    private Half[]? _embeddings;
    private int _users;
    private long _lastUsed = Environment.TickCount64;

    public SdInpainter(OnnxRuntimeFactory? factory = null, int steps = 25, float guidance = 7.5f)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        IdleModels.Register(this);
        Steps = steps;
        Guidance = guidance;
    }

    public static bool ModelsInstalled => Files.All(ModelLocator.HasModel);

    public int Steps { get; }

    public float Guidance { get; }

    /// <summary>Where the models run.</summary>
    public string Device => _factory.DeviceDescription;

    /// <summary>An <see cref="IInpainter"/> that paints one variant: the same seed gives the same picture. <paramref name="progress"/> gets 0..1 while the steps run.</summary>
    public IInpainter Variant(int seed, Action<double>? progress = null)
    {
        return new SeededInpainter(this, seed, progress);
    }

    /// <summary>Fills the hole of a 512 x 512 picture (hole = 1 in <paramref name="mask"/>); returns the whole decoded picture.</summary>
    public RgbImage Inpaint(RgbImage image, byte[] mask, int seed, Action<double>? progress, CancellationToken ct)
    {
        if (image.Width != Size || image.Height != Size || mask.Length != Size * Size)
        {
            throw new ArgumentException($"Stable Diffusion works on {Size}x{Size} pictures.");
        }

        using var hold = Hold();
        ct.ThrowIfCancellationRequested();

        // Masked picture in -1..1 (the hole blanked to grey) and the mask at the latent's size (any hole pixel in the 8x8 block counts).
        var pixels = new Half[3 * Size * Size];
        var plane = Size * Size;
        for (var i = 0; i < plane; i++)
        {
            var keep = mask[i] != 0 ? 0f : 1f;
            for (var c = 0; c < 3; c++)
            {
                pixels[(c * plane) + i] = (Half)(((image.Data[(i * 3) + c] / 127.5f) - 1f) * keep);
            }
        }

        var latentMask = new Half[Latent * Latent];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                if (mask[(y * Size) + x] != 0)
                {
                    latentMask[((y / 8) * Latent) + (x / 8)] = (Half)1f;
                }
            }
        }
        var masked = Encode(pixels);
        var cond = new Half[9 * Latent * Latent * 2];
        var latents = Noise(seed);
        var alphas = AlphaCumulativeProducts();
        var stepSize = 1000 / Steps;
        var timesteps = Timesteps(Steps);
        var embeddings = _embeddings!;
        var latentPlane = Latent * Latent;
        for (var step = 0; step < Steps; step++)
        {
            ct.ThrowIfCancellationRequested();
            var t = timesteps[step];
            // Two copies (unconditional, conditional) of: latents, mask, masked-picture latents.
            for (var b = 0; b < 2; b++)
            {
                var offset = b * 9 * latentPlane;
                for (var i = 0; i < 4 * latentPlane; i++)
                {
                    cond[offset + i] = (Half)latents[i];
                }

                Array.Copy(latentMask, 0, cond, offset + (4 * latentPlane), latentPlane);
                Array.Copy(masked, 0, cond, offset + (5 * latentPlane), 4 * latentPlane);
            }

            var noise = Predict(cond, t, embeddings);
            var alpha = alphas[t];
            var previous = t - stepSize;
            var alphaPrevious = previous >= 0 ? alphas[previous] : alphas[0];
            for (var i = 0; i < latents.Length; i++)
            {
                var uncond = (float)noise[i];
                var text = (float)noise[latents.Length + i];
                var eps = uncond + (Guidance * (text - uncond));
                var x0 = (latents[i] - (MathF.Sqrt(1f - alpha) * eps)) / MathF.Sqrt(alpha);
                latents[i] = (MathF.Sqrt(alphaPrevious) * x0) + (MathF.Sqrt(1f - alphaPrevious) * eps);
            }

            progress?.Invoke((step + 1.0) / (Steps + 1));
        }

        var result = Decode(latents);
        progress?.Invoke(1.0);
        return result;
    }

    private static OrtValue Tensor(Half[] data, long[] shape)
    {
        var raw = new Float16[data.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            raw[i] = new Float16(BitConverter.HalfToUInt16Bits(data[i]));
        }

        return OrtValue.CreateTensorValueFromMemory(raw, shape);
    }

    private static Half[] Read(OrtValue value)
    {
        var raw = value.GetTensorDataAsSpan<Float16>();
        var data = new Half[raw.Length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = BitConverter.UInt16BitsToHalf(raw[i].value);
        }

        return data;
    }

    /// <summary>One UNet pass per branch (unconditional, then conditional) at batch 1: the same maths as a batch of 2 with half the activation memory.</summary>
    private Half[] Predict(Half[] sample, int timestep, Half[] embeddings)
    {
        var inputs = _unet!.InputMetadata;
        var names = inputs.Keys.ToArray();
        var timestepName = names.First(n => n.Contains("timestep", StringComparison.OrdinalIgnoreCase));
        var sampleName = names.First(n => n.Contains("sample", StringComparison.OrdinalIgnoreCase));
        var hiddenName = names.First(n => n.Contains("hidden", StringComparison.OrdinalIgnoreCase));
        var outputName = _unet.OutputMetadata.Keys.First();
        var one = 9 * Latent * Latent;
        var hiddenSize = 77 * 768;
        var result = new Half[2 * 4 * Latent * Latent];
        for (var b = 0; b < 2; b++)
        {
            using var sampleValue = Tensor(sample.AsSpan(b * one, one).ToArray(), new long[] { 1, 9, Latent, Latent });
            using var hidden = Tensor(embeddings.AsSpan(b * hiddenSize, hiddenSize).ToArray(), new long[] { 1, 77, 768 });
            using var time = inputs[timestepName].ElementDataType == TensorElementType.Float16
                ? Tensor(new[] { (Half)timestep }, new long[] { 1 })
                : inputs[timestepName].ElementDataType == TensorElementType.Float
                    ? OrtValue.CreateTensorValueFromMemory(new[] { (float)timestep }, new long[] { 1 })
                    : OrtValue.CreateTensorValueFromMemory(new[] { (long)timestep }, new long[] { 1 });
            using var run = new RunOptions();
            using var output = _unet.Run(run, new[] { sampleName, timestepName, hiddenName }, new[] { sampleValue, time, hidden }, new[] { outputName });
            Read(output[0]).CopyTo(result, b * 4 * Latent * Latent);
        }

        return result;
    }

    private float[] Noise(int seed)
    {
        var random = new Random(seed);
        var data = new float[4 * Latent * Latent];
        for (var i = 0; i < data.Length; i++)
        {
            var u1 = 1.0 - random.NextDouble();
            var u2 = random.NextDouble();
            data[i] = (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        return data;
    }

    /// <summary>Cumulative products of (1 - beta) for the scaled-linear schedule of Stable Diffusion 1.x.</summary>
    public static float[] AlphaCumulativeProducts()
    {
        var alphas = new float[1000];
        double product = 1;
        var start = Math.Sqrt(0.00085);
        var end = Math.Sqrt(0.012);
        for (var i = 0; i < 1000; i++)
        {
            var beta = Math.Pow(start + ((end - start) * i / 999.0), 2);
            product *= 1 - beta;
            alphas[i] = (float)product;
        }

        return alphas;
    }

    /// <summary>The timesteps a run of <paramref name="steps"/> visits, from the noisiest ("leading" spacing with offset 1, as the model's scheduler config says).</summary>
    public static int[] Timesteps(int steps)
    {
        var size = 1000 / steps;
        return Enumerable.Range(0, steps).Select(i => ((steps - 1 - i) * size) + 1).ToArray();
    }

    private Half[] Encode(Half[] pixels)
    {
        using var session = _factory.Create(ModelLocator.Model(Folder + "/vae_encoder/model.onnx"), frugal: true);
        using var input = Tensor(pixels, new long[] { 1, 3, Size, Size });
        using var run = new RunOptions();
        using var result = session.Run(run, new[] { session.InputMetadata.Keys.First() }, new[] { input }, new[] { session.OutputMetadata.Keys.First() });
        var span = Read(result[0]);
        var latent = new Half[4 * Latent * Latent];
        for (var i = 0; i < latent.Length; i++)
        {
            latent[i] = (Half)((float)span[i] * Scale);
        }

        return latent;
    }

    private RgbImage Decode(float[] latents)
    {
        var scaled = new Half[latents.Length];
        for (var i = 0; i < scaled.Length; i++)
        {
            scaled[i] = (Half)(latents[i] / Scale);
        }

        using var session = _factory.Create(ModelLocator.Model(Folder + "/vae_decoder/model.onnx"), frugal: true);
        using var input = Tensor(scaled, new long[] { 1, 4, Latent, Latent });
        using var run = new RunOptions();
        using var result = session.Run(run, new[] { session.InputMetadata.Keys.First() }, new[] { input }, new[] { session.OutputMetadata.Keys.First() });
        var span = Read(result[0]);
        var plane = Size * Size;
        var data = new byte[plane * 3];
        for (var i = 0; i < plane; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                data[(i * 3) + c] = (byte)Math.Clamp((int)MathF.Round(((float)span[(c * plane) + i] + 1f) * 127.5f), 0, 255);
            }
        }

        return new RgbImage(Size, Size, data);
    }

    /// <summary>Frees the UNet (the biggest model Muninn runs) when no picture is being painted and none was for <paramref name="idle"/>.</summary>
    public bool ReleaseIfIdle(TimeSpan idle)
    {
        // Never waits (see IdleModel.ReleaseIfIdle): a painter busy loading is not idle.
        if (!Monitor.TryEnter(_gate))
        {
            return false;
        }

        try
        {
            if (_unet is null || _users > 0 || Environment.TickCount64 - _lastUsed < idle.TotalMilliseconds)
            {
                return false;
            }

            _unet.Dispose();
            _unet = null;
            _embeddings = null;
            return true;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    /// <summary>Loads the models if needed and keeps them loaded until the returned value is disposed.</summary>
    private IDisposable Hold()
    {
        lock (_gate)
        {
            EnsureLoaded();
            _users++;
        }

        return new Release(this);
    }

    private sealed class Release(SdInpainter owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                lock (owner._gate)
                {
                    owner._users--;
                    owner._lastUsed = Environment.TickCount64;
                }
            }
        }
    }

    private void EnsureLoaded()
    {
        lock (_gate)
        {
            if (_unet is not null)
            {
                return;
            }

            var tokenizer = new ClipTokenizer(ModelLocator.Model("clip_vocab.json"), ModelLocator.Model("clip_merges.txt"));
            using (var text = _factory.Create(ModelLocator.Model(Folder + "/text_encoder/model.onnx"), allowGpu: false))
            {
                var negative = EncodeText(text, tokenizer, Negative);
                var positive = EncodeText(text, tokenizer, Positive);
                _embeddings = negative.Concat(positive).ToArray();
            }
            _unet = _factory.Create(ModelLocator.Model(Folder + "/unet/model.onnx"), frugal: true);
        }
    }

    private static Half[] EncodeText(InferenceSession session, ClipTokenizer tokenizer, string prompt)
    {
        var ids = tokenizer.Encode(prompt);
        var padded = new int[ClipTokenizer.MaxLength];
        Array.Fill(padded, ClipTokenizer.EndToken);
        Array.Copy(ids, padded, Math.Min(ids.Length, padded.Length));
        var type = session.InputMetadata.Values.First().ElementDataType;
        using var input = type == TensorElementType.Int64
            ? OrtValue.CreateTensorValueFromMemory(padded.Select(v => (long)v).ToArray(), new long[] { 1, ClipTokenizer.MaxLength })
            : OrtValue.CreateTensorValueFromMemory(padded, new long[] { 1, ClipTokenizer.MaxLength });
        using var run = new RunOptions();
        using var result = session.Run(run, new[] { session.InputMetadata.Keys.First() }, new[] { input }, new[] { session.OutputMetadata.Keys.First() });
        var outType = session.OutputMetadata.Values.First().ElementDataType;
        if (outType == TensorElementType.Float16)
        {
            return Read(result[0]);
        }

        return result[0].GetTensorDataAsSpan<float>().ToArray().Select(v => (Half)v).ToArray();
    }

    private sealed class SeededInpainter : IInpainter
    {
        private readonly SdInpainter _owner;
        private readonly int _seed;
        private readonly Action<double>? _progress;

        public SeededInpainter(SdInpainter owner, int seed, Action<double>? progress)
        {
            _owner = owner;
            _seed = seed;
            _progress = progress;
        }

        public int InputSize => Size;

        public RgbImage Inpaint(RgbImage image, byte[] mask, CancellationToken ct) => _owner.Inpaint(image, mask, _seed, _progress, ct);
    }
}
