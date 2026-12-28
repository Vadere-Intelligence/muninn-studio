using System.Text.Json.Serialization;

namespace Muninn.Core.Model;

/// <summary>What a text item is timed against.</summary>
public enum TextAnchor
{
    /// <summary>Starts <see cref="TextItem.Start"/> seconds after the start of clip <see cref="TextItem.ClipId"/> and follows it when the film is re-timed.</summary>
    Clip,

    /// <summary>Starts <see cref="TextItem.Start"/> seconds after the start of the film.</summary>
    Time,

    /// <summary>Ends at the end of the film: it starts <see cref="TextItem.Duration"/> seconds before it, moved by <see cref="TextItem.Start"/> (negative = earlier).</summary>
    End,
}

public enum TextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>How the first line is drawn versus the others (name + detail, heading + names): lines after the first use this style.</summary>
public sealed record TextSecondary
{
    /// <summary>Size relative to the first line.</summary>
    public double Size { get; init; } = 0.55;
    public int Weight { get; init; } = 500;
    public string? Color { get; init; }
    public string? Font { get; init; }
    public bool? Uppercase { get; init; }
    public double? Tracking { get; init; }
    public bool? Italic { get; init; }
}

/// <summary>Colour and timing of the words of a text, one entry per word in reading order (seconds from the start of the item).</summary>
public sealed record TextHighlight
{
    public string Color { get; init; } = "#f4b24b";
    public List<TextWord> Words { get; init; } = new();
}

public sealed record TextWord(double Start, double End);

/// <summary>
/// Entrance, exit and emphasis of a text item. Kinds are text so a template can add one without a model change:
/// in = none, fade, slide-up, slide-down, slide-left, slide-right, typewriter, pop, blur-in, letters, words, zoom;
/// out = none, fade, slide-up, slide-down, slide-left, slide-right, pop, blur-out;
/// emphasis = none, slow-zoom, float; roll (credits) scrolls the whole block upwards over its duration.
/// </summary>
public sealed record TextAnimation
{
    public string In { get; init; } = "fade";
    public double InSeconds { get; init; } = 0.7;
    public string Out { get; init; } = "fade";
    public double OutSeconds { get; init; } = 0.5;
    public string Emphasis { get; init; } = "none";
    public Easing Easing { get; init; } = Easing.EaseOut;
}

/// <summary>
/// One piece of text over the film: a title, a caption, a lower third, a centred title card or credits. It lives in <see cref="Film.TextItems"/>
/// and is timed against a clip, an absolute time or the end of the film. All sizes are fractions so the same item works at any resolution and in vertical.
/// </summary>
public sealed record TextItem
{
    public required string Id { get; init; }

    /// <summary>Text; new lines are kept. With <see cref="Secondary"/> set, the first line is the main one.</summary>
    public string Text { get; init; } = string.Empty;

    // ---- timing ----
    public TextAnchor Anchor { get; init; } = TextAnchor.Clip;
    public string? ClipId { get; init; }

    /// <summary>Seconds from the anchor (see <see cref="TextAnchor"/>).</summary>
    public double Start { get; init; }
    public double Duration { get; init; } = 4;

    /// <summary>Where one placed on film time (<see cref="TextAnchor.Time"/>) belongs, in a film whose songs were changed.</summary>
    public SceneHook? Hook { get; init; }

    // ---- look ----
    /// <summary>Family name of one of the bundled fonts (see renderer/fonts).</summary>
    public string Font { get; init; } = "Plus Jakarta Sans";
    public int Weight { get; init; } = 700;
    public bool Italic { get; init; }

    /// <summary>Font size as a fraction of the reference height (min(height, 0.75 width)); 0.08 is a big title, 0.04 a caption.</summary>
    public double Size { get; init; } = 0.07;
    public string Color { get; init; } = "#ffffff";
    public double Opacity { get; init; } = 1;
    public bool Uppercase { get; init; }

    /// <summary>Letter spacing in em.</summary>
    public double Tracking { get; init; }
    public double LineHeight { get; init; } = 1.15;
    public TextAlign Align { get; init; } = TextAlign.Center;

    /// <summary>Outline width in em (0 = none).</summary>
    public double Outline { get; init; }
    public string OutlineColor { get; init; } = "#000000";

    /// <summary>Soft shadow strength, 0..1.</summary>
    public double Shadow { get; init; } = 0.6;

    /// <summary>Background box behind the text block (null = none).</summary>
    public string? BoxColor { get; init; }
    public double BoxOpacity { get; init; } = 0.55;

    /// <summary>Box padding and corner radius in em.</summary>
    public double BoxPadding { get; init; } = 0.5;
    public double BoxRadius { get; init; } = 0.25;

    /// <summary>Thin vertical bar at the left of the block (lower thirds). Null = none.</summary>
    public string? BarColor { get; init; }

    /// <summary>Darkens the whole picture behind the text (credits, title cards), 0..1.</summary>
    public double Scrim { get; init; }

    public TextSecondary? Secondary { get; init; }

    /// <summary>Karaoke: the word being said is drawn in another colour (subtitles made from speech).</summary>
    public TextHighlight? Highlight { get; init; }

    // ---- placement ----
    /// <summary>Position in the frame (0..1). Horizontally it is the left edge, the centre or the right edge of the block depending on <see cref="Align"/>; vertically the top, centre or bottom of the block (top below 1/3, bottom above 2/3). The block is always kept inside the safe area.</summary>
    public double X { get; init; } = 0.5;
    public double Y { get; init; } = 0.5;

    /// <summary>Widest the block may get, as a fraction of the safe width.</summary>
    public double MaxWidth { get; init; } = 0.9;

    public TextAnimation Animation { get; init; } = new();

    // ---- bookkeeping ----
    /// <summary>Template this item was made from (informative; the look is stored in the item).</summary>
    public string? Template { get; init; }

    /// <summary>Set on items Muninn generates and refreshes by itself: <c>chapter-caption</c> or <c>credits</c>.</summary>
    public string? Auto { get; init; }

    /// <summary>An automatic item the user edited: it is kept when the automatic text is refreshed.</summary>
    public bool Locked { get; init; }

    /// <summary>When set, the text follows an object of a video scene (see <see cref="TrackSpec"/>).</summary>
    public TrackSpec? Track { get; init; }

    /// <summary>Baked by the resolver from <see cref="Track"/>: one point per frame, relative to the item. Not part of the saved project.</summary>
    public List<TrackPoint>? Path { get; init; }
}

/// <summary>Film-level switches for the automatic text.</summary>
public sealed record AutoTextSettings
{
    /// <summary>A "place · date" lower third at the start of every chapter.</summary>
    public bool ChapterCaptions { get; init; }

    /// <summary>Template of those captions.</summary>
    public string CaptionTemplate { get; init; } = "lower-third-classic";

    public CreditsSettings Credits { get; init; } = new();
}

/// <summary>The closing slide: "Fin", the music credits taken from the song tags and any custom lines.</summary>
public sealed record CreditsSettings
{
    public bool Enabled { get; init; }
    public string Template { get; init; } = "credits-end";

    /// <summary>Closing word, e.g. "Fin". Empty = none.</summary>
    public string Closing { get; init; } = Muninn.Core.Localization.Loc.T("core.credits.closing");

    /// <summary>Add "Música" with the songs of the film.</summary>
    public bool ShowMusic { get; init; } = true;

    /// <summary>Own lines (thanks, names, places); an empty line separates blocks.</summary>
    public List<string> Lines { get; init; } = new();

    /// <summary>Seconds the credits are on screen; 0 = automatic from the number of lines.</summary>
    public double Duration { get; init; }
}
