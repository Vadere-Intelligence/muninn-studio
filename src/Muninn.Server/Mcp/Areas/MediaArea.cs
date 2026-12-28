using System.ComponentModel;
using Muninn.Core.Media;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What there is in the folders of the person.</summary>
internal static class MediaArea
{
    private const int MostSongs = 200;

    private const int MostFilms = 200;

    /// <summary>Reading the dates of a big library takes minutes the first time: the answer comes before, with what has been read.</summary>
    private static readonly TimeSpan DatesTime = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan SongsTime = TimeSpan.FromSeconds(20);

    /// <summary>What is read of a song is at its start; one that takes this long has something wrong, or its disk has.</summary>
    private static readonly TimeSpan SongTime = TimeSpan.FromSeconds(5);

    public sealed record ListArgs
    {
        [Description("Full paths of folders the person allowed. Their subfolders are looked at too.")]
        [AgentPath(PathRole.InputFolder)]
        public required IReadOnlyList<CheckedPath> Folders { get; init; }
    }

    private sealed record Counted(PathText Folder, int Photos, int Videos, string? From, string? To, bool? DatesIncomplete);

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<ListArgs>("media_list", "Counts the photos and videos of some folders, with their dates, and lists the songs and the films (.muninn) that are there. The films made here are in the output folder. It gives no pictures and no coordinates.", AgentEffect.Reads, ListAsync, tool: true);
    }

    private static async Task<AgentReply> ListAsync(AgentContext context, ListArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var contents = context.Paths.Contents(args.Folders.Select(f => f.Value).Distinct());
        using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
        time.CancelAfter(DatesTime);
        var folders = new List<Counted>();
        foreach (var folder in contents.Files.GroupBy(f => f.Root))
        {
            var media = folder.Where(f => MediaProbe.IsPhoto(f.Path) || MediaProbe.IsVideo(f.Path)).ToList();
            var (from, to, all) = await DatesAsync(media, context.Settings.CacheDir, time.Token, ct).ConfigureAwait(false);
            folders.Add(new Counted(Out.Path(folder.Key)!, media.Count(f => MediaProbe.IsPhoto(f.Path)), media.Count(f => MediaProbe.IsVideo(f.Path)), from, to, all ? null : true));
        }

        var songs = contents.Files.Where(f => MediaCleaner.IsAudioFile(f.Real)).ToList();
        var films = contents.Files.Where(f => Path.GetExtension(f.Path).Equals(".muninn", StringComparison.OrdinalIgnoreCase)).ToList();
        var listed = new List<object>();
        using var songsTime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        songsTime.CancelAfter(SongsTime);
        foreach (var song in songs.Take(MostSongs))
        {
            listed.Add(await SongAsync(song, songsTime.Token, ct).ConfigureAwait(false));
        }

        return new AgentReply(new
        {
            folders = folders.Concat(args.Folders.Select(f => f.Value).Distinct().Where(f => folders.All(c => c.Folder.Value != f)).Select(f => new Counted(Out.Path(f)!, 0, 0, null, null, null))),
            songs = listed,
            films = films.Take(MostFilms).Select(f => Out.Path(f.Path)),
            films_not_listed = films.Count > MostFilms ? films.Count - MostFilms : (int?)null,
            songs_not_listed = songs.Count > MostSongs ? songs.Count - MostSongs : (int?)null,
            links_out_of_the_allowed_folders = contents.Outside > 0 ? contents.Outside : (int?)null,
            unusable_names = contents.Unusable > 0 ? contents.Unusable : (int?)null,
        });
    }

    private static async Task<(string? From, string? To, bool All)> DatesAsync(IReadOnlyList<FoundFile> media, string cacheDir, CancellationToken time, CancellationToken ct)
    {
        var dates = new System.Collections.Concurrent.ConcurrentBag<DateTime>();
        var all = true;
        try
        {
            await Parallel.ForEachAsync(media, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 8), CancellationToken = time }, async (file, token) =>
            {
                try
                {
                    if ((await MediaProbe.ProbeAsync(file.Real, cacheDir, token).ConfigureAwait(false)).CapturedAt is { } taken)
                    {
                        dates.Add(taken.DateTime);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // a damaged file: making the film says so
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            all = false;
        }

        return dates.IsEmpty ? (null, null, all) : (Day(dates.Min()), Day(dates.Max()), all);
    }

    private static string Day(DateTime date)
    {
        return date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<object> SongAsync(FoundFile song, CancellationToken time, CancellationToken ct)
    {
        AudioTags? tags = null;
        // the time for all of them is over: the rest go with their names
        var late = time.IsCancellationRequested;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(time);
        limit.CancelAfter(SongTime);
        try
        {
            tags = late ? null : await MediaProbe.ProbeAudioTagsAsync(song.Real, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // told as unreadable
        }

        return new
        {
            path = Out.Path(song.Path),
            title = tags?.Title ?? Path.GetFileNameWithoutExtension(song.Path),
            artist = tags?.Artist,
            seconds = tags is null ? (double?)null : Math.Round(tags.Duration, 1),
            unreadable = tags is null && !late ? true : (bool?)null,
            not_read = late ? true : (bool?)null,
        };
    }
}
