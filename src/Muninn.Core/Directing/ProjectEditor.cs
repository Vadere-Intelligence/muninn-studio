using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Localization;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>
/// Edits made by a UI (reordering, removing or adding clips, changing styles) leave the project JSON slightly inconsistent: a clip that moved to the end
/// still has a transition, a clip that moved to the middle has none. <see cref="Normalize"/> repairs that and applies hand-set lengths so the
/// <see cref="Retimer"/> can fit everything to the music again.
/// </summary>
public static class ProjectEditor
{
    /// <summary>Seconds a freshly created transition starts with (the retimer fits it to the music right after).</summary>
    private static double DefaultTransition(StyleProfile style)
    {
        return Director.Round((style.TransitionSeconds.Min + style.TransitionSeconds.Max) / 2);
    }

    /// <param name="durations">Visible seconds per clip id (sets the length lock); null unlocks the clip.</param>
    /// <param name="shuffleSeed">Re-picks every unlocked transition with the style weights.</param>
    /// <param name="style">New style (also re-picks the unlocked transitions).</param>
    public static Project Normalize(Project project, IReadOnlyDictionary<string, double?>? durations, long? shuffleSeed, string? style)
    {
        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.");
        if (film.Tracks.Visual.Count == 0)
        {
            // a film made by hand starts empty and may be emptied again; an automatic film always keeps at least one scene
            return film.Manual ? project : throw new ArgumentException("The film has no clips.");
        }

        var restyled = style is not null && !string.Equals(style, project.Style, StringComparison.OrdinalIgnoreCase);
        var profile = FilmThemes.Tune(StyleProfile.Get(style ?? project.Style), film.Theme);
        var catalog = TransitionCatalog.Default;
        var clips = film.Tracks.Visual.ToList();
        var reroll = shuffleSeed is not null || restyled;
        var rng = new Prng(shuffleSeed ?? project.Seed ^ 0x5EED);
        string? previous = null;
        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            if (i == clips.Count - 1)
            {
                clips[i] = clip with { Transition = null };
                continue;
            }

            var transition = clip.Transition;
            if (transition is null || !catalog.Contains(transition.Name))
            {
                // by hand, a new scene joins with a plain fade: the person chooses the effects, not the style
                transition = film.Manual
                    ? new Transition { Name = BlankProject.Transition, Duration = film.Timing.TransitionSeconds.Seconds ?? BlankProject.TransitionSeconds }
                    : new Transition { Name = Director.PickTransition(catalog, profile, rng, previous), Duration = DefaultTransition(profile) };
            }
            else if (reroll && !transition.Locked)
            {
                transition = transition with { Name = Director.PickTransition(catalog, profile, rng, previous), Params = new() };
            }
            else if (transition.Name == previous && !transition.Locked && !film.Manual)
            {
                // Two neighbours that ended up with the same effect after a move: re-pick this one.
                transition = transition with { Name = Director.PickTransition(catalog, profile, rng, previous), Params = new() };
            }

            previous = transition.Name;
            clips[i] = clip with { Transition = transition };
        }

        // Lot 6d projects kept speed, stabilise and freeze as flat fields: one set of fields now.
        for (var i = 0; i < clips.Count; i++)
        {
            clips[i] = Media.VideoFx.Migrated(clips[i]);
        }

        // A video turned a quarter turn is framed by its new shape.
        var outputRatio = (double)project.Output.Width / Math.Max(1, project.Output.Height);
        for (var i = 0; i < clips.Count; i++)
        {
            if (clips[i].Kind == ClipKind.Video && clips[i].Video is { Rotate: not 0 })
            {
                var (w, h) = Media.VideoFx.DisplaySize(clips[i]);
                var fit = Math.Abs(((double)w / Math.Max(1, h) / outputRatio) - 1.0) < 0.08 ? FitMode.Cover : FitMode.ContainBlur;
                clips[i] = clips[i] with { Fit = fit };
            }
        }

        var intro = film.Intro;
        var introHalf = intro is { Active: true } ? (intro.Transition?.Duration ?? 0) / 2 : 0;

