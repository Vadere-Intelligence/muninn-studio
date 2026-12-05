using Muninn.Core.Model;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>
/// A film theme: one choice that sets the pace, the family of transitions, the look of the chapter captions, the credits and the opening slide,
/// the colour filter and the travel map. Everything it sets stays editable afterwards.
/// </summary>
public sealed record FilmTheme
{
    public required string Id { get; init; }

    /// <summary>Spanish name shown in the picker.</summary>
    public required string Name { get; init; }

    /// <summary>One warm line that says what the theme feels like.</summary>
    public required string Blurb { get; init; }

    /// <summary>Base pace and transitions: <c>soft</c>, <c>travel</c> or <c>energetic</c>.</summary>
    public required string Style { get; init; }

    /// <summary>Seconds per photo are this times the style's (above 1 = slower, calmer).</summary>
    public double PaceFactor { get; init; } = 1.0;

    /// <summary>Weights of transition families that replace the style's (0 bans the family, above 1 favours it).</summary>
    public IReadOnlyDictionary<string, double> TagWeights { get; init; } = new Dictionary<string, double>();

    public required string CaptionTemplate { get; init; }
    public required string CreditsTemplate { get; init; }
    public required string Closing { get; init; }
    public bool ChapterCaptions { get; init; }
    public required string IntroStyle { get; init; }

    /// <summary>Colour filter of the film (a look preset id), or null for none.</summary>
    public string? LookPreset { get; init; }
    public double LookIntensity { get; init; } = 1.0;
    public required string MapStyle { get; init; }
    public string MapTransport { get; init; } = MapTransports.Car;

    /// <summary>The film gets a travel map at its start when its places are far apart.</summary>
    public bool AutoMap { get; init; }

    /// <summary>Id of the disc menu template this theme starts with in the Blu-ray / DVD export (see <c>MenuThemes</c> in Muninn.Disc).</summary>
    public string MenuTemplate { get; init; } = "cine";

    /// <summary>Three colours of the picker thumbnail: background, background 2 and accent.</summary>
    public required string[] Swatch { get; init; }

    /// <summary>Font of the thumbnail's title (the same family the opening slide uses).</summary>
    public required string Font { get; init; }
}

public static class FilmThemes
{
    /// <summary>The themes with their names and closing words in the current language.</summary>
    public static IReadOnlyList<FilmTheme> All => Build();

