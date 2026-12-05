using System.Globalization;

namespace Muninn.Core.Media;

/// <summary>
/// The one clock Muninn dates media with: the <b>local wall-clock time where the shot was taken</b> (what a camera's EXIF holds and what the person
/// remembers), stored as a <see cref="DateTimeOffset"/> with a zero offset. Sorting, grouping, titles and the library all use this value.
/// <para>Sources that carry real UTC instead are converted to it:</para>
/// <list type="number">
/// <item>A photo's EXIF <c>DateTimeOriginal</c> is already wall clock. Its <c>OffsetTimeOriginal</c>, when present, is kept as the shot's offset.</item>
/// <item>A video's <c>com.apple.quicktime.creationdate</c> carries its own offset: its local part is the wall clock.</item>
/// <item>A video's <c>creation_time</c> is UTC. It is converted with the offset of the shots of the same import that carry one (the nearest in time,
/// within <see cref="InferenceWindow"/>); without one, with this machine's time zone at that date.</item>
/// <item>GPX times and file times are UTC and are converted with this machine's time zone at that date.</item>
/// </list>
/// </summary>
public static class CaptureClock
{
    /// <summary>How far in time a shot with a known offset may be from a UTC-only one and still lend it its offset (a trip may cross time zones).</summary>
    public static readonly TimeSpan InferenceWindow = TimeSpan.FromDays(2);

    /// <summary>A local date and time as Muninn's capture clock.</summary>
    public static DateTimeOffset Wall(DateTime local)
    {
        return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeSpan.Zero);
    }

    /// <summary>A UTC instant on the capture clock, with <paramref name="offset"/> when it is known and otherwise this machine's zone at that date.</summary>
    public static DateTimeOffset FromUtc(DateTimeOffset utc, TimeSpan? offset = null, TimeZoneInfo? zone = null)
    {
        var o = offset ?? (zone ?? TimeZoneInfo.Local).GetUtcOffset(utc);
        return Wall(utc.UtcDateTime + o);
    }

    /// <summary>The capture time when there is one, otherwise the file's modification time (UTC) on the capture clock.</summary>
    public static DateTimeOffset OrFileTime(DateTimeOffset? captured, DateTimeOffset modifiedUtc)
    {
        return captured ?? FromUtc(modifiedUtc);
    }

    /// <summary>EXIF <c>OffsetTimeOriginal</c> ("+02:00", "-05:30"); null when absent or not an offset.</summary>
    public static TimeSpan? ParseExifOffset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var s = text.Trim();
        var negative = s.StartsWith('-');
        if (s.StartsWith('+') || negative)
        {
            s = s[1..];
        }

        if (!TimeSpan.TryParseExact(s, new[] { @"hh\:mm", @"hhmm", @"hh" }, CultureInfo.InvariantCulture, out var o) || o > TimeSpan.FromHours(14))
        {
            return null;
        }

        return negative ? -o : o;
    }

    /// <summary>
    /// A container date. When the text carries an offset (<c>com.apple.quicktime.creationdate</c>: <c>2025-07-14T14:05:00+0200</c>) the result is
    /// its wall clock and that offset; otherwise the text is UTC (<c>creation_time</c>) and <c>Offset</c> is null.
    /// </summary>
    public static (DateTimeOffset Instant, TimeSpan? Offset)? ParseContainerDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var s = text.Trim();
        // "+0200" is not an offset .NET reads: make it "+02:00"
        if (s.Length >= 5 && (s[^5] == '+' || s[^5] == '-') && s[^4..].All(char.IsAsciiDigit) && s.IndexOf('T') > 0)
        {
            s = s[..^2] + ":" + s[^2..];
        }

        var hasOffset = s.EndsWith('Z') || (s.Length >= 6 && (s[^6] == '+' || s[^6] == '-') && s[^3] == ':');
        if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return null;
        }

        // "Z" or no offset at all means UTC: the zone of the shot is unknown
        return hasOffset && !s.EndsWith('Z') ? (parsed, parsed.Offset) : (parsed.ToUniversalTime(), null);
    }

    /// <summary>
    /// Rewrites the capture times that came from UTC with a guessed zone (<see cref="ProbedMedia.CapturedUtc"/>) using the offset of the nearest
    /// shot of the same import that carries one (<see cref="ProbedMedia.CaptureOffset"/>), within <see cref="InferenceWindow"/>. The rest is unchanged.
    /// </summary>
    public static IReadOnlyList<ProbedMedia> Harmonise(IReadOnlyList<ProbedMedia> media)
    {
        var known = media
            .Where(m => m.CapturedAt is not null && m.CaptureOffset is not null)
            .Select(m => (Utc: m.CapturedAt!.Value.UtcDateTime - m.CaptureOffset!.Value, Offset: m.CaptureOffset!.Value))
            .OrderBy(k => k.Utc)
            .ToList();
        if (known.Count == 0)
        {
            return media;
        }

        return media.Select(m =>
        {
            if (m.CapturedUtc is not { } utc || m.CaptureOffset is not null || InferOffset(known, utc.UtcDateTime) is not { } offset)
            {
                return m;
            }

            return m with { CapturedAt = FromUtc(utc, offset), CaptureOffset = offset };
        }).ToList();
    }

    private static TimeSpan? InferOffset(List<(DateTime Utc, TimeSpan Offset)> known, DateTime utc)
    {
        TimeSpan? best = null;
        var bestGap = InferenceWindow;
        foreach (var k in known)
        {
            var gap = (k.Utc - utc).Duration();
            if (gap <= bestGap)
            {
                bestGap = gap;
                best = k.Offset;
            }
        }

        return best;
    }
}
