using System.Diagnostics;
using System.Globalization;

namespace Muninn.Core.Tracking;

/// <summary>Reads a stretch of a video as small RGB frames (what the tracker looks at) through one ffmpeg run.</summary>
public static class FrameReader
{
    /// <summary>Width the frames are scaled to: enough for a face or a car, small enough to track a minute in seconds.</summary>
    public const int TrackWidth = 480;

    public static (int Width, int Height) SizeFor(int sourceWidth, int sourceHeight, int width = TrackWidth)
    {
        var height = (int)Math.Round(width * (double)sourceHeight / Math.Max(1, sourceWidth) / 2) * 2;
        return (width, Math.Max(2, height));
    }

    public static async Task<List<TrackFrame>> ReadAsync(string source, double from, double seconds, double fps, int sourceWidth, int sourceHeight, CancellationToken ct, int frameWidth = TrackWidth)
    {
        var (width, height) = SizeFor(sourceWidth, sourceHeight, frameWidth);
        var info = new ProcessStartInfo("ffmpeg")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[]
                 {
                     "-v", "error", "-ss", from.ToString("F3", CultureInfo.InvariantCulture), "-t", seconds.ToString("F3", CultureInfo.InvariantCulture), "-i", source,
                     "-an", "-sn", "-vf", $"fps={fps.ToString("0.###", CultureInfo.InvariantCulture)},scale={width}:{height}:flags=area", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1",
                 })
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Muninn.Core.Processing.ChildProcesses.Start(info) ?? throw new InvalidOperationException("Cannot start ffmpeg.");
        using var registration = ct.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        });
        var errors = process.StandardError.ReadToEndAsync(ct);
        var frames = new List<TrackFrame>();
        var size = width * height * 3;
        var stream = process.StandardOutput.BaseStream;
        while (true)
        {
            var buffer = new byte[size];
            var read = 0;
            while (read < size)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(read, size - read), ct).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            if (read < size)
            {
                break;
            }

            frames.Add(new TrackFrame(width, height, buffer));
        }

        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        if (frames.Count == 0)
        {
            throw new InvalidOperationException("ffmpeg gave no frames: " + (await errors.ConfigureAwait(false)).Trim());
        }

        return frames;
    }
}
