namespace Muninn.Core.Model;

public enum OverlayKind
{
    /// <summary>A photo (or PNG logo) on top of the film.</summary>
    Photo,

    /// <summary>A video clip on top of the film (picture in picture, green screen).</summary>
    Video,

    /// <summary>A bundled sticker (<c>sticker:heart</c>): the renderer draws it from its own SVG catalogue.</summary>
    Sticker,

    /// <summary>
    /// Not a picture: a patch of the film under it that is blurred or pixelated (<c>blur:soft</c>, <c>blur:mosaic</c>) to hide a face, a plate or a screen.
    /// The renderer reads the frame drawn so far, so there is no media to load.
    /// </summary>
    Blur,

    /// <summary>Not a picture: snow, rain, confetti and friends drawn by the renderer over the whole frame (<c>particles:snow</c>); see <see cref="OverlayItem.Particles"/>.</summary>
    Particles,
}

/// <summary>How an overlay is mixed with what is under it.</summary>
public enum OverlayBlend
{
    Normal,
    Multiply,
    Screen,
    Overlay,
}

/// <summary>Soft gradient mask: the overlay fades along a direction (0 = to the right, 90 = downwards), fully visible before <see cref="From"/> and gone after <see cref="To"/>.</summary>
public sealed record GradientMask
{
    public double Angle { get; init; } = 90;
    public double From { get; init; } = 0.5;
    public double To { get; init; } = 1;
}

/// <summary>
/// Shape of an overlay: <c>none</c> (the box itself, with its rounded corners), <c>circle</c>, <c>rounded</c>, <c>heart</c>, <c>star</c>
/// or <c>soft</c> (an irregular brush-like blob with a feathered edge). <see cref="Feather"/> softens the edge, 0..1.
/// </summary>
public sealed record OverlayMask
{
    public string Shape { get; init; } = "none";
    public double Feather { get; init; }
    public GradientMask? Gradient { get; init; }
}

/// <summary>Colour removal: <c>chroma</c> (green or blue screen: pixels close to <see cref="Color"/> become transparent) or <c>luma</c> (dark pixels, or bright ones with <see cref="Invert"/>).</summary>
public sealed record OverlayKey
{
    public string Mode { get; init; } = "none";
    public string Color { get; init; } = "#00ff00";

    /// <summary>How far from the key colour still counts as background, 0..1 (luma: the brightness level).</summary>
    public double Tolerance { get; init; } = 0.35;

    /// <summary>Width of the soft edge between removed and kept, 0..1.</summary>
    public double Softness { get; init; } = 0.15;

    /// <summary>Removes the colour cast of the key colour on the edges of the subject, 0..1.</summary>
    public double Spill { get; init; } = 0.5;

    /// <summary>Luma key only: remove the bright pixels instead of the dark ones.</summary>
    public bool Invert { get; init; }
}

/// <summary>The end of a movement: the overlay glides from its own placement to these values over its whole time. Null fields stay as they are.</summary>
public sealed record OverlayMotion
{
    public double? X { get; init; }
    public double? Y { get; init; }
    public double? Width { get; init; }
    public double? Rotation { get; init; }
    public double? Opacity { get; init; }
    public Easing Easing { get; init; } = Easing.EaseInOut;
}

/// <summary>
/// Entrance, exit and idle motion. in = none, fade, pop, zoom, slide-up, slide-down, slide-left, slide-right, spin;
/// out = none, fade, pop, zoom, slide-up, slide-down, slide-left, slide-right;
/// emphasis = none, bounce, float, spin, pulse, sway. All of them are plain functions of the time, so the preview and the export agree.
/// </summary>
public sealed record OverlayAnimation
{
    public string In { get; init; } = "fade";
    public double InSeconds { get; init; } = 0.5;
    public string Out { get; init; } = "fade";
    public double OutSeconds { get; init; } = 0.4;
    public string Emphasis { get; init; } = "none";
}

/// <summary>
/// One picture, video or sticker on top of the film (picture in picture, logo, decoration). It lives in <see cref="Film.Overlays"/> and is timed like
/// a text: against a clip, an absolute time or the end of the film. Positions and sizes are fractions of the frame so the same item works at any
/// resolution and in vertical.
/// </summary>
public sealed record OverlayItem
{
    public required string Id { get; init; }
    public OverlayKind Kind { get; init; } = OverlayKind.Photo;

    /// <summary>File path, <c>sticker:&lt;id&gt;</c> for a bundled sticker or <c>blur:soft</c> / <c>blur:mosaic</c> for a hidden patch.</summary>
    public string Source { get; init; } = string.Empty;
    public int SourceWidth { get; init; }
    public int SourceHeight { get; init; }

    /// <summary>Video only: start offset in the source, in seconds.</summary>
    public double In { get; init; }

    /// <summary>Video only: the source is HDR and is tone-mapped when normalised.</summary>
    public bool Hdr { get; init; }

    // ---- timing ----
    public TextAnchor Anchor { get; init; } = TextAnchor.Clip;
    public string? ClipId { get; init; }
    public double Start { get; init; }
    public double Duration { get; init; } = 4;

    /// <summary>Where one placed on film time (<see cref="TextAnchor.Time"/>) belongs, in a film whose songs were changed.</summary>
    public SceneHook? Hook { get; init; }

    // ---- placement ----
    /// <summary>Centre of the overlay in the frame, 0..1.</summary>
    public double X { get; init; } = 0.5;
    public double Y { get; init; } = 0.5;

