using System.Text.Json.Serialization;
using Muninn.Core.Model;

namespace Muninn.Core.Photobook;

/// <summary>A box in a picture, as fractions of its width and height (origin top-left).</summary>
public sealed record BoxN(double X, double Y, double W, double H)
{
    [JsonIgnore]
    public double Right => X + W;

    [JsonIgnore]
    public double Bottom => Y + H;

    [JsonIgnore]
    public double CenterX => X + (W / 2);

    [JsonIgnore]
    public double CenterY => Y + (H / 2);
}

/// <summary>The part of a clip's look that a printed photo can follow cheaply (colour adjustments, crop, turns). Filters, LUTs and AI steps are not applied.</summary>
public sealed record BookLook
{
    public double Exposure { get; init; }
    public double Brightness { get; init; }
    public double Contrast { get; init; }
    public double Saturation { get; init; }
    public double Vibrance { get; init; }
    public double Warmth { get; init; }
    public double Tint { get; init; }
    public BoxN? Crop { get; init; }
    public int Rotate { get; init; }

    [JsonIgnore]
    public bool IsNeutral => Exposure == 0 && Brightness == 0 && Contrast == 0 && Saturation == 0 && Vibrance == 0 && Warmth == 0 && Tint == 0;

    /// <summary>The film's look and the clip's own, added together (as the renderer does). Null when nothing printable is set.</summary>
    public static BookLook? From(Look? film, Look? clip)
    {
        double Sum(Func<Look, double?> pick)
        {
            return (film is null ? 0 : pick(film) ?? 0) + (clip is null ? 0 : pick(clip) ?? 0);
        }

        var look = new BookLook
        {
            Exposure = Math.Clamp(Sum(l => l.Exposure), -2, 2),
            Brightness = Math.Clamp(Sum(l => l.Brightness), -1, 1),
            Contrast = Math.Clamp(Sum(l => l.Contrast), -1, 1),
            Saturation = Math.Clamp(Sum(l => l.Saturation), -1, 1),
            Vibrance = Math.Clamp(Sum(l => l.Vibrance), -1, 1),
            Warmth = Math.Clamp(Sum(l => l.Warmth), -1, 1),
            Tint = Math.Clamp(Sum(l => l.Tint), -1, 1),
            Crop = clip?.Crop is { W: > 0, H: > 0 } c ? new BoxN(Math.Clamp(c.X, 0, 1), Math.Clamp(c.Y, 0, 1), Math.Min(c.W, 1), Math.Min(c.H, 1)) : null,
            Rotate = (((clip?.Rotate ?? 0) % 360) + 360) % 360,
        };
        return look.IsNeutral && look.Crop is null && look.Rotate == 0 ? null : look;
    }
}

/// <summary>A picture of the book with what the layout needs to know about it.</summary>
public sealed record BookPhoto
{
    public required string Id { get; init; }

    /// <summary>File to print (for a video, the still chosen for it).</summary>
    public required string Path { get; init; }

    /// <summary>Size in pixels as the picture is seen (turned upright).</summary>
    public required int Width { get; init; }

    public required int Height { get; init; }

    /// <summary>0..1: how much the photo deserves a big place (aesthetic score, sharpness, faces, stars).</summary>
    public double Importance { get; init; } = 0.5;

    public List<BoxN> Faces { get; init; } = new();

    /// <summary>The salient region (analysis) when it is not just the centre.</summary>
    public BoxN? Focus { get; init; }

    /// <summary>The main subject (ISNet mask) when known.</summary>
    public BoxN? Subject { get; init; }

    public DateTimeOffset? TakenAt { get; init; }

    public string? Place { get; init; }

    public double? Lat { get; init; }

    public double? Lon { get; init; }

    /// <summary>Text the person put on this scene in the film (title, caption).</summary>
    public string? Caption { get; init; }

    public bool IsVideo { get; init; }

    public BookLook? Look { get; init; }

    [JsonIgnore]
    public double Aspect => (double)Width / Math.Max(1, Height);
}

public sealed record BookChapter
{
    public required string Title { get; init; }

    /// <summary>Place and dates under the title, e.g. «Gijón · 12–15 de agosto de 2025».</summary>
    public string? Subtitle { get; init; }

    public List<string> PhotoIds { get; init; } = new();
}

public sealed record BookStop(string Label, double Lat, double Lon);

/// <summary>Everything the layout is made from (the film, already read: no file is opened by the layout).</summary>
public sealed record BookInput
{
    public string Title { get; init; } = string.Empty;

    public string? Subtitle { get; init; }

    public List<BookChapter> Chapters { get; init; } = new();

    public Dictionary<string, BookPhoto> Photos { get; init; } = new(StringComparer.Ordinal);

    public List<BookStop> Stops { get; init; } = new();

    /// <summary>Optional GPS track (lat, lon) drawn on the map page.</summary>
    public List<double[]>? Track { get; init; }

    /// <summary>The songs, one line each («Title · Artist»).</summary>
    public List<string> Music { get; init; } = new();

    /// <summary>Attribution lines of music under a licence that asks for the author (CC BY).</summary>
    public List<string> MusicCredits { get; init; } = new();

    /// <summary>Own lines of the film's credits (thanks, names).</summary>
    public List<string> CreditLines { get; init; } = new();

    /// <summary>Language of the printed text (<c>es</c> or <c>en</c>).</summary>
    public string Language { get; init; } = "es";
}

public sealed record BookOptions
{
    public string Format { get; init; } = "a4-landscape";

    /// <summary>Total pages wanted, covers included. 0 = the format's default.</summary>
    public int MinPages { get; init; }

    public int MaxPages { get; init; }

