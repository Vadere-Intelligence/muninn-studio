using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp;

/// <summary>What the agent sees of a film: names, times and numbers, never the project itself. <see cref="AgentAnswer"/> cleans the texts.</summary>
internal static class FilmViews
{
    /// <summary>More than these are not named one by one.</summary>
    private const int MostTold = 30;

    public static object Summary(OpenFilm film)
    {
        return new
        {
            film = film.Handle,
            path = Out.Path(film.Path),
            title = film.Project.Name,
            film.Revision,
            unsaved_changes = film.Unsaved,
            changed_on_disk = film.ChangedOutside ? true : (bool?)null,
            open_in_muninn = AppMethods.IsProjectLocked(film.Path) ? true : (bool?)null,
            undo_steps = film.UndoSteps,
            redo_steps = film.RedoSteps,
            duration_seconds = Math.Round(film.Project.Films.Sum(f => Seconds(film.Project, f)), 1),
            sections = film.Project.Films.Select((f, i) => new
            {
                section = i + 1,
                title = f.Name,
                duration_seconds = Math.Round(Seconds(film.Project, f), 1),
                theme = f.Theme,
                scenes = f.Tracks.Visual.Count,
                photos = f.Tracks.Visual.Count(c => c.Kind == ClipKind.Photo),
                videos = f.Tracks.Visual.Count(c => c.Kind == ClipKind.Video),
                left_out = f.Excluded.Count,
                // the titles of the chapters are the names of the places
                chapters = f.Chapters.Select(c => Out.Place(c.Title)).ToList(),
                songs = Songs(f),
            }).ToList(),
        };
    }

    /// <summary>
    /// What an edit brought with it: a film that follows its music is put together again, so that songs, texts, layers or sounds may go or change their place without
    /// having been named. The agent asked for one thing and has to know about the others. Null when there is nothing to tell.
    /// </summary>
    public static object? Also(EditedFilm edit)
    {
        var (was, now) = (edit.Was.Project, edit.Film.Project);
        var before = was.Films.Sum(f => Seconds(was, f));
        var longer = Math.Abs(before - now.Films.Sum(f => Seconds(now, f))) >= 0.1;
        var songs = SongsLost(was, now);
        var texts = Lost(was, now, f => f.TextItems.Where(t => IsOn(f, t.Anchor, t.ClipId)).Select(t => (t.Id, t.Id, t.Start)));
        var layers = Lost(was, now, f => f.Overlays.Where(o => IsOn(f, o.Anchor, o.ClipId)).Select(o => (o.Id, o.Id, o.Start)));
        var sounds = Lost(was, now, f => f.Tracks.Audio.SelectMany(t => t.Clips).Select(c => (c.Id, c.Id, c.Start)));
        var gone = songs is not null || (texts.Gone ?? layers.Gone ?? sounds.Gone) is not null;
        var moved = texts.Moved ?? layers.Moved ?? sounds.Moved;
        return !longer && !gone && moved is null ? null : new
        {
            seconds_before = longer ? Math.Round(before, 1) : (double?)null,
            no_longer_there = !gone ? null : new { songs, texts = texts.Gone, layers = layers.Gone, sounds = sounds.Gone },
            moved = moved is null ? null : new { texts = texts.Moved, layers = layers.Moved, sounds = sounds.Moved },
        };
    }

    /// <summary>What hangs from a scene goes with it: its text or layer stays in the project, and nobody sees it.</summary>
    private static bool IsOn(Film film, TextAnchor anchor, string? scene)
    {
        return anchor != TextAnchor.Clip || scene is null || film.Tracks.Visual.Any(c => c.Id == scene);
    }