        // The film is fitted to its music (the mode, or once): a time typed by hand becomes the scene's weight (what it would last at factor 1), so the fit keeps the proportion;
        // unlocking drops the weight and the scene takes the usual one again.
        var fitOn = film.Timing.FitToMusic || film.Timing.FitStamp is not null;
        var fitFactor = film.Timing.FitFactor is > 0 ? film.Timing.FitFactor.Value : 1.0;
        if (durations is not null)
        {
            // (once a fit is made of what the project says, the factor the others will have is known: the scene lasts what was typed)
            var next = fitOn && (!film.Timing.FitToMusic || film.TimedTo is { Arranged: true }) ? MusicFit.FactorWith(film, durations) : null;
            fitFactor = next ?? fitFactor;
            for (var i = 0; i < clips.Count; i++)
            {
                if (!durations.TryGetValue(clips[i].Id, out var wanted))
                {
                    continue;
                }

                if (wanted is null)
                {
                    clips[i] = clips[i] with { DurationLocked = false, Own = null, FitWeight = fitOn ? null : clips[i].FitWeight };
                    continue;
                }

                // a length that is not a number is ignored; one past what a project may hold is the longest it may hold
                if (!double.IsFinite(wanted.Value))
                {
                    continue;
                }

                var longest = clips[i].Kind == ClipKind.Video ? ProjectSanitizer.MaxVideoSeconds : ProjectSanitizer.MaxStillSeconds;
                wanted = Math.Min(wanted.Value, longest);

                var before = i > 0 ? (clips[i - 1].Transition?.Duration ?? 0) / 2 : introHalf;
                var after = i < clips.Count - 1 ? (clips[i].Transition?.Duration ?? 0) / 2 : 0;
                // a scene that plays the clip of a motion photo is never shorter than the clip
                var visible = Math.Max(Math.Max(0.5, wanted.Value), MotionScenes.MinVisible(film, clips[i]));
                var weight = fitOn && MusicFit.IsScalable(film, clips[i]) ? Director.Round(Math.Max(0.1, visible - MusicFit.FixedPart(film, clips[i])) / fitFactor) : clips[i].FitWeight;
                clips[i] = clips[i] with { Duration = Director.Round(visible + before + after), DurationLocked = true, Own = null, FitWeight = weight };
            }
        }

        // The same holds for a scene whose mode changed (a choice of the scene or of the film) after its length was set.
        for (var i = 0; i < clips.Count; i++)
        {
            var minimum = MotionScenes.MinVisible(film, clips[i]);
            if (minimum <= 0)
            {
                continue;
            }

            var before = i > 0 ? (clips[i - 1].Transition?.Duration ?? 0) / 2 : introHalf;
            var after = i < clips.Count - 1 ? (clips[i].Transition?.Duration ?? 0) / 2 : 0;
            if (clips[i].Duration - before - after < minimum - 0.001)
            {
                clips[i] = clips[i] with { Duration = Director.Round(minimum + before + after) };
            }
        }

        if (intro is not null)
        {
            var backdrop = clips.FirstOrDefault(c => c.Kind == ClipKind.Photo)?.Source;
            intro = intro with { Backdrop = backdrop };
        }

        // A video added by hand with sound needs the "original sound" track, which the director only creates when the first film had one.
        var audio = film.Tracks.Audio;
        if (clips.Any(c => (c.Kind == ClipKind.Video && c.HasAudio && c.Volume > 0) || c.Motion is { Sound: true, HasAudio: true }) && audio.All(t => t.Kind != AudioTrackKind.Original))
        {
            audio = audio.Concat(new[] { new AudioTrack { Id = "original", Kind = AudioTrackKind.Original, Volume = 1.0 } }).ToList();
        }

