using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Analysis.Music;
using Muninn.Analysis.Runtime;
using Muninn.Core.Audio;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>
/// The music of a film. After every change of the songs the film is put together again on them, as in the editor, and the answer says how: how long it is, which
/// songs do not sound and what can be done about it.
/// </summary>
internal static class MusicArea
{
    private const string AgainHelp = " The film is put together again: its cuts, the length of its photos and what is placed on it follow the new music. The answer says how it went and what can be done about it.";
    private const string LengthenHelp = "If songs do not fit in the film, make it as long as all of them, in the same step. It cannot be done with a fixed time for the photos.";

    public record ChangeArgs : FilmEditArgs
    {
        [Description(LengthenHelp)]
        public bool LengthenFilm { get; init; }
    }

    public sealed record ReorderArgs : ChangeArgs
    {
        [Description("The present position (from 1) of every song, in the order they are to sound. [2,1] swaps two songs.")]
        public required IReadOnlyList<int> Order { get; init; }
    }

    public sealed record AddArgs : FilmJobArgs
    {
        [Description("Full paths of songs, in the order they are to sound.")]
        [AgentPath(PathRole.Song)]
        public IReadOnlyList<CheckedPath> Files { get; init; } = Array.Empty<CheckedPath>();

        [Description("Songs of Muninn's own music, by their id, after those of 'files'. Their credits are added to the film.")]
        [AgentText]
        public IReadOnlyList<string> MuninnMusic { get; init; } = Array.Empty<string>();

        [Description("In front of the song in this position, from 1. Without it, after the last one.")]
        [Range(1, 1000)]
        public int? Before { get; init; }

        [Description(LengthenHelp)]
        public bool LengthenFilm { get; init; }
    }

    public sealed record RemoveArgs : ChangeArgs
    {
        [Description("The songs, by their position in music.view, from 1. A film cannot be left without songs.")]
        [MinLength(1)]
        public required IReadOnlyList<int> Songs { get; init; }
    }

    public sealed record RepeatArg
    {
        [Description("Second of the file where the part that goes round begins.")]
        [Range(0.0, 36_000.0)]
        public double? Start { get; init; }

        [Description("Second of the file where it ends.")]
        [Range(0.0, 36_000.0)]
        public double? End { get; init; }

        [Description("Stops repeating it.")]
        public bool Off { get; init; }
    }

    public sealed record SetArgs : ChangeArgs
    {
        [Description("The song, by its position in music.view, from 1.")]
        [Range(1, 1000)]
        public required int Song { get; init; }

        [Description("How loud, 0 (not heard) to 1.5. 1 is as it is in its file.")]
        [Range(0.0, 1.5)]
        public double? Volume { get; init; }

        [Description("Seconds it takes to come in, 0 to 8.")]
        [Range(0.0, 8.0)]
        public double? FadeIn { get; init; }

        [Description("Seconds it takes to leave, 0 to 10.")]
        [Range(0.0, 10.0)]
        public double? FadeOut { get; init; }

        [Description("Second of the file where it begins to be heard.")]
        [Range(0.0, 36_000.0)]
        public double? From { get; init; }

        [Description("Seconds it is heard, 5 or more, up to the end of its file. The pictures take this time.")]
        [Range(5.0, 36_000.0)]
        public double? Seconds { get; init; }

        [Description("A part of the song that goes round again, so that it lasts longer. Without start and end, its middle half. Then 'seconds' may be more than the file has.")]
        public RepeatArg? Repeat { get; init; }
    }

    public enum FitHow
    {
        Once,
        Keep,
        StopKeeping,
        WholeSongs,
        RepeatMusic,
        ShortenMusic,
        FadeMusic,
        LeavePhotosOut,
    }

    public enum GivesWay
    {
        Photos,
        Transitions,
        Both,
    }

    public sealed record FitArgs : FilmEditArgs
    {
        [Description("once: the film as long as its music, now. keep: also after every change. stop-keeping: leaves it as it is. whole-songs: songs that were cut play to their end, and the film with them. And when the film cannot be as long as its music: repeat-music plays the songs again until the pictures end, shorten-music cuts it where the photos cannot last longer, leave-photos-out takes out as many as are too many (they stay in scene.left_out), fade-music lets the music end first, softly.")]
        public FitHow? How { get; init; }

        [Description("What gets shorter or longer: photos, transitions or both. Videos never do.")]
        public GivesWay? GivesWay { get; init; }
    }

    public sealed record ListenArgs : LongJobArgs
    {
        [Description("Full paths of songs to listen to.")]
        [AgentPath(PathRole.Song)]
        [MaxLength(50)]
        public IReadOnlyList<CheckedPath> Files { get; init; } = Array.Empty<CheckedPath>();

