using Muninn.Core.Localization;

namespace Muninn.Disc;

/// <summary>How the main menu is arranged.</summary>
public enum MenuLayoutKind
{
    /// <summary>Title top left, entries in a column on the left.</summary>
    Left,

    /// <summary>Everything centred.</summary>
    Center,

    /// <summary>Title and entries aligned to the right edge.</summary>
    Right,

    /// <summary>A row of film posters with an underline highlight (up to four films; more fall back to <see cref="Left"/>).</summary>
    Cards,
}

/// <summary>What is drawn behind the texts when the background does not move.</summary>
public enum MenuBackdrop
{
    /// <summary>A still of the film, darkened.</summary>
    Frame,

    /// <summary>The same still, heavily blurred.</summary>
    Blur,

    /// <summary>Tilted tiles of the chapter pictures.</summary>
    Collage,

    /// <summary>A flat gradient of the theme colours, with the still as a small poster.</summary>
    Gradient,
}

public enum MenuFont
{
    Sans,
    Serif,
}

/// <summary>Own artwork painted over the background (nothing copyrighted: it is all drawn with Skia).</summary>
public enum MenuDecor
{
    None,

    /// <summary>Black bars above and below with a thin gold rule, like a cinema screen.</summary>
    Cinema,

    /// <summary>A double thin frame inset from the edges.</summary>
    Frame,

    /// <summary>Soft falling snow.</summary>
    Snow,

    /// <summary>A low sun and horizontal haze.</summary>
    Sunset,

    /// <summary>Soft round lights.</summary>
    Bokeh,

    /// <summary>Corner ticks and a thin rule, like a travel stamp.</summary>
    Passport,
}

public enum MenuThumbStyle
{
    /// <summary>A thin light border.</summary>
    Plain,

    /// <summary>A white frame with a wider lower border, like an instant photo.</summary>
    Polaroid,

    /// <summary>Black film strip borders.</summary>
    Film,
}

/// <summary>
/// One designed disc menu look. Colours are <c>#RRGGBB</c>. <see cref="Highlight"/> is the colour of the selected button (the remote's cursor).
/// All artwork is procedural: gradients, shapes and the two bundled fonts.
/// </summary>
public sealed record MenuTheme(
    string Id,
    string Name,
    string Description,
    MenuLayoutKind Layout,
    MenuFont Font,
    MenuBackdrop Backdrop,
    MenuDecor Decor,
    MenuThumbStyle Thumbs,
    MenuButtonShape Shape,
    string Text,
    string Muted,
    string Accent,
    string Highlight,
    string Top,
    string Bottom,
    double Veil,
    bool Light = false,
    bool UpperCaseTitle = false,
    int Tracking = 0);