    private static List<FilmTheme> Build()
    {
        return new List<FilmTheme>
        {
            new()
            {
                Id = "viaje", MenuTemplate = "viaje", Name = Loc.T("core.theme.viaje.name"), Blurb = Loc.T("core.theme.viaje.blurb"), Style = "travel", CaptionTemplate = "lower-third-classic", CreditsTemplate = "credits-end", Closing = Loc.T("core.theme.viaje.closing"),
                ChapterCaptions = true, AutoMap = true, IntroStyle = IntroStyles.Classic, LookPreset = "vivido", LookIntensity = 0.45, MapStyle = MapStyles.Classic, MapTransport = MapTransports.Car,
                TagWeights = new Dictionary<string, double> { ["slide"] = 3.5, ["push"] = 3, ["zoom"] = 2.2 },
                Swatch = new[] { "#1f6fb2", "#2fb7a6", "#ffb703" }, Font = "Plus Jakarta Sans",
            },
            new()
            {
                Id = "familia", MenuTemplate = "familia", Name = Loc.T("core.theme.familia.name"), Blurb = Loc.T("core.theme.familia.blurb"), Style = "soft", PaceFactor = 1.1, CaptionTemplate = "name-date", CreditsTemplate = "credits-end", Closing = Loc.T("core.theme.familia.closing"),
                IntroStyle = IntroStyles.Script, LookPreset = "calido", LookIntensity = 0.6, MapStyle = MapStyles.Classic,
                TagWeights = new Dictionary<string, double> { ["fade"] = 4, ["blend"] = 2.5, ["light-leak"] = 1.8 },
                Swatch = new[] { "#f4a261", "#e76f51", "#fff1dc" }, Font = "Dancing Script",
            },
            new()
            {
                Id = "boda", MenuTemplate = "boda", Name = Loc.T("core.theme.boda.name"), Blurb = Loc.T("core.theme.boda.blurb"), Style = "soft", PaceFactor = 1.3, CaptionTemplate = "minimal-line", CreditsTemplate = "credits-cinema", Closing = Loc.T("core.theme.boda.closing"),
                IntroStyle = IntroStyles.Serif, LookPreset = "suave", LookIntensity = 0.7, MapStyle = MapStyles.Vintage,
                TagWeights = new Dictionary<string, double> { ["fade"] = 5, ["blend"] = 3, ["blur"] = 2.4, ["light-leak"] = 2, ["slide"] = 0.2, ["wipe"] = 0.2 },
                Swatch = new[] { "#f6e9e4", "#d9b8a8", "#8c5e58" }, Font = "Playfair Display",
            },
            new()
            {
                Id = "cumpleanos", MenuTemplate = "verano", Name = Loc.T("core.theme.cumpleanos.name"), Blurb = Loc.T("core.theme.cumpleanos.blurb"), Style = "energetic", PaceFactor = 1.0, CaptionTemplate = "corner", CreditsTemplate = "credits-roll", Closing = Loc.T("core.theme.cumpleanos.closing"),
                IntroStyle = IntroStyles.Bold, LookPreset = "vivido", LookIntensity = 0.7, MapStyle = MapStyles.Classic,
                TagWeights = new Dictionary<string, double> { ["zoom"] = 3.5, ["flash"] = 2.5, ["spin"] = 2.5, ["rotate"] = 2, ["slide"] = 2.5 },
                Swatch = new[] { "#ff4d8d", "#ffb703", "#3a86ff" }, Font = "Oswald",
            },
            new()
            {
                Id = "navidad", MenuTemplate = "navidad", Name = Loc.T("core.theme.navidad.name"), Blurb = Loc.T("core.theme.navidad.blurb"), Style = "soft", PaceFactor = 1.15, CaptionTemplate = "postcard", CreditsTemplate = "credits-end", Closing = Loc.T("core.theme.navidad.closing"),
                IntroStyle = IntroStyles.Script, LookPreset = "calido", LookIntensity = 0.85, MapStyle = MapStyles.Dark,
                TagWeights = new Dictionary<string, double> { ["fade"] = 4, ["light-leak"] = 3, ["blur"] = 2, ["blend"] = 2.2 },
                Swatch = new[] { "#12372a", "#b3202a", "#f4d58d" }, Font = "Dancing Script",
            },
            new()
            {
                Id = "aventura", MenuTemplate = "viaje", Name = Loc.T("core.theme.aventura.name"), Blurb = Loc.T("core.theme.aventura.blurb"), Style = "energetic", PaceFactor = 1.05, CaptionTemplate = "route-tag", CreditsTemplate = "credits-roll", Closing = Loc.T("core.theme.aventura.closing"),
                ChapterCaptions = true, AutoMap = true, IntroStyle = IntroStyles.Bold, LookPreset = "dramatico", LookIntensity = 0.45, MapStyle = MapStyles.Dark, MapTransport = MapTransports.Suv,
                TagWeights = new Dictionary<string, double> { ["zoom"] = 3.5, ["slide"] = 3, ["push"] = 3, ["wipe"] = 2.2, ["glitch"] = 0.8 },
                Swatch = new[] { "#1b263b", "#e07a1f", "#f1faee" }, Font = "Oswald",
            },
            new()
            {
                Id = "elegante", MenuTemplate = "elegante", Name = Loc.T("core.theme.elegante.name"), Blurb = Loc.T("core.theme.elegante.blurb"), Style = "soft", PaceFactor = 1.2, CaptionTemplate = "minimal-line", CreditsTemplate = "credits-cinema", Closing = Loc.T("core.theme.elegante.closing"),
                IntroStyle = IntroStyles.Cinema, LookPreset = "cine", LookIntensity = 0.6, MapStyle = MapStyles.Dark,
                TagWeights = new Dictionary<string, double> { ["fade"] = 5, ["blend"] = 3, ["blur"] = 2, ["slide"] = 0.3, ["wipe"] = 0.3, ["zoom"] = 0.6 },
                Swatch = new[] { "#111418", "#2b303a", "#c9a96e" }, Font = "Cinzel",
            },
            new()
            {
                Id = "retro", MenuTemplate = "cine", Name = Loc.T("core.theme.retro.name"), Blurb = Loc.T("core.theme.retro.blurb"), Style = "travel", PaceFactor = 1.1, CaptionTemplate = "silent-film", CreditsTemplate = "credits-end", Closing = Loc.T("core.theme.retro.closing"),
                IntroStyle = IntroStyles.Typewriter, LookPreset = "retro", LookIntensity = 0.9, MapStyle = MapStyles.Vintage, MapTransport = MapTransports.Classic,
                TagWeights = new Dictionary<string, double> { ["retro"] = 2.5, ["fade"] = 2.5, ["flicker"] = 1.2, ["scanlines"] = 0.6, ["slide"] = 1.5 },
                Swatch = new[] { "#e8d5a7", "#b08a4f", "#6b3e26" }, Font = "Special Elite",
            },
        };
    }

