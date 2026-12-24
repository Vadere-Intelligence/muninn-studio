namespace Muninn.Disc;

/// <summary>A chapter of a disc title.</summary>
/// <param name="InsideScene">The chapter falls inside a scene (a mark of a video): its picture is the one at that moment, not the middle of the scene that follows.</param>
public sealed record DiscChapter(string Title, double Time, bool InsideScene = false);

/// <summary>One AC-3 audio track of a title.</summary>
public sealed record DiscAudioTrack(string Id, string Path, string Language, string Label)
{
    /// <summary>
    /// ISO 639-2 code of the sound of the films: the language the app is used in (the films carry no language of their own), so a player that
    /// picks the track by language, and its on-screen label, match the person's.
    /// </summary>
    public static string DefaultLanguage => Muninn.Core.Pipeline.SubtitleOutput.Iso3(Muninn.Core.Localization.Loc.Current);

    /// <summary>The same as a two-letter ISO 639-1 code (dvdauthor), <c>und</c> when unknown.</summary>
    public static string DefaultLanguage2 => Muninn.Core.Localization.Loc.Current is { Length: 2 } two ? two : "und";
}

/// <summary>An encoded film ready to be authored: elementary streams plus the artwork of its menus.</summary>
public sealed record DiscFilm
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required double Duration { get; init; }
    public required BdVideoFormat Format { get; init; }

    /// <summary>H.264 elementary stream.</summary>
    public required string VideoStream { get; init; }
    public required IReadOnlyList<DiscAudioTrack> Audio { get; init; }
    public required IReadOnlyList<DiscChapter> Chapters { get; init; }

    /// <summary>A still of the film for the menu background.</summary>
    public required string BackgroundFrame { get; init; }

    /// <summary>One still per chapter (same order as <see cref="Chapters"/>).</summary>
    public required IReadOnlyList<string> ChapterThumbnails { get; init; }
}

public sealed record DiscSpec(string Title, IReadOnlyList<DiscFilm> Films);

/// <summary>Pixel rectangle on the 1920x1080 menu canvas.</summary>
public sealed record MenuRect(int X, int Y, int W, int H);

public enum MenuTextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>Things drawn into a menu background picture (the buttons themselves are separate highlight shapes).</summary>
public abstract record MenuDraw;

public sealed record MenuText(string Text, int X, int Y, int Size, string Color = "#FFFFFF", bool Bold = false, MenuTextAlign Align = MenuTextAlign.Left, MenuFont Font = MenuFont.Sans, int Tracking = 0, bool Shadow = true) : MenuDraw;

/// <summary>A picture scaled to cover <see cref="Rect"/>, with a thin light border.</summary>
public sealed record MenuImage(string Path, MenuRect Rect, MenuThumbStyle Style = MenuThumbStyle.Plain) : MenuDraw;

public enum MenuButtonRole
{
    Navigate,
    Chapter,
    Audio,
}

/// <param name="Target">Navigation target: a menu page id or a film id.</param>
public sealed record MenuButtonDef(string Id, MenuButtonRole Role, string Label, MenuRect Rect, string? Target = null, string? FilmId = null, string? ContentRef = null);

public enum MenuButtonShape
{
    /// <summary>Marker to the left of a text item.</summary>
    TriangleRight,

    /// <summary>Underline below a thumbnail or a text.</summary>
    Line,
}

public sealed record MenuPageDef(string Id, string Name, string BackgroundFrame, double Darkness, MenuButtonShape Shape, IReadOnlyList<MenuDraw> Draws, IReadOnlyList<MenuButtonDef> Buttons)
{
    /// <summary>Path of the rendered background PNG (set by the painter).</summary>
    public string? BackgroundPng { get; init; }

    /// <summary>The look this page is painted with (null = the default template).</summary>
    public MenuTheme? Theme { get; init; }

    /// <summary>Pictures for a collage backdrop.</summary>
    public IReadOnlyList<string>? Collage { get; init; }

    /// <summary>Moving background of this page: loop video (.264), its looped music (.ac3) and the length of the loop in seconds.</summary>
    public MenuMotion? Motion { get; init; }
}

/// <summary>A background that moves: an H.264 elementary stream and optionally AC-3 music, both of <see cref="Seconds"/>.</summary>
public sealed record MenuMotion(string VideoStream, string? AudioStream, double Seconds);

public sealed record MenuSet(MenuPageDef Main, IReadOnlyList<MenuPageDef> ChapterPages, MenuPageDef? Audio)
{
    public IEnumerable<MenuPageDef> All()
    {
        yield return Main;
        foreach (var page in ChapterPages)
        {
            yield return page;
        }

        if (Audio is not null)
        {
            yield return Audio;
        }
    }
}