        var edited = film with { Tracks = film.Tracks with { Visual = clips, Audio = audio }, Intro = intro };
        return project with { Style = profile.Name, Films = project.Films.Select((f, i) => i == 0 ? edited : f).ToList() };
    }

    /// <summary>A clip for a photo or video the user adds by hand: same fit and framing rules as the director, a default transition and a note saying it was added by hand.</summary>
    /// <param name="insight">Face / saliency analysis of the photo: when given, the Ken Burns aims at it like the director's photos do.</param>
    /// <param name="manual">The film is made by hand (<see cref="Film.Manual"/>): the scene joins the next one with a plain fade, not with a transition of the style.</param>
    public static Clip CreateClip(MediaItem media, string id, string styleName, OutputSettings output, long seed, PhotoInsight? insight = null, string? theme = null, bool manual = false)
    {
        var style = FilmThemes.Tune(StyleProfile.Get(styleName), theme);
        var rng = new Prng(seed);
        var isVideo = media.Kind == ClipKind.Video;
        var aspect = (double)media.Width / Math.Max(1, media.Height);
        var outputRatio = (double)output.Width / output.Height;
        var panorama = isVideo ? PanoramaModes.Off : Panoramas.Of(media);
        var fit = isVideo ? (Math.Abs((aspect / outputRatio) - 1.0) < 0.08 ? FitMode.Cover : FitMode.ContainBlur) : Panoramas.FitFor(media.Width, media.Height, output, panorama);
        var why = new List<string> { Loc.T("core.editor.addedByYou") };
        var kenBurns = isVideo ? null : Director.MakeClipKenBurns(rng, style, media, fit, output, insight, why, panorama);
        if (isVideo && media.HasAudio)
        {
            why.Add("original sound kept; the music ducks under it");
        }

        return new Clip
        {
            Id = id,
            Kind = media.Kind,
            Source = media.Path,
            SourceWidth = media.Width,
            SourceHeight = media.Height,
            In = 0,
            Duration = isVideo ? Director.Round(Math.Clamp(media.Duration, 1.0, 8.0)) : Director.Round(style.PaceSeconds),
            Fit = fit,
            KenBurns = kenBurns,
            Panorama = panorama == PanoramaModes.Off ? null : panorama,
            Transition = manual
                ? new Transition { Name = BlankProject.Transition, Duration = BlankProject.TransitionSeconds }
                : new Transition { Name = Director.PickTransition(TransitionCatalog.Default, style, rng, null), Duration = DefaultTransition(style) },
            HasAudio = isVideo && media.HasAudio,
            Volume = isVideo && media.HasAudio ? 1.0 : 0.0,
            Hdr = media.Hdr,
            Motion = isVideo ? null : media.Motion,
            Why = why,
        };
    }

    /// <summary>Inserts new clips after the last existing clip captured before them (ties and unknown dates go to the end). <paramref name="whenOf"/> gives the capture time of a source.</summary>
    public static Project InsertByDate(Project project, IReadOnlyList<(MediaItem Media, Clip Clip)> added, Func<string, DateTimeOffset?> whenOf)
    {
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        foreach (var (media, clip) in added.OrderBy(a => CaptureClock.OrFileTime(a.Media.CapturedAt, a.Media.Modified)))
        {
            var when = CaptureClock.OrFileTime(media.CapturedAt, media.Modified);
            var index = clips.Count;
            for (var i = 0; i < clips.Count; i++)
            {
                if (whenOf(clips[i].Source) is { } other && other > when)
                {
                    index = i;
                    break;
                }
            }

            clips.Insert(index, clip);
        }

        var addedSources = added.Select(a => a.Media.Path).ToHashSet(StringComparer.Ordinal);
        var excluded = film.Excluded.Where(e => !addedSources.Contains(e.Source)).ToList();
        var edited = film with { Tracks = film.Tracks with { Visual = clips }, Excluded = excluded };
        return project with { Films = project.Films.Select((f, i) => i == 0 ? edited : f).ToList() };
    }

    /// <summary>
    /// Next clip id (<c>c001</c> style) given the ids in use: one past the highest, so an id that was freed (a scene removed or joined into another) is not given to a
    /// new scene, which would pick up the texts and overlays still anchored to the old one.
    /// </summary>
    public static string NextClipId(IEnumerable<string> used)
    {
        var highest = 0;
        foreach (var id in used)
        {
            if (id.Length > 1 && id[0] == 'c' && int.TryParse(id.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n))
            {
                highest = Math.Max(highest, n);
            }
        }

        return $"c{highest + 1:D3}";
    }

    /// <summary>
    /// The texts and overlays anchored to a scene that became part of another one hang on that one now, at the same moment of the film
    /// (offset by where the absorbed scene started), so they neither disappear nor jump to whatever scene gets the freed id later.
    /// </summary>
    /// <param name="moved">Absorbed scene → the scene it is in now and how much later it started than that one.</param>
    /// <param name="hostSeconds">Length of the new scene when it is shorter than the ones it takes the place of: what hung on them still plays inside it.</param>
    public static Film Reanchor(Film film, IReadOnlyDictionary<string, (string Host, double Offset)> moved, double? hostSeconds = null)
    {
        double StartIn(double start, double length, double offset)
        {
            var at = start + offset;
            return Director.Round(hostSeconds is { } room ? Math.Min(at, Math.Max(0, room - length)) : at);
        }

        var texts = film.TextItems.Select(t => t.Anchor == TextAnchor.Clip && t.ClipId is { } id && moved.TryGetValue(id, out var to)
            ? t with { ClipId = to.Host, Start = StartIn(t.Start, t.Duration, to.Offset) }
            : t).ToList();
        var overlays = film.Overlays.Select(o => o.Anchor == TextAnchor.Clip && o.ClipId is { } id && moved.TryGetValue(id, out var to)
            ? o with { ClipId = to.Host, Start = StartIn(o.Start, o.Duration, to.Offset) }
            : o).ToList();
        return film with { TextItems = texts, Overlays = overlays };
    }

    /// <summary>Every clip id the film uses or still refers to: its scenes and the scenes its texts and overlays are anchored to.</summary>
    public static IEnumerable<string> IdsInUse(Film film)
    {
        return film.Tracks.Visual.Select(c => c.Id)
            .Concat(film.TextItems.Select(t => t.ClipId).OfType<string>())
            .Concat(film.Overlays.Select(o => o.ClipId).OfType<string>());
    }
}

