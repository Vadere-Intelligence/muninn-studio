using System.Text.Json;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Core.Timeline;

/// <summary>
/// Everything the GPU renderer needs to produce a film, frame by frame. This JSON is the contract with
/// renderer/ (TypeScript): the renderer contains no montage logic, it only plays this plan.
/// </summary>
public sealed record RenderPlan
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public required string FilmId { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required Fps Fps { get; init; }
    public required int TotalFrames { get; init; }
    public required double Duration { get; init; }

    /// <summary>Frames of fade from black at the start / to black at the end.</summary>
    public int FadeInFrames { get; init; }
    public int FadeOutFrames { get; init; }

    /// <summary>Visual track in play order. Clips overlap only during transitions.</summary>
    public List<PlanClip> Clips { get; init; } = new();
    public List<PlanTransition> Transitions { get; init; } = new();
    public List<PlanTitle> Titles { get; init; } = new();

    /// <summary>Text items with their frame range: titles, captions, lower thirds, credits.</summary>
    public List<PlanText> Texts { get; init; } = new();

    /// <summary>Pictures, videos and stickers over the film with their frame range and normalised media.</summary>
    public List<PlanOverlay> Overlays { get; init; } = new();

    /// <summary>Film-wide look (added to each clip's own).</summary>
    public Look? Look { get; init; }

    /// <summary>3D LUTs used by the looks, by the path the look names.</summary>
    public Dictionary<string, PlanLut>? Luts { get; init; }

    /// <summary>Imported transitions and image effects ("Mis efectos") the film uses, with their code (null when it uses none).</summary>
    public List<UserShader>? CustomShaders { get; init; }

    /// <summary>Mask picture (absolute path) of every luma / displacement transition the film uses, by transition name; preview, thumbnails and export load the same file (null when none).</summary>
    public Dictionary<string, string>? TransitionMasks { get; init; }

    /// <summary>Language of the texts the renderer draws itself (country names on the animated map): the engine's language when the plan is made.</summary>
    public string Locale { get; init; } = Loc.Current;
}

public sealed record PlanClip
{
    public required string Id { get; init; }
    public required ClipKind Kind { get; init; }

    /// <summary>Normalised asset: oriented PNG for photos; for videos an SDR file at output fps holding exactly <see cref="Frames"/> frames.</summary>
    public required string Asset { get; init; }
    public required int AssetWidth { get; init; }
    public required int AssetHeight { get; init; }

    /// <summary>First frame (inclusive) and number of frames this clip is visible.</summary>
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public required FitMode Fit { get; init; }
    public KenBurns? KenBurns { get; init; }

    /// <summary>Set on the opening slide: <see cref="Asset"/> is only its blurred, darkened backdrop (empty = plain dark) and this is the text on top.</summary>
    public PlanIntro? Intro { get; init; }

    /// <summary>Set on map clips (<see cref="Kind"/> = map): <see cref="Asset"/> is empty and the renderer draws the travel map.</summary>
    public MapSpec? Map { get; init; }

    /// <summary>Set on collage clips (<see cref="Kind"/> = collage): <see cref="Asset"/> is empty and the renderer lays the photos out.</summary>
    public PlanCollage? Collage { get; init; }

    /// <summary>
    /// Set on a diptych scene: the scene's own photo (<see cref="Asset"/>, <see cref="KenBurns"/>, <see cref="Look"/>...) fills the left half of the frame and this is the photo of the right half.
    /// Both are framed for their half (<see cref="PlanPair.LeftWidth"/> by the frame's height).
    /// </summary>
    public PlanPair? Pair { get; init; }

    /// <summary>Corner inset with the position along the GPX track (photos and videos).</summary>
    public PlanMiniMap? MiniMap { get; init; }
    public Look? Look { get; init; }

    /// <summary>360° photos shown as a projection: <c>planet</c> (tiny planet) or <c>unfold</c> (tiny planet that opens into a normal view). Null = flat.</summary>
    public string? Planet { get; init; }

    /// <summary>Faces to hide, as tracked ellipses in the picture of <see cref="Asset"/> (the shader applies them, so the preview and the export agree).</summary>
    public PlanFaceBlur? FaceBlur { get; init; }

