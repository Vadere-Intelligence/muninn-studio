using Muninn.Core.Localization;
using System.Text.Json;
using Muninn.Analysis.Music;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Search;
using Muninn.Core.Audio;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <param name="Folder">The photos of a film to be (the start screen).</param>
/// <param name="Project">...or the film being edited (the editor): its photos, chapters and length.</param>
/// <param name="Songs">The person's own songs to consider next to (or instead of) Muninn's library.</param>
/// <param name="Source"><c>library</c> (default: Muninn's music), <c>own</c> (only <paramref name="Songs"/>) or <c>any</c> (both).</param>
/// <param name="Exclude">Library ids already in the film: left out of the suggestions.</param>
public sealed record MusicSuggestParams(string? Folder = null, Project? Project = null, string Style = "soft", int Count = 5, List<string>? Songs = null, string Source = "library", List<string>? Exclude = null, double? FilmSeconds = null);

/// <summary>Music that fits the photos: mood of the photos and of the songs, and the match between them.</summary>
public sealed partial class AppMethods
{
    private const int MoodSample = 36;

    private void RegisterMusicMatch(RpcDispatcher rpc)
    {
        rpc.Register("music.suggest", MusicSuggest);
    }

    private static readonly SemaphoreSlim MusicGate = new(1, 1);

