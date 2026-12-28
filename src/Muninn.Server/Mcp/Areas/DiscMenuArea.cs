using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Disc;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What a disc can have, whether the films fit and what its menu looks like.</summary>
internal static class DiscMenuArea
{
    /// <summary>The menu of a disc. <see cref="DiscArea"/> takes it as it is.</summary>
    public sealed record MenuArgs
    {
        [Description("A menu theme of muninn_check or disc.options (which says what each looks like). Without it, the one that goes with the theme of the first film.")]
        [AgentText]
        public string? Theme { get; init; }

        [Description("Title on the main page. Without it, that of the disc.")]
        [AgentText]
        public string? Title { get; init; }

        [Description("Line under the title. Without it, how many films there are and how long they are.")]
        [AgentText]
        public string? Subtitle { get; init; }

        [Description("Other words for the buttons and the titles of the pages. The ones left out keep the words of the language of Muninn.")]
        public MenuWords? Words { get; init; }

        [Description("Other names for the films on their buttons.")]
        public IReadOnlyList<FilmWord>? Films { get; init; }

        [Description("Other names and pictures for the buttons of the chapters.")]
        public IReadOnlyList<ChapterWord>? Chapters { get; init; }

        [Description("Full path of a photo for the background. Without it, a picture of the film.")]
        [AgentPath(PathRole.Photo)]
        public CheckedPath? BackgroundPhoto { get; init; }

        [Description("Move the background of the main page: a stretch of the film, of background_video, or a slow zoom of background_photo. Blu-ray (bd) only, where it moves unless this is false.")]
        public bool? Moving { get; init; }

        [Description("Full path of a video for the moving background.")]
        [AgentPath(PathRole.Video)]
        public CheckedPath? BackgroundVideo { get; init; }

        [Description("Second of the video or film the moving background starts at. Without it, a third of the way in.")]
        [Range(0, 24 * 3600)]
        public double? MovingFrom { get; init; }

        [Description("Seconds the moving background and its music last before they start again.")]
        [Range(5, 30)]
        public double LoopSeconds { get; init; } = MenuCustomization.DefaultLoopSeconds;

        [Description("Full path of a song for the main page. It sounds only if the background moves. Without it, the first song of the first film.")]
        [AgentPath(PathRole.Song)]
        public CheckedPath? Song { get; init; }

        [Description("No music on the main page.")]
        public bool Silent { get; init; }

        [Description("Second of the song it starts at.")]
        [Range(0, 4 * 3600)]
        public double? SongFrom { get; init; }
    }

    public sealed record MenuWords
    {
        [AgentText]
        public string? PlayAll { get; init; }

        [AgentText]
        public string? Chapters { get; init; }

        [AgentText]
        public string? Audio { get; init; }

        [AgentText]
        public string? Back { get; init; }

        [AgentText]
        public string? Previous { get; init; }

        [AgentText]
        public string? Next { get; init; }

        [AgentText]
        public string? ChaptersTitle { get; init; }

        [AgentText]
        public string? AudioTitle { get; init; }
    }

    public sealed record FilmWord
    {
        [Description("Which film of the disc, from 1. Each section of a project counts as one.")]
        [Range(1, 99)]
        public required int Film { get; init; }

        [AgentText]
        public required string Name { get; init; }
    }

    public sealed record ChapterWord
    {
        [Description("Which film of the disc, from 1.")]
        [Range(1, 99)]
        public required int Film { get; init; }

        [Description("Which chapter of the film, from 1.")]
        [Range(1, 999)]
        public required int Chapter { get; init; }

        [AgentText]
        public string? Name { get; init; }

        [Description("Full path of a photo for its button.")]
        [AgentPath(PathRole.Photo)]
        public CheckedPath? Photo { get; init; }
    }

    public sealed record EstimateArgs
    {
        [Description("The films of the disc, in order: their handles, or the paths of their .muninn files.")]
        [AgentPath(PathRole.Film)]
        public required IReadOnlyList<CheckedPath> Films { get; init; }

        [Description("bd (Blu-ray), dvd, uhd (Ultra HD Blu-ray) or avchd.")]
        [AgentText]
        public string Format { get; init; } = "bd";

        [Description("The disc to fit it on, one of those of the format in disc.options. Without it, the smallest one it fits on.")]
        [AgentText]
        public string? Medium { get; init; }

        [Description("Paint the subtitles of the films on the picture.")]
        public bool BurnSubtitles { get; init; }
    }

    public sealed record PreviewArgs
    {
        [Description("The films of the disc, in order: their handles, or the paths of their .muninn files.")]
        [AgentPath(PathRole.Film)]
        public required IReadOnlyList<CheckedPath> Films { get; init; }

        [Description("Title of the disc. Without it, that of the first film.")]
        [AgentText]
        public string? Title { get; init; }