    public static FilmTheme? Find(string? id)
    {
        return string.IsNullOrEmpty(id) ? null : All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The style's profile with the theme's pace and transition families on top. An unknown or empty theme leaves the profile as it is.</summary>
    public static StyleProfile Tune(StyleProfile profile, string? themeId)
    {
        if (Find(themeId) is not { } theme)
        {
            return profile;
        }

        var weights = new Dictionary<string, double>(profile.TagWeights, StringComparer.Ordinal);
        foreach (var (tag, weight) in theme.TagWeights)
        {
            weights[tag] = weight;
        }

        return profile with
        {
            TagWeights = weights,
            PaceSeconds = profile.PaceSeconds * theme.PaceFactor,
            MaxShot = profile.MaxShot * Math.Max(1.0, theme.PaceFactor),
        };
    }

    /// <summary>The profile that governs a project: its base style with its film's theme.</summary>
    public static StyleProfile For(Project project)
    {
        return Tune(StyleProfile.Get(project.Style), project.Films.FirstOrDefault()?.Theme);
    }

    /// <summary>
    /// Sets everything the theme decides on the project: base style, film filter, caption and credits templates, opening slide look and map style.
    /// The user's own adjustments (colour sliders, texts they edited) are kept. Transitions and photo times are re-fitted by the caller (see <c>theme.apply</c>).
    /// </summary>
    public static Project Apply(Project project, FilmTheme theme)
    {
        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.");
        var look = film.Look ?? new Look();
        look = theme.LookPreset is null ? look with { Preset = null, Intensity = null } : look with { Preset = theme.LookPreset, Intensity = theme.LookIntensity };
        var themed = film with
        {
            Theme = theme.Id,
            Look = IsEmpty(look) ? null : look,
            AutoText = film.AutoText with
            {
                ChapterCaptions = theme.ChapterCaptions,
                CaptionTemplate = theme.CaptionTemplate,
                Credits = film.AutoText.Credits with { Enabled = true, Template = theme.CreditsTemplate, Closing = theme.Closing },
            },
            Map = film.Map with { Style = theme.MapStyle, Transport = theme.MapTransport, Mode = theme.AutoMap ? "auto" : film.Map.Mode },
            Intro = film.Intro is null ? null : film.Intro with { Style = theme.IntroStyle },
        };
        return project with { Style = theme.Style, Films = project.Films.Select((f, i) => i == 0 ? themed : f).ToList() };
    }

    /// <summary>Takes the theme off (the colour filter it set and the theme mark); the rest stays as it is.</summary>
    public static Project Clear(Project project)
    {
        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.");
        var look = film.Look is null ? null : film.Look with { Preset = null, Intensity = null };
        var next = film with { Theme = null, Look = look is null || IsEmpty(look) ? null : look };
        return project with { Films = project.Films.Select((f, i) => i == 0 ? next : f).ToList() };
    }

    private static bool IsEmpty(Look look)
    {
        return look == new Look();
    }
}