/// <summary>The catalogue of menu themes (Spanish names).</summary>
public static class MenuThemes
{
    public static IReadOnlyList<MenuTheme> All => new[]
    {
        new MenuTheme("cine", Loc.T("disc.theme.cine.name"), Loc.T("disc.theme.cine.description"), MenuLayoutKind.Left, MenuFont.Sans, MenuBackdrop.Frame, MenuDecor.Cinema, MenuThumbStyle.Film, MenuButtonShape.TriangleRight,
            "#FFFFFF", "#CFCFCF", "#E8B33C", "#E8B33C", "#0B0B0D", "#1B1A14", 0.42, UpperCaseTitle: true, Tracking: 6),
        new MenuTheme("viaje", Loc.T("disc.theme.viaje.name"), Loc.T("disc.theme.viaje.description"), MenuLayoutKind.Cards, MenuFont.Sans, MenuBackdrop.Collage, MenuDecor.Passport, MenuThumbStyle.Plain, MenuButtonShape.Line,
            "#FFFFFF", "#E1E6EA", "#3DD6C6", "#FF9F43", "#0E2A33", "#07141A", 0.55),
        new MenuTheme("familia", Loc.T("disc.theme.familia.name"), Loc.T("disc.theme.familia.description"), MenuLayoutKind.Center, MenuFont.Sans, MenuBackdrop.Blur, MenuDecor.Bokeh, MenuThumbStyle.Polaroid, MenuButtonShape.TriangleRight,
            "#FFF8F0", "#F1DCCB", "#FF7A59", "#FFB199", "#3A1F1A", "#190D0B", 0.40),
        new MenuTheme("boda", Loc.T("disc.theme.boda.name"), Loc.T("disc.theme.boda.description"), MenuLayoutKind.Center, MenuFont.Serif, MenuBackdrop.Blur, MenuDecor.Frame, MenuThumbStyle.Polaroid, MenuButtonShape.Line,
            "#5B4630", "#8D7A64", "#B98F4F", "#B98F4F", "#FBF6EE", "#EADFCB", 0.55, Light: true),
        new MenuTheme("navidad", Loc.T("disc.theme.navidad.name"), Loc.T("disc.theme.navidad.description"), MenuLayoutKind.Center, MenuFont.Serif, MenuBackdrop.Gradient, MenuDecor.Snow, MenuThumbStyle.Polaroid, MenuButtonShape.TriangleRight,
            "#FFFFFF", "#E9D9D9", "#E5484D", "#FFD36B", "#1A5A3C", "#0B2A1C", 0.20),
        new MenuTheme("minimal", Loc.T("disc.theme.minimal.name"), Loc.T("disc.theme.minimal.description"), MenuLayoutKind.Left, MenuFont.Sans, MenuBackdrop.Gradient, MenuDecor.None, MenuThumbStyle.Plain, MenuButtonShape.Line,
            "#F2F2F2", "#9A9AA2", "#FFFFFF", "#FFFFFF", "#17181C", "#0C0C0F", 0.0),
        new MenuTheme("elegante", Loc.T("disc.theme.elegante.name"), Loc.T("disc.theme.elegante.description"), MenuLayoutKind.Right, MenuFont.Serif, MenuBackdrop.Frame, MenuDecor.Frame, MenuThumbStyle.Plain, MenuButtonShape.TriangleRight,
            "#F6F1E7", "#B9B4A8", "#C9A862", "#C9A862", "#0C1730", "#050A18", 0.58, Tracking: 2),
        new MenuTheme("verano", Loc.T("disc.theme.verano.name"), Loc.T("disc.theme.verano.description"), MenuLayoutKind.Center, MenuFont.Sans, MenuBackdrop.Gradient, MenuDecor.Sunset, MenuThumbStyle.Plain, MenuButtonShape.TriangleRight,
            "#FFFFFF", "#FFE7D1", "#FFC857", "#FFFFFF", "#E8573F", "#6A1F4A", 0.18),
    };

    public const string DefaultId = "cine";

    public static MenuTheme Default => All[0];

    public static MenuTheme Find(string? id)
    {
        return All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown menu template '{id}': use {string.Join(", ", All.Select(t => t.Id))}.");
    }

    public static MenuTheme FindOrDefault(string? id)
    {
        return string.IsNullOrWhiteSpace(id) ? Default : Find(id);
    }
}

/// <summary>
/// What the user changes on top of a template: texts, the background picture or moving background, the menu music and the chapter pictures.
/// Every field is optional; null means "the template's default". Serialised in camelCase by the app server.
/// </summary>
public sealed record MenuCustomization
{
    public string Template { get; init; } = MenuThemes.DefaultId;

    /// <summary>Main menu title (default: the disc title).</summary>
    public string? Title { get; init; }

    /// <summary>Line under the title (default: "2 películas · 1:23").</summary>
    public string? Subtitle { get; init; }

    /// <summary>Button and page texts: <c>play_all</c>, <c>chapters</c>, <c>audio</c>, <c>back</c>, <c>previous</c>, <c>next</c>, <c>chapters_title</c>, <c>audio_title</c>, a film id (<c>film1</c>) or a chapter id (<c>film1_c2</c>).</summary>
    public Dictionary<string, string>? Labels { get; init; }

    /// <summary>A photo used as the menu background instead of a still of the film.</summary>
    public string? BackgroundImage { get; init; }

    /// <summary>Move the main menu background: a loop of the film (or of <see cref="BackgroundClip"/>, or a slow zoom of <see cref="BackgroundImage"/>).</summary>
    public bool Animated { get; init; }

    /// <summary>Video file to loop behind the main menu (default: a stretch of the first film).</summary>
    public string? BackgroundClip { get; init; }

    /// <summary>Where in the clip or film the loop starts, in seconds (default: a third of the way in).</summary>
    public double? ClipStart { get; init; }

    /// <summary>Loop length in seconds (5 to 30, default 16).</summary>
    public double? LoopSeconds { get; init; }

    /// <summary>Song played on a loop in the main menu.</summary>
    public string? MusicFile { get; init; }

    /// <summary>Where in the song the loop starts, in seconds.</summary>
    public double? MusicStart { get; init; }

    /// <summary>Picture of a chapter button: chapter id (<c>film1_c2</c>) to an image file.</summary>
    public Dictionary<string, string>? ChapterImages { get; init; }

    public const double DefaultLoopSeconds = 16;

    public double Loop => Math.Clamp(LoopSeconds ?? DefaultLoopSeconds, 5, 30);

    public string Label(string key, string fallback)
    {
        return Labels is not null && Labels.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : fallback;
    }
}