        [Description("The menu, as disc_create takes it.")]
        public MenuArgs? Menu { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("disc.options", "What a disc can be: formats, blank discs with their size, and the themes of the menu with what each looks like.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<EstimateArgs>("disc.estimate", "How big a disc of these films would be, whether it fits and on which blank disc. Nothing is made.", AgentEffect.Reads, EstimateAsync);
        yield return AgentAction.Create<PreviewArgs>("disc.menu_preview", "Paints the pages of the menu of a disc before making it, and walks its buttons as the remote control does. Says what does not fit or cannot be reached. You get the picture only if the person allowed it.", AgentEffect.Reads, PreviewAsync);
    }

    /// <summary>The menu theme that goes with the theme of a film.</summary>
    public static string? Template(OpenFilm film)
    {
        return FilmThemes.Find(film.Project.Films.FirstOrDefault()?.Theme)?.MenuTemplate;
    }

    /// <summary>The menu as the engine takes it: the one the app starts with, changed by what the agent says and cleaned by the same rule as the editor of menus.</summary>
    /// <param name="first">The first film of the disc: its theme and its music are those of the menu.</param>
    public static async Task<MenuCustomization> ReadAsync(AgentContext context, MenuArgs args, OpenFilm first, string format, CancellationToken ct)
    {
        var template = Template(first);
        var start = (await context.Rules.QueryAsync("disc.startingMenu", new { film = first.Json, bluray = format == "bd", template }, ct).ConfigureAwait(false)).As<MenuCustomization>();
        var labels = new Dictionary<string, string?>
        {
            ["play_all"] = args.Words?.PlayAll,
            ["chapters"] = args.Words?.Chapters,
            ["audio"] = args.Words?.Audio,
            ["back"] = args.Words?.Back,
            ["previous"] = args.Words?.Previous,
            ["next"] = args.Words?.Next,
            ["chapters_title"] = args.Words?.ChaptersTitle,
            ["audio_title"] = args.Words?.AudioTitle,
        };
        foreach (var film in args.Films ?? Array.Empty<FilmWord>())
        {
            labels[$"film{film.Film}"] = film.Name;
        }

        foreach (var chapter in args.Chapters ?? Array.Empty<ChapterWord>())
        {
            labels[$"film{chapter.Film}_c{chapter.Chapter}"] = chapter.Name;
        }

        var menu = new MenuCustomization
        {
            Template = args.Theme is null ? start.Template : DiscArea.MenuTheme(args.Theme),
            Title = args.Title is null ? null : Untrusted.Text(args.Title),
            Subtitle = args.Subtitle is null ? null : Untrusted.Text(args.Subtitle),
            Labels = labels.Where(l => l.Value is not null).ToDictionary(l => l.Key, l => Untrusted.Text(l.Value)),
            BackgroundImage = args.BackgroundPhoto?.Value,
            Animated = args.Moving ?? start.Animated,
            BackgroundClip = args.BackgroundVideo?.Value,
            MusicFile = args.Song?.Value ?? (args.Silent ? null : start.MusicFile),
            ChapterImages = (args.Chapters ?? Array.Empty<ChapterWord>()).Where(c => c.Photo is not null).ToDictionary(c => $"film{c.Film}_c{c.Chapter}", c => c.Photo!.Value),
        };
        var cleaned = await context.Rules.QueryAsync("disc.menu", new { menu = JsonSerializer.SerializeToElement(menu, RpcJson.Options) }, ct).ConfigureAwait(false);
        // the app has no controls for these three
        return cleaned.As<MenuCustomization>() with { ClipStart = args.MovingFrom, LoopSeconds = args.LoopSeconds, MusicStart = args.SongFrom };
    }

    /// <summary>A name for a film or a chapter the disc does not have would be passed over without a word.</summary>
    public static void RequireParts(MenuArgs args, IReadOnlyList<Film> films)
    {
        var wrong = (args.Films ?? Array.Empty<FilmWord>()).Select(f => (f.Film, Chapter: 0)).Concat((args.Chapters ?? Array.Empty<ChapterWord>()).Select(c => (c.Film, c.Chapter)))
            .Where(p => p.Film > films.Count || p.Chapter > films[p.Film - 1].Chapters.Count).ToList();
        if (wrong.Count > 0)
        {
            var (film, chapter) = wrong[0];
            throw AgentException.Say("no-such-part", ("film", film), ("chapter", chapter), ("films", films.Count), ("chapters", film <= films.Count ? films[film - 1].Chapters.Count : 0));
        }
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        var themes = await context.Engine.CallAsync("disc.themes", new { }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            formats = Preflight.Formats.Select(f =>
            {
                var format = Preflight.Format(f);
                var missing = Preflight.Disc(format);
                return new { format = f, name = Preflight.NameOf(format), ready = missing.Count == 0, missing, notes = Preflight.DiscNotes(format).Select(Out.Say), menu = format != DiscFormat.Avchd, menu_moves = format == DiscFormat.Bd, media = DiscSizing.MediaFor(format).Select(m => new { medium = m.Key, m.Name, usable_bytes = m.UsableBytes }) };
            }),
            menu_themes = themes.GetProperty("themes").EnumerateArray().Select(t => new { theme = t.Str("id"), name = t.Str("name"), about = t.Str("description"), layout = t.Str("layout"), letters = t.Str("font"), light = t.GetProperty("light").GetBoolean() }),
        });
    }

