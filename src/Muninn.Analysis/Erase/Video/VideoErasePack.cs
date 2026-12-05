using System.Globalization;
using Muninn.Core.Audio;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;

namespace Muninn.Analysis.Erase.Video;

/// <summary>
/// The optional pack that fills the hole in a video: ProPainter (S-Lab License 1.0, non-commercial use only) in its own Python environment, installed
/// by <c>tools/video-erase/setup.sh</c> into <c>&lt;tools&gt;/video-erase</c>. It is run as a subprocess and is never bundled with Muninn or its installers.
/// </summary>
public static class VideoErasePack
{
    /// <summary>The licence line the interface shows next to the feature.</summary>
    public const string LicenceNote = "Uso no comercial";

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
        var python = VideoErasePack.Python() ?? throw new InvalidOperationException("El paquete de borrado de vídeo no está instalado.");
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
            throw new InvalidOperationException("ProPainter ha fallado: " + failure);
        }

        var frames = Directory.GetDirectories(outputDir).Select(d => System.IO.Path.Combine(d, "frames")).FirstOrDefault(Directory.Exists)
            ?? throw new InvalidOperationException("ProPainter no ha dejado fotogramas.");
        return Directory.GetFiles(frames, "*.png").OrderBy(f => f, StringComparer.Ordinal).ToList();
    }
}
