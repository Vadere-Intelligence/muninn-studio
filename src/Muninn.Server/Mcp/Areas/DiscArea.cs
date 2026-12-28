using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Disc;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Disc images.</summary>
internal static class DiscArea
{
    public sealed record CreateArgs : LongJobArgs
    {
        [Description("The films of the disc, in order: their handles, or the paths of their .muninn files. Every section of a film goes on the disc.")]
        [AgentPath(PathRole.Film)]
        public required IReadOnlyList<CheckedPath> Films { get; init; }

        [Description("Name of the .iso file to make in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewFile, ".iso")]
        public required CheckedPath Out { get; init; }

        [Description("bd (Blu-ray), dvd, uhd (Ultra HD Blu-ray) or avchd.")]
        [AgentText]
        public string Format { get; init; } = "bd";

        [Description("Title of the disc. Without it, that of the first film.")]
        [AgentText]
        public string? Title { get; init; }

        [Description("The menu: its theme (one of muninn_check), words, pictures and music. Without it, the one that goes with the first film. disc.menu_preview paints it.")]
        public DiscMenuArea.MenuArgs? Menu { get; init; }

        [Description("dvd only: pal (25 pictures per second, Europe) or ntsc (America, Japan). Without it, that of the films.")]
        [AgentText]
        public string? DvdSystem { get; init; }

        [Description("Paint the subtitles of the films on the picture: a disc made by Muninn has no subtitle track.")]
        public bool BurnSubtitles { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Planned<CreateArgs>("disc_create", "Makes the image (.iso) of a disc with menus from one or more films. It takes long, and the person has to allow it each time: if the answer has the status needs-permission, nothing has been made; show the summary to the person and, only if they say yes, call again with the confirmation. The result says in 'verified' whether the disc was checked.", AgentEffect.MakesDisc, longJob: true, PlanAsync, tool: true, waitSeconds: 5);
    }

    public static string MenuTheme(string theme)
    {
        return MenuThemes.All.FirstOrDefault(t => t.Id == theme)?.Id
            ?? throw AgentException.Say("unknown-theme", ("theme", Untrusted.Text(theme)), ("known", string.Join(", ", MenuThemes.All.Select(t => t.Id))));
    }

    private static async Task<AgentPlan> PlanAsync(AgentContext context, CreateArgs args, CancellationToken ct)
    {
        var format = Preflight.Format(args.Format);
        if (args.DvdSystem is not null)
        {
            AreaTools.OneOf("dvd_system", args.DvdSystem, new[] { "pal", "ntsc" });
        }

        Preflight.Require(Preflight.Disc(format));
        AppMethods.CheckWritable(args.Out);
        var films = new List<OpenFilm>();
        foreach (var film in args.Films)
        {
            films.Add(await context.OpenAsync(film, ct).ConfigureAwait(false));
            Preflight.RequireMedia(films[^1]);
        }

        var menu = await DiscMenuArea.ReadAsync(context, args.Menu ?? new DiscMenuArea.MenuArgs(), films[0], args.Format, ct).ConfigureAwait(false);
        if (format != DiscFormat.Bd)
        {
            menu = menu with { Animated = false };
        }

        var sources = AppMethods.LoadSources(films.Select(f => new DiscFilmRef(f.Project)).ToList());
        if (args.Menu is not null)
        {
            DiscMenuArea.RequireParts(args.Menu, sources.Select(s => s.Film).ToList());
        }

        var title = Untrusted.Text(string.IsNullOrWhiteSpace(args.Title) ? films[0].Project.Name : args.Title);
        var estimate = await context.Engine.CallAsync("disc.estimate", new { films = films.Select(f => new { project = f.Json }), format = args.Format, burnSubtitles = args.BurnSubtitles }, null, ct).ConfigureAwait(false);
        var bytes = estimate.GetProperty("bytes").GetInt64();
        if (!estimate.GetProperty("fits").GetBoolean())
        {
            throw AgentException.Say("does-not-fit", ("detail", string.Join(" ", estimate.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()))));
        }

        DiskSpace.Ensure(new[] { (args.Out.Value, bytes) });
        var summary = new List<Question> { Question.Say("mcp.ask.disc", ("format", Question.Term(Preflight.NameOf(format))), ("path", Question.Path(args.Out))), Question.Say("mcp.ask.title", ("title", Question.Name(title))) };
        summary.AddRange(sources.Select(s => Question.Say("mcp.ask.film", ("title", Question.Name(s.Film.Name)), ("length", Question.Term(FilmViews.Length(FilmViews.Seconds(s.Project, s.Film)))), ("scenes", s.Film.Tracks.Visual.Count))));
        if (format != DiscFormat.Avchd)
        {
            summary.Add(Question.Say("mcp.ask.menu", ("theme", Question.Name(MenuThemes.FindOrDefault(menu.Template).Name))));
        }

        summary.AddRange(AboutSubtitles(args.BurnSubtitles, sources.Select(s => s.Film)));
        summary.Add(Question.Say("mcp.ask.size", ("size", Question.Size(bytes)), ("media", Question.Term(estimate.GetProperty("media").GetProperty("name").GetString()))));
        summary.AddRange(Preflight.DiscNoteKeys(format).Select(k => Question.Say(k)));
        if (OnlineMaps.Note(context.Settings, films.Select(f => f.Project)) is not null)
        {
            summary.Add(Question.Say("mcp.maps.offline", ("argument", Question.Term(McpSettings.OnlineMapsArg))));
        }

        return new AgentPlan(token => BuildAsync(context, args, films, title, menu, token), summary, Fingerprint(films, sources));
    }

    /// <summary>What the person has to know of the subtitles before they say yes: they are painted, or those of a film will be missing.</summary>
    internal static IEnumerable<Question> AboutSubtitles(bool burn, IEnumerable<Film> films)
    {
        return burn
            ? new[] { Question.Say("mcp.ask.subtitles") }
            : films.Where(DiscBuilder.HasSoftSubtitles).Select(f => Question.Say("mcp.ask.noSubtitles", ("title", Question.Name(f.Name))));
    }

    /// <summary>The warnings of the engine: the one of the subtitles names a box of the window, and here it is an argument.</summary>
    internal static IEnumerable<string> InItsWords(IEnumerable<string> warnings, IEnumerable<Film> films)
    {
        var said = films.GroupBy(f => f.Name).ToDictionary(g => Loc.T("disc.subtitles.notOnDisc", ("film", g.Key)), g => Loc.T("mcp.disc.noSubtitles", ("film", g.Key)), StringComparer.Ordinal);
        return warnings.Select(w => said.GetValueOrDefault(w, w));
    }

    /// <summary>The films as they are, and the size and time of every file they show.</summary>
    private static string Fingerprint(IReadOnlyList<OpenFilm> films, IReadOnlyList<DiscBuilder.FilmSource> sources)
    {
        var text = string.Join('\n', films.Select(f => f.Fingerprint).Concat(sources.Select(s => DiscBuilder.StreamKey(s.Project, s.Film))));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static async Task<AgentReply> BuildAsync(AgentContext context, CreateArgs args, IReadOnlyList<OpenFilm> films, string title, MenuCustomization menu, CancellationToken ct)
    {
        // made in a folder of its own and named only when it is whole
        var part = Path.Combine(context.Job!.Staging(args.Out), "disc.iso");
        var reply = await context.Engine.CallAsync("disc.start", new { films = films.Select(f => new { project = OnlineMaps.Drawn(context.Settings, f.Project) }), @out = part, title, format = args.Format, menu, dvdSystem = args.DvdSystem, burnSubtitles = args.BurnSubtitles }, AreaTools.Follow(context), ct).ConfigureAwait(false);
        List<string> Lines(string name)
        {
            return reply.GetProperty(name).EnumerateArray().Select(l => l.GetString()!).ToList();
        }

        var warnings = InItsWords(Lines("warnings"), films.SelectMany(f => f.Project.Films)).ToList();
        if (OnlineMaps.Note(context.Settings, films.Select(f => f.Project)) is { } maps)
        {
            warnings.Add(maps);
        }

        // if somebody took that name during the hours it was being made, it gets the next one: the work is not lost and nothing is written over
        var path = AreaTools.Name(context, part, args.Out);
        if (path != args.Out)
        {
            warnings.Add(Loc.T("mcp.disc.otherName", ("wanted", Path.GetFileName(args.Out)), ("name", Path.GetFileName(path))));
        }

        var problems = Lines("problems");
        var verified = reply.GetProperty("verified").GetString();
        return new AgentReply(new
        {
            path = Out.Path(path),
            bytes = reply.GetProperty("bytes").GetInt64(),
            size = ExportSizeEstimator.Format(reply.GetProperty("bytes").GetInt64()),
            format = args.Format,
            for_disc = reply.Maybe("media")?.Str("name"),
            verified,
            verified_reason = Out.Say(Loc.T(verified switch
            {
                "yes" => "mcp.verified.yes",
                "partial" => args.Format == "avchd" ? "mcp.verified.avchd" : "mcp.verified.partial",
                "not-checked" => "mcp.verified.notWalked",
                _ => "mcp.verified.problems",
            })),
            problems = problems.Select(Out.Say),
            warnings = AreaTools.Said(warnings),
        });
    }
}
