using Muninn.Core.Beats;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>
/// Re-runs only the timing of an existing project (<c>muninn retime</c>): clips, order, framing and transition names stay,
/// the lengths of photos and transitions follow <see cref="Film.Timing"/>, hand-locked clip lengths and transitions are kept,
/// and the music is rebuilt to the new length when the photo time is fixed.
/// </summary>
public static class Retimer
{
    /// <param name="song">Full length and beat analysis of a song file.</param>
    /// <param name="timing">Replaces the film's timing block when given.</param>
    /// <param name="target">Wanted film length in seconds (rebuilds the music to it).</param>
    public static Project Retime(Project project, Func<string, SongInput> song, Timing? timing = null, double? target = null)
    {
        var films = project.Films.Select(f => RetimeFilm(f, project, song, timing ?? f.Timing, target)).ToList();
        return project with { Films = films };
    }

    private static Film RetimeFilm(Film film, Project project, Func<string, SongInput> songFor, Timing timing, double? target)
    {
        var clips = film.Tracks.Visual;
        var music = film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music && t.Songs.Count > 0);
        if (clips.Count == 0 || music is null)
        {
            return film with { Timing = timing };
        }

        var style = StyleProfile.Get(project.Style);
        var visible = ClipTimes.Visible(film);
        var lead = ClipTimes.Lead(film);
        var oldIntro = film.Intro is { Active: true } ? film.Intro : null;

        // Distinct songs in their first-play order: a repeated playlist from an earlier fixed-time run collapses to its list.
        var files = music.Songs.Select(s => s.File).Distinct(StringComparer.Ordinal).ToList();
        var songs = files.Select(f =>
        {
            var input = songFor(f);
            return (Song: input, Analysis: input.Beats ?? BeatAnalysis.Fallback(f, input.Duration));
        }).ToList();

