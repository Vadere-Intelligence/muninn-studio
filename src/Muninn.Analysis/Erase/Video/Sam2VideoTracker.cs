using System.Globalization;
using System.Runtime.InteropServices;
using Muninn.Core.Processing;
using SkiaSharp;

namespace Muninn.Analysis.Erase.Video;

/// <summary>
/// Follows the object with the SAM 2 video predictor (memory attention over the frames, so it keeps hold of the same person when others cross) in the Python
/// environment of the video pack (<c>sam2_track.py</c>; the <c>sam2</c> package is Apache-2.0). Used when the pack's SAM 2 part is installed; otherwise
/// <see cref="MaskTracker"/> follows the object frame by frame with the ONNX image model.
/// </summary>
public static class Sam2VideoTracker
{
    public static bool Available => VideoErasePack.Python() is not null && File.Exists(VideoErasePack.Sam2Script()) && File.Exists(VideoErasePack.Sam2Checkpoint()) && Environment.GetEnvironmentVariable("MUNINN_NO_SAM2_VIDEO") != "1";

    public static async Task<byte[][]> TrackAsync(IReadOnlyList<string> framePaths, int w, int h, IReadOnlyList<(int Frame, byte[] Mask)> keys, string workDir, CancellationToken ct)
    {
        var frames = System.IO.Path.Combine(workDir, "frames");
        var masks = System.IO.Path.Combine(workDir, "keys");
        var output = System.IO.Path.Combine(workDir, "out");
        Directory.CreateDirectory(frames);
        Directory.CreateDirectory(masks);
        for (var i = 0; i < framePaths.Count; i++)
        {
            File.Copy(framePaths[i], System.IO.Path.Combine(frames, i.ToString("D5", CultureInfo.InvariantCulture) + ".jpg"), overwrite: true);
        }

        var entries = new List<string>();
        foreach (var group in keys.GroupBy(k => Math.Clamp(k.Frame, 0, framePaths.Count - 1)))
        {
            var path = System.IO.Path.Combine(masks, group.Key.ToString("D5", CultureInfo.InvariantCulture) + ".png");
            Write(path, group.Last().Mask, w, h);
            entries.Add($"{{\"frame\": {group.Key.ToString(CultureInfo.InvariantCulture)}, \"mask\": {System.Text.Json.JsonSerializer.Serialize(path)}}}");
        }

        var keyFile = System.IO.Path.Combine(workDir, "keys.json");
        await File.WriteAllTextAsync(keyFile, "[" + string.Join(",", entries) + "]", ct).ConfigureAwait(false);
        var env = new Dictionary<string, string> { ["PYTHONUNBUFFERED"] = "1", ["PYTHONNOUSERSITE"] = "1", ["PYTORCH_CUDA_ALLOC_CONF"] = "expandable_segments:True" };
        // The graphics card may be busy with something else (the fill, another program): when it runs out of memory the tiny model is run on the processor instead.
        ProcessResult? result = null;
        foreach (var device in new[] { "auto", "cpu" })
        {
            result = await ProcessRunner.RunAsync(
                VideoErasePack.Python()!,
                new[] { "-I", VideoErasePack.Sam2Script(), "--frames", frames, "--keys", keyFile, "--out", output, "--checkpoint", VideoErasePack.Sam2Checkpoint(), "--device", device },
                environment: env,
                cancellationToken: ct).ConfigureAwait(false);
            if (result.ExitCode == 0 || !result.StdErr.Contains("out of memory", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        if (result!.ExitCode != 0)
        {
            throw new InvalidOperationException("SAM 2 no ha podido seguir el objeto: " + string.Join(' ', result.StdErr.Split('\n').Where(l => l.Trim().Length > 0).TakeLast(3)).Trim());
        }

        var tracked = new byte[framePaths.Count][];
        for (var i = 0; i < tracked.Length; i++)
        {
            tracked[i] = Read(System.IO.Path.Combine(output, i.ToString("D5", CultureInfo.InvariantCulture) + ".png"), w, h);
        }

        return tracked;
    }

    private static void Write(string path, byte[] mask, int w, int h)
    {
        var gray = new byte[w * h];
        for (var i = 0; i < gray.Length; i++)
        {
            gray[i] = mask[i] != 0 ? (byte)255 : (byte)0;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        Marshal.Copy(gray, 0, bitmap.GetPixels(), gray.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static byte[] Read(string path, int w, int h)
    {
        using var bitmap = SKBitmap.Decode(path) ?? throw new InvalidOperationException("No se puede leer " + path);
        using var gray = bitmap.Copy(SKColorType.Gray8);
        var bytes = new byte[gray.Width * gray.Height];
        Marshal.Copy(gray.GetPixels(), bytes, 0, bytes.Length);
        var mask = new byte[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            mask[i] = bytes[i] > 127 ? (byte)1 : (byte)0;
        }

        return gray.Width == w && gray.Height == h ? mask : MaskOps.Resize(mask, gray.Width, gray.Height, w, h);
    }
}
