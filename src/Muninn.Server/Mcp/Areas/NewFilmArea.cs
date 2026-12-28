using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Muninn.Core.Audio;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What helps to choose before a film is made: the recent films, Muninn's own music, how long it will be, and a film to put together by hand.</summary>
internal static class NewFilmArea
{
    private const int MostSongs = 200;

    public sealed record RecentArgs;

    public sealed record MusicArgs
    {
        [Description("Words of the title, the author, the kind or the tags.")]
        [AgentText]
        public string? Text { get; init; }

        [Description("One of the kinds of the answer, as music-calm.")]
        [AgentText]
        public string? Category { get; init; }
    }

    public sealed record SuggestArgs : LongJobArgs
    {
        [Description("A film that is already made. Either this or 'folders'.")]
        [AgentPath(PathRole.Film)]
        public CheckedPath? Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("Full paths of the folders of a film to be.")]
        [AgentPath(PathRole.InputFolder)]
        public IReadOnlyList<CheckedPath> Folders { get; init; } = Array.Empty<CheckedPath>();

        [Description("The theme the film will have, one of muninn_check.")]
        [AgentText]
        public string? Theme { get; init; }

        [Description("How long the film is to be, in seconds.")]
        [Range(5, 4 * 3600)]
        public double? DurationSeconds { get; init; }
    }

    public sealed record EstimateArgs
    {
        [Description("Full paths of the folders with the photos and videos.")]
        [AgentPath(PathRole.InputFolder)]
        public required IReadOnlyList<CheckedPath> Folders { get; init; }

        [Description("Full paths of the songs, in order.")]
        [AgentPath(PathRole.Song)]
        public IReadOnlyList<CheckedPath> Music { get; init; } = Array.Empty<CheckedPath>();

        [Description("Ids of songs of music.list, after those of 'music'.")]
        [AgentText]
        public IReadOnlyList<string> MuninnMusic { get; init; } = Array.Empty<string>();

        public FilmArea.Pace Pace { get; init; }

        [Description("The same seconds for every photo.")]
        [Range(1, 30)]
        public double? PhotoSeconds { get; init; }

        [Description("An opening slide with the title.")]
        public bool Intro { get; init; } = true;
    }

    public sealed record BlankArgs : LongJobArgs
    {
        [Description("Title of the film.")]
        [AgentText]
        public required string Title { get; init; }

        [Description("Full paths of folders whose photos and videos go in, all of them, by date. Without it, the film is empty.")]
        [AgentPath(PathRole.InputFolder)]
        public IReadOnlyList<CheckedPath> Folders { get; init; } = Array.Empty<CheckedPath>();

        [Description("Full paths of songs, in order. The photos are not fitted to them.")]
        [AgentPath(PathRole.Song)]
        public IReadOnlyList<CheckedPath> Music { get; init; } = Array.Empty<CheckedPath>();

        [Description("Name of the .muninn file, in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewFile, ProjectPackage.Extension)]
        public required CheckedPath Out { get; init; }

        [Description("Shape of the picture: 16:9, 9:16 (vertical), 1:1, 4:5, 4:3 or 21:9.")]
        [AgentText]
        public string Shape { get; init; } = CanvasAspects.Default;

        [Description("720p, 1080p or 2160p.")]
        [AgentText]
        public string Resolution { get; init; } = "1080p";

        [Description("Use the AI models, if they are installed, to frame faces.")]
        public bool UseAi { get; init; } = true;
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<RecentArgs>("film.recent", "The films the person opened or saved last in the app, the newest first. Of those outside the allowed folders, only how many there are.", AgentEffect.Reads, RecentAsync);
        yield return AgentAction.Create<MusicArgs>("music.list", "The songs Muninn brings (the extra 'sounds'), free to use, with their id for film_create and music.add.", AgentEffect.Reads, MusicAsync);
        yield return AgentAction.Planned<SuggestArgs>("music.suggest", "Songs of Muninn that suit a film: with the AI models installed, those that match its photos; without them, those for its theme.", AgentEffect.Reads, longJob: true, PlanSuggestAsync);
        yield return AgentAction.Create<EstimateArgs>("film.estimate", "About how long a film would be with these folders and songs, and which songs would be cut or left out. Nothing is made.", AgentEffect.Reads, EstimateAsync);
        yield return AgentAction.Planned<BlankArgs>("film.blank", "Makes a film to put together by hand: empty, or with everything in some folders by date, with no choosing, no fitting to the music and no intro.", AgentEffect.MakesFiles, longJob: true, PlanBlank);
    }

    private static object View(LibraryItem song)
    {
        return new { song = song.Id, title = song.Title, category = song.Category, seconds = Math.Round(song.Duration), author = song.Author, licence = song.License };
    }

    private static Task<AgentReply> RecentAsync(AgentContext context, RecentArgs args, CancellationToken ct)
    {
        var (seen, others) = RecentFilms.Read(context.Paths);
        return Task.FromResult(new AgentReply(new
        {
            films = seen.Select(f => new { film = Out.Path(f.Path), title = f.Name, seconds = f.Seconds is { } s ? Math.Round(s, 1) : (double?)null, last_used = DateTimeOffset.FromUnixTimeMilliseconds(f.OpenedAt).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) }),
            outside_the_allowed_folders = others > 0 ? others : (int?)null,
        }));
    }

    private static Task<AgentReply> MusicAsync(AgentContext context, MusicArgs args, CancellationToken ct)
    {
        var library = new AudioLibrary();
        if (!library.Installed)
        {
            throw AgentException.Say("no-sounds");
        }

        var categories = library.Items().Where(i => i.Kind == "music").GroupBy(i => i.Category).ToDictionary(g => g.Key, g => g.Count());
        if (args.Category is not null)
        {
            AreaTools.OneOf("category", args.Category, categories.Keys);
        }

        var songs = library.Search(args.Text, "music", args.Category);
        return Task.FromResult(new AgentReply(new { songs = songs.Take(MostSongs).Select(View), total = songs.Count, categories = categories.Select(c => new { category = c.Key, songs = c.Value }) }));
    }

    private static async Task<AgentPlan> PlanSuggestAsync(AgentContext context, SuggestArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        if (args.Film is null == (args.Folders.Count == 0))
        {
            throw AgentException.Say("film-or-folders");
        }

        FilmArea.CheckTheme(args.Theme);
        var library = new AudioLibrary();
        if (!library.Installed)
        {
            throw AgentException.Say("no-sounds");
        }

        var film = args.Film is null ? null : await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var contents = context.Paths.Contents(args.Folders.Select(f => f.Value).Distinct());
        return new AgentPlan(async token =>
        {
            string? folder = null;
            if (film is null)
            {
                FilmArea.Stage(context.Files, contents, Path.Combine(context.Job!.Work, "media"), out folder);
                context.Files.Folder(folder);
            }

            var view = film?.View(args.Section);
            var reply = await context.Engine.CallAsync("music.suggest", new { folder, project = view, filmSeconds = args.DurationSeconds, source = "library" }, AreaTools.Follow(context), token).ConfigureAwait(false);
            var chosen = (await context.Rules.QueryAsync("music.propose", new { reply, items = JsonSerializer.SerializeToElement(library.Items().Where(i => i.Kind == "music"), RpcJson.Options), theme = args.Theme ?? view?.Films[0].Theme }, token).ConfigureAwait(false)).GetProperty("songs").EnumerateArray().Select(s => s.Str("id")!);
            return new AgentReply(new
            {
                songs = chosen.Select(library.Find).Where(s => s is not null).Select(s => View(s!)),
                matched_to_the_photos = reply.GetProperty("available").GetBoolean(),
                note = reply.GetProperty("available").GetBoolean() ? null : reply.Str("reason"),
                others = reply.GetProperty("suggestions").EnumerateArray().Select(s => new { song = s.GetProperty("song").Str("id"), why = s.Str("reason") }),
            });
        }, Binding: film is null ? string.Empty : $"{film.Handle} {film.Revision}");
    }

    private static async Task<AgentReply> EstimateAsync(AgentContext context, EstimateArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var files = context.Paths.Contents(args.Folders.Select(f => f.Value).Distinct()).Files;
        var photos = files.Count(f => MediaProbe.IsPhoto(f.Path));
        var videos = files.Count(f => MediaProbe.IsVideo(f.Path));
        if (photos + videos == 0)
        {
            throw AgentException.Say("no-media");
        }

        var songs = args.Music.Select(m => m.Value).Concat(FilmArea.OwnMusic(args.MuninnMusic).Keys).ToList();
        var infos = songs.Count == 0 ? new List<object>() : (await context.Engine.CallAsync("media.songs", new { files = songs }, null, ct).ConfigureAwait(false)).GetProperty("songs").EnumerateArray()
            .Select(s => (object)new { title = Untrusted.Text(s.Str("title")), seconds = s.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : (double?)null }).ToList();
        var asked = await context.Rules.QueryAsync("film.estimate", new { photos, videos, style = args.Pace.ToString().ToLowerInvariant(), photoSeconds = args.PhotoSeconds, intro = args.Intro, songs = infos }, ct).ConfigureAwait(false);
        var seconds = asked.GetProperty("seconds").GetDouble();
        return new AgentReply(new { photos, videos, about_seconds = Math.Round(seconds), about = FilmViews.Length(seconds), music = asked.Maybe("cut") is { } cut ? new { longer_than_the_film_of_seconds = Math.Round(cut.GetProperty("filmSeconds").GetDouble()), songs_left_out = cut.Lines("leftOut") } : null });
    }

    private static Task<AgentPlan> PlanBlank(AgentContext context, BlankArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        FilmArea.CheckPicture(args.Shape, args.Resolution);
        AppMethods.CheckWritable(args.Out);
        var contents = context.Paths.Contents(args.Folders.Select(f => f.Value).Distinct());
        if (args.Folders.Count > 0 && !contents.Files.Any(FilmArea.IsMedia))
        {
            throw AgentException.Say("no-media");
        }

        return Task.FromResult(new AgentPlan(async token =>
        {
            string? folder = null;
            var real = args.Folders.Count == 0 ? new Dictionary<string, string>() : FilmArea.Stage(context.Files, contents, Path.Combine(context.Job!.Work, "media"), out folder);
            var reply = await context.Engine.CallAsync("project.blank", new { mediaFolder = folder, name = Untrusted.Text(args.Title), songs = args.Music, resolution = args.Resolution, aspect = args.Shape, useAi = args.UseAi }, AreaTools.Follow(context), token).ConfigureAwait(false);
            var film = await context.Films.CreateAsync(ProjectStore.MapPaths(reply.GetProperty("project").As<Project>(), path => real.GetValueOrDefault(path, path)), args.Out, token).ConfigureAwait(false);
            return new AgentReply(new { film = FilmViews.Summary(film), not_usable = reply.GetProperty("skipped").GetArrayLength() is > 0 and var skipped ? skipped : (int?)null });
        }));
    }
}