    /// <summary>Where the crop window sits (cover fit only) as the scene plays, when it follows the subject.</summary>
    public PlanReframe? Reframe { get; init; }

    /// <summary>A motion photo that plays its clip: the renderer draws the clip at the start of the scene and, in <c>motion-still</c>, blends into the still photo (<see cref="Asset"/>).</summary>
    public PlanMotion? Motion { get; init; }

    /// <summary>A photo shown in 3D: the camera moves a little and the foreground moves against the background (null = flat).</summary>
    public PlanDepth3d? Depth3d { get; init; }

    /// <summary>The part of a very big photo that the scene enlarges, sharper than <see cref="Asset"/> (null: <see cref="Asset"/> has all the pixels the frame needs).</summary>
    public PhotoDetail? Detail { get; init; }
}

/// <summary>
/// A part of the photo of a scene with more pixels than the scene's asset, which is the same photo, whole and reduced. The renderer reads the sharp part where
/// the reduced photo falls short and the whole one everywhere else, so whatever looks far from the pixel it paints (blurred backdrop, clarity, glow) does not change.
/// </summary>
public sealed record PhotoDetail
{
    /// <summary>The picture; empty when the whole photo is enough from <see cref="FromFrame"/> on.</summary>
    public required string Asset { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }

    /// <summary>Where the part sits: 0..1 of the whole upright photo, from its top-left corner.</summary>
    public required Rect Region { get; init; }

    /// <summary>Size of the whole photo the picture is computed for, in pixels.</summary>
    public required int PhotoWidth { get; init; }
    public required int PhotoHeight { get; init; }

    /// <summary>First frame of the scene this part is for. A camera that goes from the whole photo to a corner of it needs several parts, each sharper and smaller than the one before.</summary>
    public int FromFrame { get; init; }

    /// <summary>The next part, from its own <see cref="FromFrame"/> on (null: this one lasts to the end of the scene).</summary>
    public PhotoDetail? Next { get; init; }
}

/// <summary>
/// A «Foto en 3D» as the renderer plays it. The scene's own <see cref="PlanClip.Asset"/> is the photo; <see cref="Depth"/> is an image with R = depth (near is bright), G = depth of the background
/// layer and B = foreground opacity, and <see cref="Background"/> holds the colours behind the foreground (alpha = where they replace the photo). Both are in the photo's own proportions.
/// </summary>
public sealed record PlanDepth3d
{
    public required string Depth { get; init; }
    public required int DepthWidth { get; init; }
    public required int DepthHeight { get; init; }
    public required string Background { get; init; }
    public required int BackgroundWidth { get; init; }
    public required int BackgroundHeight { get; init; }

    /// <summary>0..1: how far the camera travels (1 = a peak parallax of 6 % of the frame's width).</summary>
    public double Amount { get; init; } = 0.5;

    /// <summary><c>orbit</c>, <c>slide</c> or <c>dolly</c>.</summary>
    public string Motion { get; init; } = "orbit";
}

/// <summary>
/// The clip of a motion photo as the renderer plays it. <see cref="Asset"/> is a normalised video (output fps, exactly <see cref="Frames"/> frames);
/// the scene's own <see cref="PlanClip.Asset"/> is the still photo.
/// </summary>
public sealed record PlanMotion
{
    /// <summary><c>motion</c> (the clip is the scene) or <c>motion-still</c> (the clip, then the still photo).</summary>
    public required string Mode { get; init; }

    public required string Asset { get; init; }
    public required int AssetWidth { get; init; }
    public required int AssetHeight { get; init; }

    /// <summary>Frames the clip is on screen, from the first frame of the scene.</summary>
    public required int Frames { get; init; }

    /// <summary>Frames at the end of the clip over which it blends into the still (0 in <c>motion</c>).</summary>
    public int Blend { get; init; }

    /// <summary>The file the clip comes from (with its own sound) and where the played part starts in it: what the mixer hears when the scene keeps the clip's sound.</summary>
    public string? Source { get; init; }

    public double In { get; init; }
}

/// <summary>One face to hide: <c>[t, cx, cy, rx, ry]</c> per key, <c>t</c> seconds from the first frame of the scene, the rest fractions of the asset's picture. Outside the first and last key it is not there.</summary>
public sealed record PlanFaceMask
{
    public List<double[]> Keys { get; init; } = new();
}

