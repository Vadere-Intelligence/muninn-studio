namespace Muninn.Analysis.Video.Highlights;

/// <summary>One sampled frame of a video: the still-picture measures (0..1) at <see cref="T"/> seconds.</summary>
public sealed class FrameSample
{
    public double T { get; set; }

    public double Sharp { get; set; }

    public double Exposure { get; set; }

    /// <summary>LAION aesthetic score mapped to 0..1; meaningful only when <see cref="HighlightSignals.HasAesthetic"/>.</summary>
    public double Aesthetic { get; set; }

    /// <summary>0 without a face; up to 1 for a clear face that fills a good part of the frame.</summary>
    public double Face { get; set; }
}

/// <summary>
/// What is measured in a video, one value per second of footage (bin <c>i</c> is the second <c>[i, i + 1)</c>) plus a few moments.
/// This is the part that costs time (decoding, models); scoring and choosing segments from it are cheap pure functions, so it is cached per file hash
/// and a different target length never reads the video again.
/// </summary>
public sealed class HighlightSignals
{
    /// <summary>Bump when the measures change in a way that invalidates cached results.</summary>
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;

    public double Duration { get; set; }

    public bool HasAudio { get; set; }

    public bool HasAesthetic { get; set; }

    public bool HasFaces { get; set; }

    public bool HasSpeech { get; set; }

    /// <summary>Subject motion with the camera's own movement taken out, 0..1.</summary>
    public double[] Activity { get; set; } = Array.Empty<double>();

    /// <summary>Camera shake, 0 (tripod) to 1 (very shaky).</summary>
    public double[] Shake { get; set; } = Array.Empty<double>();

    /// <summary>Audio interest, 0..1: loudness bursts over the surrounding level, loud noisy sound (applause, laughter, cheering).</summary>
    public double[] Audio { get; set; } = Array.Empty<double>();

    /// <summary>Fraction of the second that somebody speaks (voice detector).</summary>
    public double[] Speech { get; set; } = Array.Empty<double>();

    /// <summary>Times of hard cuts (a new shot starts).</summary>
    public List<double> Cuts { get; set; } = new();

    /// <summary>Times where the picture is calmest (little motion, no shake): good places to start or end a piece.</summary>
    public List<double> Calm { get; set; } = new();

    /// <summary>Spoken passages as <c>[start, end]</c> pairs.</summary>
    public List<double[]> SpeechRanges { get; set; } = new();

    public List<FrameSample> Samples { get; set; } = new();

    public int Seconds => (int)Math.Ceiling(Math.Max(Duration, 0));
}
