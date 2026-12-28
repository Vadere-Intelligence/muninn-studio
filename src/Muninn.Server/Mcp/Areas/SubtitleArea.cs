using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Audio;
using Muninn.Core.Localization;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The subtitles of a film: written by hand or from what is heard in it, their look, and their file.</summary>
internal static class SubtitleArea
{
    private const string StartHelp = "Second of the section where it comes in.";
    private const string EndHelp = "Second where it goes.";
    private const string LanguageHelp = "The language they are written in, as es, en, ca, gl, eu, fr, de, it or pt: players show it.";

    private static readonly string[] Languages = { "es", "en", "ca", "gl", "eu", "fr", "de", "it", "pt" };

    public sealed record LineArg
    {
        [Description(StartHelp)]
        [Range(0.0, 1_000_000.0)]
        public required double Start { get; init; }

        [Description(EndHelp)]
        [Range(0.0, 1_000_000.0)]
        public required double End { get; init; }

        [Description("What it says: one or two short lines, parted by a line feed.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(300)]
        public required string Text { get; init; }
    }

    public sealed record WriteArgs : FilmEditArgs
    {
        [Description("The subtitles, up to 500 at once.")]
        [MinLength(1)]
        [MaxLength(500)]
        public required IReadOnlyList<LineArg> Lines { get; init; }

        [Description("Takes out the ones there are. Without it, these are added to them.")]
        public bool InsteadOfAll { get; init; }

        [Description(LanguageHelp + " Without it, that of the ones there are; if there are none, the film says that it is not known.")]
        [AgentText]
        public string? Language { get; init; }
    }

    public sealed record ChangeArg
    {
        [Description("The subtitle, by its id in subtitles.view.")]
        [AgentText]
        public required string Subtitle { get; init; }

        [Description(StartHelp)]
        [Range(0.0, 1_000_000.0)]
        public double? Start { get; init; }

        [Description(EndHelp)]
        [Range(0.0, 1_000_000.0)]
        public double? End { get; init; }

        [Description("What it says now.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(300)]
        public string? Text { get; init; }
    }

    public sealed record ChangeArgs : FilmEditArgs
    {
        [Description("What changes in each one.")]
        [MinLength(1)]
        [MaxLength(500)]
        public required IReadOnlyList<ChangeArg> Changes { get; init; }
    }

    public sealed record RemoveArgs : FilmEditArgs
    {
        [Description("The subtitles, by their id in subtitles.view.")]
        [AgentText]
        [MinLength(1)]
        public IReadOnlyList<string>? Subtitles { get; init; }

        [Description("Instead of them, all of them.")]
        public bool All { get; init; }
    }

    public enum Look
    {
        Classic,
        Box,
        Karaoke,
        Cine,
    }

    public enum Position
    {
        Bottom,
        Top,
    }

    public sealed record StyleArgs : FilmEditArgs
    {
        [Description("Whether they are seen.")]
        public bool? Shown { get; init; }

        [Description("Painted on the picture for good. If not, they are a track that whoever watches can switch off.")]
        public bool? BurnedIn { get; init; }

        [Description("classic: white with an outline. box: over a dark box. karaoke: each word lights up as it is said, only in those that Muninn wrote from what it heard. cine: as in a cinema.")]
        public Look? Look { get; init; }

        [Description("At the bottom or at the top of the picture.")]
        public Position? Position { get; init; }

        [Description("Height of the letters, 3 to 9 % of the picture.")]
        [Range(3.0, 9.0)]
        public double? Size { get; init; }

        [Description(LanguageHelp)]
        [AgentText]
        public string? Language { get; init; }
    }

    public enum Language
    {
        Es,
        En,
    }

    public sealed record GenerateArgs : FilmJobArgs
    {
        [Description("The language that is spoken.")]
        public required Language Language { get; init; }

        [Description("Which model listens, of the subtitle_models of audio.options. Without it, small: medium hears better and takes longer.")]
        [AgentText]
        public string? Model { get; init; }
    }

    public sealed record SaveArgs : FilmReadArgs
    {
        [Description("Name of the .srt file, in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewFile, ".srt")]
        public required CheckedPath Out { get; init; }
    }

    private sealed record CueView(string Id, double Start, double End, ToldView Says);

    private sealed record CuesView(int Count, int? Next, bool Shown, bool BurnedIn, string? Language, string Look, string Position, double Size, IReadOnlyList<string>? Covered, int? WithoutWordTimes, IReadOnlyList<CueView> Subtitles);

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<SceneArea.PageArgs>("subtitles.view", "The subtitles of a section, with their ids and times, and how they look.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Planned<GenerateArgs>("subtitles.generate", "Writes the subtitles of what is said in the videos and the voices of the film, in the place of those there are. It listens on this computer, and may take as long as the film.", AgentEffect.Edits, longJob: true, PlanGenerateAsync);
        yield return AgentAction.Create<WriteArgs>("subtitles.write", "Adds subtitles written by you.", AgentEffect.Edits, (c, a, ct) => EditAsync(c, a, "subtitles.write", new { a.Lines, a.InsteadOfAll, Language = Known(a.Language) }, ct));
        yield return AgentAction.Create<ChangeArgs>("subtitles.change", "Corrects the words or the times of subtitles.", AgentEffect.Edits, (c, a, ct) => EditAsync(c, a, "subtitles.change", new { a.Changes }, ct));
        yield return AgentAction.Create<RemoveArgs>("subtitles.remove", "Takes subtitles out.", AgentEffect.Edits, RemoveAsync);
        yield return AgentAction.Create<StyleArgs>("subtitles.style", "How the subtitles look, where they are, and whether they are painted on the picture.", AgentEffect.Edits, StyleAsync);
        yield return AgentAction.Create<SaveArgs>("subtitles.save", "Writes the subtitles of a section in an .srt file, for other programs.", AgentEffect.MakesFiles, SaveAsync);
    }

    private static string? Known(string? language)
    {
        return language is null ? null : AreaTools.OneOf("language", language, Languages);
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, SceneArea.PageArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var view = await PictureSupport.ReadAsync<CuesView>(context, "subtitles.view", film, args.Section, new { args.FromPosition, args.Most }, ct).ConfigureAwait(false);
        return new AgentReply(new { film = film.Handle, film.Revision, state = State(view), next_position = view.Next, subtitles = view.Subtitles.Select(c => new { subtitle = c.Id, start_seconds = c.Start, end_seconds = c.End, c.Says }) });
    }

    private static object State(CuesView view)
    {
        return new
        {
            subtitles = view.Count,
            view.Shown,
            view.BurnedIn,
            // written in the film by whoever made it
            language = view.Language is null or "und" ? null : Untrusted.Text(view.Language),
            view.Look,
            view.Position,
            view.Size,
            // one at a time is on screen
            covered_by_another = view.Covered,
            that_do_not_light_up = view.WithoutWordTimes,
        };
    }

    private static Task<AgentReply> EditAsync(AgentContext context, FilmEditArgs args, string rule, object given, CancellationToken ct)
    {
        return EditAsync(context, args.Film, args.Revision, args.Section, rule, given, ct);
    }

    /// <summary>An edit of the subtitles, and how they are left.</summary>
    private static async Task<AgentReply> EditAsync(AgentContext context, CheckedPath film, long revision, int? section, string rule, object given, CancellationToken ct)
    {
        CuesView? left = null;
        return await MontageSupport.EditAsync(context, film, revision, async draft =>
        {
            var args = JsonSerializer.SerializeToNode(given, given.GetType(), AgentJson.Rule)!.AsObject();
            args["filmSeconds"] = PictureSupport.FilmSeconds(draft.Film, section);
            await draft.RuleAsync(section, rule, args, ct).ConfigureAwait(false);
            left = ReadViews.To<CuesView>(await draft.ReadAsync(section, "subtitles.view", new { most = 1 }, ct).ConfigureAwait(false));
        }, ct, _ => State(left!)).ConfigureAwait(false);
    }

    private static Task<AgentReply> RemoveAsync(AgentContext context, RemoveArgs args, CancellationToken ct)
    {
        return (args.Subtitles is null) == !args.All ? throw AgentException.Say("one-of", ("fields", "subtitles, all")) : EditAsync(context, args, "subtitles.remove", new { args.Subtitles, args.All }, ct);
    }

    private static Task<AgentReply> StyleAsync(AgentContext context, StyleArgs args, CancellationToken ct)
    {
        return args is { Shown: null, BurnedIn: null, Look: null, Position: null, Size: null, Language: null }
            ? throw AgentException.Say("one-of", ("fields", "shown, burned_in, look, position, size, language"))
            : EditAsync(context, args, "subtitles.style", new { args.Shown, args.BurnedIn, args.Look, args.Position, args.Size, Language = Known(args.Language) }, ct);
    }

    private static async Task<AgentPlan> PlanGenerateAsync(AgentContext context, GenerateArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var models = AudioTools.WhisperModels();
        if ((AudioTools.WhisperExecutable() is null && AudioTools.WhisperGpu() is null) || models.Count == 0)
        {
            throw AgentException.Say("no-listener", ("page", Remedies.Page));
        }

        if (args.Model is not null && !models.Contains(args.Model))
        {
            throw AgentException.Say("unknown-option", ("name", "model"), ("value", Untrusted.Text(args.Model)), ("known", string.Join(", ", models)));
        }

        Preflight.RequireMedia(film);
        var model = args.Model ?? (models.Contains("small") ? "small" : models[0]);
        return PictureSupport.Plan(film, async work =>
        {
            context.Progress(new JobProgress("listening", 0, 0));
            var language = args.Language == Language.En ? "en" : "es";
            var reply = await context.Engine.CallAsync("subtitles.generate", new { project = film.View(args.Section), language, model }, null, work).ConfigureAwait(false);
            var cues = reply.GetProperty("cues");
            return cues.GetArrayLength() == 0
                ? new AgentReply(new { changed = false, note = MontageSupport.Say("nobody-speaks"), film = FilmViews.Summary(film) })
                : await EditAsync(context, args.Film, args.Revision, args.Section, "subtitles.heard", new { cues, language }, work).ConfigureAwait(false);
        });
    }

    private static async Task<AgentReply> SaveAsync(AgentContext context, SaveArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var cues = film.Section(args.Section).Subtitles?.Cues;
        if (cues is not { Count: > 0 })
        {
            throw AgentException.Say("no-subtitles");
        }

        await FilmSessions.PublishAsync(args.Out, part => context.Engine.CallAsync("subtitles.save", new { cues, path = part, format = "srt" }, null, ct)).ConfigureAwait(false);
        return new AgentReply(new { file = Out.Path(args.Out), subtitles = cues.Count });
    }
}