    /// <summary>One that would begin after the end of the film is taken out by the engine. They are told so that they can be put in again.</summary>
    private static IReadOnlyList<object>? SongsLost(Project was, Project now)
    {
        static IEnumerable<Song> Of(Project project) => project.Films.SelectMany(MusicOf).Where(s => !s.Repeat);
        // the same song may be there twice, and only one of them go
        var there = Of(now).GroupBy(s => s.File, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var gone = Of(was).Where(s => !there.TryGetValue(s.File, out var left) || (there[s.File] = left - 1) < 0)
            .Select(s => (object)new { title = s.Title ?? Path.GetFileNameWithoutExtension(s.File), file = Out.Path(s.File), muninn_music = s.LibraryId }).Take(MostTold).ToList();
        return gone.Count > 0 ? gone : null;
    }

    /// <summary>The things of a section (its ids are of their section) that the edit left out of the film, and those that begin at another time.</summary>
    private static (IReadOnlyList<string>? Gone, IReadOnlyList<string>? Moved) Lost(Project was, Project now, Func<Film, IEnumerable<(string Id, string Name, double Start)>> of)
    {
        var kept = now.Films.SelectMany(of).ToLookup(x => x.Id, x => x.Start);
        var gone = was.Films.SelectMany(of).Where(x => !kept.Contains(x.Id)).Select(x => x.Name).Distinct().Take(MostTold).ToList();
        var moved = was.Films.SelectMany(f => of(f).Select(x => (Of: f.Id, x.Id, x.Name, x.Start)))
            .Where(x => now.Films.FirstOrDefault(f => f.Id == x.Of) is { } same && of(same).Any(y => y.Id == x.Id && Math.Abs(y.Start - x.Start) >= 0.1)).Select(x => x.Name).Distinct().Take(MostTold).ToList();
        return (gone.Count > 0 ? gone : null, moved.Count > 0 ? moved : null);
    }

    public static IReadOnlyList<object> Songs(Film film)
    {
        var position = 0;
        return MusicOf(film).Select(s => (object)new
        {
            // what Muninn repeats to fill the film is not one of its songs: it has no place in the list
            position = s.Repeat ? (int?)null : ++position,
            repeated_by_muninn = s.Repeat ? true : (bool?)null,
            title = s.Title ?? Path.GetFileNameWithoutExtension(s.File),
            s.Artist,
            file = Path.GetFileName(s.File),
            seconds = Math.Round(s.Duration, 1),
        }).ToList();
    }

    public static IReadOnlyList<Song> MusicOf(Film film)
    {
        return film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music)?.Songs ?? new List<Song>();
    }

    public static double Seconds(Project project, Film film)
    {
        return film.Tracks.Visual.Count == 0 ? 0 : PreviewBuilder.SourcePlan(film, project.Output).Duration;
    }

    /// <summary>9:58, 1:02:03.</summary>
    public static string Length(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Round(seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }
}

internal static class JobViews
{
    public static object Of(JobFolder job, JobState state)
    {
        var progress = state.IsOver ? null : state.Progress;
        double? fraction = progress is { Total: > 0 } p ? Math.Clamp((double)p.Done / p.Total, 0, 1) : null;
        var inStage = state.StageStarted is { } since ? (DateTimeOffset.UtcNow - since).TotalSeconds : 0;
        return new
        {
            job_id = job.Id,
            action = job.Request?.Action,
            status = state.Status,
            cancelling = !state.IsOver && job.CancelAsked ? true : (bool?)null,
            progress?.Stage,
            stage_percent = fraction is { } f ? (int)(f * 100) : (int?)null,
            stage_seconds_left = fraction is > 0.03 and < 1 ? (int)(inStage * (1 - fraction) / fraction) : (int?)null,
            film = progress?.Films > 1 ? $"{progress.Film}/{progress.Films}" : null,
            seconds = state.Started is { } started ? (int)((state.Finished ?? DateTimeOffset.UtcNow) - started).TotalSeconds : (int?)null,
            error = state.Error is { } error ? new { error.Code, message = Out.Say(error.Message) } : null,
            result = state.Answer,
        };
    }
}
