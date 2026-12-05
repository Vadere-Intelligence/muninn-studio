using Muninn.Core.Localization;

namespace Muninn.Core.Media;

/// <summary>
/// A silent track (FLAC of digital silence, a few kilobytes) of a given length, kept in the cache and made again when missing. The preview plays it in place of a
/// song whose file has gone, so the rest of the film still sounds and keeps its timing.
/// </summary>
public static class SilentTrack
{
    public static string Title => Loc.T("core.silent.title");
    private const string Prefix = "muninn-silence-";

    public static string PathFor(int seconds, string cacheDir)
    {
        return Path.Combine(Path.GetFullPath(cacheDir), "silence", $"{Prefix}{seconds}s.flac");
    }

    /// <summary>Whether a song path is one of these silent tracks (they can always be made again).</summary>
    public static bool IsSilentTrack(string path, out int seconds)
    {
        seconds = 0;
        var name = Path.GetFileNameWithoutExtension(path);
        return name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith('s')
            && int.TryParse(name.AsSpan(Prefix.Length, name.Length - Prefix.Length - 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out seconds) && seconds > 0;
    }

    /// <summary>Writes the silent track at <paramref name="file"/> unless it exists. The length comes from the file name.</summary>
    public static async Task EnsureAsync(string file, CancellationToken ct)
    {
        if (File.Exists(file))
        {
            return;
        }

        if (!IsSilentTrack(file, out var seconds))
        {
            throw new ArgumentException($"Not a silent track: {file}", nameof(file));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var partial = file + "." + Environment.ProcessId + ".part.flac";
        try
        {
            await Processing.ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                new[]
                {
                    "-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo", "-t", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "-metadata", "title=" + Title, "-c:a", "flac", partial,
                },
                cancellationToken: ct).ConfigureAwait(false);
            File.Move(partial, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }
    }
}
