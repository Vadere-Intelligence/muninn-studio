using System.Text.Json.Serialization;

namespace Muninn.Core.Covers;

/// <summary>A rectangle in 0..1 of a picture.</summary>
public sealed record NRect(double X, double Y, double W, double H)
{
    [JsonIgnore]
    public double Right => X + W;

    [JsonIgnore]
    public double Bottom => Y + H;

    [JsonIgnore]
    public double CenterX => X + (W / 2);

    [JsonIgnore]
    public double CenterY => Y + (H / 2);

    public NRect Grow(double fraction)
    {
        var dx = W * fraction;
        var dy = H * fraction;
        return new NRect(X - dx, Y - dy, W + (2 * dx), H + (2 * dy));
    }

    public double Overlap(NRect other)
    {
        var w = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        var h = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }
}

/// <summary>Which part of a picture shows: the centre (0..1 of the picture) and a zoom of 1 or more (1 = the biggest piece that fits the frame).</summary>
public sealed record CoverCrop(double X = 0.5, double Y = 0.5, double Zoom = 1);

/// <summary>One picture of the design with what the analysis knows about it (faces, subject, quality).</summary>
public sealed record CoverImage
{
    public required string Path { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>Faces (YuNet) in 0..1 of the picture.</summary>
    public List<NRect> Faces { get; init; } = new();

    /// <summary>The main subject (ISNet mask or focus region), 0..1.</summary>
    public NRect? Subject { get; init; }

    /// <summary>A coarse mask of the subject (rows of 0..9 digits as text, one string per row) when the model ran; the box is used otherwise.</summary>
    public List<string>? SubjectMask { get; init; }

    public double Aesthetic { get; init; }
    public double Sharpness { get; init; }
    public CoverCrop Crop { get; init; } = new();
    public string? Caption { get; init; }
    public double? Lat { get; init; }
    public double? Lon { get; init; }

    /// <summary>Second of the video this still comes from; null for photos.</summary>
    public double? VideoAt { get; init; }

    /// <summary>The video file this still comes from (null for photos). With <see cref="VideoAt"/> it lets the still be drawn again when its cache file is gone.</summary>
    public string? VideoSource { get; init; }
}

/// <summary>The colours of a design. Hex strings (#rrggbb).</summary>
public sealed record CoverPalette
{
    /// <summary>Dark background.</summary>
    public string Bg { get; init; } = "#15171d";

    /// <summary>Light text on the dark background.</summary>
    public string Ink { get; init; } = "#f7f7f7";

    public string Accent { get; init; } = "#ff2d55";

    /// <summary>Light paper for the minimal styles.</summary>
    public string Paper { get; init; } = "#f3f0ea";

    /// <summary>Dark text on the paper.</summary>
    public string PaperInk { get; init; } = "#1a1a1a";
}

public sealed record CoverChapter(string Title, string Time);

public sealed record CoverRoutePoint(double Lat, double Lon, string? Name = null);

/// <summary>What the booklet (and anything else that wants the same look) reuses: the title, subtitle, palette, font and picture of the chosen design.</summary>
public sealed record CoverIdentity(string Title, string Subtitle, CoverPalette Palette, string Font, string Style, CoverImage? Hero);

/// <summary>
/// One cover design: the same record renders to every format. Saved as JSON beside the project (<c>covers.save</c>) so the photobook booklet can pick the look up.
/// </summary>
public sealed record CoverDesign
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>Style id, see <see cref="CoverStyles"/>.</summary>
    public string Style { get; init; } = "poster";

    /// <summary>Font id of the title (see <see cref="CoverFonts"/>), or "auto" for the style's own.</summary>
    public string Font { get; init; } = "auto";

    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Synopsis { get; init; } = string.Empty;

    /// <summary>The line about the disc, e.g. «Blu-ray · 4K UHD». Plain text, never a logo.</summary>
    public string Tech { get; init; } = string.Empty;

    /// <summary>The same line for the DVD case; falls back to <see cref="Tech"/> when empty.</summary>
    public string TechDvd { get; init; } = string.Empty;

    /// <summary>«1 h 12 min» or similar.</summary>
    public string Duration { get; init; } = string.Empty;

    /// <summary>"en" or "es": the language of the printed words (Chapters, Music...).</summary>
    public string Lang { get; init; } = "es";

    public CoverImage? Hero { get; init; }

    /// <summary>A picture for the YouTube thumbnail when the hero is not the best one for it (faces, a clear subject). Null = the hero.</summary>
    public CoverImage? ThumbHero { get; init; }

    /// <summary>Other pictures for the mosaic, the polaroids and the back.</summary>
    public List<CoverImage> Images { get; init; } = new();

    public CoverPalette Palette { get; init; } = new();
    public List<CoverChapter> Chapters { get; init; } = new();

    /// <summary>Attribution lines (CC BY music and sounds) and the music credits.</summary>
    public List<string> Credits { get; init; } = new();

    /// <summary>What the back shows next to the text: <c>chapters</c> (the list), <c>grid</c> (a grid of pictures) or <c>none</c>.</summary>
    public string BackMode { get; init; } = "chapters";

    public List<CoverRoutePoint> Route { get; init; } = new();

    /// <summary>Makes the little random choices (angles of the polaroids) repeatable.</summary>
    public int Seed { get; init; } = 1;

    public CoverIdentity Identity() => new(Title, Subtitle, Palette, Font, Style, Hero);
}
