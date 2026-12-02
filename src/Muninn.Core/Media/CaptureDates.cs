namespace Muninn.Core.Media;

/// <summary>One rule for capture dates read from files: a date before the first digital cameras or in the future is a clock or tag error.</summary>
public static class CaptureDates
{
    /// <summary>Earliest capture date taken as real (1990-01-01); anything older (1970 epoch zeros, 1904 QuickTime zeros) is "no date".</summary>
    public static readonly DateTimeOffset Earliest = new(1990, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The date when it lies between <see cref="Earliest"/> and tomorrow, otherwise null ("no date").</summary>
    public static DateTimeOffset? Plausible(DateTimeOffset? date, DateTimeOffset? now = null)
    {
        if (date is not { } value)
        {
            return null;
        }

        var limit = (now ?? DateTimeOffset.UtcNow).AddDays(1);
        return value >= Earliest && value <= limit ? value : null;
    }
}
