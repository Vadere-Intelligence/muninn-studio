using System.Text.Json;
using Muninn.Core.Beats;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>A probed photo or video the director can use.</summary>
public sealed record MediaItem(
    string Path,
    ClipKind Kind,
    int Width,
    int Height,
    double Duration,
    bool HasAudio,
    DateTimeOffset? CapturedAt,
    DateTimeOffset Modified,
    bool Hdr,
    MotionSpec? Motion = null,
    MediaItem? Companion = null,
    string? Panorama = null);

public sealed record SongInput(string File, double Duration, BeatAnalysis? Beats = null, string? Title = null, string? Artist = null, SongStructure? Structure = null);

public sealed record DirectorOptions
{
    public long Seed { get; init; } = 1;
    public string Style { get; init; } = "soft";

    /// <summary>Id of a film theme (see <see cref="FilmThemes"/>): its pace and transition families go on top of <see cref="Style"/>.</summary>
    public string? Theme { get; init; }
    public OutputSettings Output { get; init; } = new();

    /// <summary>Wanted film length. When null every song is used in full and the film ends with the music.</summary>
    public double? TargetDuration { get; init; }

    /// <summary>Longest natural segment kept from a video, in seconds.</summary>
    public double MaxVideoSegment { get; init; } = 8;

    public double? Crossfade { get; init; }
    public bool ChapterCards { get; init; }
    public string ProjectName { get; init; } = "Muninn";
    public string FilmId { get; init; } = "film-1";
    public string FilmName { get; init; } = "Film";

    /// <summary>Local AI analysis (culling, duplicates, people, focus regions, best video segments, chapters). Null = no AI: every photo is used.</summary>
    public DirectorInsights? Insights { get; init; }

    /// <summary>Upper bound on the number of photos (null = as many as the music and <see cref="MinPhotoSeconds"/> allow). Needs no analysis.</summary>
    public int? MaxPhotos { get; init; }

    /// <summary>
    /// Density in automatic mode: the shortest average time a photo may get. When the library is bigger than music / this, the lowest-scoring photos are dropped.
    /// With a fixed photo time (<see cref="Timing"/>) the fixed time takes its place.
    /// </summary>
    public double MinPhotoSeconds { get; init; } = 2.0;

    /// <summary>Photo and transition times: automatic (fit to the music) or fixed. Stored in the film so a UI (and <c>muninn retime</c>) can edit it.</summary>
    public Timing Timing { get; init; } = new();

    /// <summary>«Juntar fotos verticales»: null = on when the canvas is landscape, false = never. See <see cref="PortraitPairs"/>.</summary>
    public bool? PairPortraits { get; init; }

    /// <summary>
    /// «Seguir la estructura de la canción»: in automatic pace the cuts follow the sections of each song (see <see cref="SongStructureTiming"/>). Off by default; needs
    /// <see cref="SongInput.Structure"/> and is ignored for a fixed photo time.
    /// </summary>
    public bool FollowSongStructure { get; init; }

    /// <summary>Choose video segments that contain speech when the scores are close, and keep their original sound.</summary>
    public bool PreferSpeech { get; init; } = true;

    /// <summary>Shortest chapter when chapters come from the analysis (single song).</summary>
    public double MinChapterSeconds { get; init; } = 10;

    /// <summary>
    /// What the film does with motion photos (Samsung, Google, Live Photos): <c>still</c> (null, as before), <c>motion</c> or <c>motion-still</c>.
    /// When it is not still the director gives the mode only to the photos whose clip really moves (cheap frame differencing: almost static or just shaky clips stay photos).
    /// </summary>
    public string? MotionPhotos { get; init; }

    /// <summary>Opening slide with the town and the date (automatic from the analysis). False = never.</summary>
    public bool Intro { get; init; } = true;

    /// <summary>Hand-written text of the opening slide; replaces what the analysis would give.</summary>
    public string? IntroPlace { get; init; }
    public string? IntroDate { get; init; }

    /// <summary>Wanted length of the opening slide; it ends on the first downbeat after it so the cuts stay on the beat.</summary>
    public double IntroSeconds { get; init; } = 4.5;
}

/// <summary>
/// Automatic montage. Pure and deterministic: the same input and seed always give the same project.
/// The film is fitted to the music: it lasts exactly as long as the song playlist (minus crossfades),
/// optionally trimmed (on a downbeat) to <see cref="DirectorOptions.TargetDuration"/>, and the last song fades out with the picture.
/// </summary>
public static partial class Director
{
    private sealed class Item
    {
        public required MediaItem Media { get; init; }
        public int Cells { get; set; }
        public int MaxCells { get; set; } = int.MaxValue;
        public int MinCells { get; set; } = 1;

        /// <summary>Cells the shot would like before the film is fitted to the music; the fitting takes cells proportionally to it.</summary>
        public double Wanted { get; set; }
        public bool IsVideo => Media.Kind == ClipKind.Video;
    }

    private sealed class Slot
    {
        public required MediaItem Media { get; init; }
        public required double Start { get; init; }
        public required double End { get; init; }
        public required int Song { get; init; }
        public required double Bpm { get; init; }
        public VideoPlan? Plan { get; init; }
    }

    /// <summary>Shortest film a wanted length can ask for, in seconds.</summary>
    public const double MinTarget = 5.0;

