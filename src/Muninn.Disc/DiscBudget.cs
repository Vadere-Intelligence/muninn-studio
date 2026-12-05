using System.Globalization;
using Muninn.Core.Localization;

namespace Muninn.Disc;

/// <summary>One film as the size budget sees it: how long it plays and how many AC-3 tracks it carries.</summary>
public sealed record BudgetFilm(double Seconds, int AudioTracks = 1);

/// <summary>The outcome of sizing a disc: the medium, the video rate the encoder will be capped at, and the largest size the streams can reach.</summary>
/// <param name="VideoKbps">Video rate used for the size (an upper bound): the cap when it bites, otherwise the encoder's normal rate (peak rate for HEVC).</param>
/// <param name="CapKbps">The cap to hand the encoder (x264/x265 VBV or MPEG-2 rate), never above the encoder maximum.</param>
public sealed record DiscPlan(
    DiscFormat Format,
    DiscMedia Media,
    double BudgetKbps,
    int VideoKbps,
    int CapKbps,
    bool Reduced,
    bool Fits,
    long Bytes,
    string? Warning,
    DiscMedia? Suggestion);

/// <summary>
/// Size budget of a disc. The usable capacity of the medium, minus the audio, the menus and a 3 % safety margin, is shared over the playing time
/// (films that are played twice by "play all" count twice); that gives the average video rate the films can have. The encoders are capped at it
/// (x264/x265 VBV maxrate, MPEG-2 maxrate), so the size shown before encoding is an upper bound and not a guess of an average.
/// </summary>
public static class DiscBudget
{
    public const double SafetyMargin = 0.03;
    public const double AudioKbps = 384;

    /// <summary>Menu streams, stills and file system tables: a reserve instead of a measurement (moving menus are the largest part).</summary>
    public static long MenuReserveBytes(DiscFormat format)
    {
        return format switch
        {
            DiscFormat.Uhd => 400_000_000,
            DiscFormat.Bd => 300_000_000,
            DiscFormat.Dvd => 100_000_000,
            _ => 50_000_000,
        };
    }

    /// <summary>Rate the encoder aims at when there is room (the average that was always assumed).</summary>
    public static int NormalKbps(DiscFormat format)
    {
        return format switch
        {
            DiscFormat.Uhd => 30000,
            DiscFormat.Dvd => DvdEncoding.VideoKbps,
            DiscFormat.Avchd => 15000,
            _ => 15000,
        };
    }

    /// <summary>Highest video rate the encoder is ever allowed to reach (below the spec: BD 40 Mbit/s video, UHD 64 Mbit/s inner zone, DVD 9.8 Mbit/s total).</summary>
    public static int EncoderMaxKbps(DiscFormat format)
    {
        return format switch
        {
            DiscFormat.Uhd => UhdEncoding.DefaultMaxRateKbps,
            DiscFormat.Dvd => DvdEncoding.MaxKbps,
            DiscFormat.Avchd => AvchdBuilder.MaxRateKbps,
            _ => 25000,
        };
    }

    /// <summary>Below this average rate the picture is bad enough that the disc is refused rather than made.</summary>
    public static int FloorKbps(DiscFormat format)
    {
        return format switch
        {
            DiscFormat.Uhd => 8000,
            DiscFormat.Dvd => 2500,
            _ => 4000,
        };
    }

    /// <summary>Below this rate the reduction is strong and a bigger disc is suggested.</summary>
    public static int StrongReductionKbps(DiscFormat format)
    {
        return format switch
        {
            DiscFormat.Uhd => 18000,
            DiscFormat.Dvd => 4000,
            _ => 10000,
        };
    }

    /// <summary>Playing time on the disc: with several films on a menu disc the first n-1 are authored twice (see <see cref="DiscSizing.EstimateDiscBytes"/>).</summary>
    private static IEnumerable<(BudgetFilm Film, double Weight)> Weighted(DiscFormat format, IReadOnlyList<BudgetFilm> films)
    {
        var twice = format is DiscFormat.Bd or DiscFormat.Uhd;
        for (var i = 0; i < films.Count; i++)
        {
            yield return (films[i], twice && i < films.Count - 1 ? 2 : 1);
        }
    }

    /// <summary>The average video rate in kbit/s the films can have on <paramref name="media"/>.</summary>
    public static double BudgetKbps(DiscFormat format, DiscMedia media, IReadOnlyList<BudgetFilm> films)
    {
        var weighted = Weighted(format, films).ToList();
        var seconds = weighted.Sum(w => w.Film.Seconds * w.Weight);
        if (seconds <= 0)
        {
            return EncoderMaxKbps(format);
        }

        var audioBytes = weighted.Sum(w => w.Film.Seconds * w.Weight * w.Film.AudioTracks * AudioKbps * 1000.0 / 8.0);
        var streamBytes = (media.UsableBytes * (1 - SafetyMargin) - MenuReserveBytes(format)) / DiscSizing.OverheadFactor(format) - audioBytes;
        return Math.Max(0, streamBytes * 8.0 / 1000.0 / seconds);
    }