/// <summary>The faces of a scene to hide and how.</summary>
public sealed record PlanFaceBlur
{
    /// <summary><c>blur</c>, <c>pixelate</c> or <c>block</c>.</summary>
    public string Style { get; init; } = "blur";
    public double Strength { get; init; } = 0.8;
    public List<PlanFaceMask> Masks { get; init; } = new();
}

/// <summary>The path of the crop window of a scene: <c>[t, cx, cy]</c> per key, the centre of the crop as fractions of the asset's picture.</summary>
public sealed record PlanReframe
{
    public List<double[]> Keys { get; init; } = new();
}

/// <summary>The right half of a diptych scene as the renderer plays it, and where the halves sit in the frame (pixels of the plan's own size).</summary>
public sealed record PlanPair
{
    /// <summary>Normalised (upright) photo of the right half.</summary>
    public required string Asset { get; init; }
    public required int AssetWidth { get; init; }
    public required int AssetHeight { get; init; }
    public FitMode Fit { get; init; } = FitMode.Cover;
    public KenBurns? KenBurns { get; init; }
    public Look? Look { get; init; }
    public PlanFaceBlur? FaceBlur { get; init; }
    public PlanReframe? Reframe { get; init; }

    /// <summary>The part of the photo the scene enlarges, sharper than <see cref="Asset"/>.</summary>
    public PhotoDetail? Detail { get; init; }

    /// <summary>Pixels: the left half, the space between the halves and the right half (they add up to the frame's width).</summary>
    public required int LeftWidth { get; init; }
    public required int RightWidth { get; init; }
    public required int Gutter { get; init; }
}

/// <summary>A collage with its photos resolved to the files the renderer reads.</summary>
public sealed record PlanCollage
{
    public required CollageSpec Spec { get; init; }
    public List<PlanCollageCell> Cells { get; init; } = new();
}

public sealed record PlanCollageCell
{
    public required string Asset { get; init; }
    public int AssetWidth { get; init; }
    public int AssetHeight { get; init; }
}

/// <summary>An overlay placed on the film's frame timeline. <see cref="Item"/> carries the whole look; <see cref="Asset"/> is the media the renderer reads (empty for stickers).</summary>
public sealed record PlanOverlay
{
    public required string Id { get; init; }
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public string Asset { get; init; } = string.Empty;
    public int AssetWidth { get; init; }
    public int AssetHeight { get; init; }
    public required OverlayItem Item { get; init; }
}


/// <summary>A small map in a corner of a clip: the track, the style and where the marker is at the start and the end of the clip.</summary>
public sealed record PlanMiniMap
{
    public required string Corner { get; init; }
    public required string Style { get; init; }
    public string? Color { get; init; }
    public required string Transport { get; init; }
    public required List<double[]> Track { get; init; }
    public required double[] From { get; init; }
    public required double[] To { get; init; }
}

public sealed record PlanIntro
{
    public string? Place { get; init; }
    public string? Date { get; init; }

    /// <summary>Look of the text (see <see cref="IntroStyles"/>). Null = classic.</summary>
    public string? Style { get; init; }
}

public sealed record PlanTransition
{
    public required string FromClip { get; init; }
    public required string ToClip { get; init; }

    /// <summary>The transition covers [StartFrame, StartFrame + Frames). Progress at frame f is (f - StartFrame + 0.5) / Frames.</summary>
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public required string Name { get; init; }
    public Dictionary<string, JsonElement> Params { get; init; } = new();
}

public sealed record PlanTitle
{
    public required string Text { get; init; }
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public int FadeFrames { get; init; }
}

/// <summary>A text item placed on the film's frame timeline. <see cref="Item"/> carries the whole look (the renderer draws it; no montage logic).</summary>
public sealed record PlanText
{
    public required string Id { get; init; }
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public required TextItem Item { get; init; }
}

public sealed record LayerState(string ClipId, int LocalFrame);

/// <summary>What is on screen at one output frame (used by tests; the renderer implements the same logic in TypeScript).</summary>
public sealed record FrameState(IReadOnlyList<LayerState> Layers, PlanTransition? Transition, double Progress, double Fade);