    private async Task<object?> MusicSuggest(RpcContext ctx)
    {
        var p = ctx.Get<MusicSuggestParams>();
        if (p.Project is null && string.IsNullOrWhiteSpace(p.Folder))
        {
            throw new RpcException(-32602, "music.suggest needs a folder or a project.");
        }

        // one at a time: the first call may analyse a whole library of songs, and two of them would repeat the work
        await MusicGate.WaitAsync(ctx.Cancellation).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => MusicSuggestCore(ctx, p), ctx.Cancellation).ConfigureAwait(false);
        }
        finally
        {
            MusicGate.Release();
        }
    }

    private object MusicSuggestCore(RpcContext ctx, MusicSuggestParams p)
    {
        var (photos, chapterSpans, filmSeconds, style, videos) = p.Project is { } project ? FromProject(project) : FromFolder(p.Folder!, p.Style);
        if (p.FilmSeconds is > 0)
        {
            filmSeconds = p.FilmSeconds.Value;
        }

        var library = new AudioLibrary();
        var wantLibrary = p.Source is "library" or "any" && library.Installed;
        var wantOwn = p.Source is "own" or "any" && p.Songs is { Count: > 0 };
        if (!ClipTextEncoder.Available || !ModelLocator.HasModel("clip_vit_l14_image.onnx"))
        {
            return new { available = false, reason = Loc.T("server.music.noModels"), mood = (object?)null, suggestions = Array.Empty<object>(), playlist = Array.Empty<object>(), chapters = Array.Empty<object>(), filmSeconds };
        }

        using var loader = new PhotoSignalLoader(_aiCache);
        // the same photo can be in the film twice ("duplicate scene"): it counts once
        var sample = PhotoSignalLoader.Sample(photos.Distinct(StringComparer.Ordinal).ToList(), MoodSample);
        var signals = new Dictionary<string, PhotoSignal>(StringComparer.Ordinal);
        foreach (var s in loader.Load(sample, ctx.Cancellation))
        {
            signals[s.Path] = s.Signal;
        }
        using var text = new ClipTextEncoder(new OnnxRuntimeFactory(ComputeMode.Cpu));
        var analyzer = PhotoMoodAnalyzer.Create(text);
        var videoFraction = videos;
        var whole = analyzer.Analyze(signals.Values.ToList(), videoFraction);

        // chapters: the groups of photos the film has (project) or the ones the dates make (folder)
        var chapters = new List<MoodChapter>();
        foreach (var span in chapterSpans)
        {
            var inChapter = span.Photos.Where(signals.ContainsKey).Select(f => signals[f]).ToList();
            var mood = inChapter.Count >= 2 ? analyzer.Analyze(inChapter, videoFraction) : whole;
            chapters.Add(new MoodChapter(span.Start, span.Duration, mood));
        }

        if (chapters.Count == 0)
        {
            chapters.Add(new MoodChapter(0, filmSeconds, whole));
        }

        var profiles = new List<SongProfile>();
        var features = new SongFeatureService(Path.Combine(_cacheDir, "music-features"));
        var factory = new OnnxRuntimeFactory(ComputeMode.Auto);
        var exclude = new HashSet<string>(p.Exclude ?? new List<string>(), StringComparer.Ordinal);
        if (wantLibrary)
        {
            var items = library.Items().Where(i => i.Kind == "music" && !exclude.Contains(i.Id)).ToList();
            var done = 0;
            foreach (var item in items)
            {
                ctx.Cancellation.ThrowIfCancellationRequested();
                AudioFeatures? f = null;
                try
                {
                    f = features.Get(library.FilePath(item), factory);
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException)
                {
                    ServerLog.Write($"music.suggest: no features for {item.Id}", ex.Message);
                }

                profiles.Add(SongMood.ForLibrary(item, f));
                ctx.Notify("progress", new { requestId = ctx.Id, task = "music", stage = "songs", done = ++done, total = items.Count, current = item.Id });
            }
        }

        if (wantOwn)
        {
            foreach (var file in p.Songs!.Where(File.Exists))
            {
                ctx.Cancellation.ThrowIfCancellationRequested();
                try
                {
                    profiles.Add(SongMood.ForFile(file, CleanTitle(file), features.Get(file, factory)));
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException)
                {
                    ServerLog.Write($"music.suggest: cannot read {file}", ex.Message);
                }
            }
        }

        var pace = Pacing.ForStyle(style);
        var suggestions = MusicMatcher.Suggest(whole, pace, filmSeconds, profiles, Math.Clamp(p.Count, 1, 12));
        var playlist = chapters.Count > 1 ? MusicMatcher.Playlist(chapters, pace, filmSeconds, profiles) : SinglePlaylist(suggestions, filmSeconds, whole, pace, profiles);
        var byId = library.Items().ToDictionary(i => i.Id, StringComparer.Ordinal);

        object Describe(SongProfile s) => new
        {
            id = s.Id,
            source = s.Source,
            title = s.Title,
            file = s.File,
            category = s.Category,
            categoryEs = s.Category is not null && byId.TryGetValue(s.Id, out var item) ? item.CategoryEs : null,
            author = s.Source == "library" && byId.TryGetValue(s.Id, out var it) ? it.Author : null,
            duration = Math.Round(s.Duration, 1),
            bpm = Math.Round(s.Bpm, 0),
            moods = Moods.Top(s.Mood, 2).Select(i => Moods.Ids[i]).ToArray(),
        };

        return new
        {
            available = true,
            filmSeconds = Math.Round(filmSeconds, 1),
            mood = DescribeMood(whole),
            chapters = chapters.Select(c => new { start = Math.Round(c.Start, 1), duration = Math.Round(c.Duration, 1), mood = DescribeMood(c.Mood) }).ToList(),
            suggestions = suggestions.Select(s => new { song = Describe(s.Song), score = s.Score, moodMatch = s.MoodMatch, reason = s.Reason }).ToList(),
            playlist = playlist.Select(e => new { song = Describe(e.Song), start = e.Start, duration = e.Duration, reason = e.Reason }).ToList(),
        };
    }

    /// <summary>A film that fits one mood: its best suggestions, in order, until the film is covered.</summary>
    private static List<PlaylistEntry> SinglePlaylist(List<Suggestion> suggestions, double filmSeconds, MoodProfile whole, double pace, IReadOnlyList<SongProfile> profiles)
    {
        var plan = new List<PlaylistEntry>();
        var covered = 0.0;
        var ranked = suggestions.Count >= profiles.Count ? suggestions : MusicMatcher.Suggest(whole, pace, filmSeconds, profiles, profiles.Count);
        foreach (var s in ranked)
        {
            if (covered >= filmSeconds - 8)
            {
                break;
            }

            var length = Math.Min(s.Song.Duration, filmSeconds - covered);
            plan.Add(new PlaylistEntry(s.Song, Math.Round(covered, 2), Math.Round(length, 2), s.Reason, s.Score));
            covered += s.Song.Duration;
        }

        return plan;
    }

    private static object DescribeMood(MoodProfile mood)
    {
        return new
        {
            top = Moods.Top(mood.Vector, 3).Select(i => new { id = Moods.Ids[i], labelEs = Moods.AdjectiveEs[i], weight = Math.Round(mood.Vector[i], 3) }).ToList(),
            energy = Math.Round(mood.Energy, 3),
            year = mood.MedianYear,
            phrase = mood.Phrase is null ? null : Muninn.Analysis.Music.Reasons.PhraseText(mood.Phrase),
            photos = mood.Photos,
        };
    }

    private sealed record ChapterSpan(double Start, double Duration, List<string> Photos);

    private static (List<string> Photos, List<ChapterSpan> Chapters, double Seconds, string Style, double VideoFraction) FromProject(Project project)
    {
        var film = FirstFilm(project);
        var photos = new List<string>();
        var starts = new List<(double Start, double Duration, Clip Clip)>();
        var t = 0.0;
        foreach (var clip in film.Tracks.Visual)
        {
            starts.Add((t, clip.Duration, clip));
            if (clip.Kind == ClipKind.Photo && File.Exists(clip.Source))
            {
                photos.Add(clip.Source);
            }

            t += clip.Duration;
        }

        var spans = new List<ChapterSpan>();
        var chapters = film.Chapters.OrderBy(c => c.Time).ToList();
        for (var i = 0; i < chapters.Count; i++)
        {
            var from = chapters[i].Time;
            var to = i + 1 < chapters.Count ? chapters[i + 1].Time : t;
            var inside = starts.Where(s => s.Clip.Kind == ClipKind.Photo && s.Start >= from - 0.01 && s.Start < to).Select(s => s.Clip.Source).ToList();
            if (to > from)
            {
                spans.Add(new ChapterSpan(from, to - from, inside));
            }
        }

        var videos = film.Tracks.Visual.Count == 0 ? 0 : film.Tracks.Visual.Count(c => c.Kind == ClipKind.Video) / (double)film.Tracks.Visual.Count;
        var stills = film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo).ToList();
        var average = stills.Count == 0 ? 5.5 : stills.Average(c => c.Duration);
        return (photos, spans, t, average < 3.5 ? "energetic" : average < 5 ? "travel" : "soft", videos);
    }

    private static (List<string> Photos, List<ChapterSpan> Chapters, double Seconds, string Style, double VideoFraction) FromFolder(string folder, string style)
    {
        if (!Directory.Exists(folder))
        {
            throw new RpcException(-32602, $"The folder does not exist: {folder}");
        }

        var media = MediaProbe.FindMedia(folder).ToList();
        var photos = media.Where(MediaProbe.IsPhoto).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var videoCount = media.Count(MediaProbe.IsVideo);
        var perPhoto = style switch { "energetic" => 3.0, "travel" => 4.5, _ => 5.5 };
        var seconds = 4.5 + videoCount * 6 + photos.Count * perPhoto;
        return (photos, ChaptersByDate(photos, seconds), seconds, style, media.Count == 0 ? 0 : videoCount / (double)media.Count);
    }

    /// <summary>Photos far apart in time (more than 5 hours, at most 8 chapters) start a new chapter; without capture dates the folder is one chapter.</summary>
    private static List<ChapterSpan> ChaptersByDate(List<string> photos, double seconds)
    {
        var dated = new List<(string File, DateTimeOffset Time)>();
        foreach (var f in photos)
        {
            try
            {
                var meta = Muninn.Analysis.Pipeline.MediaMetadata.ReadPhoto(f);
                if (meta.TakenAt is { } taken && meta.TakenAtSource != Muninn.Analysis.Pipeline.TakenAtSources.Mtime)
                {
                    dated.Add((f, taken));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // no date for this one
            }
        }

        if (dated.Count < photos.Count / 2 || dated.Count == 0)
        {
            return new List<ChapterSpan>();
        }

        dated = dated.OrderBy(d => d.Time).ToList();
        var groups = new List<List<string>> { new() { dated[0].File } };
        for (var i = 1; i < dated.Count; i++)
        {
            if ((dated[i].Time - dated[i - 1].Time).TotalHours > 5)
            {
                groups.Add(new List<string>());
            }

            groups[^1].Add(dated[i].File);
        }

        // too many chapters is noise: fold the smallest into their neighbour
        while (groups.Count > 8)
        {
            var smallest = Enumerable.Range(0, groups.Count).OrderBy(i => groups[i].Count).First();
            var into = smallest == 0 ? 1 : smallest - 1;
            groups[into].AddRange(groups[smallest]);
            groups.RemoveAt(smallest);
        }

        var total = groups.Sum(g => g.Count);
        var spans = new List<ChapterSpan>();
        var start = 0.0;
        foreach (var g in groups)
        {
            var length = seconds * g.Count / total;
            spans.Add(new ChapterSpan(start, length, g));
            start += length;
        }

        return spans;
    }
}