    /// <summary>0 = airier (few photos per page, more full-page pictures) .. 1 = fuller.</summary>
    public double Density { get; init; } = 0.5;

    public string? Title { get; init; }

    public string? Subtitle { get; init; }

    public bool CropMarks { get; init; }

    public double BleedMm { get; init; } = BookFormats.DefaultBleedMm;

    /// <summary>The picture density wanted on paper.</summary>
    public int Dpi { get; init; } = 300;

    /// <summary>Booklet only: write the printer spreads of a saddle stitch (8-1, 2-7, ...) instead of one page per PDF page.</summary>
    public bool Imposed { get; init; }

    /// <summary>Changes the choices that are a matter of taste; the same seed always gives the same book.</summary>
    public int Seed { get; init; }
}

public static class PageKinds
{
    public const string Cover = "cover";
    public const string Map = "map";
    public const string Opener = "opener";
    public const string Photos = "photos";
    public const string Journal = "journal";
    public const string Tracks = "tracks";
    public const string Notes = "notes";
    public const string Blank = "blank";
    public const string Back = "back";
}

/// <summary>A picture placed on a page. Coordinates are millimetres from the top-left corner of the trim; they go negative (or past the page) where a picture bleeds.</summary>
public sealed record BookSlot
{
    public required string PhotoId { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double W { get; init; }
    public required double H { get; init; }

    /// <summary>The part of the picture shown (fractions of the upright picture).</summary>
    public required BoxN Crop { get; init; }

    /// <summary>Effective density of the picture on paper, dots per inch, at this slot.</summary>
    public double Dpi { get; init; }

    public bool Bleeds { get; init; }
}

/// <summary>A piece of text on a page. The renderer wraps it inside <see cref="W"/> and shrinks it a little when it does not fit in <see cref="H"/>.</summary>
public sealed record BookText
{
    public required string Role { get; init; }
    public required string Text { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double W { get; init; }

    /// <summary>Height of the box. With <see cref="BottomAnchor"/> the text ends at Y + H, otherwise it starts at Y.</summary>
    public double H { get; init; }

    public required string Font { get; init; }
    public required double SizePt { get; init; }
    public string Color { get; init; } = "#26231f";
    public string Align { get; init; } = "left";
    public double Tracking { get; init; }
    public double LineHeight { get; init; } = 1.3;
    public bool Uppercase { get; init; }
    public bool BottomAnchor { get; init; }
    public double Opacity { get; init; } = 1;
}

public sealed record BookMapSpec(double X, double Y, double W, double H, List<BookStop> Stops, List<double[]>? Track, bool Dark);

public sealed record BookPage
{
    public required int Index { get; init; }
    public required string Kind { get; init; }
    public string? TemplateId { get; init; }

    /// <summary><c>paper</c> (white) or <c>ink</c> (dark).</summary>
    public string Background { get; init; } = "paper";

    /// <summary>Darkening of the lower part of the page over the picture, 0..1 (cover, full-page pictures with a caption).</summary>
    public double Scrim { get; init; }

    public List<BookSlot> Slots { get; init; } = new();
    public List<BookText> Texts { get; init; } = new();
    public BookMapSpec? Map { get; init; }

    /// <summary>Faint writing lines (a notes page).</summary>
    public bool Ruled { get; init; }

    /// <summary>The templates this page could use instead (same number of pictures).</summary>
    public List<string> Alternatives { get; init; } = new();
}

/// <summary>
/// One page before it is laid out: what it is and what goes on it. The pages of a layout are made from its groups, so an edit (another template, a swap,
/// a removed photo) changes the groups and the pages are made again (pages after the change move from a left to a right page).
/// </summary>
public sealed record BookGroup
{
    public required string Kind { get; init; }
    public List<string> PhotoIds { get; init; } = new();
    public string? Template { get; init; }
    public string? Title { get; init; }
    public string? Subtitle { get; init; }

    /// <summary>Booklet journal: the text under the pictures.</summary>
    public string? Body { get; init; }

    public List<string> Lines { get; init; } = new();
    public List<string> Lines2 { get; init; } = new();

    /// <summary>The pictures are in the order of the slots of the template (a person put them there): the layout does not move them.</summary>
    public bool Locked { get; init; }

    /// <summary>Chapter number on an opener.</summary>
    public int Number { get; init; }
}

/// <summary>A thing the person should know before printing.</summary>
public sealed record BookWarning(string Kind, int Page = 0, string? PhotoId = null, double Value = 0, int Count = 0);

public sealed record BookLayout
{
    public required string Format { get; init; }
    public required double WidthMm { get; init; }
    public required double HeightMm { get; init; }
    public double BleedMm { get; init; } = BookFormats.DefaultBleedMm;
    public bool CropMarks { get; init; }
    public bool Imposed { get; init; }
    public int Dpi { get; init; } = 300;
    public string Title { get; init; } = string.Empty;
    public string Language { get; init; } = "es";
    public int Seed { get; init; }
    public BookFamily Family { get; init; }
    public List<BookGroup> Groups { get; init; } = new();
    public List<BookPage> Pages { get; init; } = new();
    public List<BookStop> Stops { get; init; } = new();
    public List<double[]>? Track { get; init; }
    public Dictionary<string, BookPhoto> Photos { get; init; } = new(StringComparer.Ordinal);
    public List<BookWarning> Warnings { get; init; } = new();

    /// <summary>Photos left out because the page limit could not hold them.</summary>
    public List<string> Dropped { get; init; } = new();

    /// <summary>Photos taken out by hand: they stay out when the book is laid out again.</summary>
    public List<string> Excluded { get; init; } = new();
}
