using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Select;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>The CUDA probe and what happens when the graphics card is full: the job goes on (on the CPU if it must) instead of failing.</summary>
public sealed class GpuFallbackTests : IDisposable
{
    private static readonly string[] EnvNames = { "MUNINN_MODELS", "PHOTOSTORY_MODELS", "MUNINN_TOOLS" };
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-gpu-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _env = EnvNames.ToDictionary(n => n, Environment.GetEnvironmentVariable);
    private readonly Action _probe = OnnxRuntimeFactory.RunProbe;
    private readonly TimeSpan _again = OnnxRuntimeFactory.ProbeAgainAfter;

    public GpuFallbackTests()
    {
        Directory.CreateDirectory(_dir);
        OnnxRuntimeFactory.ForgetProbe();
    }

    public void Dispose()
    {
        foreach (var (name, value) in _env)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        OnnxRuntimeFactory.RunProbe = _probe;
        OnnxRuntimeFactory.ProbeAgainAfter = _again;
        OnnxRuntimeFactory.SessionMaker = null;
        OnnxRuntimeFactory.ForgetProbe();
        TestFiles.DeleteDirectory(_dir);
    }

    private sealed class FakeModel : IDisposable
    {
        public FakeModel(bool cpu)
        {
            Cpu = cpu;
        }

        public bool Cpu { get; }

        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
        }
    }

    private static Exception CardFull() => new InvalidOperationException("BFCArena::AllocateRawInternal Failed to allocate memory for requested buffer of size 1073741824");

    [Fact]
    public void TheProbeGraphRunsAndNeedsNoDownloadedModel()
    {
        using var session = new InferenceSession(OnnxRuntimeFactory.ProbeModel());
        using var input = OrtValue.CreateTensorValueFromMemory(new float[64], new long[] { 1, 1, 8, 8 });
        using var run = new RunOptions();
        using var result = session.Run(run, new[] { "x" }, new[] { input }, new[] { "y" });
        Assert.Equal(4, result[0].GetTensorDataAsSpan<float>().Length);

        // an empty models folder (only the slow-motion pack, say) never reads as "CUDA does not work"
        Environment.SetEnvironmentVariable("MUNINN_MODELS", _dir);
        var factory = new OnnxRuntimeFactory(ComputeMode.Auto);
        _ = factory.UsesGpu;
        Assert.DoesNotContain("not found", factory.CudaUnavailableReason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AFullCardIsProbedAgainByEveryFactoryButMissingLibrariesAreNot()
    {
        OnnxRuntimeFactory.ProbeAgainAfter = TimeSpan.Zero;
        var calls = 0;
        OnnxRuntimeFactory.RunProbe = () =>
        {
            calls++;
            throw CardFull();
        };
        var first = new OnnxRuntimeFactory();
        Assert.False(first.UsesGpu);
        Assert.NotNull(first.CudaUnavailableReason);

        // the card has room again: a later check (any factory) uses it
        OnnxRuntimeFactory.RunProbe = () => calls++;
        Assert.True(new OnnxRuntimeFactory().UsesGpu);
        Assert.True(first.UsesGpu);
        Assert.Null(first.CudaUnavailableReason);
        Assert.Equal(2, calls);

        OnnxRuntimeFactory.ForgetProbe();
        OnnxRuntimeFactory.RunProbe = () =>
        {
            calls++;
            throw new DllNotFoundException("libonnxruntime_providers_cuda.so: cannot open shared object file");
        };
        Assert.False(new OnnxRuntimeFactory().UsesGpu);
        Assert.False(new OnnxRuntimeFactory().UsesGpu);
        Assert.Equal(3, calls);
    }

    [Fact]
    public void ASessionTheCardHasNoRoomForIsMadeOnTheCpu()
    {
        OnnxRuntimeFactory.RunProbe = () => { };
        var model = Path.Combine(_dir, "probe.onnx");
        File.WriteAllBytes(model, OnnxRuntimeFactory.ProbeModel());
        var asked = new List<bool>();
        OnnxRuntimeFactory.SessionMaker = (file, gpu, _, _) =>
        {
            asked.Add(gpu);
            return gpu ? throw CardFull() : new InferenceSession(file);
        };
        var other = new IdleModel<FakeModel>(() => new FakeModel(false));
        FakeModel loaded;
        using (var lease = other.Use())
        {
            loaded = lease.Value;
        }

        using var session = new OnnxRuntimeFactory().Create(model);
        Assert.Equal(new[] { true, true, false }, asked);
        Assert.True(loaded.Disposed, "the idle models gave their memory back before the second try");

        // the GPU asked for explicitly is not silently replaced
        asked.Clear();
        Assert.ThrowsAny<InvalidOperationException>(() => new OnnxRuntimeFactory(ComputeMode.Gpu).Create(model));
        Assert.Equal(new[] { true, true }, asked);
    }

    [Fact]
    public void ARunThatFillsTheCardIsRetriedThenMovedToTheCpu()
    {
        var made = new List<FakeModel>();
        var holder = new IdleModel<FakeModel>(
            () =>
            {
                var m = new FakeModel(false);
                made.Add(m);
                return m;
            },
            () =>
            {
                var m = new FakeModel(true);
                made.Add(m);
                return m;
            });
        var tries = 0;
        var answer = holder.Run(model =>
        {
            tries++;
            return model.Cpu ? 42 : throw CardFull();
        });
        Assert.Equal(42, answer);
        Assert.Equal(3, tries);
        Assert.True(holder.OnCpu);
        Assert.True(made[0].Disposed, "the graphics card copy is freed");
        Assert.True(made[^1].Cpu);

        // other failures are not hidden
        Assert.Throws<InvalidOperationException>(() => holder.Run<int>(_ => throw new InvalidOperationException("bad input")));
    }

    [Fact]
    public void TheSubjectModelLeavesTheCardWhenIdle()
    {
        if (!SubjectSegmenter.ModelInstalled)
        {
            return;
        }

        using var segmenter = new SubjectSegmenter(new OnnxRuntimeFactory(ComputeMode.Cpu));
        var data = new byte[64 * 48 * 3];
        Array.Fill(data, (byte)90);
        var saliency = segmenter.Infer(new RgbImage(64, 48, data));
        Assert.Equal(1024 * 1024, saliency.Length);
        Assert.True(segmenter.Loaded);
        IdleModels.ReleaseIdle(TimeSpan.Zero);
        Assert.False(segmenter.Loaded);
    }
}