    private static async Task<IReadOnlyList<OpenFilm>> OpenAsync(AgentContext context, IReadOnlyList<CheckedPath> films, CancellationToken ct)
    {
        var open = new List<OpenFilm>();
        foreach (var film in films)
        {
            open.Add(await context.OpenAsync(film, ct).ConfigureAwait(false));
            Preflight.RequireMedia(open[^1]);
        }

        return open;
    }

    private static async Task<AgentReply> EstimateAsync(AgentContext context, EstimateArgs args, CancellationToken ct)
    {
        var format = Preflight.Format(args.Format);
        if (args.Medium is not null)
        {
            AreaTools.OneOf("medium", args.Medium, DiscSizing.MediaFor(format).Select(m => m.Key));
        }

        var films = await OpenAsync(context, args.Films, ct).ConfigureAwait(false);
        var e = await context.Engine.CallAsync("disc.estimate", new { films = films.Select(f => new { project = f.Json }), format = args.Format, media = args.Medium, burnSubtitles = args.BurnSubtitles }, null, ct).ConfigureAwait(false);
        object? Medium(string name)
        {
            return e.TryGetProperty(name, out var m) && m.ValueKind == JsonValueKind.Object ? new { medium = m.Str("key"), name = m.Str("name"), usable_bytes = m.GetProperty("usableBytes").GetInt64() } : null;
        }

        return new AgentReply(new
        {
            films = e.GetProperty("films").EnumerateArray().Select(f => new { title = f.Str("name"), seconds = Math.Round(f.GetProperty("seconds").GetDouble(), 1), bytes = f.GetProperty("bytes").GetInt64() }),
            bytes = e.GetProperty("bytes").GetInt64(),
            size = Muninn.Core.Pipeline.ExportSizeEstimator.Format(e.GetProperty("bytes").GetInt64()),
            fits = e.GetProperty("fits").GetBoolean(),
            medium = Medium("media"),
            suggested_medium = Medium("suggestedMedia"),
            has_subtitles_that_would_be_lost = e.TryGetProperty("softSubtitles", out var soft) && soft.ValueKind == JsonValueKind.True && !args.BurnSubtitles ? true : (bool?)null,
            warnings = AreaTools.Said(DiscArea.InItsWords(e.Lines("warnings"), films.SelectMany(f => f.Project.Films))),
        });
    }

    private static async Task<AgentReply> PreviewAsync(AgentContext context, PreviewArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var films = await OpenAsync(context, args.Films, ct).ConfigureAwait(false);
        var menu = args.Menu ?? new MenuArgs();
        RequireParts(menu, films.SelectMany(f => f.Project.Films).ToList());
        Preflight.Require(Preflight.MenuFont());
        var typed = await ReadAsync(context, menu, films[0], "bd", ct).ConfigureAwait(false) with { Animated = false };
        var reply = await context.Engine.CallAsync("disc.menuPreview", new
        {
            films = films.Select(f => new { project = OnlineMaps.Drawn(context.Settings, f.Project) }),
            title = string.IsNullOrWhiteSpace(args.Title) ? Untrusted.Text(films[0].Project.Name) : Untrusted.Text(args.Title),
            menu = typed,
        }, null, ct).ConfigureAwait(false);
        var pages = reply.GetProperty("pages").EnumerateArray().ToList();
        var lost = await context.Rules.QueryAsync("disc.unreachable", new { pages = reply.GetProperty("pages") }, ct).ConfigureAwait(false);
        var sheet = await AreaTools.SheetAsync(context, pages.Select(p => p.Str("png")!).ToList(), "menu", ct, 960, 540).ConfigureAwait(false);
        return AreaTools.Pictured(context, sheet, "image/jpeg", !PaintedPlaces.InMenu(films.Select(f => f.Project).ToList(), args.Title, typed, films.Select(f => f.Typed).ToList()), new
        {
            pages = pages.Select(p => new
            {
                page = p.Str("id"),
                name = p.Str("name"),
                first_button = p.Str("defaultButton"),
                buttons = p.GetProperty("buttons").EnumerateArray().Select(b => new
                {
                    button = b.Str("id"),
                    // the names of the chapters are those of the places
                    label = b.Str("role") == "chapter" ? null : b.Str("label"),
                    chapter = b.Str("role") == "chapter" ? Out.Place(b.Str("label")) : null,
                    does = b.Str("role"),
                    goes_to = b.Str("target"),
                }),
            }),
            maps = AreaTools.Maps(context, films.Select(f => f.Project)),
            line_under_the_title = reply.Str("summary"),
            problems = reply.Said("problems"),
            buttons_the_remote_does_not_reach = lost.Lines("buttons"),
        });
    }
}