    public static Project Generate(
        IReadOnlyList<MediaItem> media,
        IReadOnlyList<SongInput> songs,
        DirectorOptions options,
        Project? previous = null)
    {
        if (media.Count == 0)
        {
            throw new ArgumentException("The director needs at least one photo or video.", nameof(media));
        }

        // A wanted length that is not a length (zero, negative, not a number) is no wish at all; a very short one is at least a few seconds.
        if (options.TargetDuration is { } asked)
        {
            options = options with { TargetDuration = double.IsFinite(asked) && asked > 0 ? Math.Max(MinTarget, asked) : null };
        }

        if (songs.Count == 0)
        {
            return GenerateSilent(media, options, previous);
        }

        var style = FilmThemes.Tune(StyleProfile.Get(options.Style), options.Theme);
        var rng = new Prng(options.Seed);
        var fps = options.Output.Fps.Value;

        var lockedClips = previous?.Films.FirstOrDefault()?.Tracks.Visual.Where(c => c.Locked).ToList() ?? new List<Clip>();
        var lockedSources = lockedClips.Select(c => c.Source).ToHashSet(StringComparer.Ordinal);
        var lockedVisible = LockedDurations(previous);
        var lockedTransitions = LockedTransitions(previous);
        var fixedPhoto = options.Timing.FixedPhoto;

        var insights = options.Insights;
        var excluded = new List<ExcludedMedia>();
        var notes = new Dictionary<string, string>(StringComparer.Ordinal);
        var candidates = media.ToList();
        if (insights is not null)
        {
            candidates = InsightSelection.Apply(candidates, insights, lockedSources, excluded, notes);
            if (candidates.Count == 0)
            {
                // The analysis would leave nothing (all blank, blurry or dark): a film of what there is beats no film at all.
                candidates = media.ToList();
                excluded.Clear();
                notes.Clear();
            }
        }

        // A photo that a locked diptych of the earlier film shows beside its own is not a scene of its own again, as long as the film shows diptychs at all
        // (with the setting off or on a vertical canvas the locked diptych is split and both photos are scenes of their own).
        var pairing = PortraitPairs.Enabled(options.Output, options.PairPortraits ?? true);
        var lockedCompanions = pairing ? lockedClips.Where(c => c.Pair is not null).Select(c => c.Pair!.Source).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        if (lockedCompanions.Count > 0)
        {
            candidates = candidates.Where(m => !lockedCompanions.Contains(m.Path)).ToList();
        }

        var sorted = candidates
            .OrderBy(m => CaptureClock.OrFileTime(m.CapturedAt, m.Modified))
            .ThenBy(m => m.Path, StringComparer.Ordinal)
            .ToList();

        // Songs: never more songs than media.
        var songList = songs.Take(Math.Max(1, Math.Min(songs.Count, sorted.Count))).ToList();
        var distinctSongs = songList.Count;
        var analyses = songList.Select(s => BeatAnalysis.Usable(s.Beats, s.File, s.Duration)).ToList();
        var n = songList.Count;
        var crossfade = options.Crossfade ?? style.Crossfade;
        if (n > 1)
        {
            var shortest = songList.Min(s => s.Duration);
            crossfade = Math.Min(crossfade, shortest * 0.25);
        }
        else
        {
            crossfade = 0;
        }

        // Used length of each song (trim on a downbeat when a target duration is wanted).
        var used = new double[n];
        for (var i = 0; i < n; i++)
        {
            used[i] = songList[i].Duration;
        }

        if (options.TargetDuration is { } target)
        {
            var perSong = (target + ((n - 1) * crossfade)) / n;
            for (var i = 0; i < n; i++)
            {
                if (perSong < used[i])
                {
                    used[i] = SnapDown(analyses[i], perSong);
                }
            }
        }

        // Spread the media across songs proportionally to their visual span.
        var spans = Enumerable.Range(0, n).Select(i => used[i] - (i < n - 1 ? crossfade : 0)).ToArray();

        // Opening slide: plays over the first seconds of the first song and ends on a downbeat; the first clip starts there.
        var previousIntro = previous?.Films.FirstOrDefault()?.Intro;
        var introText = ResolveIntroText(sorted, insights, options, previousIntro);
        var lead = introText.Active
            ? (fixedPhoto is null ? IntroLead(analyses[0], options.IntroSeconds) : FixedIntroLead(analyses[0], options.IntroSeconds, options.Timing.SnapToBeat))
            : 0.0;
        if (fixedPhoto is null && lead > 0 && spans[0] - lead < Math.Max(8, 2 * options.MinPhotoSeconds))
        {
            lead = 0;
            introText = introText with { Enabled = false };
        }

        double Effective(int i)
        {
            return i == 0 ? spans[0] - lead : spans[i];
        }

        var videoPlans = insights is null
            ? new Dictionary<string, VideoPlan>(StringComparer.Ordinal)
            : InsightSelection.PlanVideos(sorted, insights, options);
        // «Juntar fotos verticales»: consecutive portrait photos that belong together share a scene (a diptych) on a landscape canvas.
        var chapterOf = ChapterIndex(insights);
        Func<List<MediaItem>, List<MediaItem>>? pairUp = pairing ? list => PairPhotos(list, options, insights, chapterOf, lockedSources, lockedVisible) : null;

        var musicTrimmed = false;
        if (fixedPhoto is null && options.TargetDuration is null)
        {
            // Pleasant pace: when the music is longer than the pictures need at the style's pace, end the film earlier
            // (whole trailing songs go first, then the last one is trimmed on a downbeat) instead of stretching every photo.
            var heldSeconds = sorted.Where(m => lockedVisible.ContainsKey(m.Path)).Sum(m => lockedVisible[m.Path]);
            var videoTime = sorted.Where(m => m.Kind == ClipKind.Video && !lockedVisible.ContainsKey(m.Path)).Sum(m => NaturalSeconds(m, videoPlans, options));
            // Counted in scenes, as the retimer counts them: a diptych is one scene worth PairLayout.TimeFactor photos, a panorama its own factor.
            var freePhotos = sorted.Count(m => m.Kind == ClipKind.Photo && !lockedVisible.ContainsKey(m.Path));
            var freeWeight = (pairUp is null ? sorted : pairUp(sorted)).Where(m => m.Kind == ClipKind.Photo && !lockedVisible.ContainsKey(m.Path)).Sum(SceneWeight.Of);
            if (options.MaxPhotos is { } cap && freePhotos > Math.Max(1, cap))
            {
                freeWeight *= (double)Math.Max(1, cap) / freePhotos;
            }

            var ideal = lead + heldSeconds + videoTime + (freeWeight * style.PaceSeconds);
            var musicTotal = used.Sum() - ((n - 1) * crossfade);
            if (musicTotal - ideal > Math.Max(8.0, 3 * style.PaceSeconds))
            {
                var trimmed = TrimMusic(songList, analyses, crossfade, ideal);
                if (trimmed.Songs.Count < n || trimmed.Used[^1] < songList[trimmed.Songs.Count - 1].Duration - 0.01)
                {
                    songList = trimmed.Songs;
                    analyses = trimmed.Analyses;
                    n = songList.Count;
                    distinctSongs = n;
                    crossfade = n > 1 ? crossfade : 0;
                    used = trimmed.Used;
                    spans = Enumerable.Range(0, n).Select(i => used[i] - (i < n - 1 ? crossfade : 0)).ToArray();
                    musicTrimmed = true;
                }
            }
        }

        // Density: never more photos than the music holds at MinPhotoSeconds each (with or without analysis; without it the photos left out are spread evenly).
        // A fixed photo time without a target keeps every photo: the pictures decide the length.
        if (fixedPhoto is null || options.TargetDuration is not null || options.MaxPhotos is not null)
        {
            var videoSeconds = sorted.Where(m => m.Kind == ClipKind.Video).Sum(m => lockedVisible.TryGetValue(m.Path, out var held) ? held : NaturalSeconds(m, videoPlans, options));
            var capacity = Math.Max(1, (int)Math.Floor((spans.Sum() - lead - videoSeconds) / Math.Max(0.5, options.MinPhotoSeconds)));
            if (fixedPhoto is { } photoTime)
            {
                // The pictures decide the length: with a target the photos that fit are kept, without one every photo stays.
                var heldPhotos = sorted.Where(m => m.Kind == ClipKind.Photo && lockedVisible.ContainsKey(m.Path)).ToList();
                capacity = options.TargetDuration is { } wanted
                    ? Math.Max(1, (int)Math.Round((wanted - lead - videoSeconds - heldPhotos.Sum(m => lockedVisible[m.Path])) / photoTime) + heldPhotos.Count)
                    : int.MaxValue;
            }

            if (options.MaxPhotos is { } maxPhotos)
            {
                capacity = Math.Min(capacity, Math.Max(1, maxPhotos));
            }

            sorted = InsightSelection.Cull(sorted, capacity, insights, lockedSources, excluded);
        }

        if (lead > 0)
        {
            // The text is taken from what is really shown (after the density cull).
            var final = ResolveIntroText(sorted, insights, options, previousIntro);
            if (final.Active)
            {
                introText = final;
            }
        }

        List<Slot> slots;
        double[] starts;
        double totalDuration;
        if (fixedPhoto is { } photoSeconds)
        {
            var plan = PlanFixed(pairUp is null ? sorted : pairUp(sorted), songList.Zip(analyses, (song, analysis) => (song, analysis)).ToList(), options, style, lead, videoPlans, lockedVisible, photoSeconds);
            slots = plan.Slots;
            totalDuration = plan.Total;
            crossfade = plan.Crossfade;
            starts = plan.Entries.Select(e => e.Start).ToArray();
            used = plan.Entries.Select(e => e.Used).ToArray();
            songList = plan.Entries.Select(e => e.Song).ToList();
            analyses = plan.Entries.Select(e => e.Analysis).ToList();
            n = plan.Entries.Count;
        }
        else
        {
            var counts = Allocate(sorted.Count, Enumerable.Range(0, n).Select(Effective).ToArray());

            // Do not stretch a few photos over a long song: trim the music instead. Scenes are weighed as above (a diptych may hold 1.3 times the longest shot).
            var songStart = 0;
            for (var i = 0; i < n; i++)
            {
                var songItems = sorted.GetRange(songStart, counts[i]);
                songStart += counts[i];
                var weight = (pairUp is null ? songItems : pairUp(songItems)).Sum(SceneWeight.Of);
                var maxSpan = Math.Max(weight, 1) * style.MaxShot;
                if (Effective(i) > maxSpan && counts[i] > 0)
                {
                    var snapped = SnapDown(analyses[i], maxSpan + (i == 0 ? lead : 0));
                    used[i] = snapped + (i < n - 1 ? crossfade : 0);
                    spans[i] = snapped;
                }
            }

            starts = new double[n];
            for (var i = 1; i < n; i++)
            {
                starts[i] = starts[i - 1] + used[i - 1] - crossfade;
            }

            totalDuration = starts[n - 1] + used[n - 1];

            // Cut each song's span into slots on its beat grid.
            slots = new List<Slot>();
            var cursor = 0;
            for (var i = 0; i < n; i++)
            {
                var songItems = sorted.GetRange(cursor, counts[i]);
                cursor += counts[i];
                slots.AddRange(CutSong(songItems, analyses[i], spans[i], starts[i], i, style, options, lockedSources, videoPlans, rng, i == 0 ? lead : 0, m => Importance(insights?.Photo(m.Path)), pairUp, excluded));
            }

            // Fix tiny float drift so the slots tile [0, totalDuration] exactly.
            if (slots.Count > 0)
            {
                slots[^1] = new Slot { Media = slots[^1].Media, Start = slots[^1].Start, End = totalDuration, Song = slots[^1].Song, Bpm = slots[^1].Bpm, Plan = slots[^1].Plan };
            }

            if (lockedVisible.Count > 0)
            {
                var entries = Enumerable.Range(0, n).Select(i => new PlaylistEntry(i, i, songList[i], analyses[i], starts[i], used[i], used[i] - (i < n - 1 ? crossfade : 0))).ToList();
                slots = ApplyLockedDurations(slots, lockedVisible, lead, totalDuration, BeatGrid.FromPlaylist(entries));
            }
        }

        if (options.FollowSongStructure && fixedPhoto is null)
        {
            var playlist = Enumerable.Range(0, n).Select(i => new PlaylistEntry(i, i, songList[i], analyses[i], starts[i], used[i], used[i] - (i < n - 1 ? crossfade : 0))).ToList();
            slots = FollowStructure(slots, playlist, lead, totalDuration, lockedVisible, lockedSources, insights, options);
        }

        // The transition of the opening slide into the first clip (its own random stream: the clips do not change when the intro is on or off).
        Intro? introOut = null;
        var introTransition = 0.0;
        if (introText.Active && lead > 0 && slots.Count > 0)
        {
            var introRng = new Prng(options.Seed ^ 0x1A7120);
            var first = slots[0];
            var introName = PickTransition(TransitionCatalog.Default, style, introRng, null);
            var introLength = introRng.NextDouble(style.TransitionSeconds.Min, style.TransitionSeconds.Max);
            var transition = new Transition
            {
                Name = introName,
                Duration = Round(Math.Min(options.Timing.TransitionSeconds.Seconds ?? introLength, 0.5 * (first.End - first.Start))),
            };
            introTransition = transition.Duration;
            introOut = introText with
            {
                Duration = Round(lead + (introTransition / 2)),
                Backdrop = sorted.FirstOrDefault(m => m.Kind == ClipKind.Photo)?.Path,
                Transition = transition,
            };
        }
        else if (previousIntro is { Locked: true })
        {
            introOut = previousIntro with { Enabled = false };
        }

        var clips = BuildClips(slots, style, options, crossfade, rng, insights, notes, introTransition, lockedTransitions);

        if (lockedClips.Count > 0)
        {
            clips = ApplyLocks(clips, lockedClips, style, rng.NextUInt(), pairing);
        }

        if (lockedVisible.Count > 0)
        {
            clips = clips.Select(c => lockedVisible.ContainsKey(c.Source) ? c with { DurationLocked = true } : c).ToList();
        }

        var chapters = new List<Chapter>();
        var titles = new List<TextOverlay>();
        var songsOut = new List<Song>();
        for (var i = 0; i < n; i++)
        {
            var title = songList[i].Title ?? CleanTitle(songList[i].File);
            songsOut.Add(new Song { File = songList[i].File, In = 0, Duration = Round(used[i]), Title = title, Artist = songList[i].Artist, Bpm = analyses[i].Bpm });
            if (i >= distinctSongs)
            {
                // The playlist was repeated to fill the film: one chapter per song, not per repetition.
                continue;
            }

            var songPaths = slots.Where(sl => sl.Song == i).SelectMany(sl => sl.Media.Companion is { } c ? new[] { sl.Media.Path, c.Path } : new[] { sl.Media.Path }).Distinct(StringComparer.Ordinal).ToList();
            var described = ChapterTitles.Describe(songPaths.Select(path => insights?.Meta(path)).OfType<ChapterMeta>().ToList());
            chapters.Add(new Chapter(described ?? Loc.T("core.chapter.part", ("n", i + 1)), Round(starts[i]), songList[i].File));
        }

        // Chapter rule: several songs = one chapter per song; a single song = the analysis' suggested chapters
        // (day / place / theme) placed where their first photo appears, at least MinChapterSeconds apart.
        if (n == 1 && insights is { Chapters.Count: > 0 })
        {
            var fromAnalysis = InsightSelection.PlanChapters(insights.Chapters, slots.Select(sl => (sl.Media.Path, sl.Start)).ToList(), options.MinChapterSeconds);
            if (fromAnalysis.Count > 0)
            {
                chapters = fromAnalysis;
            }
        }

        if (options.ChapterCards)
        {
            foreach (var chapter in chapters)
            {
                var cardStart = Math.Max(chapter.Time + 0.8, introOut is { Active: true } ? lead + 0.8 : 0);
                titles.Add(new TextOverlay { Text = chapter.Title, Start = Round(cardStart), Duration = 3.2, Kind = TitleKind.ChapterCard });
            }
        }

        var audio = new List<AudioTrack>
        {
            new() { Id = "music", Kind = AudioTrackKind.Music, Volume = 1.0, Songs = songsOut, Crossfade = Round(crossfade) },
        };
        if (clips.Any(c => c.Kind == ClipKind.Video && c.HasAudio))
        {
            audio.Add(new AudioTrack { Id = "original", Kind = AudioTrackKind.Original, Volume = 1.0 });
        }

        var film = new Film
        {
            Id = options.FilmId,
            Name = options.FilmName,
            Tracks = new FilmTracks { Visual = clips, Audio = audio },
            Chapters = chapters,
            Titles = titles,
            Intro = introOut,
            Timing = options.Timing,
            PairPortraits = PairLayout.IsLandscape(options.Output) ? options.PairPortraits ?? true : false,
            FollowSongStructure = options.FollowSongStructure,
            MotionPhotos = MotionModes.Normalize(options.MotionPhotos) == MotionModes.Still ? null : MotionModes.Normalize(options.MotionPhotos),
            Excluded = excluded,
            FadeIn = 0.6,
            FadeOut = Math.Min(musicTrimmed ? 3.0 : 2.0, totalDuration / 4),
        };

        _ = fps;
        return new Project
        {
            Name = options.ProjectName,
            Seed = options.Seed,
            Style = style.Name,
            Output = options.Output,
            Films = new List<Film> { film },
        };
    }

