using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace Muninn.Analysis.Runtime;

public enum ComputeMode
{
    /// <summary>Use CUDA when it loads, otherwise CPU.</summary>
    Auto,
    Gpu,
    Cpu,
}

/// <summary>
/// Creates ONNX Runtime sessions. Tries the CUDA execution provider (ONNX Runtime GPU 1.30 needs CUDA 13 + cuDNN 9)
/// and falls back to CPU, remembering why. Whether CUDA works is probed once per process (every factory shares the answer): missing libraries
/// are remembered for good, a card that was full at the time is probed again a minute later.
/// </summary>
public sealed class OnnxRuntimeFactory
{
    private static readonly string[] CudaLibraryOrder =
    {
        "libcudart.so.13", "libnvJitLink.so.13", "libcublasLt.so.13", "libcublas.so.13", "libcurand.so.10", "libcufft.so.12",
        "libcudnn.so.9",
    };

    private const string ProbeResource = "Muninn.Analysis.Runtime.cuda-probe.onnx";

    private static readonly object ProbeGate = new();
    private static bool _preloaded;
    private static bool? _cudaWorks;
    private static bool _cudaGoneForGood;
    private static long _probeAgainAt;
    private static string? _cudaReason;

    public OnnxRuntimeFactory(ComputeMode mode = ComputeMode.Auto)
    {
        Mode = mode;
    }

    public ComputeMode Mode { get; }

