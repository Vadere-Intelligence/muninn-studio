namespace Muninn.Core.Model;

/// <summary>Frame / border around a photo. Styles: none, thin, white, polaroid, rounded, shadow.</summary>
public sealed record LookFrame
{
    public string Style { get; init; } = "none";

    /// <summary>Matte colour <c>#rrggbb</c> (null: the style's own).</summary>
    public string? Color { get; init; }

    /// <summary>0..1, border width (null: the style's own).</summary>
    public double? Size { get; init; }
}

/// <summary>A red-eye spot: centre in the upright source image (0..1, top-left) and radius as a fraction of the image height.</summary>
public sealed record RedEyeSpot(double X, double Y, double R);

/// <summary>
/// The look of a clip or of a whole film (colour correction, filter, vignette, grain, glow, light leak, frame, crop, rotation).
/// Every field is optional: null means "nothing" (adjustments) or "inherit from the film" (choices). Rendered by the shared WebGL shader
/// (renderer/src/look.ts), so the preview and the export agree. The film-wide look adds to each clip's own.
/// </summary>
public sealed record Look
{
    /// <summary>Filter id (see the app's list); <c>none</c> switches the film's filter off for this clip.</summary>
    public string? Preset { get; init; }

    /// <summary>0..1, strength of the filter (default 1).</summary>
    public double? Intensity { get; init; }

    /// <summary>Path of a .cube 3D LUT; empty string switches the film's LUT off for this clip.</summary>
    public string? Lut { get; init; }

    public double? LutIntensity { get; init; }

    /// <summary>Stops, -2..2.</summary>
    public double? Exposure { get; init; }

    public double? Brightness { get; init; }
    public double? Contrast { get; init; }
    public double? Saturation { get; init; }
    public double? Vibrance { get; init; }
    public double? Warmth { get; init; }
    public double? Tint { get; init; }
    public double? Highlights { get; init; }
    public double? Shadows { get; init; }

    /// <summary>0..1 each.</summary>
    public double? Sharpen { get; init; }

    public double? Dehaze { get; init; }
    public double? Denoise { get; init; }

    /// <summary>Tone curve (master plus red, green, blue). The clip's own wins over the film's.</summary>
    public ToneCurve? Curve { get; init; }

    /// <summary>Colour mixer: hue, saturation and luminance of 8 colour bands, each -1..1 (adds up with the film's).</summary>
    public HslMix? Hsl { get; init; }

    /// <summary>Colour grading wheels for shadows, midtones, highlights and global.</summary>
    public ColorGrading? Grading { get; init; }

    /// <summary>-1..1, local contrast over a wide radius.</summary>
    public double? Clarity { get; init; }

    /// <summary>-1..1, local contrast over fine detail.</summary>
    public double? Texture { get; init; }

    /// <summary>Clip only: up to 8 local adjustments (linear gradient, radial gradient, brush) in picture coordinates.</summary>
    public List<LocalMask>? Masks { get; init; }

    public double? Vignette { get; init; }
    public double? Grain { get; init; }
    public double? Glow { get; init; }

    /// <summary>Soft focus over the whole picture, 0..1 (0 = sharp). Blurs the picture itself; a patch over a face or a plate is the «Difuminar» overlay.</summary>
    public double? Blur { get; init; }

    /// <summary>Light leak / bokeh: warm, sunset, cool, golden, bokeh, bokeh-gold.</summary>
    public string? Leak { get; init; }

    public double? LeakAmount { get; init; }

    /// <summary>Image effect: an id from renderer/src/effects.ts (<c>sketch</c>, <c>kaleido-6</c>...) or <c>user:&lt;name&gt;</c> for an imported one; <c>none</c> clears the film's.</summary>
    public string? Fx { get; init; }

    /// <summary>0..1, how strong the effect is.</summary>
    public double? FxAmount { get; init; }
    public LookFrame? Frame { get; init; }

    /// <summary>Clip only: crop rectangle in the straightened picture (0..1, top-left).</summary>
    public Rect? Crop { get; init; }

    /// <summary>Clip only: clockwise quarter turns as degrees (0, 90, 180, 270).</summary>
    public int? Rotate { get; init; }

    /// <summary>Clip only: degrees clockwise, -30..30.</summary>
    public double? Straighten { get; init; }

    /// <summary>Clip only: keystone and lens distortion, applied before the straighten angle and the crop (see <see cref="PerspectiveFix"/>); null or all zeros = none.</summary>
    public PerspectiveFix? Perspective { get; init; }

    /// <summary>Clip only: portrait-mode blur of what is behind the subject (see <see cref="BackgroundBlur"/>); null or not enabled = none.</summary>
    public BackgroundBlur? BackgroundBlur { get; init; }

    public List<RedEyeSpot>? RedEye { get; init; }

    /// <summary>Clip only: AI upscaling for the export: <c>auto</c> (when the photo is too small for the frame), <c>on</c>, <c>off</c>.</summary>
    public string? Upscale { get; init; }

    /// <summary>Clip only: restoration at export: <c>faces</c> (AI face restoration for blurry or old portraits) or <c>old</c> (dust and scratches, enlargement and faces: "Restaurar foto antigua"); null or <c>off</c> = nothing.</summary>
    public string? Restore { get; init; }

    /// <summary>0..1, how much of the restored faces is blended in (null: 1).</summary>
    public double? RestoreAmount { get; init; }

    /// <summary>Clip only: colourise a black and white or sepia photo with AI at export (and in the editor preview once processed); null or false = nothing. Always the last step after restoration.</summary>
    public bool? Colorize { get; init; }

