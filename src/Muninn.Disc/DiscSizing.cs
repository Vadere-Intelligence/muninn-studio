namespace Muninn.Disc;

/// <summary>A disc medium. <see cref="UsableBytes"/> is a safe figure below the nominal capacity (layer break guard, file system and menus).</summary>
public sealed record DiscMedia(string Key, string Name, long UsableBytes);

/// <summary>Which medium a set of encoded films needs, and what to say when it does not fit.</summary>
public static class DiscSizing
{
    public static readonly IReadOnlyList<DiscMedia> BluRayMedia = new[]
    {
        new DiscMedia("bd25", "BD-25", 23_000_000_000),
        new DiscMedia("bd50", "BD-50", 46_000_000_000),
    };

    /// <summary>A UHD disc image also plays from a plain BD-R of 25 GB when the film is short: the format does not need the bigger media, only the bitrate does.</summary>
    public static readonly IReadOnlyList<DiscMedia> UhdMedia = new[]
    {
        new DiscMedia("bd25", "BD-25", 23_000_000_000),
        new DiscMedia("bd50", "BD-50", 46_000_000_000),
        new DiscMedia("bd66", "BD-66", 61_000_000_000),
        new DiscMedia("bd100", "BD-100", 92_000_000_000),
    };

    public static readonly IReadOnlyList<DiscMedia> DvdMedia = new[]
    {
        new DiscMedia("dvd5", "DVD-5", 4_300_000_000),
        new DiscMedia("dvd9", "DVD-9 (doble capa)", 7_800_000_000),
    };

    /// <summary>AVCHD goes onto a DVD (about 20 minutes of 1080 at 17 Mbit/s per layer), a BD-R or anything that holds files.</summary>
    public static readonly IReadOnlyList<DiscMedia> AvchdMedia = new[]
    {
        new DiscMedia("dvd5", "DVD-5", 4_300_000_000),
        new DiscMedia("dvd9", "DVD-9 (doble capa)", 7_800_000_000),
        new DiscMedia("bd25", "BD-25", 23_000_000_000),
    };

    /// <summary>The media a format can be written to, smallest first.</summary>
    public static IReadOnlyList<DiscMedia> MediaFor(DiscFormat format)
    {
        return format switch
        {
            DiscFormat.Uhd => UhdMedia,
            DiscFormat.Dvd => DvdMedia,
            DiscFormat.Avchd => AvchdMedia,
            _ => BluRayMedia,
        };
    }

    /// <summary>Elementary stream bytes to bytes on the disc: 192-byte source packets of 188-byte transport packets plus PES headers (about 6 %). A Blu-ray figure keeps its old margin (1.0).</summary>
    public static double OverheadFactor(DiscFormat format)
    {
        return format == DiscFormat.Uhd ? 1.06 : 1.0;
    }

    public static DiscMedia Parse(DiscFormat format, string key)
    {
        var text = key.Replace("-", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();
        return MediaFor(format).FirstOrDefault(m => m.Key == text)
            ?? throw new ArgumentException($"{key}: a {format} disc is written to {string.Join(", ", MediaFor(format).Select(m => m.Key))}.");
    }

    /// <summary>Estimated bytes of a video stream: the average bitrate of the video plus the audio tracks over the duration.</summary>
    public static long EstimateStreamBytes(double seconds, double videoKbps, int audioTracks, double audioKbps = 384)
    {
        return (long)(seconds * ((videoKbps + (audioTracks * audioKbps)) * 1000.0 / 8.0));
    }

    /// <summary>
    /// Bytes the streams take on the disc. With several films the first n-1 are authored twice (the "play all" chain, see <see cref="ObdaProject.PlayAllTarget"/>),
    /// so they count twice. <paramref name="filmBytes"/> is the elementary stream size of every film (video plus audio), in disc order.
    /// </summary>
    public static long EstimateDiscBytes(IReadOnlyList<long> filmBytes, DiscFormat format)
    {
        if (filmBytes.Count == 0)
        {
            return 0;
        }

        // A DVD plays on in a chain with a register and stores every film once; an AVCHD disc has no menu and so no chain either.
        var sum = format is DiscFormat.Dvd or DiscFormat.Avchd ? filmBytes.Sum() : filmBytes.Sum() + filmBytes.Take(filmBytes.Count - 1).Sum();
        return (long)(sum * OverheadFactor(format));
    }

    /// <summary>The smallest medium of the format that holds <paramref name="bytes"/>, or null when even the largest does not.</summary>
    public static DiscMedia? Choose(DiscFormat format, long bytes)
    {
        return MediaFor(format).FirstOrDefault(m => bytes <= m.UsableBytes);
    }

    /// <summary>Warnings for a plan: content larger than the chosen/target medium, and the compatibility note for the big recordable media.</summary>
    public static List<string> Warnings(DiscFormat format, long bytes, DiscMedia target, bool explicitTarget)
    {
        var warnings = new List<string>();
        if (bytes > target.UsableBytes)
        {
            warnings.Add($"the streams need about {bytes / 1_000_000_000.0:F1} GB and a {target.Name} holds about {target.UsableBytes / 1_000_000_000.0:F0} GB: the ISO will not fit that disc"
                         + (explicitTarget ? " (--disc-size)" : string.Empty));
        }

        if (format == DiscFormat.Uhd && target.UsableBytes > UhdMedia.First(m => m.Key == "bd50").UsableBytes)
        {
            warnings.Add($"{target.Name} is a BD-R XL disc: many players cannot read recordable media of more than 50 GB; keep the film under about {UhdMedia.First(m => m.Key == "bd50").UsableBytes / 1_000_000_000} GB if the disc must play everywhere");
        }

        return warnings;
    }
}