        var items = new List<CutItem>();
        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            if (clip.DurationLocked)
            {
                items.Add(new CutItem(visible[i], CutKind.Locked));
            }
            else if (clip.Kind == ClipKind.Video)
            {
                items.Add(new CutItem(visible[i], CutKind.Rigid));
            }
            else
            {
                items.Add(new CutItem(timing.FixedPhoto ?? visible[i], CutKind.Flexible));
            }
        }

        List<PlaylistEntry> entries;
        double[] ends;
        double crossfade;
        if (timing.FixedPhoto is { } photoSeconds)
        {
            var plan = FixedTimeline.Plan(items, songs, music.Crossfade > 0.01 ? music.Crossfade : null, style, lead, photoSeconds, target, timing.SnapToBeat);
            entries = plan.Entries;
            ends = plan.Ends;
            crossfade = plan.Crossfade;
        }
        else
        {
            crossfade = music.Crossfade;
            if (target is { } wanted)
            {
                crossfade = Math.Min(music.Crossfade > 0.01 ? music.Crossfade : style.Crossfade, songs.Min(s => s.Song.Duration) * 0.25);
                entries = MusicPlaylist.Build(songs, crossfade, wanted, 2.0);
                if (entries.Count == 1)
                {
                    crossfade = 0;
                }
            }
            else
            {
                // Fit to the music the project already has.
                entries = new List<PlaylistEntry>();
                var start = 0.0;
                for (var k = 0; k < music.Songs.Count; k++)
                {
                    var source = Math.Max(0, files.IndexOf(music.Songs[k].File));
                    var used = music.Songs[k].Duration;
                    var isLast = k == music.Songs.Count - 1;
                    entries.Add(new PlaylistEntry(k, source, songs[source].Song, songs[source].Analysis, start, used, used - (isLast ? 0 : crossfade)));
                    start += used - crossfade;
                }
            }

            var total = MusicPlaylist.Total(entries);
            ends = TimingCutter.Cut(items, lead, total, BeatGrid.FromPlaylist(entries), true, out _);
        }

        var totalDuration = MusicPlaylist.Total(entries);

        // Slots: the visible part of every clip.
        var starts = new double[clips.Count];
        var cursor = lead;
        for (var i = 0; i < clips.Count; i++)
        {
            starts[i] = cursor;
            cursor = ends[i];
        }

        PlaylistEntry EntryAt(double t)
        {
            return MusicPlaylist.At(entries, t);
        }

        // Transitions between the clips.
        var catalog = TransitionCatalog.Default;
        var lengths = new double[Math.Max(0, clips.Count - 1)];
        for (var k = 0; k < clips.Count - 1; k++)
        {
            var current = clips[k].Transition;
            var lenA = ends[k] - starts[k];
            var lenB = ends[k + 1] - starts[k + 1];
            double length;
            if (current is { Locked: true })
            {
                length = current.Duration;
            }
            else if (timing.TransitionSeconds.Seconds is { } seconds)
            {
                length = seconds;
            }
            else
            {
                var a = EntryAt(starts[k]);
                var b = EntryAt(starts[k + 1]);
                if (a.Index != b.Index)
                {
                    length = Math.Max(crossfade * 0.75, style.TransitionSeconds.Min);
                }
                else
                {
                    var beats = (style.TransitionBeats.Min + style.TransitionBeats.Max) / 2;
                    length = Math.Clamp(beats * 60.0 / a.Analysis.Bpm, style.TransitionSeconds.Min, style.TransitionSeconds.Max);
                }
            }

            lengths[k] = Directing.Director.Round(Math.Min(length, 0.5 * Math.Min(lenA, lenB)));
        }

        // Opening slide transition.
        Intro? intro = film.Intro;
        var introLength = 0.0;
        if (oldIntro is not null)
        {
            var current = oldIntro.Transition;
            var wanted = current is { Locked: true } || oldIntro.Locked ? current?.Duration ?? 0 : timing.TransitionSeconds.Seconds ?? current?.Duration ?? 0;
            introLength = Directing.Director.Round(Math.Min(wanted, 0.5 * (ends[0] - starts[0])));
            intro = oldIntro with
            {
                Duration = Directing.Director.Round(lead + (introLength / 2)),
                Transition = current is null ? null : current with { Duration = introLength },
            };
        }

        var newClips = new List<Clip>();
        for (var i = 0; i < clips.Count; i++)
        {
            var before = i > 0 ? lengths[i - 1] / 2 : introLength / 2;
            var after = i < clips.Count - 1 ? lengths[i] / 2 : 0;
            var duration = Directing.Director.Round(ends[i] - starts[i] + before + after);
            Transition? transition = null;
            if (i < clips.Count - 1)
            {
                transition = clips[i].Transition is { } t
                    ? t with { Duration = lengths[i] }
                    : new Transition { Name = catalog.All.First().Name, Duration = lengths[i] };
            }

            newClips.Add(clips[i] with { Duration = duration, Transition = transition });
        }

        // Chapters follow the clip (or the song) they were attached to.
        var chapters = new List<Chapter>();
        var distinct = files.Count;
        var songChapters = distinct > 1 && film.Chapters.Count == distinct;
        for (var c = 0; c < film.Chapters.Count; c++)
        {
            var old = film.Chapters[c];
            double time;
            if (songChapters)
            {
                // A song that no longer plays (the music was trimmed shorter) loses its chapter.
                var entry = entries.FirstOrDefault(e => e.SourceIndex == c);
                if (entry is null)
                {
                    continue;
                }

                time = entry.Start;
            }
            else
            {
                var index = 0;
                var oldStarts = TimelineResolver.ClipStarts(film);
                for (var i = 0; i < oldStarts.Length; i++)
                {
                    if (oldStarts[i] <= old.Time + 0.01)
                    {
                        index = i;
                    }
                }

                time = old.Time <= 0.01 ? 0 : starts[index];
            }

            chapters.Add(old with { Time = Directing.Director.Round(time) });
        }

        var titles = film.Titles;
        if (titles.Count == film.Chapters.Count && chapters.Count == film.Chapters.Count && titles.All(t => t.Kind == TitleKind.ChapterCard))
        {
            titles = titles.Select((t, i) => t with { Start = Directing.Director.Round(Math.Max(chapters[i].Time + 0.8, oldIntro is not null ? lead + 0.8 : 0)) }).ToList();
        }

        titles = titles.Where(t => t.Start < totalDuration - 1).ToList();

        var songsOut = entries.Select(e =>
        {
            var existing = music.Songs.FirstOrDefault(s => s.File == e.Song.File);
            return new Song { File = e.Song.File, In = 0, Duration = Directing.Director.Round(e.Used), Title = existing?.Title ?? e.Song.Title, Artist = existing?.Artist ?? e.Song.Artist, Bpm = e.Analysis.Bpm };
        }).ToList();
        var audio = film.Tracks.Audio.Select(t => ReferenceEquals(t, music) ? t with { Songs = songsOut, Crossfade = Directing.Director.Round(crossfade) } : t).ToList();

        return film with
        {
            Tracks = new FilmTracks { Visual = newClips, Audio = audio },
            Chapters = chapters,
            Titles = titles,
            Intro = intro,
            Timing = timing,
            FadeOut = Math.Min(2.0, totalDuration / 4),
        };
    }
}