    /// <summary>0..1, strength of the added colour (null: <see cref="Muninn.Core.Looks.ColorizePolicy.DefaultAmount"/>).</summary>
    public double? ColorizeAmount { get; init; }

    /// <summary>Clip only: artistic style painted over a photo (<c>mosaic</c>, <c>candy</c>, <c>udnie</c>, <c>rain-princess</c>, <c>pointilism</c>; see <see cref="Muninn.Core.Looks.ArtStyles"/>) at export and in the editor preview once processed; null = none. Always the last step of the photo chain.</summary>
    public string? ArtStyle { get; init; }

    /// <summary>0..1, how much of the painting is mixed with the photo (null: <see cref="Muninn.Core.Looks.StylePolicy.DefaultAmount"/>).</summary>
    public double? ArtStyleAmount { get; init; }

    /// <summary>Clip only: objects removed from the photo (see <see cref="EraseOp"/>), applied before every other step of the photo chain; null or empty = none.</summary>
    public List<EraseOp>? Erase { get; init; }

    /// <summary>Clip only: spot healing and clone strokes («Retoque»), applied right after the removals, in order; null or empty = none.</summary>
    public List<SpotOp>? Spots { get; init; }

    /// <summary>Clip only: portrait retouching (skin, eyes, teeth) on the faces of the photo; null or not enabled = none.</summary>
    public PortraitRetouch? Portrait { get; init; }
}

/// <summary>Plan-side 3D LUT: <c>Data</c> is base64 of Size^3 RGB uint16 triplets, little endian, red fastest.</summary>
public sealed record PlanLut(int Size, string Data);

/// <summary>A point of a tone curve, both 0..1.</summary>
public sealed record CurvePoint(double X, double Y);

/// <summary>Tone curves, each a list of points sorted by x. Null or the identity does nothing.</summary>
public sealed record ToneCurve
{
    public List<CurvePoint>? Master { get; init; }
    public List<CurvePoint>? Red { get; init; }
    public List<CurvePoint>? Green { get; init; }
    public List<CurvePoint>? Blue { get; init; }
}

/// <summary>One colour band of the mixer: shifts of hue, saturation and luminance, each -1..1.</summary>
public sealed record HslBand
{
    public double? H { get; init; }
    public double? S { get; init; }
    public double? L { get; init; }
}

/// <summary>The 8 bands of the colour mixer.</summary>
public sealed record HslMix
{
    public HslBand? Red { get; init; }
    public HslBand? Orange { get; init; }
    public HslBand? Yellow { get; init; }
    public HslBand? Green { get; init; }
    public HslBand? Aqua { get; init; }
    public HslBand? Blue { get; init; }
    public HslBand? Purple { get; init; }
    public HslBand? Magenta { get; init; }
}

/// <summary>A colour wheel: hue 0..360, saturation 0..1, luminance -1..1.</summary>
public sealed record GradeWheel
{
    public double? Hue { get; init; }
    public double? Sat { get; init; }
    public double? Lum { get; init; }
}

public sealed record ColorGrading
{
    public GradeWheel? Shadows { get; init; }
    public GradeWheel? Midtones { get; init; }
    public GradeWheel? Highlights { get; init; }
    public GradeWheel? Global { get; init; }

    /// <summary>0..1, how far the three zones overlap (null: 0.5).</summary>
    public double? Blending { get; init; }

    /// <summary>-1..1, moves the boundary between shadows and highlights.</summary>
    public double? Balance { get; init; }
}

/// <summary>What a local mask changes; same meaning as the global sliders of the same name.</summary>
public sealed record LocalAdjust
{
    public double? Exposure { get; init; }
    public double? Contrast { get; init; }
    public double? Highlights { get; init; }
    public double? Shadows { get; init; }
    public double? Warmth { get; init; }
    public double? Tint { get; init; }
    public double? Saturation { get; init; }
    public double? Clarity { get; init; }
    public double? Sharpen { get; init; }
    public double? Dehaze { get; init; }
}

/// <summary>One brush stroke: diameter as a fraction of the picture height, centre points in the upright picture (0..1, top-left).</summary>
public sealed record BrushStroke
{
    public bool? Erase { get; init; }
    public double Size { get; init; }
    public double? Feather { get; init; }
    public double? Flow { get; init; }
    public List<CurvePoint> Points { get; init; } = [];
}

/// <summary>
/// A local adjustment: <c>linear</c> (full at x0,y0, gone at x1,y1), <c>radial</c> (centre cx,cy, half sizes rx,ry as fractions of the width / height,
/// angle in degrees, feather 0..1), <c>brush</c> (vector strokes) or an AI selection: <c>subject</c>, <c>sky</c> or <c>background</c> (the subject turned
/// round), which carry their <see cref="Raster"/>. All in picture coordinates, so it follows crops, turns and any output size.
/// </summary>
public sealed record LocalMask
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "linear";
    public bool? Enabled { get; init; }
    public bool? Invert { get; init; }
    public double? X0 { get; init; }
    public double? Y0 { get; init; }
    public double? X1 { get; init; }
    public double? Y1 { get; init; }
    public double? Cx { get; init; }
    public double? Cy { get; init; }
    public double? Rx { get; init; }
    public double? Ry { get; init; }
    public double? Angle { get; init; }
    public double? Feather { get; init; }
    public List<BrushStroke>? Strokes { get; init; }

    /// <summary>The baked selection of an AI mask (<c>subject</c>, <c>sky</c>, <c>background</c>); the shader samples it like a brush layer.</summary>
    public MaskRaster? Raster { get; init; }

    public LocalAdjust? Adjust { get; init; }
}