/// <summary>Plain-Spanish text for the reasons the director left a photo out.</summary>
public static class ExcludedReasons
{
    /// <summary>Reason the editor writes when a scene is taken out by hand, so it can be brought back from the "left out" list.</summary>
    public const string RemovedByUser = "removed by you";

    /// <summary>Reason written for the photos that were joined into a panorama (they come back from the "left out" list).</summary>
    public const string Stitched = "stitched into a panorama";

    /// <summary>The short video of an iPhone Live Photo: the photo is used, the video goes to the "left out" list.</summary>
    public const string LivePhoto = "live-photo";

    /// <summary>Two devices shot the same scene at the same moment (once their clocks are put right): the better one stays, the other is listed here.</summary>
    public const string BurstOtherDevice = "burst-device";

    public sealed record Described(string Code, string Text, string? DuplicateOf);

    public static Described Describe(string reason)
    {
        var r = reason.Trim();
        if (r == RemovedByUser)
        {
            return new Described("removed", Loc.T("core.reason.removed"), null);
        }

        if (r == Stitched)
        {
            return new Described("stitched", Loc.T("core.reason.stitched"), null);
        }

        // files that could not be used at all (see UnusableMediaException and AutoMontage)
        switch (r)
        {
            case "unreadable":
                return new Described("damaged", Loc.T("core.reason.unreadable"), null);
            case "empty-file":
                return new Described("damaged", Loc.T("core.reason.emptyFile"), null);
            case "audio-only":
                return new Described("audio-only", Loc.T("core.reason.audioOnly"), null);
            case "too-short":
                return new Described("short", Loc.T("core.reason.tooShort"), null);
            case "too-big":
                return new Described("too-big", Loc.T("core.reason.tooBig"), null);
            case "missing":
                return new Described("missing", Loc.T("core.reason.missing"), null);
            case LivePhoto:
                return new Described("live-photo", Loc.T("core.reason.livePhoto"), null);
        }

        if (r.StartsWith("excluded: looks like", StringComparison.Ordinal))
        {
            if (r.Contains("screenshot", StringComparison.Ordinal))
            {
                return new Described("screenshot", Loc.T("core.reason.screenshot"), null);
            }

            if (r.Contains("document", StringComparison.Ordinal))
            {
                return new Described("document", Loc.T("core.reason.document"), null);
            }

            if (r.Contains("meme", StringComparison.Ordinal))
            {
                return new Described("meme", Loc.T("core.reason.meme"), null);
            }

            return new Described("blank", Loc.T("core.reason.blank"), null);
        }

        if (r.StartsWith("excluded: damaged", StringComparison.Ordinal))
        {
            return new Described("damaged", Loc.T("core.reason.damaged"), null);
        }

        if (r.StartsWith("excluded: blurry", StringComparison.Ordinal))
        {
            return new Described("blurry", Loc.T("core.reason.blurry"), null);
        }

        if (r.StartsWith("excluded: too dark", StringComparison.Ordinal))
        {
            return new Described("dark", Loc.T("core.reason.dark"), null);
        }

        if (r.StartsWith("excluded: blown highlights", StringComparison.Ordinal))
        {
            return new Described("bright", Loc.T("core.reason.bright"), null);
        }

        if (r.StartsWith("excluded: poor exposure", StringComparison.Ordinal))
        {
            return new Described("exposure", Loc.T("core.reason.exposure"), null);
        }

        if (r.StartsWith("excluded: ", StringComparison.Ordinal) && r.Contains(" of ", StringComparison.Ordinal))
        {
            var kind = r["excluded: ".Length..r.IndexOf(' ', "excluded: ".Length)];
            var after = r[(r.IndexOf(" of ", StringComparison.Ordinal) + 4)..];
            var name = after.Contains(" (", StringComparison.Ordinal) ? after[..after.IndexOf(" (", StringComparison.Ordinal)] : after;
            if (kind == BurstOtherDevice)
            {
                return new Described(BurstOtherDevice, Loc.T("core.reason.otherDevice"), name);
            }

            return kind == "burst"
                ? new Described("burst", Loc.T("core.reason.burst"), name)
                : new Described("duplicate", Loc.T("core.reason.duplicate"), name);
        }

        if (r.StartsWith(InsightSelection.DroppedEvenly, StringComparison.Ordinal))
        {
            // Ranked by the analysis (the reason quotes the score), or simply no room left (no analysis, or one scene per beat at most).
            return new Described("low-score", Loc.T(r.Contains("score", StringComparison.Ordinal) ? "core.reason.lowScore" : "core.reason.noRoom"), null);
        }

        return new Described("other", Loc.T("core.reason.other"), null);
    }
}
