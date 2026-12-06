namespace Muninn.Analysis.Video.Highlights;

/// <summary>What «Mejores momentos» is asked for.</summary>
public sealed record HighlightOptions
{
    public const double MinTargetSeconds = 3;
    public const double MaxTargetSeconds = 20;
    public const double DefaultTargetSeconds = 6;

    /// <summary>A piece shorter than this is never suggested (two pieces of one second are a stutter, not a highlight).</summary>
    public const double MinSegmentSeconds = 2;

    /// <summary>Total length of what is kept, in seconds (split between the segments).</summary>
    public double TargetSeconds { get; init; } = DefaultTargetSeconds;

    /// <summary>How many pieces to keep (1 to 3).</summary>
    public int Segments { get; init; } = 1;

    /// <summary>
    /// Where the music beats fall, in seconds after the first piece starts playing on the timeline. When given, the end of every piece is moved to the nearest beat
    /// (within <see cref="BeatReach"/>) so the cuts of the film land on the music. Null = no music grid.
    /// </summary>
    public IReadOnlyList<double>? Beats { get; init; }

    /// <summary>How far a boundary may move to land on a scene change, a calm moment, a pause in speech or a beat.</summary>
    public double SnapReach { get; init; } = 0.75;

    public double BeatReach { get; init; } = 0.75;

    /// <summary>Clips not longer than this many seconds over the target are left whole: there is nothing worth cutting out.</summary>
    public double SlackSeconds { get; init; } = 1.0;

    public HighlightOptions Clamped()
    {
        return this with
        {
            TargetSeconds = double.IsFinite(TargetSeconds) ? Math.Clamp(TargetSeconds, MinTargetSeconds, MaxTargetSeconds) : DefaultTargetSeconds,
            Segments = Math.Clamp(Segments, 1, 3),
        };
    }
}

/// <summary>A piece of the video worth keeping, in seconds of the source.</summary>
/// <param name="Reasons">Up to two codes of what made it good: <c>faces</c>, <c>motion</c>, <c>sound</c>, <c>picture</c>, <c>look</c>.</param>
public sealed record HighlightSegment(double Start, double End, double Score, IReadOnlyList<string> Reasons)
{
    public double Length => End - Start;
}

/// <summary>The scores of every second plus the term-by-term parts they were built from (for the reasons).</summary>
public sealed class HighlightScores
{
    /// <summary>Final score of each second, 0..1.</summary>
    public double[] Score { get; init; } = Array.Empty<double>();

    public double[] Look { get; init; } = Array.Empty<double>();

    public double[] Motion { get; init; } = Array.Empty<double>();

    public double[] Faces { get; init; } = Array.Empty<double>();

    public double[] Sound { get; init; } = Array.Empty<double>();

    public double[] Picture { get; init; } = Array.Empty<double>();
}
