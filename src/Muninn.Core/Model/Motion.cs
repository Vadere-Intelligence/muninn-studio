namespace Muninn.Core.Model;

/// <summary>How a motion photo (Samsung, Google or Apple Live Photo) is shown in a film. Strings, so they travel in the project JSON as they are.</summary>
public static class MotionModes
{
    /// <summary>The photo, as always: Ken Burns on the still.</summary>
    public const string Still = "still";

    /// <summary>The short clip plays at the scene's place.</summary>
    public const string Motion = "motion";

    /// <summary>The clip plays, then the scene holds on the still photo (the best quality) with a gentle Ken Burns.</summary>
    public const string MotionStill = "motion-still";

    public static readonly string[] All = { Still, Motion, MotionStill };

    /// <summary>The mode named by <paramref name="text"/>, or <see cref="Still"/> for anything else (null, an unknown word).</summary>
    public static string Normalize(string? text)
    {
        return text switch
        {
            Motion => Motion,
            MotionStill => MotionStill,
            _ => Still,
        };
    }

    public static bool IsValid(string? text)
    {
        return text is Still or Motion or MotionStill;
    }
}

/// <summary>Where the moving part of a motion photo comes from.</summary>
public static class MotionKinds
{
    /// <summary>A JPEG or HEIC with an MP4 appended (the <c>MotionPhoto_Data</c> / SEFT trailer, or the XMP container of newer phones).</summary>
    public const string Samsung = "samsung";

    /// <summary><c>MVIMG_*.jpg</c> (MicroVideo XMP) or the Motion Photo XMP container.</summary>
    public const string Google = "google";

    /// <summary>A photo and a <c>.MOV</c> next to it, paired by content identifier or by name and time.</summary>
    public const string Apple = "apple";
}

/// <summary>
/// The moving part of a photo and what the film does with it. The first block is what the probe found in the file (it never changes unless the file does),
/// the second block is what the person chose for this scene.
/// </summary>
public sealed record MotionSpec
{
    /// <summary>See <see cref="MotionKinds"/>.</summary>
    public required string Kind { get; init; }

    /// <summary>Embedded video (Samsung, Google): where the MP4 starts in the photo file, and its length in bytes. Zero for a Live Photo.</summary>
    public long Offset { get; init; }

    public long Length { get; init; }

    /// <summary>Live Photo: the <c>.MOV</c> next to the photo.</summary>
    public string? Companion { get; init; }

    /// <summary>The file the clip plays from: the extracted MP4 in the cache (embedded) or the companion MOV. A hint: it is made again from <see cref="Offset"/> when it is gone.</summary>
    public string? Video { get; init; }

    /// <summary>Hash of the photo file the extracted clip is named after.</summary>
    public string? Hash { get; init; }

    /// <summary>Second of the clip that shows the still photo (XMP presentation timestamp), or -1 when the file does not say.</summary>
    public double KeyTime { get; init; } = -1;

    /// <summary>Length of the clip in seconds.</summary>
    public double Seconds { get; init; }

    /// <summary>The clip has a sound track.</summary>
    public bool HasAudio { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public double Fps { get; init; }

    /// <summary>Cheap frame differencing says the clip really moves (null = not measured yet, false = almost static or just shaky).</summary>
    public bool? Moving { get; init; }

    /// <summary>One of <see cref="MotionModes"/>; null = what the film says (<see cref="Film.MotionPhotos"/>).</summary>
    public string? Mode { get; init; }

    /// <summary>The clip's own sound is heard (as the original sound of the film), at <see cref="Volume"/>. Off by default.</summary>
    public bool Sound { get; init; }

    public double Volume { get; init; } = 1.0;

    /// <summary>Stabilise the clip (as for a video).</summary>
    public bool Stabilize { get; init; }
}
