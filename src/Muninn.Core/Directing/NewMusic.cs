using Muninn.Core.Beats;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// The person has changed the songs of a finished film (order, one more, one less, a length) and the <see cref="Retimer"/> puts the film together again on the new list:
/// the cuts fall on its beats and the film ends with it. Such a film is <see cref="TimedTo.Arranged"/> from then on, and every re-fit of it, of new songs or of anything
/// else, is worked out from what the project says and never from what the last re-fit made of it: an automatic scene lasts what the style, its kind and its own draw give
/// it (<see cref="SceneSeconds"/>), what the engine had to cut or move a little remembers its own length (<see cref="OwnLength"/>), and what is placed on film time
/// remembers its scene (<see cref="SceneHooks"/>). So the same songs give the same film, whatever happened in between.
/// </summary>
internal static class NewMusic
{
    /// <summary>The shortest the last song plays, seconds: less is not hearing it (the same limit as when the film is made).</summary>
    private const double MinTail = 20.0;

    /// <summary>The opening slide goes this far from its own length to end on a bar, and to a beat when no bar is that near; never under what it takes to read it.</summary>
    private const double BarReach = 1.5;
    private const double BeatReach = 0.75;
    private const double MinSlide = 3.0;

    private static List<Song> SongsOf(Film film)
    {
        return film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music)?.Songs ?? new List<Song>();
    }

    public static TimedTo Timed(IEnumerable<Song> songs, bool arranged, List<TimedScene>? scenes = null)
    {
        return new TimedTo { Songs = songs.Select(TimedSong.Of).ToList(), Arranged = arranged, Scenes = scenes };
    }

    /// <summary>
    /// A film that does not say what it was timed to (just made, or from an older version) is taken to be timed to the songs it has. With a fixed photo time the engine
    /// repeats the list to fill it, and an older version did not mark the repeats: there, a file that comes again is one of them.
    /// </summary>
    public static Film Adopt(Film film)
    {
        if (film.TimedTo is not null)
        {
            return film;
        }

        var songs = SongsOf(film);
        if (film.Timing.FixedPhoto is not null && songs.DistinctBy(s => s.File, StringComparer.Ordinal).Count() < songs.Count)
        {
            var marked = songs.Select((s, i) => !s.Whole && songs.Take(i).Any(o => o.File == s.File) ? s with { Repeat = true } : s).ToList();
            film = film with { Tracks = film.Tracks with { Audio = film.Tracks.Audio.Select(t => ReferenceEquals(t.Songs, songs) ? t with { Songs = marked } : t).ToList() } };
        }

        return film with { TimedTo = Timed(songs, false) };
    }

    /// <summary>Whether the songs are other ones than the film was timed to. A song without a length is always new: the engine leaves none like that.</summary>
    public static bool Changed(Film film)
    {
        var songs = SongsOf(film);
        return songs.Any(s => s.Duration <= 0.01) || (film.TimedTo is { } timed && !timed.Songs.SequenceEqual(songs.Select(TimedSong.Of)));
    }

    /// <summary>
    /// The person's list: without the repeats the engine added. A repeat that was moved before the song it repeats takes that song with it, and one whose song was taken out
    /// stands for it.
    /// </summary>
    public static List<Song> Persons(IReadOnlyList<Song> songs)
    {
        var result = new List<Song>();
        var taken = new HashSet<Song>(ReferenceEqualityComparer.Instance);
        foreach (var song in songs)
        {
            if (!song.Repeat)
            {
                if (taken.Add(song))
                {
                    result.Add(song);
                }
            }
            else if (!result.Any(s => s.File == song.File))
            {
                var original = songs.FirstOrDefault(s => !s.Repeat && s.File == song.File) ?? song with { Repeat = false, Duration = 0, Own = null };
                taken.Add(original);
                result.Add(original);
            }
        }

        return result;
    }

    /// <summary>
    /// The length a song has when nothing cuts it short. In a film that was not <see cref="TimedTo.Arranged"/> yet the last song of its list ended where the pictures did: that was
    /// the engine's cut, and the song has the rest of its file too.
    /// </summary>
    /// <param name="whole">What is left of the file from the start point of the song.</param>
    public static double OwnSeconds(Song song, double whole, Film film)
    {
        if (song.Duration <= 0.01)
        {
            return Director.Round(whole);
        }

        var before = film.TimedTo;
        var cutByTheEngine = before is { Arranged: false, Songs.Count: > 0 } && before.Songs[^1] == TimedSong.Of(song) && !song.Whole && song.Loop is null
            && !film.Timing.FitToMusic && film.Timing.FitStamp is null;
        var own = cutByTheEngine ? Director.Round(Math.Max(whole, song.Duration)) : OwnLength.Of(song.Own, song.Duration, song.Duration);
        // (its start may have been moved since: only a loop plays longer than what is left of the file)
        return song.Loop is null && whole > 0.01 ? Math.Min(own, Director.Round(whole)) : own;
    }

    /// <summary>
    /// Seconds an automatic scene asks for: the pace of the style, what the scene is worth (<see cref="SceneWeight"/>) and a draw of its own in the beats the style holds a photo
    /// for, so they do not all last the same. Only the proportions between scenes count (<see cref="Share"/>).
    /// </summary>
    public static double SceneSeconds(long seed, Clip clip, StyleProfile style)
    {
        var (low, high) = (Math.Max(4, (4 * style.BarsMid.Min) - 2), (4 * style.BarsMid.Max) + 4);
        var beats = low + (2 * Draw(seed ^ 0x5CE7E, clip.Id).NextInt(0, (high - low) / 2));
        return style.PaceSeconds * SceneWeight.Of(clip) * beats * 2 / (low + high);
    }

    /// <summary>
    /// Shares <paramref name="room"/> seconds among the automatic scenes in proportion to what each one asks for, none under its floor and none over
    /// <see cref="MusicFit.MaxPhotoSeconds"/> while there is a way.
    /// </summary>
    public static void Share(List<CutItem> items, IReadOnlyList<double> floors, double room)
    {
        var scenes = Enumerable.Range(0, items.Count).Where(i => items[i].Kind == CutKind.Flexible).ToList();
        double At(int i, double factor) => Math.Clamp(items[i].Desired * factor, floors[i], Math.Max(floors[i], MusicFit.MaxPhotoSeconds));
        room -= items.Where(i => i.Kind != CutKind.Flexible).Sum(i => i.Desired);
        var (low, high) = (0.0, 1000.0);
        for (var k = 0; k < 60; k++)
        {
            var middle = (low + high) / 2;
            if (scenes.Sum(i => At(i, middle)) < room)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        foreach (var i in scenes)
        {
            items[i] = items[i] with { Desired = At(i, high) };
        }
    }

    /// <summary>
    /// Seconds of every song at the automatic pace. Every song is played, all but the last one for their own length. The last one ends on the downbeat nearest to where the
    /// pictures end at the style's pace, unless its length is the person's (<see cref="Song.Whole"/>): then the pictures take its time. Songs that not even the longest photos
    /// (<paramref name="longest"/>) would reach are left out, and the film is made on the others as if they had not been asked for.
    /// </summary>
    /// <param name="own">The own length of every song (<see cref="OwnSeconds"/>): none plays longer.</param>
    /// <param name="crossfadeOf">The crossfade of a list with these lengths: a song that is left out does not count for the others.</param>
    /// <param name="ideal">Length of the pictures at the style's pace.</param>
    /// <param name="slack">A last song that ends this close to the pictures is not cut.</param>
    public static double[] Lengths(IReadOnlyList<Song> list, IReadOnlyList<BeatAnalysis> analyses, IReadOnlyList<double> own, Func<IReadOnlyList<double>, double> crossfadeOf, double ideal, double longest, double slack)
    {
        var count = list.Count;
        double Start() => own.Take(count - 1).Sum() - ((count - 1) * crossfadeOf(own.Take(count).ToArray()));
        while (count > 1 && longest - Start() < Math.Min(MinTail, own[count - 1]))
        {
            count--;
        }

        var used = own.Take(count).ToArray();
        var last = count - 1;
        var start = Start();
        if (!list[last].Whole && start + used[last] - ideal > slack)
        {
            var input = new SongInput(list[last].File, used[last], analyses[last]);
            used[last] = Director.TrimMusic(new List<SongInput> { input }, new List<BeatAnalysis> { analyses[last] }, 0, Math.Max(MinTail, ideal - start)).Used[0];
        }

        if (start + used[last] > longest + 0.5)
        {
            var room = longest - start;
            var bar = analyses[last].EffectiveDownbeats().LastOrDefault(d => d <= room);
            used[last] = room - bar <= 6 ? bar : room;
        }

        return used;
    }

    /// <summary>The end of the opening slide on the bar of the first song (or else the beat) nearest to its own length; that length when none is near.</summary>
    public static double LeadOnBeat(double wanted, BeatAnalysis first)
    {
        if (wanted <= 0)
        {
            return wanted;
        }

        var shortest = Math.Min(wanted, MinSlide) - 0.01;
        var bar = BeatGrid.Nearest(first.EffectiveDownbeats().Where(d => d >= shortest).ToArray(), wanted);
        if (Math.Abs(bar - wanted) <= BarReach)
        {
            return bar;
        }

        var beat = BeatGrid.Nearest(first.Beats.Where(d => d >= shortest).ToArray(), wanted);
        return Math.Abs(beat - wanted) <= BeatReach ? beat : wanted;
    }

    /// <summary>Seconds an automatic transition lasts at a tempo, in the beats the style likes: drawn once and for all for the scene it follows.</summary>
    public static double TransitionSeconds(long seed, string clipId, StyleProfile style, double bpm)
    {
        return Math.Clamp(Draw(seed, clipId).NextDouble(style.TransitionBeats.Min, style.TransitionBeats.Max) * 60.0 / bpm, style.TransitionSeconds.Min, style.TransitionSeconds.Max);
    }

    private static Prng Draw(long seed, string clipId)
    {
        return new Prng(seed ^ clipId.Aggregate(17L, (h, c) => unchecked((h * 31) + c)));
    }

    /// <summary>What a fit is made under (see <see cref="Timing.FitSettings"/>).</summary>
    public static string FitSettings(Timing timing)
    {
        static string Of(TimeSetting setting) => setting.Seconds is { } s ? s.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "auto";
        return $"{(timing.FitToMusic ? "mode" : "once")}|{Of(timing.PhotoSeconds)}|{Of(timing.TransitionSeconds)}";
    }

    /// <summary>
    /// Whether a film that was fitted is fitted to its new songs: a one-off fit whose times nobody changed since. The mode decides by itself while it is on, and once it is
    /// off the next change of songs is at the automatic pace. An older version did not write what it fitted under: then only a fixed photo time says that it is over.
    /// </summary>
    public static bool KeepsFit(Timing timing)
    {
        return timing.FitSettings is { } settings ? settings == FitSettings(timing with { FitToMusic = false }) : timing.FixedPhoto is null;
    }
}
