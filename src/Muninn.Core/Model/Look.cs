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
}

/// <summary>Plan-side 3D LUT: <c>Data</c> is base64 of Size^3 RGB uint16 triplets, little endian, red fastest.</summary>
public sealed record PlanLut(int Size, string Data);
