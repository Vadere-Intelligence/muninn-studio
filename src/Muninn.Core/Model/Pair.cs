namespace Muninn.Core.Model;

/// <summary>
/// The second photo of a diptych scene: two portrait photos side by side in a landscape film. The scene's own fields (<see cref="Clip.Source"/>,
/// <see cref="Clip.KenBurns"/>, <see cref="Clip.Look"/>...) describe the LEFT photo; this record carries the same things for the RIGHT one, so every half is
/// edited, framed and drawn like any photo scene (it is just a photo that is shown in half a frame).
/// </summary>
public sealed record PairSpec
{
    public required string Source { get; init; }

    /// <summary>Display size of the source after rotation.</summary>
    public int SourceWidth { get; init; }

    public int SourceHeight { get; init; }

    /// <summary>Camera move of this half. The windows are in the layout space of the HALF frame (see <see cref="PairLayout"/>).</summary>
    public KenBurns? KenBurns { get; init; }

    public Look? Look { get; init; }

    /// <inheritdoc cref="Clip.Retouches"/>
    public System.Text.Json.JsonElement? Retouches { get; init; }

    public FitMode Fit { get; init; } = FitMode.Cover;

    public FaceBlurSpec? FaceBlur { get; init; }

    public ReframeSpec? Reframe { get; init; }

    public ClipPlace? Place { get; init; }

    public DateTimeOffset? TakenAt { get; init; }

    /// <summary>The photo's motion clip, mini map and 3D setting from when it was a scene of its own: not drawn in the half frame, given back when the diptych is split.</summary>
    public MotionSpec? Motion { get; init; }

    public MiniMapSpec? MiniMap { get; init; }

    public Depth3dSpec? Depth3d { get; init; }

    /// <summary>Why the director framed this half the way it did.</summary>
    public List<string> Why { get; init; } = new();
}

/// <summary>Where the two halves of a diptych sit in the frame. One source of truth for the director (framing) and the plan; the plan carries the pixel numbers (<c>PlanPair</c>), so the renderer works none of it out.</summary>
public static class PairLayout
{
    /// <summary>Space between the halves as a fraction of the frame's width (about 15 px at 1920): thin, so it reads as a seam and not as a border.</summary>
    public const double GutterFraction = 0.008;

    /// <summary>The scene stays on screen this many times longer than a single photo does.</summary>
    public const double TimeFactor = 1.3;

    /// <summary>A film shows diptychs only on a canvas at least this much wider than tall (16:9, 21:9, 4:3), never on 9:16, 1:1 or 4:5.</summary>
    public const double MinCanvasRatio = 1.25;

    public static bool IsLandscape(OutputSettings output)
    {
        return output.Width >= output.Height * MinCanvasRatio;
    }

    /// <summary>Pixel width of the gutter, an even number of pixels.</summary>
    public static int GutterPixels(int frameWidth)
    {
        return Math.Max(2, (int)Math.Round(frameWidth * GutterFraction) / 2 * 2);
    }

    /// <summary>Pixel width of the left and of the right half (the same when the frame is wide enough to split evenly).</summary>
    public static (int Left, int Right) HalfWidths(int frameWidth)
    {
        var rest = frameWidth - GutterPixels(frameWidth);
        var left = rest / 2;
        return (left, rest - left);
    }

    /// <summary>The frame one half is framed for: half the width (minus the gutter), the whole height.</summary>
    public static OutputSettings HalfOutput(OutputSettings output)
    {
        return output with { Width = Math.Max(2, HalfWidths(output.Width).Left) };
    }

    /// <summary>The companion photo as a scene of its own (id <c>&lt;host&gt;#pair</c>), so framing, faces, looks and the face blur can be worked out with the code of a single photo.</summary>
    public static Clip CompanionAsClip(Clip host)
    {
        var pair = host.Pair ?? throw new ArgumentException("The scene has no companion photo.", nameof(host));
        return new Clip
        {
            Id = host.Id + "#pair",
            Kind = ClipKind.Photo,
            Source = pair.Source,
            SourceWidth = pair.SourceWidth,
            SourceHeight = pair.SourceHeight,
            Duration = host.Duration,
            Fit = pair.Fit,
            KenBurns = pair.KenBurns,
            Look = pair.Look,
            Retouches = pair.Retouches,
            FaceBlur = pair.FaceBlur,
            Reframe = pair.Reframe,
            Place = pair.Place,
            TakenAt = pair.TakenAt,
            Motion = pair.Motion,
            MiniMap = pair.MiniMap,
            Depth3d = pair.Depth3d,
            Why = pair.Why,
        };
    }

    /// <summary>The scene without its companion: the left photo alone (its framing is for a half frame; see <c>PortraitPairs.Split</c> for the one that works it out again).</summary>
    public static Clip WithoutCompanion(Clip host)
    {
        return host with { Pair = null };
    }

    /// <summary>The picture fields of a scene of its own, as a companion record.</summary>
    public static PairSpec ToSpec(Clip clip)
    {
        return new PairSpec
        {
            Source = clip.Source,
            SourceWidth = clip.SourceWidth,
            SourceHeight = clip.SourceHeight,
            KenBurns = clip.KenBurns,
            Look = clip.Look,
            Retouches = clip.Retouches,
            Fit = clip.Fit,
            FaceBlur = clip.FaceBlur,
            Reframe = clip.Reframe,
            Place = clip.Place,
            TakenAt = clip.TakenAt,
            Motion = clip.Motion,
            MiniMap = clip.MiniMap,
            Depth3d = clip.Depth3d,
            Why = clip.Why,
        };
    }

    /// <summary>The scene with the picture fields of <paramref name="photo"/> in its own place (what a scene of its own holds for the left half).</summary>
    public static Clip WithPhoto(Clip host, Clip photo)
    {
        return host with
        {
            Source = photo.Source,
            SourceWidth = photo.SourceWidth,
            SourceHeight = photo.SourceHeight,
            KenBurns = photo.KenBurns,
            Look = photo.Look,
            Retouches = photo.Retouches,
            Fit = photo.Fit,
            FaceBlur = photo.FaceBlur,
            Reframe = photo.Reframe,
            Place = photo.Place,
            TakenAt = photo.TakenAt,
            Motion = photo.Motion,
            MiniMap = photo.MiniMap,
            Depth3d = photo.Depth3d,
            Why = photo.Why,
        };
    }

    /// <summary>The left and the right photo change sides: what the clip's own fields hold and what the companion holds are exchanged, with their framing and looks.</summary>
    public static Clip Swap(Clip host)
    {
        if (host.Pair is null)
        {
            return host;
        }

        var left = host with { Pair = null };
        var swapped = WithPhoto(host, CompanionAsClip(host));
        return swapped with { Pair = ToSpec(left) };
    }
}