    /// <summary>Bytes the disc holds when the video runs at <paramref name="videoKbps"/> all the time (audio and play-all copies included, without menus).</summary>
    public static long BytesAt(DiscFormat format, IReadOnlyList<BudgetFilm> films, double videoKbps)
    {
        var bytes = Weighted(format, films).Sum(w => w.Film.Seconds * w.Weight * ((videoKbps + (w.Film.AudioTracks * AudioKbps)) * 1000.0 / 8.0));
        return (long)(bytes * DiscSizing.OverheadFactor(format)) + MenuReserveBytes(format);
    }

    /// <summary>
    /// Sizes the disc. <paramref name="mediaKey"/> null picks the smallest medium where the films keep their normal quality, or the biggest one when none does.
    /// </summary>
    public static DiscPlan Plan(DiscFormat format, IReadOnlyList<BudgetFilm> films, string? mediaKey = null)
    {
        var all = DiscSizing.MediaFor(format);
        DiscMedia media;
        if (mediaKey is not null)
        {
            media = DiscSizing.Parse(format, mediaKey);
        }
        else
        {
            media = all.FirstOrDefault(m => BudgetKbps(format, m, films) >= NormalKbps(format)) ?? all[^1];
        }

        var budget = BudgetKbps(format, media, films);
        var normal = NormalKbps(format);
        var max = EncoderMaxKbps(format);
        var reduced = budget < normal;

        // HEVC runs at constant quality below its peak rate, so its worst case is the cap itself; the 1080/MPEG-2 encoders aim at the average, so the bound is the average.
        var ceiling = format == DiscFormat.Uhd ? max : normal;
        var cap = (int)Math.Floor(Math.Min(budget, max));
        var videoKbps = (int)Math.Floor(Math.Min(budget, ceiling));
        var fits = budget >= FloorKbps(format);
        var bytes = BytesAt(format, films, videoKbps);

        DiscMedia? suggestion = null;
        string? warning = null;
        if (reduced)
        {
            var mbps = Math.Round(budget / 1000.0).ToString("0", CultureInfo.InvariantCulture);
            warning = fits
                ? Loc.T("disc.budget.reduced", ("media", media.Name), ("size", (media.UsableBytes / 1_000_000_000).ToString("F0", CultureInfo.InvariantCulture)), ("mbps", mbps))
                : Loc.T("disc.budget.tooBig", ("media", media.Name), ("size", (media.UsableBytes / 1_000_000_000).ToString("F0", CultureInfo.InvariantCulture)), ("mbps", mbps));
            if (budget < StrongReductionKbps(format) || !fits)
            {
                suggestion = all.Where(m => m.UsableBytes > media.UsableBytes).FirstOrDefault(m => BudgetKbps(format, m, films) > budget);
                if (suggestion is not null)
                {
                    warning += Loc.T("disc.budget.suggest", ("media", suggestion.Name));
                }
            }
        }

        return new DiscPlan(format, media, budget, videoKbps, cap, reduced, fits, bytes, warning, suggestion);
    }

    /// <summary>The check after encoding: the real streams against the medium. Throws <see cref="DiscDoesNotFitException"/> when they do not fit.</summary>
    public static void EnsureFits(DiscFormat format, IReadOnlyList<long> filmBytes, DiscMedia media)
    {
        var real = DiscSizing.EstimateDiscBytes(filmBytes, format) + MenuReserveBytes(format);
        if (real > media.UsableBytes)
        {
            throw new DiscDoesNotFitException(real, media);
        }
    }
}

/// <summary>The encoded films take more than the disc holds. The server turns it into the <c>disc-too-big</c> error.</summary>
public sealed class DiscDoesNotFitException : Exception
{
    public DiscDoesNotFitException(long bytes, DiscMedia media)
        : base(string.Create(CultureInfo.InvariantCulture, $"The streams take {bytes} bytes and a {media.Name} holds {media.UsableBytes}."))
    {
        Bytes = bytes;
        Media = media;
    }

    public long Bytes { get; }
    public DiscMedia Media { get; }

    /// <summary>The sentence for people.</summary>
    public string PersonMessage => Loc.T("disc.budget.person", ("size", (Bytes / 1_000_000_000.0).ToString("F1", Loc.Culture)), ("media", Media.Name), ("capacity", (Media.UsableBytes / 1_000_000_000.0).ToString("F0", Loc.Culture)));

}
