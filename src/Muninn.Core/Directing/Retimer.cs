using Muninn.Core.Beats;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using Muninn.Core.Localization;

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
    /// <param name="fitNow">Fit the film to its music once (<see cref="MusicFit"/>) even when <see cref="Timing.FitToMusic"/> is off. A <paramref name="target"/> wins over the fit.</param>
    /// <param name="videoLength">Length in seconds of a video file (0 or unknown = no limit). A video never shows more than the footage it has left after its in point: the transitions next to it are shortened to fit.</param>
    /// <param name="newMusic">The person has just changed the songs of the first film, the one that is edited (see <see cref="NewMusic"/>): none is left out, a film fitted to its music is fitted to the new one, and the automatic transitions, the opening slide and what hangs on film time follow it. The other films get the usual re-fit.</param>
    public static Project Retime(Project project, Func<string, SongInput> song, Timing? timing = null, double? target = null, bool fitNow = false, Func<string, double>? videoLength = null, bool newMusic = false)
    {
        // Zero, negative or not a number is no wanted length; a very short one gives every scene at least a second.
        if (target is { } asked)
        {
            var scenes = project.Films.Count == 0 ? 0 : project.Films.Max(f => f.Tracks.Visual.Count);
            target = double.IsFinite(asked) && asked > 0 ? Math.Max(Math.Max(Directing.Director.MinTarget, scenes * 2 * TimingCutter.MinSlot), asked) : null;
        }

        var films = project.Films.Select((f, i) => RetimeFilm(f, project, song, timing ?? f.Timing, target, fitNow, videoLength, newMusic && i == 0)).ToList();
        return project with { Films = films };
    }

    /// <summary>The beat grid of a song that starts <paramref name="start"/> seconds into its file (a trimmed start): beat times count from where the song is heard.</summary>
    internal static BeatAnalysis ShiftBeats(BeatAnalysis analysis, double start)
    {
        if (start <= 0.001)
        {
            return analysis;
        }

        return analysis with
        {
            Beats = analysis.Beats.Select(b => Math.Round(b - start, 4)).Where(b => b >= 0).ToArray(),
            Downbeats = analysis.Downbeats.Select(b => Math.Round(b - start, 4)).Where(b => b >= 0).ToArray(),
            Energy = analysis.Energy.Select(e => e with { T = e.T - start }).Where(e => e.T >= 0).ToList(),
            Duration = Math.Max(0, analysis.Duration - start),
        };
    }

    /// <summary>The sections of a song that starts <paramref name="start"/> seconds into its file, counted from where it is heard (the ones that end before are left out).</summary>
    internal static SongStructure? ShiftStructure(SongStructure? structure, double start)
    {
        if (structure is null || start <= 0.001)
        {
            return structure;
        }

        var sections = structure.Sections
            .Where(s => s.End > start + 0.01)
            .Select(s => s with { Start = Math.Round(Math.Max(0, s.Start - start), 4), End = Math.Round(s.End - start, 4) })
            .ToList();
        return structure with { Duration = Math.Max(0, structure.Duration - start), Sections = sections };
    }

    /// <summary>
    /// What a fit depends on, as a short text: the timing settings (not the scope, which only says how the next fit is made), the playlist (files, start points, lengths, crossfade),
    /// the lead, the scenes in order, and the lengths nothing but a person or a video edit sets (a hand-set scene, a hard cut, a video, a motion photo that keeps its clip).
    /// The lengths the fit itself decides (the photos and the transitions it scales) are left out, so the fit's own result matches. Stored in <see cref="Timing.FitStamp"/>.
    /// </summary>
    internal static string FitSignature(Film film, Timing timing)
    {
        var clips = film.Tracks.Visual;
        var visible = ClipTimes.Visible(film);
        var music = film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music && t.Songs.Count > 0);
        var text = new System.Text.StringBuilder();
        string N(double v) => Math.Round(v, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        text.Append("t:").Append(timing.PhotoSeconds.Seconds is { } ps ? N(ps) : "auto").Append('|').Append(timing.TransitionSeconds.Seconds is { } ts ? N(ts) : "auto").Append('|').Append(timing.SnapToBeat ? '1' : '0');
        text.Append(";l:").Append(N(ClipTimes.Lead(film)));
        if (music is not null)
        {
            text.Append(";m:").Append(N(music.Songs.Count > 1 ? music.Crossfade : 0));
            foreach (var song in music.Songs)
            {
                text.Append('|').Append(song.File).Append('@').Append(N(song.In)).Append('+').Append(N(song.Duration));
            }
        }

        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            text.Append(";c:").Append(clip.Id).Append(',').Append((int)clip.Kind);
            if (clip.DurationLocked || !MusicFit.IsScalable(film, clip))
            {
                text.Append(',').Append(clip.DurationLocked ? 'L' : 'F').Append(N(visible[i]));
            }

            if (clip.Transition is { } transition && transition.Duration <= 0.001)
            {
                text.Append(",t").Append(N(transition.Duration));
            }
        }

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())))[..24];
    }

    /// <summary>
    /// The crossfade between songs as the director sets it when it makes the film: the track's own (the style's when the track has none, as after adding songs
    /// to a film made with a single one), at most a quarter of the shortest song so a short song is not mostly fades; none with a single song.
    /// </summary>
    internal static double SongCrossfade(IReadOnlyList<double> lengths, double stored, StyleProfile style)
    {
        if (lengths.Count < 2)
        {
            return 0;
        }

        var wanted = stored > 0.01 ? stored : style.Crossfade;
        return Math.Max(0, Math.Min(wanted, lengths.Min() * 0.25));
    }

    private static Film RetimeFilm(Film film, Project project, Func<string, SongInput> songFor, Timing timing, double? target, bool fitNow, Func<string, double>? videoLength, bool newMusic = false)
    {
        var clips = film.Tracks.Visual;
        var music = film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music && t.Songs.Count > 0);
        if (clips.Count == 0)
        {
            return film with { Timing = timing };
        }

        if (newMusic)
        {
            film = film with { MusicReference = NewMusic.Remember(film) };
        }

        if (music is null)
        {
            return RetimeSilent(film, project, songFor, timing, target, videoLength, newMusic);
        }

        if (newMusic && !music.Arranged)
        {
            var arranged = music with { Arranged = true };
            film = film with { Tracks = film.Tracks with { Audio = film.Tracks.Audio.Select(t => ReferenceEquals(t, music) ? arranged : t).ToList() } };
            music = arranged;
        }

        var style = FilmThemes.For(project);
        var visible = ClipTimes.Visible(film);
        var lead = ClipTimes.Lead(film);
        var oldIntro = film.Intro is { Active: true } ? film.Intro : null;

        // The songs the film is made of. A playlist the engine built for a fixed photo time or a wanted length collapses to its list: the distinct songs in their first-play
        // order, or, when the person has arranged the songs, every one of theirs (the same file can be there twice) without the repeats the engine added.
        // At the automatic pace and in a fit the playlist is played as it is. Every song counts with its own start point, volume and length.
        // A song whose start was trimmed (Song.In) is heard from there: its length, beats and sections count from that point, so every cut lands on a beat that is heard
        // and the playlist never asks for more of the file than there is.
        var rebuilt = timing.FixedPhoto is not null || target is not null;
        List<Song> BaseSongs()
        {
            var persons = music.Arranged ? music.Songs.Where(s => !s.Repeat).ToList() : new List<Song>();
            return persons.Count > 0 ? persons
                : rebuilt || music.Arranged ? music.Songs.DistinctBy(s => s.File, StringComparer.Ordinal).ToList()
                : music.Songs;
        }

        (SongInput Song, BeatAnalysis Analysis) Heard(Song song)
        {
            var input = songFor(song.File);
            var analysis = BeatAnalysis.Usable(input.Beats, song.File, input.Duration);
            if (song.In <= 0.001)
            {
                return (input, analysis);
            }

            var shifted = ShiftBeats(analysis, song.In);
            return (input with { Duration = Math.Max(0, input.Duration - song.In), Beats = shifted, Structure = ShiftStructure(input.Structure, song.In) }, shifted);
        }

        // A film that was fitted and has not been changed in a way that matters since (its stamp still matches) stays fitted, mode on or not: an edit that does not touch
        // the timing (a look, a title, a transition name) must not cut the film again at the automatic pace or trim the playlist. What invalidates it is listed at FitSignature:
        // changing the photo or transition time settings, the playlist, adding, removing or reordering scenes, a hand-set length, a video's length (speed, trim).
        // Other songs are not a reason to lose a one-off fit the person asked for: the film is fitted to the new ones, unless the times were changed since.
        var stillFitted = timing.FitStamp is not null && (newMusic ? NewMusic.KeepsFit(timing) : string.Equals(timing.FitStamp, FitSignature(film, timing), StringComparison.Ordinal));
        var fit = (timing.FitToMusic || fitNow || stillFitted) && target is null;
        var played = fit ? music.Songs : BaseSongs();
        var songs = played.Select(Heard).ToList();
        if (newMusic && !fit && played[0].File != SilentStandIn && (timing.FixedPhoto is null || timing.SnapToBeat))
        {
            lead = NewMusic.LeadOnBeat(film.MusicReference!.Lead, songs[0].Analysis);
        }
        else if (newMusic && !fit)
        {
            lead = film.MusicReference!.Lead;
        }

        // (once the songs have changed, any other edit asks for the same seconds, so it leaves the cuts where they are)
        var asked = film.MusicReference is { } reference ? clips.Select((c, i) => reference.Scenes.GetValueOrDefault(c.Id, visible[i])).ToArray() : visible;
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
            else if (MotionScenes.IsRigid(film, clip))
            {
                // a motion photo that is only its clip keeps its length like a video, and is never shorter than the clip
                items.Add(new CutItem(Math.Max(visible[i], MotionScenes.MinVisible(film, clip)), CutKind.Rigid));
            }
            else
            {
                items.Add(new CutItem(Math.Max(timing.FixedPhoto is { } fixedSeconds ? fixedSeconds * (clip.Pair is null ? 1.0 : PairLayout.TimeFactor) : asked[i], MotionScenes.MinVisible(film, clip)), CutKind.Flexible));
            }
        }

        var musicTrimmed = false;
        List<PlaylistEntry> entries;
        double[] ends;
        double crossfade;
        FitState? fitted = null;
        if (fit)
        {
            // Fit to the music: the playlist is exactly as the person left it (nothing is trimmed or added) and the pictures follow it.
            crossfade = SongCrossfade(played.Select((s, k) => s.Duration > 0.01 ? s.Duration : songs[k].Song.Duration).ToList(), music.Crossfade, style);
            entries = new List<PlaylistEntry>();
            var at = 0.0;
            for (var k = 0; k < played.Count; k++)
            {
                var input = songs[k].Song;
                var used = played[k].Duration > 0.01 ? played[k].Duration : input.Duration;
                var last = k == played.Count - 1;
                entries.Add(new PlaylistEntry(k, k, input, songs[k].Analysis, at, used, used - (last ? 0 : crossfade)));
                at += used - crossfade;
            }

            fitted = FitFilm(film, clips, visible, lead, style, timing, MusicPlaylist.Total(entries));
            ends = fitted.Ends;
        }
        else if (timing.FixedPhoto is { } photoSeconds)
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
                // Automatic pace, as when the film was created: when the music the film has is longer than the pictures need at the style's pace,
                // whole trailing songs go first and the last one is trimmed on a downbeat (instead of stretching every photo). Music is never added back.
                var inputs = played.Select((s, k) => songs[k].Song with { Duration = s.Duration }).ToList();
                var analyses = songs.Select(s => s.Analysis).ToList();
                if (played.Count < music.Songs.Count && !played[^1].Whole)
                {
                    // the repeats that go now were cut in its place: the last song may play to its end again
                    played = played.SkipLast(1).Append(played[^1] with { Duration = songs[^1].Song.Duration }).ToList();
                }

                var used = played.Select(s => s.Duration).ToArray();
                crossfade = SongCrossfade(used, music.Crossfade, style);
                // The pictures at the style's pace, scene by scene as the director counts them (a diptych is worth PairLayout.TimeFactor photos, a panorama its factor).
                var flexibleWeight = Enumerable.Range(0, clips.Count).Where(i => items[i].Kind == CutKind.Flexible).Sum(i => SceneWeight.Of(clips[i]));
                var ideal = lead + items.Where(i => i.Kind != CutKind.Flexible).Sum(i => i.Desired) + (flexibleWeight * style.PaceSeconds);
                var musicTotal = used.Sum() - ((inputs.Count - 1) * crossfade);
                var slack = Math.Max(8.0, 3 * style.PaceSeconds);
                if (music.Arranged)
                {
                    var longest = lead + items.Where(i => i.Kind != CutKind.Flexible).Sum(i => i.Desired) + (flexibleWeight * MusicFit.MaxPhotoSeconds);
                    (used, musicTrimmed) = NewMusic.Lengths(played, analyses, songs.Select(s => s.Song.Duration).ToList(), crossfade, ideal, longest, slack);
                    crossfade = SongCrossfade(used, crossfade, style);
                }
                else if (ideal - musicTotal > slack)
                {
                    // The pictures need clearly more music than the film has (scenes were added back, a diptych was split): the last song plays further again,
                    // up to the whole of it, and ends on the downbeat nearest to where the pictures end. The same margin as the trim keeps a re-fit stable.
                    var last = inputs.Count - 1;
                    var whole = songs[last].Song.Duration;
                    if (whole > used[last] + 0.01)
                    {
                        var longer = inputs.Select((input, k) => k == last ? input with { Duration = whole } : input).ToList();
                        var grown = Directing.Director.TrimMusic(longer, analyses, crossfade, ideal);
                        if (grown.Songs.Count == inputs.Count && grown.Used[^1] > used[last] + 0.01)
                        {
                            used[last] = grown.Used[^1];
                        }
                    }
                }
                else if (musicTotal - ideal > slack)
                {
                    var trimmed = Directing.Director.TrimMusic(inputs, analyses, crossfade, ideal);
                    if (trimmed.Songs.Count < inputs.Count || trimmed.Used[^1] < inputs[trimmed.Songs.Count - 1].Duration - 0.01)
                    {
                        used = trimmed.Used;
                        crossfade = used.Length > 1 ? crossfade : 0;
                        musicTrimmed = true;
                    }
                }

                entries = new List<PlaylistEntry>();
                var start = 0.0;
                for (var k = 0; k < used.Length; k++)
                {
                    var isLast = k == used.Length - 1;
                    entries.Add(new PlaylistEntry(k, k, songs[k].Song, songs[k].Analysis, start, used[k], used[k] - (isLast ? 0 : crossfade)));
                    start += used[k] - crossfade;
                }
            }

            var total = MusicPlaylist.Total(entries);
            if (target is null)
            {
                RelaxStretched(items, clips, style, total - lead);
            }

            ends = TimingCutter.Cut(items, lead, total, BeatGrid.FromPlaylist(entries), true, out _);
            if (film.FollowSongStructure)
            {
                var weights = clips.Select(SceneWeight.Of).ToList();
                ends = SongStructureTiming.Shape(items, weights, lead, total, entries, true, ChapterStarts(film)) ?? ends;
            }

            EnforceMotionMinimums(film, clips, lead, ends);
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
            if (fitted?.Transitions is { } scaled)
            {
                length = scaled[k];
            }
            else if (current is { Locked: true })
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
                else if (newMusic)
                {
                    // the tempo under this cut may be another one: the transition lasts the beats the style likes, of the song that plays now
                    length = Math.Clamp(NewMusic.TransitionBeats(project.Seed, clips[k].Id, style) * 60.0 / a.Analysis.Bpm, style.TransitionSeconds.Min, style.TransitionSeconds.Max);
                }
                else if (current is not null && current.Duration >= style.TransitionSeconds.Min - 0.001 && current.Duration <= style.TransitionSeconds.Max + 0.001)
                {
                    // An automatic transition that is still one the style would draw keeps its own length: a re-fit does not flatten them all to one value.
                    length = current.Duration;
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
        }

        if (videoLength is not null)
        {
            CapToFootage(clips, starts, ends, lengths, ref introLength, videoLength);
        }

        if (oldIntro is not null)
        {
            var current = oldIntro.Transition;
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
                var weight = fitted?.TransitionWeights[i];
                transition = clips[i].Transition is { } t
                    ? t with { Duration = lengths[i], FitWeight = weight }
                    : new Transition { Name = catalog.All.First().Name, Duration = lengths[i], FitWeight = weight };
            }

            newClips.Add(clips[i] with { Duration = duration, Transition = transition, FitWeight = fitted is not null && MusicFit.IsScalable(film, clips[i]) ? fitted.ClipWeights[i] : null });
        }

        // Chapters: one per song (several songs) take their title from the pictures that now play during the song, so reordering,
        // adding or removing songs never leaves a title on the wrong part of the film; the others follow the clip they were attached to.
        var oldStarts = TimelineResolver.ClipStarts(film);
        var files = played.Select(s => s.File).Distinct(StringComparer.Ordinal).ToList();
        var plays = entries.Select(e => e with { SourceIndex = files.IndexOf(played[e.SourceIndex].File) }).ToList();
        var perSong = film.Chapters.Count > 0 && (film.Chapters.Any(c => c.Song is not null) || (files.Count > 1 && film.Chapters.Count == files.Count));
        var chapters = perSong ? SongChapters(film, files, plays, clips, starts, oldStarts) : FollowClips(film, starts, oldStarts);

        var titles = film.Titles;
        var cardsFollowChapters = titles.Count > 0 && titles.All(t => t.Kind == TitleKind.ChapterCard);
        if (cardsFollowChapters && perSong)
        {
            var length = titles[0].Duration;
            titles = chapters.Select(ch => new TextOverlay { Text = ch.Title, Start = Directing.Director.Round(Math.Max(ch.Time + 0.8, oldIntro is not null ? lead + 0.8 : 0)), Duration = length, Kind = TitleKind.ChapterCard }).ToList();
        }
        else if (cardsFollowChapters && titles.Count == film.Chapters.Count && chapters.Count == film.Chapters.Count)
        {
            titles = titles.Select((t, i) => t with { Start = Directing.Director.Round(Math.Max(chapters[i].Time + 0.8, oldIntro is not null ? lead + 0.8 : 0)) }).ToList();
        }

        // a title stays while the film goes on: the film can run past its music (videos longer than the song, a hand-set length)
        var filmEnd = Math.Max(totalDuration, ends[^1]);
        // (one placed on film time goes to its scene first, when the music is new)
        titles = titles.Where(t => t.Start < filmEnd - 1 || (newMusic && t.Kind == TitleKind.Text)).ToList();

        // What the user shaped by hand (start point, volume, fades, envelope, loop, credit) survives the re-fit.
        var songsOut = fitted is not null ? music.Songs.ToList() : entries.Select(e => played[e.SourceIndex] with
        {
            Duration = Directing.Director.Round(e.Used),
            Title = played[e.SourceIndex].Title ?? e.Song.Title,
            Artist = played[e.SourceIndex].Artist ?? e.Song.Artist,
            Bpm = e.Analysis.Bpm,
            Repeat = music.Arranged && e.Index >= played.Count,
        }).ToList();
        var audio = film.Tracks.Audio.Select(t => ReferenceEquals(t, music) ? t with { Songs = songsOut, Crossfade = Directing.Director.Round(crossfade) } : t).ToList();

        var newTiming = fitted is null ? timing with { FitFactor = null, FitTransitionFactor = null, FitStamp = null, FitSettings = null } : timing with { FitFactor = fitted.PhotoFactor, FitTransitionFactor = fitted.TransitionFactor, FitStamp = null, FitSettings = timing.FitToMusic || fitNow ? NewMusic.FitSettings(timing) : timing.FitSettings };
        var result = film with
        {
            Tracks = new FilmTracks { Visual = newClips, Audio = audio },
            Chapters = chapters,
            Titles = titles,
            Intro = intro,
            Timing = newTiming,
            FadeOut = Math.Min(musicTrimmed || (fitted is not null && fitted.Miss < -MusicFit.Tolerance) ? 3.0 : 2.0, totalDuration / 4),
        };
        result = fitted is null ? result : result with { Timing = newTiming with { FitStamp = FitSignature(result, newTiming) } };
        return newMusic ? NewMusic.FollowScenes(film, result) : result;
    }

    /// <summary>
    /// Photos stretched over much more music than there is now count from the style's pace, in the same proportions: the cutter never squeezes a scene under a share of the
    /// length it has, and with that share of a very long photo the film would run past its music. Any other film is cut as it always was.
    /// </summary>
    private static void RelaxStretched(List<CutItem> items, IReadOnlyList<Clip> clips, StyleProfile style, double available)
    {
        var photos = Enumerable.Range(0, items.Count).Where(i => items[i].Kind == CutKind.Flexible).ToList();
        var asked = photos.Sum(i => items[i].Desired);
        var pace = photos.Sum(i => SceneWeight.Of(clips[i])) * style.PaceSeconds;
        var room = available - items.Where(i => i.Kind != CutKind.Flexible).Sum(i => i.Desired);
        if (asked <= pace || asked * TimingCutter.MinFlexScale <= room)
        {
            return;
        }

        foreach (var i in photos)
        {
            items[i] = items[i] with { Desired = items[i].Desired * pace / asked };
        }
    }

    /// <summary>The file name of the silent stand-in song of a film without music (no real file can have it).</summary>
    private const string SilentStandIn = "\u0000silence";

    /// <summary>
    /// A film without music: the pictures decide the length, as when the director made it (photos at the style's pace, or the fixed photo time, videos and hand-set
    /// scenes at their own length; or the wanted length). The film is re-timed against a silent stand-in song of that length, which is then taken out again.
    /// </summary>
    private static Film RetimeSilent(Film film, Project project, Func<string, SongInput> songFor, Timing timing, double? target, Func<string, double>? videoLength, bool newMusic)
    {
        var clips = film.Tracks.Visual;
        var style = FilmThemes.For(project);
        var visible = ClipTimes.Visible(film);
        // (nothing to land on: the opening slide lasts what it lasted before the songs changed)
        var lead = newMusic ? film.MusicReference!.Lead : ClipTimes.Lead(film);
        var pictures = lead;
        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            var minimum = clip.Kind == ClipKind.Video ? 0 : MotionScenes.MinVisible(film, clip);
            if (clip.DurationLocked || clip.Kind == ClipKind.Video || MotionScenes.IsRigid(film, clip))
            {
                pictures += Math.Max(visible[i], minimum);
            }
            else
            {
                var seconds = timing.FixedPhoto is { } fixedSeconds ? fixedSeconds * (clip.Pair is null ? 1.0 : PairLayout.TimeFactor) : style.PaceSeconds * SceneWeight.Of(clip);
                pictures += Math.Max(seconds, minimum);
            }
        }

        var fixedTime = timing.FixedPhoto is not null;
        var length = Math.Max(1.0, fixedTime ? Math.Max(pictures, target ?? 0) : target is > 0 ? target.Value : pictures);
        var standIn = new SongInput(SilentStandIn, length, null, "Silencio");
        var silentTiming = timing with { FitToMusic = false, FitStamp = null, FitSettings = null, FitFactor = null, FitTransitionFactor = null };
        var song = new Song { File = SilentStandIn, Duration = Directing.Director.Round(length) };
        var hasTrack = film.Tracks.Audio.Any(t => t.Kind == AudioTrackKind.Music);
        var audio = hasTrack
            ? film.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = new List<Song> { song }, Crossfade = 0 } : t).ToList()
            : film.Tracks.Audio.Append(new AudioTrack { Id = "music", Kind = AudioTrackKind.Music, Volume = 1.0, Songs = new List<Song> { song } }).ToList();
        var withMusic = film with { Tracks = film.Tracks with { Audio = audio }, Timing = silentTiming };

        // Only the fixed photo time takes the wanted length itself (the pictures may be fewer than it asks for); the automatic pace fills the stand-in.
        var retimed = RetimeFilm(withMusic, project, file => file == SilentStandIn ? standIn : songFor(file), silentTiming, fixedTime ? target : null, false, videoLength, newMusic);
        var silentAudio = retimed.Tracks.Audio
            .Where(t => hasTrack || t.Kind != AudioTrackKind.Music)
            .Select(t => t.Kind == AudioTrackKind.Music ? t with { Songs = new List<Song>(), Crossfade = 0 } : t)
            .ToList();
        return retimed with
        {
            Tracks = retimed.Tracks with { Audio = silentAudio },
            Chapters = retimed.Chapters.Select(c => c with { Song = null }).ToList(),
            Timing = timing with { FitFactor = null, FitTransitionFactor = null, FitStamp = null, FitSettings = null },
        };
    }

    /// <summary>
    /// A video never shows more than the footage it has left after its in point: the part under the transitions at both ends counts, so when the transitions next to it
    /// (stretched by the fit, or long by nature) would run it past the end of its file they are shortened, both by the same share.
    /// </summary>
    private static void CapToFootage(IReadOnlyList<Clip> clips, double[] starts, double[] ends, double[] lengths, ref double introLength, Func<string, double> videoLength)
    {
        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            if (clip.Kind != ClipKind.Video)
            {
                continue;
            }

            var length = videoLength(clip.Source);
            if (length <= 0)
            {
                continue;
            }

            // source seconds used per timeline second (speed, ramp, reverse; 0 for a frozen picture)
            var unit = clip with { Duration = 1 };
            var perSecond = Math.Max(Media.VideoFx.SourceTimeAt(unit, 1), Media.VideoFx.SourceTimeAt(unit, 0)) - clip.In;
            if (perSecond <= 1e-6)
            {
                continue;
            }

            var room = Math.Max(0, ((length - clip.In) / perSecond) - (ends[i] - starts[i]));
            var before = i > 0 ? lengths[i - 1] : introLength;
            var after = i < clips.Count - 1 ? lengths[i] : 0;
            var halves = (before + after) / 2;
            if (halves <= room + 1e-6 || halves <= 0)
            {
                continue;
            }

            var share = (2 * room) / (before + after);
            if (i > 0)
            {
                lengths[i - 1] = Directing.Director.Round(lengths[i - 1] * share);
            }
            else
            {
                introLength = Directing.Director.Round(introLength * share);
            }

            if (i < clips.Count - 1)
            {
                lengths[i] = Directing.Director.Round(lengths[i] * share);
            }
        }
    }

    /// <summary>
    /// A scene that plays the clip of a motion photo is never shorter than the clip (and a short hold on the still): the cutter may shorten any scene a little to land on a beat,
    /// so a scene below its minimum takes the time from the scenes after it, as far as they can give it.
    /// </summary>
    internal static void EnforceMotionMinimums(Film film, IReadOnlyList<Clip> clips, double lead, double[] ends)
    {
        var floors = clips.Select(c => c.Kind == ClipKind.Video ? 0.5 : Math.Max(0.5, MotionScenes.MinVisible(film, c))).ToArray();
        for (var i = 0; i < clips.Count - 1; i++)
        {
            var minimum = MotionScenes.MinVisible(film, clips[i]);
            if (minimum <= 0)
            {
                continue;
            }

            var start = i == 0 ? lead : ends[i - 1];
            var need = minimum - (ends[i] - start);
            if (need <= 1e-6)
            {
                continue;
            }

            ends[i] += need;
            for (var j = i + 1; j < clips.Count - 1; j++)
            {
                if (ends[j] - ends[j - 1] >= floors[j])
                {
                    break;
                }

                ends[j] = ends[j - 1] + floors[j];
            }
        }
    }

    /// <summary>What the fit decided: where every clip ends, the transitions it scales (null = the normal rule), the weights to keep and the factors.</summary>
    private sealed record FitState(double[] Ends, double[]? Transitions, double[] ClipWeights, double[] TransitionWeights, double PhotoFactor, double TransitionFactor, double Miss);

    /// <summary>Base weights of the clips and transitions (kept from the last fit, or the current times when there are none), then <see cref="MusicFit.Solve"/>.</summary>
    private static FitState FitFilm(Film film, IReadOnlyList<Clip> clips, double[] visible, double lead, StyleProfile style, Timing timing, double musicTotal)
    {
        var n = clips.Count;
        var scalable = clips.Select(c => MusicFit.IsScalable(film, c)).ToArray();
        var fixedPart = clips.Select(c => MusicFit.FixedPart(film, c)).ToArray();
        var known = Enumerable.Range(0, n).Where(i => scalable[i] && clips[i].FitWeight is > 0).Select(i => clips[i].FitWeight!.Value).ToList();
        // A scene without a weight (added after the fit started) takes the average one; before any fit has run, it keeps the time it has.
        var established = timing.FitFactor is not null;
        var meanClip = established && known.Count > 0 ? known.Average() : 0;
        var weights = new double[n];
        for (var i = 0; i < n; i++)
        {
            weights[i] = !scalable[i]
                ? Math.Max(visible[i], clips[i].Kind == ClipKind.Video ? 0 : MotionScenes.MinVisible(film, clips[i]))
                : clips[i].FitWeight is > 0 ? clips[i].FitWeight!.Value : meanClip > 0 ? meanClip : Math.Max(0.1, visible[i] - fixedPart[i]);
        }

        // A hard cut stays a hard cut: a locked transition of 0 seconds (the freeze-frame still makes them) or one the fit already saw at weight 0 is never scaled
        // and does not count for the average weight of the others. A locked transition of some length scales like the others (Locked also means "the name was picked"),
        // unless its length was typed since the last fit: it then takes typed / factor as its weight, as the clips do. Unlocked ones follow the normal path.
        var fixedTransition = new bool[Math.Max(0, n - 1)];
        var typedWeight = new double?[Math.Max(0, n - 1)];
        var previousFactor = timing.FitTransitionFactor is > 0 ? timing.FitTransitionFactor.Value : (double?)null;
        for (var k = 0; k < fixedTransition.Length; k++)
        {
            if (clips[k].Transition is not { } t0)
            {
                continue;
            }

            fixedTransition[k] = t0.FitWeight == 0 || (t0.Locked && t0.Duration <= 0.001);
            if (!fixedTransition[k] && t0.Locked)
            {
                if (t0.FitWeight is > 0 && previousFactor is { } factor0)
                {
                    typedWeight[k] = Math.Abs(t0.Duration - (t0.FitWeight.Value * factor0)) > 0.05 ? t0.Duration / factor0 : null;
                }
                else
                {
                    typedWeight[k] = t0.Duration;
                }
            }
        }

        var knownTransitions = Enumerable.Range(0, Math.Max(0, n - 1)).Where(k => !fixedTransition[k] && typedWeight[k] is null && clips[k].Transition?.FitWeight is > 0).Select(k => clips[k].Transition!.FitWeight!.Value).ToList();
        var meanTransition = established && knownTransitions.Count > 0 ? knownTransitions.Average() : 0;
        var fallback = Directing.Director.Round((style.TransitionSeconds.Min + style.TransitionSeconds.Max) / 2);
        var transitionWeights = new double[Math.Max(0, n - 1)];
        for (var k = 0; k < transitionWeights.Length; k++)
        {
            var t = clips[k].Transition;
            transitionWeights[k] = fixedTransition[k] ? 0 : typedWeight[k] is { } typed ? typed : t?.FitWeight is > 0 ? t.FitWeight.Value : meanTransition > 0 ? meanTransition : t is not null ? t.Duration : fallback;
        }

        var introHalf = film.Intro is { Active: true } intro ? (intro.Transition?.Duration ?? 0) / 2 : 0;
        var plan = MusicFit.Solve(weights, scalable, transitionWeights, introHalf, musicTotal - lead, timing.FitScope, fixedPart, fixedTransition);
        var ends = new double[n];
        var cursor = lead;
        for (var i = 0; i < n; i++)
        {
            cursor += plan.Slots[i];
            ends[i] = cursor;
        }

        if (Math.Abs(plan.Miss) < 1e-6)
        {
            ends[n - 1] = musicTotal;
        }

        return new FitState(ends, plan.Transitions, weights, transitionWeights, plan.PhotoFactor, plan.TransitionFactor, plan.Miss);
    }

    /// <summary>Indexes of the scenes the chapters of the film start on (the same rule as <see cref="FollowClips"/>: the last scene that starts at or before the chapter).</summary>
    private static List<int> ChapterStarts(Film film)
    {
        var starts = TimelineResolver.ClipStarts(film);
        var result = new List<int>();
        foreach (var chapter in film.Chapters.Where(c => c.Time > 0.01))
        {
            var index = 0;
            for (var i = 0; i < starts.Length; i++)
            {
                if (starts[i] <= chapter.Time + 0.01)
                {
                    index = i;
                }
            }

            result.Add(index);
        }

        return result;
    }

    private static List<Chapter> FollowClips(Film film, double[] starts, double[] oldStarts)
    {
        var chapters = new List<Chapter>();
        foreach (var old in film.Chapters)
        {
            var index = 0;
            for (var i = 0; i < oldStarts.Length; i++)
            {
                if (oldStarts[i] <= old.Time + 0.01)
                {
                    index = i;
                }
            }

            chapters.Add(old with { Time = Directing.Director.Round(old.Time <= 0.01 ? 0 : starts[index]) });
        }

        return chapters;
    }

    /// <summary>One chapter per distinct song, at the time it starts playing. Its title is that of the old chapter most of its pictures belonged to.</summary>
    private static List<Chapter> SongChapters(Film film, IReadOnlyList<string> files, IReadOnlyList<PlaylistEntry> entries, IReadOnlyList<Clip> clips, double[] starts, double[] oldStarts)
    {
        var oldChapters = film.Chapters.OrderBy(c => c.Time).ToList();
        int OwnerOf(int clip)
        {
            var owner = 0;
            for (var c = 0; c < oldChapters.Count; c++)
            {
                if (oldChapters[c].Time <= oldStarts[clip] + 0.01)
                {
                    owner = c;
                }
            }

            return owner;
        }

        // First play of every distinct song, in time order.
        var firsts = entries.GroupBy(e => e.SourceIndex).Select(g => g.OrderBy(e => e.Start).First()).OrderBy(e => e.Start).ToList();
        var chapters = new List<Chapter>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var k = 0; k < firsts.Count; k++)
        {
            var from = k == 0 ? double.NegativeInfinity : firsts[k].Start - 0.01;
            var to = k == firsts.Count - 1 ? double.PositiveInfinity : firsts[k + 1].Start - 0.01;
            var votes = new Dictionary<int, double>();
            for (var i = 0; i < clips.Count; i++)
            {
                if (starts[i] >= from && starts[i] < to)
                {
                    var owner = OwnerOf(i);
                    votes[owner] = votes.GetValueOrDefault(owner) + clips[i].Duration;
                }
            }

            var winner = votes.Count > 0 ? votes.OrderByDescending(v => v.Value).ThenBy(v => v.Key).First().Key : -1;
            var title = winner >= 0 ? oldChapters[winner].Title : null;

            // A title already used by an earlier chapter becomes "Parte N", unless nothing moved (the chapter keeps its own place and title).
            if (title is null || (!used.Add(title) && winner != k))
            {
                title = Loc.T("core.chapter.part", ("n", k + 1));
                used.Add(title);
            }

            chapters.Add(new Chapter(title, k == 0 ? 0 : Directing.Director.Round(firsts[k].Start), files[firsts[k].SourceIndex]));
        }

        return chapters;
    }
}