        [Description("Songs of Muninn's own music, by their id.")]
        [AgentText]
        [MaxLength(50)]
        public IReadOnlyList<string> MuninnMusic { get; init; } = Array.Empty<string>();
    }

    private sealed record RepeatView(double Start, double End);

    private sealed record SongView(int? Position, string Title, string? Artist, string File, string? Library, double Start, double Seconds, double? From, double Volume, double? FadeIn, double? FadeOut, RepeatView? Repeats, bool? FixedLength, bool? AddedToFill);

    private sealed record MusicView(IReadOnlyList<SongView> Songs, double Crossfade, IReadOnlyList<string> Credits);

    private sealed record LeftOutView(string Title, string File, string? LibraryId);

    private sealed record CutView(string Title, double Seconds);

    private sealed record ReportView(int Songs, double FilmSeconds, double MusicSeconds, bool EndTogether, bool KeptFitted, string GivesWay, double? SecondsCut, IReadOnlyList<LeftOutView>? LeftOut, CutView? Cut, double? PastTheMusic, string? Problem, double Shortest, double Longest, int? PhotosToDrop);

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<FilmReadArgs>("music.view", "The songs of a section, in order, with the part of each one that is heard, and how the film and its music go together.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Planned<ListenArgs>("music.listen", "What songs are like before using them: length, beats per minute, mood and energy. The mood is worked out from the sound; the beats need the extra 'beats'.", AgentEffect.Reads, longJob: true, PlanListenAsync);
        yield return AgentAction.Create<ReorderArgs>("music.reorder", "Changes the order of the songs." + AgainHelp, AgentEffect.Edits, (c, a, ct) => ChangeAsync(c, a, "music.reorder", new { a.Order }, ct));
        yield return AgentAction.Planned<AddArgs>("music.add", "Adds songs: files, or Muninn's own music." + AgainHelp, AgentEffect.Edits, longJob: true, PlanAddAsync);
        yield return AgentAction.Create<RemoveArgs>("music.remove", "Takes songs out." + AgainHelp, AgentEffect.Edits, (c, a, ct) => ChangeAsync(c, a, "music.remove", new { a.Songs }, ct));
        yield return AgentAction.Create<SetArgs>("music.set", "Changes one song: its volume and fades, which change nothing else, or the part of it that is heard." + AgainHelp, AgentEffect.Edits, SetAsync);
        yield return AgentAction.Create<FitArgs>("music.fit", "Makes the film as long as its music, once or from now on, or does what there is to do when it cannot be. While it is fitted, lengths fixed with scene.length can change too when scenes or songs are taken out.", AgentEffect.Edits, FitAsync);
    }

    // ---- looking ----

