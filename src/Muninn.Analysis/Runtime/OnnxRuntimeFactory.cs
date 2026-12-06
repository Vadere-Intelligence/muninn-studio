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
/// and falls back to CPU, remembering why.
/// </summary>
public sealed class OnnxRuntimeFactory
{
    private static readonly string[] CudaLibraryOrder =
    {
        "libcudart.so.13", "libnvJitLink.so.13", "libcublasLt.so.13", "libcublas.so.13", "libcurand.so.10", "libcufft.so.12",
        "libcudnn.so.9",
    };

    private static bool _preloaded;
    private readonly object _gate = new();
    private bool? _cudaWorks;

    public OnnxRuntimeFactory(ComputeMode mode = ComputeMode.Auto)
    {
        Mode = mode;
    }

    public ComputeMode Mode { get; }

    /// <summary>Human readable reason when CUDA is not used.</summary>
    public string? CudaUnavailableReason { get; private set; }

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

    /// <summary>Create a session. <paramref name="allowGpu"/> false forces CPU for small models where GPU transfer costs more.</summary>
    public InferenceSession Create(string modelFile, bool allowGpu = true, int cpuThreads = 0, bool frugal = false)
    {
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
        };
        if (cpuThreads > 0)
        {
            options.IntraOpNumThreads = cpuThreads;
        }

        if (allowGpu && UsesGpu)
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

        try
        {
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
        lock (_gate)
        {
            if (_cudaWorks.HasValue)
            {
                return _cudaWorks.Value;
            }

            try
            {
                PreloadCudaLibraries();
                using var options = new SessionOptions { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
                options.AppendExecutionProvider_CUDA(0);
                // Run a tiny real model to be sure kernels load (cuDNN is loaded lazily).
                var probe = ModelLocator.Model("aesthetic_l14.onnx");
                using var session = new InferenceSession(probe, options);
                using var input = OrtValue.CreateTensorValueFromMemory(new float[768], new long[] { 1, 768 });
                using var runOptions = new RunOptions();
                using var result = session.Run(runOptions, new[] { "clip_embedding" }, new[] { input }, new[] { "score" });
                _cudaWorks = true;
            }
            catch (Exception ex) when (Mode != ComputeMode.Gpu)
            {
                _cudaWorks = false;
                CudaUnavailableReason = ex.Message.Split('\n')[0];
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("GPU requested but the CUDA execution provider failed: " + ex.Message, ex);
            }

            return _cudaWorks.Value;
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
