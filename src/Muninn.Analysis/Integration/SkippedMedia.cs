using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Analysis.Integration;

/// <summary>
/// A file of the library (or a song) that could not be used, and why. <see cref="Reason"/> is a stable id the UI translates:
/// <c>unreadable</c>, <c>empty-file</c>, <c>audio-only</c>, <c>too-short</c>, <c>missing</c>, <c>unreadable-song</c>, <c>missing-song</c>.
/// </summary>
public sealed record SkippedMedia(string File, string Reason, string? Detail)
{
    public const string Missing = "missing";
    public const string UnreadableSong = "unreadable-song";
    public const string MissingSong = "missing-song";

    /// <summary>Photo or video for library files; null for songs.</summary>
    public ClipKind? Kind => Reason is UnreadableSong or MissingSong ? null : MediaProbe.IsVideo(File) ? ClipKind.Video : ClipKind.Photo;

    public static SkippedMedia From(string file, Exception ex)
    {
        return ex switch
        {
            UnusableMediaException u => new SkippedMedia(file, u.Reason, u.Message),
            FileNotFoundException => new SkippedMedia(file, Missing, ex.Message),
            _ => new SkippedMedia(file, UnusableMediaException.Unreadable, ex.Message),
        };
    }
}

/// <summary>The project of <see cref="AutoMontage.BuildWithReportAsync"/> and the files it had to leave out.</summary>
public sealed record MontageResult(Project Project, IReadOnlyList<SkippedMedia> Skipped);

/// <summary>Every photo and video of the folder is unusable (all damaged, empty or unreadable).</summary>
public sealed class NoUsableMediaException : InvalidOperationException
{
    public NoUsableMediaException(IReadOnlyList<SkippedMedia> skipped)
        : base($"None of the {skipped.Count} photos and videos could be read.")
    {
        Skipped = skipped;
    }

    public IReadOnlyList<SkippedMedia> Skipped { get; }
}

/// <summary>Songs were chosen but none can be read.</summary>
public sealed class NoUsableSongsException : InvalidOperationException
{
    public NoUsableSongsException(IReadOnlyList<SkippedMedia> skipped)
        : base($"None of the {skipped.Count} songs could be read.")
    {
        Skipped = skipped;
    }

    public IReadOnlyList<SkippedMedia> Skipped { get; }
}
