using System.Globalization;
using Muninn.Core.Looks;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// «Fotos en 3D automáticas»: which photos of a film the director shows as a 3D photo. Only the ones where it will look good: a clear foreground against a clearly
/// farther background (the depth map splits in two), a subject that is a piece of its own and does not fill the frame, and a photo that is not a panorama, a document,
/// a screenshot or a flat scene. At most one scene in every <see cref="MinSpacing"/>, never two in a row. Pure: the facts of each photo come from the caller.
/// </summary>
public static class Depth3dDirector
{
    /// <summary>The 3D scenes are at least this many scenes apart (one in every four at most; never two in a row).</summary>
    public const int MinSpacing = 4;

    /// <summary>A camera move needs time to be seen: shorter scenes stay flat.</summary>
    public const double MinSeconds = 2.5;

    /// <summary>What the scene says about why it is in 3D (the app turns the English sentence into the language of its interface).</summary>
    public const string AutoWhy = "Shown as a 3D photo (clear foreground against the background)";

    /// <summary>A depth map with a clear foreground: the near part is 10 to 60 % of the frame, in one piece, mostly clear of the border (at most 30 % of the border ring), a clean two-level split (Otsu separation at least 0.85) and far from the background.</summary>
    public static bool IsGoodCandidate(Depth3dFacts facts)
    {
        return facts.ForegroundShare is >= 0.10 and <= 0.60
            && facts.BorderShare <= 0.30
            && facts.Separation >= 0.85
            && facts.Gap >= 0.35
            && facts.MainShare >= 0.60
            && facts.Contrast >= 0.25;
    }

    /// <summary>How good a candidate is (higher is better), to choose between neighbours.</summary>
    public static double Score(Depth3dFacts facts)
    {
        var size = 1 - (Math.Abs(facts.ForegroundShare - 0.30) / 0.30);
        return (0.4 * facts.Separation) + (0.3 * Math.Clamp(facts.Gap, 0, 1)) + (0.2 * facts.MainShare) + (0.1 * Math.Clamp(size, 0, 1)) - (0.2 * facts.BorderShare);
    }