    /// <summary>Width as a fraction of the frame width.</summary>
    public double Width { get; init; } = 0.3;

    /// <summary>Width / height of the box; 0 follows the source.</summary>
    public double Aspect { get; init; }

    /// <summary>Degrees, clockwise.</summary>
    public double Rotation { get; init; }
    public double Opacity { get; init; } = 1;

    /// <summary>Picture inside the box: <c>cover</c> fills it (cropping), <c>contain</c> shows it whole.</summary>
    public string Fit { get; init; } = "cover";

    /// <summary>Centre of interest when cropping (0..1) and extra zoom (1 = none).</summary>
    public double FocusX { get; init; } = 0.5;
    public double FocusY { get; init; } = 0.5;
    public double Zoom { get; init; } = 1;

    /// <summary>Blur overlays only: how much is hidden, 0..1 (blur radius or size of the mosaic cells).</summary>
    public double Strength { get; init; } = 0.6;

    /// <summary>Particle overlays only: what and how many. Deterministic (same seed, same particles), so the preview and the export match.</summary>
    public ParticleSpec? Particles { get; init; }

    // ---- look ----
    /// <summary>Corner rounding, as a fraction of the shorter side of the box (0..0.5).</summary>
    public double Radius { get; init; }
    public OverlayMask Mask { get; init; } = new();

    /// <summary>Border width as a fraction of the reference height (0 = none).</summary>
    public double Border { get; init; }
    public string BorderColor { get; init; } = "#ffffff";

    /// <summary>Drop shadow strength, 0..1.</summary>
    public double Shadow { get; init; }
    public OverlayKey Key { get; init; } = new();
    public OverlayBlend Blend { get; init; } = OverlayBlend.Normal;

    // ---- motion ----
    public OverlayMotion? Motion { get; init; }
    public OverlayAnimation Animation { get; init; } = new();

    // ---- sound (video overlays) ----
    /// <summary>Video only: the source has an audio stream.</summary>
    public bool HasAudio { get; init; }

    /// <summary>Volume of the overlay's own sound, 0 mutes it. Only heard when <see cref="HasAudio"/>.</summary>
    public double Volume { get; init; } = 1;

    /// <summary>Audio track the sound joins: <c>original</c> (the sound of the videos, default) or <c>effects</c>. Ducking follows that track.</summary>
    public string AudioTrack { get; init; } = "original";

    // ---- tracking ----
    /// <summary>When set, the item follows an object of a video scene (see <see cref="TrackSpec"/>).</summary>
    public TrackSpec? Track { get; init; }

    /// <summary>Baked by the resolver from <see cref="Track"/>: one point per frame, relative to the item. Not part of the saved project.</summary>
    public List<TrackPoint>? Path { get; init; }

    // ---- bookkeeping ----
    /// <summary>What it is for, informative: <c>pip</c>, <c>photo</c>, <c>sticker</c>, <c>logo</c>.</summary>
    public string? Role { get; init; }
}

/// <summary>One photo of a collage.</summary>
public sealed record CollageCell
{
    public required string Source { get; init; }
    public int SourceWidth { get; init; }
    public int SourceHeight { get; init; }

    /// <summary>Centre of interest of the photo inside its cell (0..1).</summary>
    public double FocusX { get; init; } = 0.5;
    public double FocusY { get; init; } = 0.5;
}

/// <summary>
/// A scene made of several photos (<see cref="ClipKind.Collage"/>): a template places them (grid, diagonal, scattered polaroids), each one slowly
/// zooms (its own Ken Burns) and comes in one after the other.
/// </summary>
public sealed record CollageSpec
{
    /// <summary>Template id (see renderer/src/collage-templates.json).</summary>
    public string Template { get; init; } = "grid-2";
    public List<CollageCell> Cells { get; init; } = new();

    /// <summary>Space between photos, as a fraction of the reference height.</summary>
    public double Gap { get; init; } = 0.012;

    /// <summary>Corner rounding of every cell, 0..0.5.</summary>
    public double Radius { get; init; } = 0.02;

    /// <summary>Background: <c>blur</c> (the first photo, blurred) or a colour like <c>#101418</c>.</summary>
    public string Background { get; init; } = "blur";

    /// <summary>How the photos arrive: none, fade, pop, slide.</summary>
    public string Entrance { get; init; } = "pop";

    /// <summary>Seconds between one photo coming in and the next.</summary>
    public double Stagger { get; init; } = 0.25;

    /// <summary>Ken Burns strength: 0 keeps every photo still.</summary>
    public double Motion { get; init; } = 1;
}

/// <summary>Settings of a particle overlay (see renderer/src/particles.ts).</summary>
public sealed record ParticleSpec
{
    /// <summary>snow, rain, confetti, sparks, bubbles, petals, dust or hearts.</summary>
    public string Style { get; init; } = "snow";

    /// <summary>How many, 0..1.</summary>
    public double Density { get; init; } = 0.5;

    /// <summary>How fast, 0.2..3 (1 = natural).</summary>
    public double Speed { get; init; } = 1;

    /// <summary>How big, 0.4..2.5 (1 = natural).</summary>
    public double Size { get; init; } = 1;

    /// <summary>Colour <c>#rrggbb</c>; null = the style's own.</summary>
    public string? Color { get; init; }

    /// <summary>Makes two particle layers differ; the same seed always gives the same particles.</summary>
    public int Seed { get; init; } = 1;
}
