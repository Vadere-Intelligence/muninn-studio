using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>
/// «Ajustar a la música»: makes the film exactly as long as its music by stretching or shrinking the photos and / or the transitions
/// proportionally. Videos, the opening slide and text overlays never change length.
/// <para>
/// The film lasts <c>lead + sum of the visible slots</c> (a transition overlaps the two slots it joins, so on its own it adds nothing).
/// Every scene that scales has a base weight (<see cref="Clip.FitWeight"/>, the visible seconds it had when the fit started or the time the person gave it)
/// and its slot is <c>weight x factor</c>; transitions have a weight too (<see cref="Transition.FitWeight"/>). The weights are never changed by the fit,
/// only the factors are solved from the music, so fitting twice gives the same film and repeated edits never drift.
/// </para>
/// <list type="bullet">
/// <item><c>both</c> and <c>photos</c>: slots = weight x f (each clamped to 1..30 s); f is solved so the slots add up to the music.
/// In <c>both</c> the transitions use the same factor (capped); in <c>photos</c> they keep their normal rule.</item>
/// <item><c>transitions</c>: a photo keeps its hold (its slot minus the halves of its transitions); the transitions are scaled and, because they take
/// time between two holds, change the length. The visible slots of the photos move by the halves of the neighbouring transitions.</item>
/// </list>
/// </summary>
public static class MusicFit
{
    /// <summary>Shortest slot of a photo, map or collage, in seconds.</summary>
    public const double MinPhotoSeconds = 1.0;

    /// <summary>Longest slot of a photo, map or collage, in seconds.</summary>
    public const double MaxPhotoSeconds = 30.0;

    /// <summary>Longest transition the fit produces, in seconds.</summary>
    public const double MaxTransitionSeconds = 6.0;

    /// <summary>Difference (seconds) under which the film counts as exactly as long as the music.</summary>
    public const double Tolerance = 0.05;

    /// <summary>The result of <see cref="Solve"/>.</summary>
    /// <param name="Slots">Visible seconds of every clip.</param>
    /// <param name="Transitions">Length of every transition when the scope scales them (<c>both</c>, <c>transitions</c>); null for <c>photos</c> (the normal rule applies).</param>
    /// <param name="PhotoFactor">Slot / weight of the photos (for <c>transitions</c> it is 1).</param>
    /// <param name="TransitionFactor">Length / weight of the transitions.</param>
    /// <param name="Miss">Film length minus music length, seconds: above zero the film is longer than the music could make it shorter.</param>
    public sealed record Plan(double[] Slots, double[]? Transitions, double PhotoFactor, double TransitionFactor, double Miss);