    /// <summary>A scene the director may turn into a 3D photo: a plain photo on its own, long enough, not pinned and not a strip (panorama, 360°).</summary>
    /// <param name="visibleSeconds">How long the scene is seen on its own (without the transitions at its ends); its whole duration when not given.</param>
    public static bool CanBe3d(Film film, Clip clip, double? visibleSeconds = null)
    {
        if (clip.Kind != ClipKind.Photo || !Depth3dPolicy.Compatible(clip) || clip.Depth3d is not null || clip.Locked || clip.DurationLocked)
        {
            return false;
        }

        if ((visibleSeconds ?? clip.Duration) < MinSeconds || PortraitPairs.PlaysMotion(film, clip) || clip.Motion is not null)
        {
            return false;
        }

        var aspect = PortraitPairs.EffectiveAspect(clip.SourceWidth, clip.SourceHeight, clip.Look);
        if (aspect is < 0.5 or > 2.0 || Panoramas.Detect(clip.Source, clip.SourceWidth, clip.SourceHeight) != PanoramaModes.Off)
        {
            return false;
        }

        return !clip.Why.Any(w => w.Contains("screenshot", StringComparison.OrdinalIgnoreCase) || w.Contains("document", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The scenes (indices into <paramref name="clips"/>) that get 3D: the best candidates first, none closer than <see cref="MinSpacing"/> scenes to another (a 3D scene already in the film counts).</summary>
    public static IReadOnlyList<int> Choose(Film film, IReadOnlyList<Clip> clips, Func<string, Depth3dFacts?> factsOf)
    {
        var taken = Enumerable.Range(0, clips.Count).Where(i => clips[i].Depth3d is { Enabled: true }).ToList();
        var visible = ClipTimes.Visible(film with { Tracks = film.Tracks with { Visual = clips.ToList() } });
        var candidates = new List<(int Index, double Score)>();
        for (var i = 0; i < clips.Count; i++)
        {
            if (CanBe3d(film, clips[i], visible[i]) && factsOf(clips[i].Source) is { } facts && IsGoodCandidate(facts))
            {
                candidates.Add((i, Score(facts)));
            }
        }

        var chosen = new List<int>();
        foreach (var (index, _) in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Index))
        {
            if (taken.All(t => Math.Abs(t - index) >= MinSpacing) && chosen.All(c => Math.Abs(c - index) >= MinSpacing))
            {
                chosen.Add(index);
            }
        }

        chosen.Sort();
        return chosen;
    }

    /// <summary>
    /// Film 0 with «Fotos en 3D automáticas» on (<paramref name="enabled"/>) or off. On: the setting is written and the scenes that qualify get <see cref="Clip.Depth3d"/> (marked
    /// <see cref="Depth3dSpec.Auto"/>); the ones the person set by hand are never touched. Off: only the automatic ones are taken away. Lengths and cuts are not changed.
    /// </summary>
    public static Project Apply(Project project, bool enabled, Func<string, Depth3dFacts?> factsOf)
    {
        if (project.Films.Count == 0)
        {
            return project;
        }

        var film = project.Films[0];
        var clips = film.Tracks.Visual;
        var result = clips.ToList();
        if (enabled)
        {
            // The film may have changed since the last run: an automatic 3D scene that became too short, or that a removal put next to another 3D scene, goes flat again.
            clips = Revalidate(film, factsOf);
            result = clips.ToList();
            var chosen = Choose(film, clips, factsOf);
            foreach (var i in chosen)
            {
                var motion = Depth3dMotions.All[(int)((uint)StableHash(clips[i].Source, project.Seed) % Depth3dMotions.All.Count)];
                result[i] = clips[i] with
                {
                    Depth3d = new Depth3dSpec { Auto = true, Motion = motion },
                    Why = clips[i].Why.Prepend(AutoWhy).ToList(),
                };
            }
        }
        else
        {
            for (var i = 0; i < result.Count; i++)
            {
                if (result[i].Depth3d is { Auto: true })
                {
                    result[i] = result[i] with { Depth3d = null, Why = result[i].Why.Where(w => w != AutoWhy).ToList() };
                }
            }
        }

        var changed = film with { Tracks = film.Tracks with { Visual = result }, Depth3dAuto = enabled ? true : null };
        return project with { Films = project.Films.Select((f, i) => i == 0 ? changed : f).ToList() };
    }

    /// <summary>
    /// The scenes of the film with every automatic 3D scene checked again: it stays 3D while it is long enough (seen on its own) and no closer than <see cref="MinSpacing"/>
    /// to a 3D scene the person set or to a better automatic one (the earlier one when there are no facts to compare). The ones the person set are never touched.
    /// </summary>
    private static List<Clip> Revalidate(Film film, Func<string, Depth3dFacts?> factsOf)
    {
        var clips = film.Tracks.Visual.ToList();
        var visible = ClipTimes.Visible(film);
        var kept = Enumerable.Range(0, clips.Count).Where(i => clips[i].Depth3d is { Enabled: true, Auto: not true }).ToList();
        var automatic = Enumerable.Range(0, clips.Count)
            .Where(i => clips[i].Depth3d is { Auto: true })
            .OrderByDescending(i => factsOf(clips[i].Source) is { } facts ? Score(facts) : double.MinValue)
            .ThenBy(i => i)
            .ToList();
        foreach (var i in automatic)
        {
            if (visible[i] >= MinSeconds && kept.All(k => Math.Abs(k - i) >= MinSpacing))
            {
                kept.Add(i);
                continue;
            }

            clips[i] = clips[i] with { Depth3d = null, Why = clips[i].Why.Where(w => w != AutoWhy).ToList() };
        }

        return clips;
    }

    /// <summary>
    /// <see cref="Apply"/> with the facts measured by the installed depth model (cached per photo, so only photos that can be 3D scenes are measured). Without the model nothing
    /// is proposed (the setting is still written when turned on, and the scenes are proposed the next time it runs with the model).
    /// </summary>
    public static async Task<Project> ApplyAsync(Project project, bool enabled, string cacheDir, Action<int, int>? progress, CancellationToken ct)
    {
        if (project.Films.Count == 0 || !enabled || PhotoDepth3ds.Default is not { Available: true } probe)
        {
            return Apply(project, enabled, _ => null);
        }

        var film = project.Films[0];
        var visible = ClipTimes.Visible(film);
        var sources = film.Tracks.Visual.Where((c, i) => (CanBe3d(film, c, visible[i]) || c.Depth3d is { Auto: true }) && File.Exists(c.Source)).Select(c => c.Source).Distinct(StringComparer.Ordinal).ToList();
        var facts = new Dictionary<string, Depth3dFacts>(StringComparer.Ordinal);
        for (var i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(i, sources.Count);
            try
            {
                if (await probe.AnalyseAsync(sources[i], cacheDir, ct).ConfigureAwait(false) is { } measured)
                {
                    facts[sources[i]] = measured;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // a photo that cannot be measured simply stays flat
            }
        }

        progress?.Invoke(sources.Count, sources.Count);
        return Apply(project, true, source => facts.GetValueOrDefault(source));
    }

    /// <summary>Same input, same answer: the move of each photo does not depend on the run.</summary>
    private static int StableHash(string text, long seed)
    {
        var h = (int)(seed & 0x7fffffff);
        foreach (var c in text.ToLower(CultureInfo.InvariantCulture))
        {
            h = unchecked((h * 31) + c);
        }

        return h & 0x7fffffff;
    }
}