    /// <summary>How long a probe that failed for a passing reason (the card was full) is trusted before CUDA is tried again.</summary>
    internal static TimeSpan ProbeAgainAfter { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The probe itself; throws when CUDA cannot run it. Replaced by tests.</summary>
    internal static Action RunProbe { get; set; } = DefaultProbe;

    /// <summary>Makes a session (model file, on the GPU or not, CPU threads, frugal); null = the real one. Replaced by tests.</summary>
    internal static Func<string, bool, int, bool, InferenceSession>? SessionMaker { get; set; }

    /// <summary>Human readable reason when CUDA is not used.</summary>
    public string? CudaUnavailableReason
    {
        get
        {
            if (Mode == ComputeMode.Cpu)
            {
                return null;
            }

            lock (ProbeGate)
            {
                return _cudaWorks == false ? _cudaReason : null;
            }
        }
    }

    public bool UsesGpu
    {
        get
        {
            if (Mode == ComputeMode.Cpu)
            {
                return false;
            }

            return ProbeCuda();
        }
    }

    public string DeviceDescription => UsesGpu ? "CUDA (ONNX Runtime GPU)" : "CPU";

    /// <summary>
    /// Create a session. <paramref name="allowGpu"/> false forces CPU for small models where GPU transfer costs more. When the graphics card has no
    /// room for the model, the idle models give their memory back and the GPU is tried once more; when it still has no room, the session is made on
    /// the CPU (slower, but the job finishes) unless the GPU was asked for explicitly.
    /// </summary>
    public InferenceSession Create(string modelFile, bool allowGpu = true, int cpuThreads = 0, bool frugal = false)
    {
        if (!allowGpu || !UsesGpu)
        {
            return NewSession(modelFile, false, cpuThreads, frugal);
        }

        try
        {
            return NewSession(modelFile, true, cpuThreads, frugal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && Muninn.Core.Processing.Failures.IsGpuOutOfMemory(ex))
        {
            IdleModels.ReleaseIdle(TimeSpan.Zero);
        }

        try
        {
            return NewSession(modelFile, true, cpuThreads, frugal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && Mode != ComputeMode.Gpu && Muninn.Core.Processing.Failures.IsGpuOutOfMemory(ex))
        {
            Console.Error.WriteLine($"[onnx] {Path.GetFileName(modelFile)}: no room on the graphics card, running on the CPU");
            return NewSession(modelFile, false, cpuThreads, frugal);
        }
    }

    private static InferenceSession NewSession(string modelFile, bool gpu, int cpuThreads, bool frugal)
    {
        if (SessionMaker is { } maker)
        {
            return maker(modelFile, gpu, cpuThreads, frugal);
        }

        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
        };
        try
        {
            if (cpuThreads > 0)
            {
                options.IntraOpNumThreads = cpuThreads;
            }

            if (gpu)
            {
                if (frugal)
                {
                    // Big models on a small card: grow the memory pool by what is asked, not by doubling, and do not hunt for the fastest convolution with huge workspaces.
                    using var cuda = new OrtCUDAProviderOptions();
                    cuda.UpdateOptions(new Dictionary<string, string>
                    {
                        ["device_id"] = "0",
                        ["arena_extend_strategy"] = "kSameAsRequested",
                        ["cudnn_conv_algo_search"] = "HEURISTIC",
                        ["cudnn_conv_use_max_workspace"] = "0",
                    });
                    options.AppendExecutionProvider_CUDA(cuda);
                }
                else
                {
                    options.AppendExecutionProvider_CUDA(0);
                }
            }

            return new InferenceSession(modelFile, options);
        }
        finally
        {
            // the session keeps what it needs from the options
            options.Dispose();
        }
    }

    private bool ProbeCuda()
    {
        lock (ProbeGate)
        {
            var stale = _cudaWorks == false && !_cudaGoneForGood && Environment.TickCount64 >= _probeAgainAt;
            if (_cudaWorks.HasValue && !stale)
            {
                if (!_cudaWorks.Value && Mode == ComputeMode.Gpu)
                {
                    throw new InvalidOperationException("GPU requested but the CUDA execution provider failed: " + _cudaReason);
                }

                return _cudaWorks.Value;
            }

            try
            {
                RunProbe();
                _cudaWorks = true;
                _cudaReason = null;
            }
            catch (Exception ex)
            {
                _cudaWorks = false;
                _cudaReason = ex.Message.Split('\n')[0];
                // A full card is a passing state: probe again later. Anything else (no driver, no libraries) stays true for the life of the process.
                _cudaGoneForGood = !Muninn.Core.Processing.Failures.IsGpuOutOfMemory(ex);
                _probeAgainAt = Environment.TickCount64 + (long)ProbeAgainAfter.TotalMilliseconds;
                if (Mode == ComputeMode.Gpu)
                {
                    throw new InvalidOperationException("GPU requested but the CUDA execution provider failed: " + ex.Message, ex);
                }
            }

            return _cudaWorks.Value;
        }
    }

    /// <summary>Runs a tiny graph embedded in the assembly on CUDA (a convolution and a matrix product, so cuDNN and cuBLAS load): no downloaded model is needed.</summary>
    private static void DefaultProbe()
    {
        PreloadCudaLibraries();
        using var options = new SessionOptions { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        options.AppendExecutionProvider_CUDA(0);
        using var session = new InferenceSession(ProbeModel(), options);
        using var input = OrtValue.CreateTensorValueFromMemory(new float[64], new long[] { 1, 1, 8, 8 });
        using var runOptions = new RunOptions();
        using var result = session.Run(runOptions, new[] { "x" }, new[] { input }, new[] { "y" });
    }

    /// <summary>The bytes of the probe graph (input <c>x</c> [1,1,8,8], output <c>y</c> [1,4]).</summary>
    internal static byte[] ProbeModel()
    {
        using var stream = typeof(OnnxRuntimeFactory).Assembly.GetManifestResourceStream(ProbeResource)
            ?? throw new InvalidOperationException("The CUDA probe graph is missing from the assembly.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Forgets the probe (tests only).</summary>
    internal static void ForgetProbe()
    {
        lock (ProbeGate)
        {
            _cudaWorks = null;
            _cudaGoneForGood = false;
            _probeAgainAt = 0;
            _cudaReason = null;
        }
    }

    private static void PreloadCudaLibraries()
    {
        if (_preloaded)
        {
            return;
        }

        _preloaded = true;
        var dirs = ModelLocator.CudaLibraryDirectories().Where(Directory.Exists).ToList();
        foreach (var lib in CudaLibraryOrder)
        {
            foreach (var dir in dirs)
            {
                var path = Path.Combine(dir, lib);
                if (File.Exists(path) && NativeLibrary.TryLoad(path, out _))
                {
                    break;
                }
            }
        }
    }
}
