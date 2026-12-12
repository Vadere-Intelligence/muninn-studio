using System.Globalization;
using Muninn.Core.Audio;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Localization;

namespace Muninn.Analysis.Erase.Video;

/// <summary>
/// The optional pack that fills the hole in a video: ProPainter (S-Lab License 1.0, non-commercial use only) in its own Python environment, installed
/// by <c>tools/video-erase/setup.sh</c> into <c>&lt;tools&gt;/video-erase</c>. It is run as a subprocess and is never bundled with Muninn or its installers.
/// </summary>
public static class VideoErasePack
{
    /// <summary>The licence line the interface shows next to the feature.</summary>
    public static string LicenceNote => Loc.T("analysis.erase.licence");

    private static string? _device;

    public static string Root()
    {
        var env = Environment.GetEnvironmentVariable("MUNINN_VIDEOERASE_ROOT");
        return !string.IsNullOrWhiteSpace(env) ? env : System.IO.Path.Combine(AudioTools.Root(), "video-erase");
    }

    public static string? Python()
    {
        var root = Root();
        var candidates = new[] { System.IO.Path.Combine(root, "env", "bin", "python"), System.IO.Path.Combine(root, "env", "Scripts", "python.exe") };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string SourceDirectory()
    {
        return System.IO.Path.Combine(Root(), "src");
    }

    public static string Script()
    {
        return System.IO.Path.Combine(SourceDirectory(), "inference_propainter.py");
    }

    /// <summary>The SAM 2 video tracker script copied into the pack by <c>setup.sh</c>.</summary>
    public static string Sam2Script()
    {
        return System.IO.Path.Combine(Root(), "sam2_track.py");
    }

    public const string Sam2CheckpointName = "sam2.1_hiera_tiny.pt";

    public static string Sam2Checkpoint()
    {
        return System.IO.Path.Combine(Root(), "models", Sam2CheckpointName);
    }

    /// <summary>The MiniMax-Remover part of the pack (optional, CC BY-NC 4.0 weights): its source, its script and its three weight folders.</summary>
    public static string MiniMaxRoot()
    {
        return System.IO.Path.Combine(Root(), "minimax");
    }

    public static string MiniMaxScript()
    {
        return System.IO.Path.Combine(Root(), "minimax_fill.py");
    }

    public static readonly string[] MiniMaxFiles = { "vae/diffusion_pytorch_model.safetensors", "transformer/diffusion_pytorch_model.safetensors", "scheduler/scheduler_config.json", "transformer/config.json", "vae/config.json" };

    public static bool MiniMaxInstalled => Installed && File.Exists(MiniMaxScript()) && MiniMaxFiles.All(f => File.Exists(System.IO.Path.Combine(MiniMaxRoot(), f)));

    /// <summary>
    /// The fill engine to use: MiniMax-Remover (generative, better for what no frame ever shows) when its part of the pack is installed, with ProPainter as the
    /// fallback when it fails or runs out of graphics memory; ProPainter alone otherwise; null when the pack is not installed. <c>MUNINN_VIDEOERASE_ENGINE=propainter</c> forces ProPainter.
    /// </summary>
    public static IVideoFillRunner? Runner()
    {
        if (!Installed)
        {
            return null;
        }

        var forced = Environment.GetEnvironmentVariable("MUNINN_VIDEOERASE_ENGINE");
        if (MiniMaxInstalled && !string.Equals(forced, "propainter", StringComparison.OrdinalIgnoreCase))
        {
            return new FallbackRunner(new MiniMaxRunner(), new ProPainterRunner());
        }

        return new ProPainterRunner();
    }

    /// <summary>The second engine the quality gate tries where the first one's fill looks bad: ProPainter when MiniMax-Remover is the main engine, else none.</summary>
    public static IVideoFillRunner? AlternateRunner()
    {
        var forced = Environment.GetEnvironmentVariable("MUNINN_VIDEOERASE_ENGINE");
        return Installed && MiniMaxInstalled && !string.Equals(forced, "propainter", StringComparison.OrdinalIgnoreCase) ? new ProPainterRunner() : null;
    }

    /// <summary>The scene analysis (people and camera motion) when the pack has its parts, else null (the v3 method is used).</summary>
    public static ISceneAnalyzer? Scene()
    {
        return ScenePrepRunner.Available ? new ScenePrepRunner() : null;
    }

    public static readonly string[] WeightFiles = { "ProPainter.pth", "raft-things.pth", "recurrent_flow_completion.pth" };

    public static bool Installed => Python() is not null && File.Exists(Script()) && WeightFiles.All(f => File.Exists(System.IO.Path.Combine(SourceDirectory(), "weights", f)));

    /// <summary>The device if it is already known; otherwise starts finding it in the background (importing PyTorch takes seconds) and returns null.</summary>
    public static string? CachedDevice()
    {
        if (_device is null && Installed)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await DeviceAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // best effort: the interface just does not show the device
                }
            });
        }

        return _device;
    }

    /// <summary>"cuda", "mps" or "cpu" as PyTorch sees it (asked once, about a second); null when the pack is not installed.</summary>
    public static async Task<string?> DeviceAsync(CancellationToken ct = default)
    {
        if (_device is not null)
        {
            return _device;
        }

        if (Python() is not { } python)
        {
            return null;
        }

        var result = await ProcessRunner.RunAsync(
            python,
            new[] { "-c", "import torch; print('cuda' if torch.cuda.is_available() else 'mps' if getattr(torch.backends, 'mps', None) and torch.backends.mps.is_available() else 'cpu')" },
            cancellationToken: ct).ConfigureAwait(false);
        _device = result.ExitCode == 0 ? result.StdOut.Trim() : "cpu";
        return _device;
    }
}