    private static async Task<AgentReply> ViewAsync(AgentContext context, FilmReadArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var view = await PictureSupport.ReadAsync<MusicView>(context, "music.view", film, args.Section, new { }, ct).ConfigureAwait(false);
        var report = ReadViews.To<ReportView>(await context.Films.ReadAsync("music.report", film, args.Section, new { lengths = await LengthsAsync(context, film.Section(args.Section), ct).ConfigureAwait(false) }, ct).ConfigureAwait(false));
        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            songs = view.Songs.Select(s => new { s.Position, s.Title, s.Artist, file = Out.Path(s.File), muninn_music = s.Library, start_seconds = s.Start, s.Seconds, s.From, s.Volume, s.FadeIn, s.FadeOut, repeats = s.Repeats, fixed_length = s.FixedLength, repeated_by_muninn = s.AddedToFill }),
            overlap_seconds = view.Crossfade,
            credits = view.Credits.Count > 0 ? view.Credits : null,
            music = Told(report, false),
        });
    }

    private static Task<AgentPlan> PlanListenAsync(AgentContext context, ListenArgs args, CancellationToken ct)
    {
        if (args.Files.Count + args.MuninnMusic.Count == 0)
        {
            throw AgentException.Say("one-of", ("fields", "files, muninn_music"));
        }

        var own = args.MuninnMusic.Select(Own).ToList();
        Preflight.Require(Preflight.Media());
        return Task.FromResult(new AgentPlan(async work =>
        {
            var features = new SongFeatureService(Path.Combine(context.Settings.CacheDir, "music-features"));
            var library = new AudioLibrary();
            var infos = await SongsAsync(context, args.Files, work).ConfigureAwait(false);
            var all = args.Files.Select((f, i) => (File: f.Value, Title: infos[i].GetProperty("title").GetString()!, Item: (LibraryItem?)null)).Concat(own.Select(i => (File: library.FilePath(i), Title: AudioLibrary.TitleOf(i), Item: (LibraryItem?)i))).ToList();
            var heard = new List<object>();
            foreach (var song in all)
            {
                work.ThrowIfCancellationRequested();
                context.Progress(new JobProgress("listening", heard.Count, all.Count));
                var sound = await Task.Run(() => features.Get(song.File), work).ConfigureAwait(false);
                var profile = song.Item is { } item ? SongMood.ForLibrary(item, sound) : SongMood.ForFile(song.File, song.Title, sound);
                heard.Add(new
                {
                    song.Title,
                    file = song.Item is null ? Out.Path(song.File) : null,
                    muninn_music = song.Item?.Id,
                    seconds = Math.Round(song.Item is null ? infos[heard.Count].GetProperty("duration").GetDouble() : profile.Duration, 1),
                    beats_per_minute = profile.Bpm > 0 ? Math.Round(profile.Bpm) : (double?)null,
                    moods = Moods.Top(profile.Mood, 2).Select(m => Moods.Ids[m]).ToList(),
                    // 0 = still, 1 = as lively as it gets
                    energy = Math.Round(profile.Energy, 2),
                });
            }

            return new AgentReply(new { songs = heard, needs_extras = PictureSupport.Has(ModelFeatures.Beats) ? null : PictureSupport.Extras(ModelFeatures.Beats) });
        }));
    }

    // ---- changing the songs ----

    private static async Task<AgentPlan> PlanAddAsync(AgentContext context, AddArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        if (args.Files.Count + args.MuninnMusic.Count == 0)
        {
            throw AgentException.Say("one-of", ("fields", "files, muninn_music"));
        }

        var own = args.MuninnMusic.Select(Own).Select(i => i.Id).ToList();
        film.Section(args.Section);
        Preflight.Require(Preflight.Media());
        return PictureSupport.Plan(film, async work =>
        {
            var files = await SongsAsync(context, args.Files, work).ConfigureAwait(false);
            var library = new List<JsonElement>();
            foreach (var id in own)
            {
                library.Add((await context.Engine.CallAsync("library.use", new { id }, null, work).ConfigureAwait(false)).GetProperty("song"));
            }

            context.Progress(new JobProgress("editing", 0, 0));
            return await ChangeAsync(context, args.Film, args.Revision, args.Section, "music.add", new { files, library, args.Before }, args.LengthenFilm, work).ConfigureAwait(false);
        });
    }

    private static async Task<AgentReply> SetAsync(AgentContext context, SetArgs args, CancellationToken ct)
    {
        if (args.Volume is null && args.FadeIn is null && args.FadeOut is null && args.From is null && args.Seconds is null && args.Repeat is null)
        {
            throw AgentException.Say("one-of", ("fields", "volume, fade_in, fade_out, from, seconds, repeat"));
        }

        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var file = FilmViews.MusicOf(film.Section(args.Section)).Where(s => !s.Repeat).ElementAtOrDefault(args.Song - 1)?.File;
        var seconds = file is null || !context.Files.Exists(file) ? null : (await LengthsAsync(context, film.Section(args.Section), ct).ConfigureAwait(false)).FirstOrDefault(l => l.File == file)?.Duration;
        return await ChangeAsync(context, args, "music.set", new { args.Song, args.Volume, args.FadeIn, args.FadeOut, args.From, args.Seconds, args.Repeat, fileSeconds = seconds }, ct).ConfigureAwait(false);
    }

    private static async Task<AgentReply> FitAsync(AgentContext context, FitArgs args, CancellationToken ct)
    {
        if (args.How is null && args.GivesWay is null)
        {
            throw AgentException.Say("one-of", ("fields", "how, gives_way"));
        }

        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var lengths = args.How == FitHow.WholeSongs ? await LengthsAsync(context, film.Section(args.Section), ct).ConfigureAwait(false) : null;
        return await ChangeAsync(context, args.Film, args.Revision, args.Section, "music.fit", new { args.How, args.GivesWay, lengths }, false, ct).ConfigureAwait(false);
    }

    private static Task<AgentReply> ChangeAsync(AgentContext context, ChangeArgs args, string rule, object given, CancellationToken ct)
    {
        return ChangeAsync(context, args.Film, args.Revision, args.Section, rule, given, args.LengthenFilm, ct);
    }

    /// <summary>A change of the songs in one step, longer film included, and how the film was put together again.</summary>
    private static async Task<AgentReply> ChangeAsync(AgentContext context, CheckedPath film, long revision, int? section, string rule, object given, bool lengthen, CancellationToken ct)
    {
        ReportView? report = null;
        return await MontageSupport.EditAsync(context, film, revision, async draft =>
        {
            var edit = await draft.RuleAsync(section, rule, given, ct).ConfigureAwait(false);
            JsonElement? asked = edit.Changed ? MusicOf(edit.View) : null;
            if (lengthen && asked is not null)
            {
                await draft.RuleAsync(section, "music.lengthen", new { asked }, ct).ConfigureAwait(false);
            }

            report = ReadViews.To<ReportView>(await draft.ReadAsync(section, "music.report", new { asked, lengths = await LengthsAsync(context, draft.Section(section), ct).ConfigureAwait(false) }, ct).ConfigureAwait(false));
        }, ct, _ => Told(report!, lengthen)).ConfigureAwait(false);
    }

    /// <summary>The songs a rule asked for, before the engine worked out how long each one is heard.</summary>
    private static JsonElement? MusicOf(JsonElement view)
    {
        foreach (var track in view.GetProperty("films")[0].GetProperty("tracks").GetProperty("audio").EnumerateArray())
        {
            if (track.TryGetProperty("kind", out var kind) && kind.GetString() == "music" && track.TryGetProperty("songs", out var songs))
            {
                return songs;
            }
        }

        return null;
    }

    private static object Told(ReportView r, bool lengthened)
    {
        var todo = new List<SentenceText>();
        if (r.LeftOut is { } left)
        {
            todo.Add(MontageSupport.Say(lengthened ? "songs-still-out" : "songs-left-out", ("count", left.Count)));
        }

        if (r.SecondsCut is { } cut)
        {
            todo.Add(MontageSupport.Say("songs-cut", ("seconds", cut)));
        }

        switch (r.Problem)
        {
            case "videosLongerThanMusic":
                todo.Add(MontageSupport.Say("videos-longer"));
                break;
            case "photosBelowMinimum":
                todo.Add(MontageSupport.Say("too-many-photos", ("count", r.PhotosToDrop ?? 1)));
                break;
            case "musicTooLong":
                todo.Add(MontageSupport.Say("music-too-long", ("seconds", r.Longest)));
                break;
            default:
                if (r.PastTheMusic is { } past)
                {
                    todo.Add(MontageSupport.Say("past-the-music", ("seconds", past)));
                }
                else if (!r.EndTogether && r.Songs > 0)
                {
                    todo.Add(MontageSupport.Say("not-together"));
                }

                break;
        }

        return new
        {
            film_seconds = r.FilmSeconds,
            music_seconds = r.MusicSeconds,
            end_together = r.EndTogether,
            kept_fitted = r.KeptFitted,
            gives_way = r.GivesWay,
            songs_left_out = r.LeftOut?.Select(s => new { s.Title, file = Out.Path(s.File), muninn_music = s.LibraryId }),
            last_song_cut_at = r.Cut,
            seconds_of_songs_not_heard = r.SecondsCut,
            what_to_do = todo.Count > 0 ? todo : null,
        };
    }

    // ---- files ----

    private sealed record SongLength(string File, double Duration);

    private static LibraryItem Own(string id)
    {
        var library = new AudioLibrary();
        return !library.Installed ? throw AgentException.Say("no-sounds") : library.Find(id) is { Kind: "music" } song ? song : throw AgentException.Say("unknown-song", ("song", Untrusted.Text(id)));
    }

    /// <summary>How long the file of each song is; the ones that cannot be read are not in it.</summary>
    private static async Task<IReadOnlyList<SongLength>> LengthsAsync(AgentContext context, Film film, CancellationToken ct)
    {
        var files = FilmViews.MusicOf(film).Select(s => s.File).Distinct(StringComparer.Ordinal).ToList();
        if (files.Count == 0)
        {
            return Array.Empty<SongLength>();
        }

        var songs = (await context.Engine.CallAsync("media.songs", new { files }, null, ct).ConfigureAwait(false)).GetProperty("songs");
        // (what the engine does not know is not in its answer)
        return songs.EnumerateArray().Where(s => s.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number).Select(s => new SongLength(s.GetProperty("file").GetString()!, s.GetProperty("duration").GetDouble())).ToList();
    }

    /// <summary>What the files are (title, artist and length), once it is sure that all of them can be used.</summary>
    private static async Task<IReadOnlyList<JsonElement>> SongsAsync(AgentContext context, IReadOnlyList<CheckedPath> files, CancellationToken ct)
    {
        if (files.Count == 0)
        {
            return Array.Empty<JsonElement>();
        }

        var songs = (await context.Engine.CallAsync("media.songs", new { files }, null, ct).ConfigureAwait(false)).GetProperty("songs").EnumerateArray().ToList();
        var wrong = songs.Select(s => s.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null).FirstOrDefault(e => e is not null);
        return wrong is null ? songs : throw new AgentException("unreadable-song", wrong);
    }
}