    /// <summary>
    /// A film without music: the pictures decide the length (photos at the style's pace, videos at their natural length).
    /// The director plans against a silent stand-in song of exactly that length, then the stand-in is taken out of the music track.
    /// </summary>
    private static Project GenerateSilent(IReadOnlyList<MediaItem> media, DirectorOptions options, Project? previous)
    {
        var style = FilmThemes.Tune(StyleProfile.Get(options.Style), options.Theme);
        var photos = media.Count(m => m.Kind == ClipKind.Photo);
        var videoSeconds = media.Where(m => m.Kind == ClipKind.Video).Sum(m => Math.Min(m.Duration, options.MaxVideoSegment));
        var length = Math.Max(10.0, (options.Intro ? options.IntroSeconds : 0) + videoSeconds + (photos * style.PaceSeconds));
        var silent = new SongInput("silence.wav", length, null, "Silencio");
        var project = Generate(media, new[] { silent }, options, previous);
        return project with
        {
            Films = project.Films.Select(f => f with
            {
                Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(a => a.Kind == AudioTrackKind.Music ? a with { Songs = new List<Song>(), Crossfade = 0 } : a).ToList() },
                Chapters = f.Chapters.Select(c => c with { Song = null }).ToList(),
            }).ToList(),
        };
    }

    // ---- opening slide ----

    /// <summary>The text of the opening slide: hand-written values first, then the most frequent town and the real capture dates of the selected media.</summary>
    private static Intro ResolveIntroText(IReadOnlyList<MediaItem> selected, DirectorInsights? insights, DirectorOptions options, Intro? previous)
    {
        if (previous is { Locked: true })
        {
            return previous;
        }

        if (!options.Intro)
        {
            return new Intro { Enabled = false };
        }

        var metas = insights is null ? new List<ChapterMeta>() : selected.Select(m => insights.Meta(m.Path)).OfType<ChapterMeta>().ToList();
        // A few photos from another year (and far away) must not decide the place or the year range of the title.
        var late = TripOutliers.ByDate(metas.Select(m => m.TakenAt).ToList());
        var far = TripOutliers.ByDateAndPlace(metas.Select(m => (m.TakenAt, m.Lat, m.Lon)).ToList());
        var placeMetas = metas.Where((m, i) => !far[i] && m.Place is not null).ToList();
        var dateMetas = metas.Where((m, i) => !late[i] && !far[i] && m.TakenAt.HasValue).ToList();
        var place = !string.IsNullOrWhiteSpace(options.IntroPlace) ? options.IntroPlace!.Trim() : IntroText.Place(placeMetas.Select(m => new IntroText.Located(m.Place!, m.Lat, m.Lon, m.TakenAt)).ToList());
        var date = !string.IsNullOrWhiteSpace(options.IntroDate) ? options.IntroDate!.Trim() : IntroText.Date(dateMetas.Select(m => m.TakenAt!.Value.Date).ToList());
        return new Intro { Enabled = true, Place = place, Date = date, Duration = options.IntroSeconds };
    }

    // ---- allocation of items to songs and cells ----

    private static int[] Allocate(int itemCount, double[] spans)
    {
        var total = spans.Sum();
        var counts = new int[spans.Length];
        var done = 0;
        var cumulative = 0.0;
        for (var i = 0; i < spans.Length; i++)
        {
            cumulative += spans[i];
            var upTo = i == spans.Length - 1 ? itemCount : (int)Math.Round(itemCount * cumulative / total);
            upTo = Math.Max(upTo, done + (itemCount - done >= spans.Length - i ? 1 : 0));
            upTo = Math.Min(upTo, itemCount);
            counts[i] = upTo - done;
            done = upTo;
        }

        return counts;
    }

    /// <summary>
    /// Plays the songs in order until the wanted length: whole trailing songs are dropped, the last kept one is trimmed on the downbeat
    /// nearest to the end (a last song that would play less than 20 s is dropped and the one before plays in full).
    /// </summary>
    internal static (List<SongInput> Songs, List<BeatAnalysis> Analyses, double[] Used) TrimMusic(List<SongInput> songs, List<BeatAnalysis> analyses, double crossfade, double length)
    {
        const double MinTail = 20.0;
        var keptSongs = new List<SongInput>();
        var keptAnalyses = new List<BeatAnalysis>();
        var used = new List<double>();
        var start = 0.0;
        for (var k = 0; k < songs.Count; k++)
        {
            var full = songs[k].Duration;
            var needed = length - start;
            var reaches = full >= needed || k == songs.Count - 1;
            if (!reaches)
            {
                keptSongs.Add(songs[k]);
                keptAnalyses.Add(analyses[k]);
                used.Add(full);
                start += full - crossfade;
                continue;
            }

            var cut = full;
            if (full > needed)
            {
                var best = double.MaxValue;
                foreach (var d in analyses[k].EffectiveDownbeats())
                {
                    if (d < 4.0 || d > full)
                    {
                        continue;
                    }

                    var distance = Math.Abs(d - needed);
                    if (distance < best)
                    {
                        best = distance;
                        cut = d;
                    }
                }

                if (best > 6.0)
                {
                    cut = Math.Min(full, needed);
                }
            }

            if (cut < MinTail && keptSongs.Count > 0)
            {
                // The previous song plays in full (it was added at its full length).
                break;
            }

            keptSongs.Add(songs[k]);
            keptAnalyses.Add(analyses[k]);
            used.Add(cut);
            break;
        }

        return (keptSongs, keptAnalyses, used.ToArray());
    }

    private static double SnapDown(BeatAnalysis analysis, double t)
    {
        var floor = 0.0;
        foreach (var d in analysis.EffectiveDownbeats())
        {
            if (d <= t)
            {
                floor = d;
            }
            else
            {
                break;
            }
        }

        // Keep at least a few bars.
        var minimum = 8 * 60.0 / analysis.Bpm;
        return floor >= minimum ? floor : Math.Min(t, analysis.Duration);
    }

    /// <summary>First downbeat at or after the wanted intro length (within 2.5 s), else the first beat, else the wanted length itself.</summary>
    internal static double IntroLead(BeatAnalysis analysis, double wanted)
    {
        var from = wanted - 0.15;
        foreach (var d in analysis.EffectiveDownbeats())
        {
            if (d >= from)
            {
                return d <= wanted + 2.5 ? d : wanted;
            }
        }

        return wanted;
    }

    private static List<double> Grid(BeatAnalysis analysis, int level, double span, double from = 0)
    {
        var beatLength = 60.0 / analysis.Bpm;
        var margin = beatLength * 0.5;
        IEnumerable<double> times;
        if (level == 0)
        {
            times = analysis.EffectiveDownbeats();
        }
        else
        {
            var beats = analysis.Beats;
            var firstDown = analysis.EffectiveDownbeats().FirstOrDefault();
            var anchor = 0;
            var best = double.MaxValue;
            for (var i = 0; i < beats.Length; i++)
            {
                var diff = Math.Abs(beats[i] - firstDown);
                if (diff < best)
                {
                    best = diff;
                    anchor = i;
                }
            }

            var list = new List<double>();
            for (var i = 0; i < beats.Length; i++)
            {
                if (level == 2 || ((i - anchor) % 2 == 0))
                {
                    list.Add(beats[i]);
                }
            }

            times = list;
        }

        var result = new List<double> { from };
        foreach (var t in times)
        {
            if (t > from + 0.25 && t < span - margin && t > result[^1] + (beatLength * 0.4))
            {
                result.Add(t);
            }
        }

        result.Add(span);
        return result;
    }

    private static List<Slot> CutSong(
        List<MediaItem> songItems,
        BeatAnalysis analysis,
        double span,
        double songStart,
        int songIndex,
        StyleProfile style,
        DirectorOptions options,
        HashSet<string> lockedSources,
        Dictionary<string, VideoPlan> videoPlans,
        Prng rng,
        double lead = 0,
        Func<MediaItem, double>? importance = null,
        Func<List<MediaItem>, List<MediaItem>>? pairUp = null,
        List<ExcludedMedia>? excluded = null)
    {
        var result = new List<Slot>();
        if (songItems.Count == 0)
        {
            return result;
        }

        // Two portrait photos that belong together are one item (a diptych) before the grid is chosen: the song needs fewer cells.
        if (pairUp is not null)
        {
            songItems = pairUp(songItems);
        }

        // Pick the coarsest grid that has at least one cell per item; otherwise drop photos.
        var level = 0;
        var grid = Grid(analysis, 0, span, lead);
        while (grid.Count - 1 < songItems.Count && level < 2)
        {
            level++;
            grid = Grid(analysis, level, span, lead);
        }

        var cellCount = grid.Count - 1;
        var items = songItems;
        if (cellCount < items.Count)
        {
            items = DropPhotos(items, cellCount, lockedSources, excluded);
        }

        // Beat mode: with a bar grid every shot would be a whole number of bars (5,0 s or 7,5 s and nothing in between). When the song has enough
        // beats, cut on the beat grid instead and let every shot hold a musical number of beats (see PhotoBeats).
        var beatMode = false;
        if (level == 0)
        {
            var beatGrid = Grid(analysis, 2, span, lead);
            if (beatGrid.Count - 1 >= items.Count * 3)
            {
                beatMode = true;
                grid = beatGrid;
                cellCount = grid.Count - 1;
                level = 2;
            }
        }

        var cellBars = level == 0 ? 1.0 : level == 1 ? 0.5 : 0.25;
        var cellLength = (span - lead) / cellCount;
        var bars = style.BarsFor(analysis.Bpm);

        var isDown = new bool[grid.Count];
        var downs = analysis.EffectiveDownbeats();
        var tolerance = 0.25 * 60.0 / analysis.Bpm;
        for (var g = 0; g < grid.Count; g++)
        {
            var near = BeatGrid.Nearest(downs, grid[g]);
            isDown[g] = !double.IsNaN(near) && Math.Abs(near - grid[g]) <= tolerance;
        }

        var list = new List<Item>();
        var position = 0;
        foreach (var m in items)
        {
            var item = new Item { Media = m };
            if (m.Kind == ClipKind.Video)
            {
                var segment = videoPlans.TryGetValue(m.Path, out var chosen) ? chosen.End - chosen.Start : Math.Min(m.Duration, options.MaxVideoSegment);
                item.Cells = Math.Max(1, (int)Math.Round(segment / cellLength));
                item.MaxCells = Math.Max(1, (int)Math.Floor(Math.Min(m.Duration, options.MaxVideoSegment * 1.5) / cellLength));
                item.Cells = Math.Min(item.Cells, item.MaxCells);
                item.Wanted = item.Cells;
            }
            else if (beatMode)
            {
                var stretch = SceneWeight.Of(m);
                var beats = PhotoBeats(bars, stretch, importance?.Invoke(m) ?? 0.5, analysis, grid, isDown, Math.Min(position, grid.Count - 1), rng);
                item.Wanted = beats;
                item.Cells = (int)Math.Round(beats);
                item.MinCells = Math.Max(3, (int)Math.Round(3 * Math.Min(stretch, 1.5)));
                item.MaxCells = (int)Math.Ceiling(((4 * bars.Max) + 4) * stretch);
            }
            else
            {
                var wantedBars = rng.NextInt(bars.Min, bars.Max);
                var stretch = SceneWeight.Of(m);
                item.Cells = Math.Max(1, (int)Math.Ceiling(wantedBars * stretch / cellBars));
                item.MaxCells = Math.Max(1, (int)Math.Ceiling(bars.Max * stretch / cellBars));
                item.Wanted = item.Cells;
            }

            position += item.Cells;
            list.Add(item);
        }

        if (beatMode)
        {
            ScaleToSpan(list, cellCount);
        }

        FitCells(list, cellCount, rng);
        if (beatMode)
        {
            AlignToHalfBars(list, isDown);
        }

        var index = 0;
        foreach (var item in list)
        {
            // Never past the end of the grid: when even one cell per item is too many (locked scenes and videos are never dropped) the last items get no time.
            var start = grid[Math.Min(index, grid.Count - 1)];
            index += item.Cells;
            var end = grid[Math.Min(index, grid.Count - 1)];
            result.Add(new Slot { Media = item.Media, Start = songStart + start, End = songStart + end, Song = songIndex, Bpm = analysis.Bpm, Plan = videoPlans.GetValueOrDefault(item.Media.Path) });
        }

        return result;
    }

    private static List<MediaItem> DropPhotos(List<MediaItem> items, int keep, HashSet<string> lockedSources, List<ExcludedMedia>? excluded)
    {
        var drop = items.Count - keep;
        var photoIndexes = Enumerable.Range(0, items.Count)
            .Where(i => items[i].Kind == ClipKind.Photo && !lockedSources.Contains(items[i].Path))
            .ToList();
        drop = Math.Min(drop, photoIndexes.Count);
        var removed = new HashSet<int>();
        for (var k = 0; k < drop; k++)
        {
            removed.Add(photoIndexes[(int)(((k + 0.5) * photoIndexes.Count) / drop)]);
        }

        var result = new List<MediaItem>();
        for (var i = 0; i < items.Count; i++)
        {
            if (!removed.Contains(i))
            {
                result.Add(items[i]);
            }
        }

        var kept = result.Take(keep).ToList();
        if (excluded is not null)
        {
            // Every photo that does not get a beat goes to the "left out" list (both photos of a diptych), so the app can say why and bring it back.
            var shown = kept.ToHashSet();
            foreach (var m in items.Where(m => !shown.Contains(m)))
            {
                foreach (var dropped in m.Companion is { } c ? new[] { m, c } : new[] { m })
                {
                    excluded.Add(new ExcludedMedia(dropped.Path, dropped.Kind, new List<string> { $"{InsightSelection.DroppedEvenly} the beats of the song (at most one scene per beat)" }));
                }
            }
        }

        return kept;
    }

    /// <summary>How much a photo deserves to be held, 0..1 (0.5 without analysis): its quality, with a bonus for people.</summary>
    private static double Importance(PhotoInsight? insight)
    {
        return insight is null ? 0.5 : Math.Clamp((InsightSelection.Score(insight) - 0.35) / 0.7, 0, 1);
    }

    /// <summary>
    /// Beats a photo is held on the beat grid. Deterministic per seed, and musical rather than a fixed number of bars:
    /// the range comes from the style (a bar is 4 beats, so 1-2 bars = 4-12 beats, 2-3 bars = 6-16), a draw inside it is moved towards
    /// the long end for a good photo and towards the short end where the music is energetic, whole half-bars are preferred (even beat counts),
    /// a shot that starts on a downbeat is, most of the time, stretched or shortened to end exactly on the next phrase end (every 8 bars) when
    /// that is within reach (the phrase-end hold), and a panorama gets its time factor on top so it is never the first to be shortened.
    /// </summary>
    private static double PhotoBeats(
        (int Min, int Max) bars,
        double stretch,
        double importance,
        BeatAnalysis analysis,
        List<double> grid,
        bool[] isDown,
        int position,
        Prng rng)
    {
        var low = Math.Max(4, (4 * bars.Min) - 2);
        var high = (4 * bars.Max) + 4;
        var draw = rng.NextDouble();
        var phrase = rng.NextDouble();
        var energy = EnergyAt(analysis, grid[position]);
        var u = Math.Clamp(draw + (0.35 * (importance - 0.5)) - (energy is { } e ? 0.3 * (e - 0.5) : 0), 0, 0.999);
        var beats = low + (2 * (int)(u * (((high - low) / 2) + 1)));

        // Downbeats counted from the start of the cut: every eighth one closes a phrase.
        var bar = 0;
        for (var g = 0; g < position && g < isDown.Length; g++)
        {
            if (isDown[g])
            {
                bar++;
            }
        }

        if (position < isDown.Length && isDown[position] && phrase < 0.6)
        {
            var toPhrase = (8 - (bar % 8)) % 8 * 4;
            if (toPhrase >= low && toPhrase <= high + 4)
            {
                beats = toPhrase;
            }
        }

        return beats * stretch;
    }

    /// <summary>Energy of the song around <paramref name="t"/> (0..1 relative to its loudest point), or null without analysis data.</summary>
    private static double? EnergyAt(BeatAnalysis analysis, double t)
    {
        if (analysis.Energy.Count == 0)
        {
            return null;
        }

        var max = analysis.Energy.Max(p => p.V);
        if (max <= 0)
        {
            return null;
        }

        var nearest = analysis.Energy.OrderBy(p => Math.Abs(p.T - t)).First();
        return nearest.V / max;
    }

    /// <summary>Scales the wanted beats of the photos so that, with the videos, they roughly fill the grid (the exact fit is done by <see cref="FitCells"/>).</summary>
    private static void ScaleToSpan(List<Item> items, int cellCount)
    {
        var fixedCells = items.Where(i => i.IsVideo).Sum(i => i.Cells);
        var wanted = items.Where(i => !i.IsVideo).Sum(i => i.Wanted);
        if (wanted <= 0)
        {
            return;
        }

        var factor = Math.Clamp((cellCount - fixedCells) / wanted, 0.5, 2.0);
        foreach (var item in items.Where(i => !i.IsVideo))
        {
            item.Wanted *= factor;
            item.Cells = Math.Max(item.MinCells, (int)Math.Round(item.Wanted / 2) * 2);
            item.MaxCells = Math.Max(item.MaxCells, (int)Math.Ceiling(item.Wanted * 1.5));
        }
    }

    /// <summary>
    /// Moves a cut that fell on a weak beat (1 or 3 of the bar counting from 0, i.e. not a downbeat or the middle of the bar) by at most two beats onto the nearest
    /// strong one while both neighbours keep their limits, so the sum of cells does not change. Cuts on beat 3 are fine: that is what gives 6- and 10-beat shots.
    /// </summary>
    private static void AlignToHalfBars(List<Item> items, bool[] isDown)
    {
        var strong = new bool[isDown.Length];
        var since = 0;
        for (var g = 0; g < isDown.Length; g++)
        {
            since = isDown[g] ? 0 : since + 1;
            strong[g] = since % 4 == 0 || since % 4 == 2;
        }

        var boundary = 0;
        for (var i = 0; i < items.Count - 1; i++)
        {
            boundary += items[i].Cells;
            if (boundary >= strong.Length || strong[boundary])
            {
                continue;
            }

            foreach (var shift in new[] { 1, -1, 2, -2 })
            {
                var target = boundary + shift;
                if (target < 0 || target >= strong.Length || !strong[target])
                {
                    continue;
                }

                var left = items[i].Cells + shift;
                var right = items[i + 1].Cells - shift;
                if (left < items[i].MinCells || right < items[i + 1].MinCells || left > items[i].MaxCells || right > items[i + 1].MaxCells)
                {
                    continue;
                }

                items[i].Cells = left;
                items[i + 1].Cells = right;
                boundary = target;
                break;
            }
        }
    }

    /// <summary>
    /// Adjust the per-item cell counts so they add up to exactly <paramref name="cellCount"/>. Cells are taken from (or given to) the shot that is
    /// furthest above (below) what it wanted in proportion, so a panorama or a held photo is not the first to be shortened.
    /// </summary>
    private static void FitCells(List<Item> items, int cellCount, Prng rng)
    {
        const int LargeExcess = 10000;

        double Ratio(Item i)
        {
            return i.Cells / Math.Max(0.5, i.Wanted);
        }

        var sum = items.Sum(i => i.Cells);
        if (sum - cellCount > LargeExcess)
        {
            // A big library over a long song asks for many times the cells the grid has: every shot is scaled down in proportion first,
            // so the one-by-one fit below only fine-tunes (and stays fast). Smaller excesses go straight to the one-by-one fit, as they always did.
            var factor = (double)cellCount / sum;
            foreach (var item in items)
            {
                item.Cells = Math.Max(1, (int)Math.Floor(item.Cells * factor));
            }

            sum = items.Sum(i => i.Cells);
        }

        while (sum > cellCount)
        {
            var photos = items.Where(i => !i.IsVideo && i.Cells > i.MinCells).ToList();
            var pool = photos.Count > 0 ? photos : items.Where(i => i.Cells > 1).ToList();
            if (pool.Count == 0)
            {
                break;
            }

            var max = pool.Max(Ratio);
            var candidates = pool.Where(i => Ratio(i) >= max - 1e-9).ToList();
            rng.Pick(candidates).Cells--;
            sum--;
        }

        while (sum < cellCount)
        {
            var pool = items.Where(i => i.Cells < i.MaxCells).ToList();
            if (pool.Count == 0)
            {
                // Everything is at its preferred maximum: relax the cap on photos (or the last item).
                pool = items.Where(i => !i.IsVideo).ToList();
                if (pool.Count == 0)
                {
                    pool = new List<Item> { items[^1] };
                }
            }

            var min = pool.Min(Ratio);
            var candidates = pool.Where(i => Ratio(i) <= min + 1e-9).ToList();
            rng.Pick(candidates).Cells++;
            sum++;
        }
    }

    // ---- clips and transitions ----

    private static List<Clip> BuildClips(List<Slot> slots, StyleProfile style, DirectorOptions options, double crossfade, Prng rng, DirectorInsights? insights, Dictionary<string, string> notes, double introTransition = 0, Dictionary<string, Transition>? lockedTransitions = null)
    {
        var count = slots.Count;
        var catalog = TransitionCatalog.Default;
        var d = new double[Math.Max(0, count - 1)];
        var names = new string[Math.Max(0, count - 1)];
        var held = new Transition?[Math.Max(0, count - 1)];

        string? previousName = null;
        for (var k = 0; k < count - 1; k++)
        {
            var beatLength = 60.0 / slots[k].Bpm;
            var crossSong = slots[k].Song != slots[k + 1].Song;
            double length;
            if (crossSong)
            {
                length = Math.Max(crossfade * 0.75, style.TransitionSeconds.Min);
            }
            else
            {
                var beats = rng.NextDouble(style.TransitionBeats.Min, style.TransitionBeats.Max);
                length = Math.Clamp(beats * beatLength, style.TransitionSeconds.Min, style.TransitionSeconds.Max);
            }

            // Fixed transition time (0 = hard cut) replaces the automatic one; a locked transition keeps its own length.
            // The random draws above always happen, so switching the mode does not reshuffle the rest of the film.
            if (options.Timing.TransitionSeconds.Seconds is { } fixedLength)
            {
                length = fixedLength;
            }

            Transition? heldTransition = null;
            if (lockedTransitions is not null && lockedTransitions.TryGetValue(slots[k].Media.Path, out var found))
            {
                heldTransition = found;
                length = found.Duration;
            }

            var lenA = slots[k].End - slots[k].Start;
            var lenB = slots[k + 1].End - slots[k + 1].Start;
            length = Math.Min(length, 0.5 * Math.Min(lenA, lenB));
            d[k] = Round(length);
            names[k] = PickTransition(catalog, style, rng, previousName);
            if (heldTransition is not null)
            {
                names[k] = heldTransition.Name;
                held[k] = heldTransition;
            }

            previousName = names[k];
        }

        var clips = new List<Clip>();
        for (var i = 0; i < count; i++)
        {
            var slot = slots[i];
            var before = i > 0 ? d[i - 1] / 2 : introTransition / 2;
            var after = i < count - 1 ? d[i] / 2 : 0;
            var duration = Round((slot.End + after) - (slot.Start - before));
            var m = slot.Media;
            var isVideo = m.Kind == ClipKind.Video;
            var aspectRatio = (double)m.Width / Math.Max(1, m.Height);
            var outputRatio = (double)options.Output.Width / options.Output.Height;
            var panorama = isVideo ? PanoramaModes.Off : Panoramas.Of(m);
            var fit = !isVideo ? Panoramas.FitFor(m.Width, m.Height, options.Output, panorama) : (Math.Abs((aspectRatio / outputRatio) - 1.0) < 0.08 ? FitMode.Cover : FitMode.ContainBlur);

            var why = new List<string>();
            var inPoint = 0.0;
            var volume = 1.0;
            if (isVideo)
            {
                if (slot.Plan is { } plan)
                {
                    var visible = slot.End - slot.Start;
                    var planLength = plan.End - plan.Start;
                    var visibleIn = plan.Speech ? plan.Start : plan.Start + ((planLength - visible) / 2);
                    inPoint = Round(Math.Clamp(visibleIn - before, 0, Math.Max(0, m.Duration - duration)));
                    volume = plan.Speech ? 1.0 : 0.0;
                    why.AddRange(plan.Why);
                    why.Add(plan.Speech ? "original sound kept (speech); the music ducks under it" : "original sound muted (no speech)");
                }
                else
                {
                    var spare = Math.Max(0, m.Duration - duration);
                    inPoint = Round(rng.NextDouble() * spare * 0.8);
                }
            }

            KenBurns? kenBurns = null;
            PairSpec? pair = null;
            if (!isVideo && m.Companion is { } companion)
            {
                // A diptych: both photos fill half the frame, each framed for that half.
                var half = PairLayout.HalfOutput(options.Output);
                fit = FitMode.Cover;
                kenBurns = MakeClipKenBurns(rng, style, m, fit, half, insights?.Photo(m.Path), why, PanoramaModes.Off);
                var whyPair = new List<string>();
                var pairKenBurns = MakeClipKenBurns(rng, style, companion, FitMode.Cover, half, insights?.Photo(companion.Path), whyPair, PanoramaModes.Off);
                if (insights?.Photo(companion.Path) is { } companionInsight)
                {
                    whyPair.InsertRange(0, companionInsight.Reasons.Where(r => !r.StartsWith("excluded", StringComparison.Ordinal)));
                }

                whyPair.Insert(0, "Shown beside the previous portrait photo (taken close in time, same chapter)");
                why.Insert(0, PortraitPairs.PairedWhy);
                pair = new PairSpec
                {
                    Source = companion.Path,
                    SourceWidth = companion.Width,
                    SourceHeight = companion.Height,
                    KenBurns = pairKenBurns,
                    Fit = FitMode.Cover,
                    Place = PlaceOf(insights?.Meta(companion.Path)),
                    TakenAt = insights?.Meta(companion.Path)?.TakenAt,
                    Why = whyPair,
                };
                if (insights?.Photo(m.Path) is { } hostInsight)
                {
                    why.AddRange(hostInsight.Reasons.Where(r => !r.StartsWith("excluded", StringComparison.Ordinal)));
                    if (notes.TryGetValue(m.Path, out var hostNote))
                    {
                        why.Insert(0, hostNote);
                    }
                }
            }
            else if (!isVideo)
            {
                kenBurns = MakeClipKenBurns(rng, style, m, fit, options.Output, insights?.Photo(m.Path), why, panorama);
                if (insights?.Photo(m.Path) is { } insight)
                {
                    why.InsertRange(0, insight.Reasons.Where(r => !r.StartsWith("excluded", StringComparison.Ordinal)));
                    if (notes.TryGetValue(m.Path, out var note))
                    {
                        why.Insert(0, note);
                    }
                }
            }

            clips.Add(new Clip
            {
                Id = $"c{i + 1:D3}",
                Kind = m.Kind,
                Source = m.Path,
                SourceWidth = m.Width,
                SourceHeight = m.Height,
                In = inPoint,
                Duration = duration,
                Fit = fit,
                KenBurns = kenBurns,
                Pair = pair,
                Panorama = panorama == PanoramaModes.Off ? null : panorama,
                Transition = i < count - 1 ? new Transition { Name = names[i], Duration = d[i], Params = held[i]?.Params ?? new Dictionary<string, System.Text.Json.JsonElement>(), Locked = held[i] is not null } : null,
                HasAudio = isVideo && m.HasAudio,
                Volume = volume,
                Hdr = m.Hdr,
                Motion = isVideo ? null : MotionFor(m, options.MotionPhotos, slot.End - slot.Start, why),
                Why = why,
                Place = PlaceOf(insights?.Meta(m.Path)),
                TakenAt = insights?.Meta(m.Path)?.TakenAt,
            });
        }

        return clips;
    }

    /// <summary>
    /// The motion of a photo as the director leaves it. With the film option on, a clip that really moves gets the film's mode when the scene is long enough to play it
    /// and the others are set to still, so what the person sees is what the analysis found. With the option off the mode stays open (null: follows the film).
    /// </summary>
    internal static MotionSpec? MotionFor(MediaItem media, string? option, double visibleSeconds, List<string> why)
    {
        if (media.Motion is not { } spec)
        {
            return null;
        }

        var wanted = MotionModes.Normalize(option);
        if (wanted == MotionModes.Still)
        {
            return spec with { Mode = null };
        }

        if (spec.Moving != true)
        {
            why.Add("motion photo kept as a still (the clip is almost static or only shaky)");
            return spec with { Mode = MotionModes.Still };
        }

        var window = Timeline.MotionScenes.WindowFor(spec, wanted);
        var needed = wanted == MotionModes.Motion ? window.Seconds : window.Seconds + Timeline.MotionScenes.MinStillSeconds;
        if (visibleSeconds < needed)
        {
            why.Add("motion photo kept as a still (the scene is too short to play its clip)");
            return spec with { Mode = MotionModes.Still };
        }

        why.Add(wanted == MotionModes.Motion ? "motion photo: plays its clip" : "motion photo: plays its clip, then holds on the still");
        return spec with { Mode = wanted };
    }

    /// <summary>Place stamp of a clip from the analysis (null without a town).</summary>
    internal static ClipPlace? PlaceOf(ChapterMeta? meta)
    {
        return meta?.Place is { } p ? new ClipPlace(p.Name, p.Region, p.Country, meta.Lat, meta.Lon) : null;
    }

    public static string PickTransition(TransitionCatalog catalog, StyleProfile style, Prng rng, string? previous, TransitionPrefs? prefs = null)
    {
        prefs ??= TransitionPrefs.Current;
        var weights = new List<(string Name, double Weight)>();
        var anyBanned = false;
        foreach (var t in catalog.All)
        {
            if (t.Name == previous)
            {
                continue;
            }

            if (prefs.IsBanned(t))
            {
                anyBanned = true;
                continue;
            }

            var w = style.WeightOf(t);
            if (w > 0)
            {
                weights.Add((t.Name, w * prefs.Multiplier(t)));
            }
        }

        if (weights.Count == 0)
        {
            // Everything suitable is banned: a plain fade, unless the fade itself is banned too.
            var fade = catalog.All.FirstOrDefault(t => t.Name == TransitionPrefs.Fallback && t.Name != previous);
            if (anyBanned && fade is not null)
            {
                return fade.Name;
            }

            return catalog.All.First(t => t.Name != previous).Name;
        }

        var total = weights.Sum(x => x.Weight);
        var roll = rng.NextDouble() * total;
        foreach (var (name, weight) in weights)
        {
            roll -= weight;
            if (roll <= 0)
            {
                return name;
            }
        }

        return weights[^1].Name;
    }

    public static KenBurns MakeKenBurns(Prng rng, StyleProfile style)
    {
        var zoom = rng.NextDouble(style.ZoomMin, style.ZoomMax);
        var roll = rng.NextDouble();

        // Fractions of the available slack: -1 = window touches the left/top edge, +1 = right/bottom edge.
        double Frac() => rng.NextDouble(-0.7, 0.7);

        if (roll < 0.5)
        {
            return new KenBurns { From = Window(1.0, 0, 0), To = Window(1.0 + zoom, Frac(), Frac()), Easing = Easing.EaseInOut };
        }

        if (roll < 0.8)
        {
            return new KenBurns { From = Window(1.0 + zoom, Frac(), Frac()), To = Window(1.0, 0, 0), Easing = Easing.EaseInOut };
        }

        var z = 1.0 + (zoom * 0.9);
        var fy = rng.NextDouble(-0.5, 0.5);
        var horizontal = rng.NextDouble() < 0.5 ? 1.0 : -1.0;
        var fy2 = Math.Clamp(fy + rng.NextDouble(-0.2, 0.2), -0.8, 0.8);
        return new KenBurns { From = Window(z, -0.8 * horizontal, fy), To = Window(z, 0.8 * horizontal, fy2), Easing = Easing.EaseInOut };
    }

    /// <summary>Window with the given zoom whose centre sits at the given fraction of the available slack. Always inside [0,1].</summary>
    public static Rect Window(double zoom, double fx, double fy)
    {
        var size = 1.0 / zoom;
        var slack = (1.0 - size) / 2.0;
        var cx = 0.5 + (fx * slack);
        var cy = 0.5 + (fy * slack);
        return new Rect(Math.Round(cx - (size / 2), 4), Math.Round(cy - (size / 2), 4), Math.Round(size, 4), Math.Round(size, 4));
    }

    // ---- locks ----

    private static List<Clip> ApplyLocks(List<Clip> fresh, List<Clip> locked, StyleProfile style, uint repairSeed, bool pairing)
    {
        var result = new List<Clip>(fresh);
        var catalog = TransitionCatalog.Default;
        for (var i = 0; i < result.Count; i++)
        {
            var old = locked.FirstOrDefault(l => l.Source == result[i].Source && l.Kind == result[i].Kind);
            if (old is null)
            {
                continue;
            }

            var current = result[i];
            var transition = current.Transition;
            if (old.Transition is { Locked: true } lockedTransition && current.Transition is not null && catalog.Contains(lockedTransition.Name))
            {
                // The length was already fitted (and clamped to the neighbours) when the clips were built.
            transition = lockedTransition with { Duration = current.Transition.Duration };
            }

            // A locked diptych on a film that shows none any more is the left photo alone, framed again for the whole frame (its companion is a scene of its own).
            var split = old.Pair is not null && !pairing;
            result[i] = current with
            {
                Fit = split ? current.Fit : old.Fit,
                KenBurns = split ? current.KenBurns : old.KenBurns ?? current.KenBurns,
                Volume = old.Volume,
                In = old.In,
                Transition = transition,
                Locked = true,
                DurationLocked = old.DurationLocked,
                FaceBlur = old.FaceBlur ?? current.FaceBlur,
                Pair = split ? null : old.Pair,
                Depth3d = old.Depth3d,
            };
        }

        // Never the same transition twice in a row: re-pick unlocked duplicates.
        var rng = new Prng(repairSeed);
        for (var i = 1; i < result.Count - 1; i++)
        {
            var prev = result[i - 1].Transition;
            var cur = result[i].Transition;
            if (prev is not null && cur is not null && prev.Name == cur.Name && !cur.Locked)
            {
                result[i] = result[i] with { Transition = cur with { Name = PickTransition(catalog, style, rng, prev.Name) } };
            }
        }

        return result;
    }

    // ---- helpers ----

    public static double Round(double value)
    {
        return Math.Round(value, 3);
    }

    private static string CleanTitle(string file)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Replace('-', ' ').Trim();
        return name.Length == 0 ? "Chapter" : name;
    }
}