    /// <param name="weights">Per clip: the base visible seconds of a scalable scene, or the fixed visible seconds of a video.</param>
    /// <param name="scalable">Per clip: true for photos, maps and collages.</param>
    /// <param name="transitionWeights">Base length of the transition after every clip but the last.</param>
    /// <param name="introHalf">Half of the opening slide's transition (it lies over the first clip and never scales).</param>
    /// <param name="available">Music length minus the lead.</param>
    /// <param name="fixedPart">Per clip, optional: seconds at the start of a scalable scene that never scale (the clip of a motion photo that goes on to hold the still). Its weight is then only the still part.</param>
    /// <param name="fixedTransitions">Per transition, optional: true for a hard cut, which never scales and stays 0.</param>
    public static Plan Solve(IReadOnlyList<double> weights, IReadOnlyList<bool> scalable, IReadOnlyList<double> transitionWeights, double introHalf, double available, string scope, IReadOnlyList<double>? fixedPart = null, IReadOnlyList<bool>? fixedTransitions = null)
    {
        var n = weights.Count;
        scope = FitScopes.Normalize(scope);
        var slots = new double[n];
        var fixedSum = 0.0;
        var weightSum = 0.0;
        double Own(int i) => fixedPart is not null && i < fixedPart.Count ? Math.Max(0, fixedPart[i]) : 0;
        // the shortest the scalable part of a scene can be: a photo needs a second, the still after a clip a little less
        double Floor(int i) => Own(i) > 0 ? Math.Min(MinPhotoSeconds, Timeline.MotionScenes.MinStillSeconds) : MinPhotoSeconds;
        for (var i = 0; i < n; i++)
        {
            if (scalable[i])
            {
                weightSum += weights[i];
                fixedSum += Own(i);
            }
            else
            {
                slots[i] = weights[i];
                fixedSum += weights[i];
            }
        }

        if (scope == FitScopes.Transitions)
        {
            return SolveTransitions(weights, scalable, transitionWeights, introHalf, available, slots, fixedSum - Enumerable.Range(0, n).Where(i => scalable[i]).Sum(Own), fixedPart, fixedTransitions);
        }

        double Total(double f)
        {
            var sum = fixedSum;
            for (var i = 0; i < n; i++)
            {
                if (scalable[i])
                {
                    sum += Math.Clamp(weights[i] * f, Floor(i), MaxPhotoSeconds);
                }
            }

            return sum;
        }

        double factor;
        if (weightSum <= 0)
        {
            factor = 1.0;
        }
        else if (Total(0) >= available)
        {
            factor = Math.Max(0.0, (available - fixedSum) / weightSum);
        }
        else if (Total(1e6) <= available)
        {
            factor = Math.Max(0.0, (available - fixedSum) / weightSum);
        }
        else
        {
            double lo = 0, hi = 1e6;
            for (var k = 0; k < 200; k++)
            {
                var mid = (lo + hi) / 2;
                if (Total(mid) < available)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            factor = (lo + hi) / 2;
        }

        var film = fixedSum - Enumerable.Range(0, n).Where(i => scalable[i]).Sum(Own);
        for (var i = 0; i < n; i++)
        {
            if (scalable[i])
            {
                slots[i] = Own(i) + Math.Clamp(weights[i] * factor, Floor(i), MaxPhotoSeconds);
                film += slots[i];
            }
        }

        double[]? transitions = null;
        if (scope == FitScopes.Both)
        {
            transitions = new double[transitionWeights.Count];
            for (var k = 0; k < transitions.Length; k++)
            {
                transitions[k] = IsFixed(fixedTransitions, k) ? Math.Max(0, Math.Min(transitionWeights[k], 0.5 * Math.Min(slots[k], slots[k + 1]))) : CapTransition(transitionWeights[k] * factor, slots[k], slots[k + 1]);
            }
        }

        return new Plan(slots, transitions, factor, factor, film - available);
    }

    private static bool IsFixed(IReadOnlyList<bool>? fixedTransitions, int k)
    {
        return fixedTransitions is not null && k < fixedTransitions.Count && fixedTransitions[k];
    }

    /// <summary>A transition never lasts more than the maximum or more than half of the shorter of the two slots it joins.</summary>
    public static double CapTransition(double wanted, double slotA, double slotB)
    {
        return Math.Max(0, Math.Min(Math.Min(wanted, MaxTransitionSeconds), 0.5 * Math.Min(slotA, slotB)));
    }

    private static Plan SolveTransitions(IReadOnlyList<double> weights, IReadOnlyList<bool> scalable, IReadOnlyList<double> u, double introHalf, double available, double[] slots, double fixedSum, IReadOnlyList<double>? fixedPart, IReadOnlyList<bool>? fixedTransitions)
    {
        var n = weights.Count;
        // the clip of a motion photo takes the transition into the scene: only the half after it moves the still
        bool Hybrid(int i) => scalable[i] && fixedPart is not null && i < fixedPart.Count && fixedPart[i] > 0;

        // Hold of a photo: its base slot minus the halves of its base transitions (never less than a quarter of the slot).
        var hold = new double[n];
        for (var i = 0; i < n; i++)
        {
            if (scalable[i])
            {
                var before = Hybrid(i) ? 0 : i == 0 ? introHalf : u[i - 1] / 2;
                var after = i == n - 1 ? 0 : u[i] / 2;
                hold[i] = Math.Max(weights[i] - before - after, 0.25 * weights[i]);
            }
        }

        // A transition fits inside its neighbours: two thirds of a photo's hold (its slot grows with the transition), half of a video's slot.
        var cap = new double[u.Count];
        for (var k = 0; k < cap.Length; k++)
        {
            double Room(int i)
            {
                return scalable[i] ? hold[i] * 2.0 / 3.0 : 0.5 * weights[i];
            }

            cap[k] = Math.Min(MaxTransitionSeconds, Math.Min(Room(k), Room(k + 1)));
        }

        double Length(int k, double g)
        {
            return IsFixed(fixedTransitions, k) ? Math.Max(0, u[k]) : Math.Max(0, Math.Min(u[k] * g, cap[k]));
        }

        double Fill(double g, bool write)
        {
            var sum = fixedSum;
            for (var i = 0; i < n; i++)
            {
                if (!scalable[i])
                {
                    continue;
                }

                var before = Hybrid(i) ? 0 : i == 0 ? introHalf : Length(i - 1, g) / 2;
                var after = i == n - 1 ? 0 : Length(i, g) / 2;
                var slot = hold[i] + before + after + (Hybrid(i) ? fixedPart![i] : 0);
                if (write)
                {
                    slots[i] = slot;
                }

                sum += slot;
            }

            return sum;
        }

        double g;
        if (Fill(0, false) >= available)
        {
            g = 0;
        }
        else if (Fill(1e6, false) <= available)
        {
            g = 1e6;
        }
        else
        {
            double lo = 0, hi = 1e6;
            for (var k = 0; k < 200; k++)
            {
                var mid = (lo + hi) / 2;
                if (Fill(mid, false) < available)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            g = (lo + hi) / 2;
        }

        var film = Fill(g, true);
        var transitions = new double[u.Count];
        for (var k = 0; k < transitions.Length; k++)
        {
            transitions[k] = Length(k, g);
        }

        var reported = g >= 1e6 ? 1.0 : g;
        return new Plan(slots, transitions, 1.0, reported, film - available);
    }

    /// <summary>Seconds of music as played: every song's used length minus the crossfade into the next one.</summary>
    public static double MusicSeconds(AudioTrack? music)
    {
        if (music is null || music.Songs.Count == 0)
        {
            return 0;
        }

        var crossfade = music.Songs.Count > 1 ? music.Crossfade : 0;
        return Math.Max(0, music.Songs.Sum(s => s.Duration) - ((music.Songs.Count - 1) * crossfade));
    }

    /// <summary>
    /// The factor of a film that is fitted again with some scenes at the lengths typed for them: what the other photos have to be multiplied by to fill the rest of the music.
    /// Null when they cannot (or only the transitions are scaled): then a typed length only keeps its proportion to the others.
    /// </summary>
    internal static double? FactorWith(Film film, IReadOnlyDictionary<string, double?> typed)
    {
        var music = MusicSeconds(film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music));
        if (music <= 0 || FitScopes.Normalize(film.Timing.FitScope) == FitScopes.Transitions)
        {
            return null;
        }

        var clips = film.Tracks.Visual;
        var visible = ClipTimes.Visible(film);
        double? Typed(Clip clip) => typed.GetValueOrDefault(clip.Id) is { } seconds && double.IsFinite(seconds) ? seconds : null;
        var others = clips.Select(c => IsScalable(film, c) && Typed(c) is null).ToList();
        var known = clips.Where((c, i) => others[i] && c.FitWeight is > 0).Select(c => c.FitWeight!.Value).ToList();
        if (known.Count == 0)
        {
            return null;
        }

        var weights = clips.Select((c, i) => others[i] ? c.FitWeight is > 0 ? c.FitWeight.Value : known.Average() : Typed(c) ?? visible[i]).ToList();
        var fixedPart = clips.Select((c, i) => others[i] ? FixedPart(film, c) : 0).ToList();
        var plan = Solve(weights, others, new double[Math.Max(0, clips.Count - 1)], 0, music - ClipTimes.Lead(film), FitScopes.Photos, fixedPart);
        return plan.PhotoFactor > 0.001 && Math.Abs(plan.Miss) < Tolerance ? plan.PhotoFactor : null;
    }

    /// <summary>Why the fit cannot be exact, if it cannot.</summary>
    public enum Problem
    {
        None,

        /// <summary>The film is longer than the music even with the photos at their shortest and the videos alone are longer than the music.</summary>
        VideosLongerThanMusic,

        /// <summary>The film is longer than the music even with the photos at their shortest (the videos alone fit).</summary>
        PhotosBelowMinimum,

        /// <summary>The film is shorter than the music even with the photos at their longest.</summary>
        MusicTooLong,
    }

    /// <summary>What the fit of a film looks like now. A pure function of the film: nothing is stored.</summary>
    public sealed record FitReport(bool Active, string Scope, double MusicSeconds, double FilmSeconds, double Miss, double VideoSeconds, int Photos, double Shortest, double Longest, Problem Problem, int PhotosToDrop);

    public static FitReport Report(Film film)
    {
        var music = film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music && t.Songs.Count > 0);
        var clips = film.Tracks.Visual;
        var visible = ClipTimes.Visible(film);
        var lead = ClipTimes.Lead(film);
        var musicSeconds = MusicSeconds(music);
        var filmSeconds = clips.Count == 0 ? 0 : TimelineResolver.TotalDuration(film);
        var videos = 0.0;
        var photos = 0;
        var floors = 0.0;
        for (var i = 0; i < clips.Count; i++)
        {
            if (IsScalable(film, clips[i]))
            {
                photos++;
                var own = FixedPart(film, clips[i]);
                videos += own;
                floors += own > 0 ? Math.Min(MinPhotoSeconds, Timeline.MotionScenes.MinStillSeconds) : MinPhotoSeconds;
            }
            else
            {
                videos += visible[i];
            }
        }

        var shortest = lead + videos + floors;
        var longest = lead + videos + (photos * MaxPhotoSeconds);
        var miss = filmSeconds - musicSeconds;
        var problem = Problem.None;
        var toDrop = 0;
        if (music is not null && clips.Count > 0)
        {
            if (miss > Tolerance && shortest > musicSeconds + Tolerance)
            {
                problem = lead + videos > musicSeconds + Tolerance ? Problem.VideosLongerThanMusic : Problem.PhotosBelowMinimum;
                if (problem == Problem.PhotosBelowMinimum)
                {
                    toDrop = (int)Math.Ceiling((shortest - musicSeconds - Tolerance) / MinPhotoSeconds);
                }
            }
            else if (miss < -Tolerance && longest < musicSeconds - Tolerance)
            {
                problem = Problem.MusicTooLong;
            }
        }

        return new FitReport(film.Timing.FitToMusic, FitScopes.Normalize(film.Timing.FitScope), musicSeconds, filmSeconds, miss, videos, photos, shortest, longest, problem, toDrop);
    }

    /// <summary>Photos, maps and collages scale; videos never do.</summary>
    public static bool IsScalable(Clip clip)
    {
        return clip.Kind != ClipKind.Video;
    }

    /// <summary>
    /// As <see cref="IsScalable(Clip)"/>, knowing what the film does with motion photos: a motion photo that is only its clip (<c>motion</c>) keeps its length like a video;
    /// one that goes on to hold the still scales, but only after its clip (see <see cref="FixedPart"/>).
    /// </summary>
    public static bool IsScalable(Film film, Clip clip)
    {
        return clip.Kind != ClipKind.Video && !Timeline.MotionScenes.IsRigid(film, clip);
    }

    /// <summary>Seconds at the start of a scalable scene that never scale: the clip of a motion photo that holds the still afterwards.</summary>
    public static double FixedPart(Film film, Clip clip)
    {
        return IsScalable(film, clip) ? Timeline.MotionScenes.FixedSeconds(film, clip) : 0;
    }
}