/// <summary>Fills the masked part of a run of frames. The seam of the video removal: the real one is ProPainter, tests use a fake.</summary>
public interface IVideoFillRunner
{
    /// <summary>
    /// Reads <c>frames/00000.jpg...</c> and <c>masks/00000.png...</c> (255 = fill) of one chunk and writes the filled frames as PNG files into
    /// <paramref name="outputDir"/> (any names that sort in frame order). Returns the files in frame order.
    /// </summary>
    Task<IReadOnlyList<string>> FillAsync(string framesDir, string masksDir, string outputDir, int frameCount, double fps, CancellationToken ct);
}

/// <summary>Runs <c>inference_propainter.py</c> of the pack (fp16, one sub-video per chunk so it fits an 8 GB card).</summary>
public sealed class ProPainterRunner : IVideoFillRunner
{
    public async Task<IReadOnlyList<string>> FillAsync(string framesDir, string masksDir, string outputDir, int frameCount, double fps, CancellationToken ct)
    {
        var python = VideoErasePack.Python() ?? throw new InvalidOperationException(Loc.T("analysis.erase.packMissing"));
        Directory.CreateDirectory(outputDir);
        var env = new Dictionary<string, string> { ["PYTHONUNBUFFERED"] = "1", ["PYTHONNOUSERSITE"] = "1", ["PYTORCH_CUDA_ALLOC_CONF"] = "expandable_segments:True" };
        string? failure = null;

        // The next tries ask for less memory (shorter sub-videos and neighbourhoods, then a smaller picture, scaled back by ProPainter) when one ran out of graphics memory.
        foreach (var (sub, neighbours, scale) in new[] { (16, 10, 1.0), (8, 6, 0.75), (6, 4, 0.5) })
        {
            var args = new List<string>
            {
                VideoErasePack.Script(), "-i", framesDir, "-m", masksDir, "-o", outputDir, "--save_frames", "--fp16",
                "--mask_dilation", "2", "--neighbor_length", neighbours.ToString(CultureInfo.InvariantCulture), "--ref_stride", "10", "--raft_iter", "20",
                "--subvideo_length", sub.ToString(CultureInfo.InvariantCulture), "--resize_ratio", scale.ToString("0.##", CultureInfo.InvariantCulture),
                "--save_fps", Math.Max(1, (int)Math.Round(fps)).ToString(CultureInfo.InvariantCulture),
            };
            var result = await ProcessRunner.RunAsync(python, args, environment: env, workingDirectory: VideoErasePack.SourceDirectory(), cancellationToken: ct).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                failure = null;
                break;
            }

            failure = string.Join(' ', result.StdErr.Split('\n').Where(l => l.Trim().Length > 0).TakeLast(3)).Trim();
            if (!result.StdErr.Contains("out of memory", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        if (failure is not null)
        {
            throw new InvalidOperationException("ProPainter failed: " + failure);
        }

        var frames = Directory.GetDirectories(outputDir).Select(d => System.IO.Path.Combine(d, "frames")).FirstOrDefault(Directory.Exists)
            ?? throw new InvalidOperationException(Loc.T("analysis.erase.noFrames"));
        return Directory.GetFiles(frames, "*.png").OrderBy(f => f, StringComparer.Ordinal).ToList();
    }
}


/// <summary>Tries <paramref name="first"/> and, when it fails (out of graphics memory, a broken install), runs <paramref name="second"/> on the same chunk.</summary>
public sealed class FallbackRunner : IVideoFillRunner, IReleasable
{
    private readonly IVideoFillRunner _first;
    private readonly IVideoFillRunner _second;
    private bool _firstBroken;

    /// <summary>True when the first engine failed on this run and the second one made the chunks.</summary>
    public bool FirstBroken => _firstBroken;

    public FallbackRunner(IVideoFillRunner first, IVideoFillRunner second)
    {
        _first = first;
        _second = second;
    }

    public async Task<IReadOnlyList<string>> FillAsync(string framesDir, string masksDir, string outputDir, int frameCount, double fps, CancellationToken ct)
    {
        if (!_firstBroken)
        {
            try
            {
                return await _first.FillAsync(framesDir, masksDir, outputDir, frameCount, fps, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // The generative engine could not do it (not enough graphics memory, or it is not working here): the chunk goes to the other one.
                _firstBroken = true;
                if (Directory.Exists(outputDir))
                {
                    Directory.Delete(outputDir, recursive: true);
                }
            }
        }

        return await _second.FillAsync(framesDir, masksDir, outputDir, frameCount, fps, ct).ConfigureAwait(false);
    }

    /// <summary>Gives back what the first engine holds, and lets the next run try it again (an out-of-memory may have been the other programs' doing).</summary>
    public async Task ReleaseAsync()
    {
        _firstBroken = false;
        if (_first is IReleasable first)
        {
            await first.ReleaseAsync().ConfigureAwait(false);
        }

        if (_second is IReleasable second)
        {
            await second.ReleaseAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>An engine that holds graphics memory between chunks and gives it back on request.</summary>
public interface IReleasable
{
    Task ReleaseAsync();
}

/// <summary>
/// Runs <c>minimax_fill.py --serve</c> of the pack: MiniMax-Remover (CC BY-NC 4.0 weights, optional) fills the masked part with a video diffusion model at a reduced
/// size. The process is started on the first chunk, loads the 2.7 GB of weights once and answers every chunk of the run; <see cref="ReleaseAsync"/> ends it.
/// </summary>
public sealed class MiniMaxRunner : IVideoFillRunner, IReleasable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private System.Diagnostics.Process? _process;
    private readonly Queue<string> _errors = new();

    public async Task<IReadOnlyList<string>> FillAsync(string framesDir, string masksDir, string outputDir, int frameCount, double fps, CancellationToken ct)
    {
        Directory.CreateDirectory(outputDir);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var process = await EnsureStartedAsync(ct).ConfigureAwait(false);
            var job = System.Text.Json.JsonSerializer.Serialize(new { frames = framesDir, masks = masksDir, @out = outputDir });
            string? answer;
            try
            {
                await process.StandardInput.WriteLineAsync(job.AsMemory(), ct).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
                answer = await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The answer to this job would stay in the pipe and be read as the answer to the next one: the process goes (and its graphics memory with it).
                Kill();
                throw;
            }

            if (answer is null)
            {
                Kill();
                throw new InvalidOperationException("MiniMax-Remover stopped suddenly: " + Tail());
            }

            using var doc = System.Text.Json.JsonDocument.Parse(answer);
            var status = doc.RootElement.GetProperty("status").GetString();
            if (status != "ok")
            {
                throw new InvalidOperationException(status == "oom" ? "MiniMax-Remover: out of memory" : "MiniMax-Remover failed: " + Tail());
            }
        }
        finally
        {
            _gate.Release();
        }

        var files = Directory.GetFiles(outputDir, "*.png").OrderBy(f => f, StringComparer.Ordinal).ToList();
        if (files.Count == 0)
        {
            throw new InvalidOperationException("MiniMax-Remover left no frames.");
        }

        return files;
    }

    private async Task<System.Diagnostics.Process> EnsureStartedAsync(CancellationToken ct)
    {
        if (_process is { HasExited: false })
        {
            return _process;
        }

        var python = VideoErasePack.Python() ?? throw new InvalidOperationException(Loc.T("analysis.erase.packMissing"));
        var info = new System.Diagnostics.ProcessStartInfo(python)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = VideoErasePack.MiniMaxRoot(),
        };
        foreach (var a in new[] { "-I", VideoErasePack.MiniMaxScript(), "--serve", "--root", VideoErasePack.MiniMaxRoot() })
        {
            info.ArgumentList.Add(a);
        }

        info.Environment["PYTHONUNBUFFERED"] = "1";
        info.Environment["PYTHONNOUSERSITE"] = "1";
        info.Environment["PYTORCH_CUDA_ALLOC_CONF"] = "expandable_segments:True";
        info.Environment["HF_HUB_OFFLINE"] = "1";
        // tracked, so the backend's shutdown ends it too
        var process = Muninn.Core.Processing.ChildProcesses.Start(info) ?? throw new InvalidOperationException("Cannot start MiniMax-Remover.");
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { Length: > 0 })
            {
                lock (_errors)
                {
                    _errors.Enqueue(e.Data);
                    while (_errors.Count > 12)
                    {
                        _errors.Dequeue();
                    }
                }
            }
        };
        process.BeginErrorReadLine();
        _process = process;
        string? ready;
        try
        {
            ready = await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill();
            throw;
        }

        if (ready is null || !ready.Contains("ready", StringComparison.Ordinal))
        {
            var oom = (ready ?? string.Empty).Contains("oom", StringComparison.Ordinal);
            Kill();
            throw new InvalidOperationException(oom ? "MiniMax-Remover: out of memory" : "MiniMax-Remover did not start: " + Tail());
        }

        return process;
    }

    private string Tail()
    {
        lock (_errors)
        {
            return string.Join(' ', _errors.TakeLast(3)).Trim();
        }
    }

    private void Kill()
    {
        try
        {
            if (_process is { HasExited: false } p)
            {
                p.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // already gone
        }

        _process?.Dispose();
        _process = null;
    }

    public async Task ReleaseAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_process is { HasExited: false } p)
            {
                try
                {
                    p.StandardInput.Close();
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // it did not end by itself
                }
            }

            Kill();
        }
        finally
        {
            _gate.Release();
        }
    }
}
