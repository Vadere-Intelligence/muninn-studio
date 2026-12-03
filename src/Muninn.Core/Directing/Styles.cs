namespace Muninn.Core.Directing;

/// <summary>Tuning of one montage style: pacing, Ken Burns and the weighted transition pool.</summary>
public sealed record StyleProfile
{
    public required string Name { get; init; }

    /// <summary>Crossfade between songs, seconds.</summary>
    public double Crossfade { get; init; }

    /// <summary>Longest time a single photo may stay on screen (the music is trimmed rather than stretching photos beyond it).</summary>
    public double MaxShot { get; init; }

    /// <summary>Pleasant seconds per photo in automatic mode: the film is not stretched beyond what the pictures need at this pace.</summary>
    public double PaceSeconds { get; init; } = 5.0;

    /// <summary>Photo length in bars for slow (&lt;100 BPM), medium and fast (&gt;=130 BPM) songs.</summary>
    public (int Min, int Max) BarsSlow { get; init; }
    public (int Min, int Max) BarsMid { get; init; }
    public (int Min, int Max) BarsFast { get; init; }

    /// <summary>Transition length in beats, clamped to seconds.</summary>
    public (double Min, double Max) TransitionBeats { get; init; }
    public (double Min, double Max) TransitionSeconds { get; init; }

    public double ZoomMin { get; init; }
    public double ZoomMax { get; init; }

    /// <summary>Tag weights. A weight of 0 on any tag bans the transition.</summary>
    public required Dictionary<string, double> TagWeights { get; init; }
    public Dictionary<string, double> NameWeights { get; init; } = new();
    public double DefaultWeight { get; init; } = 0.5;

    public (int Min, int Max) BarsFor(double bpm)
    {
        if (bpm < 100)
        {
            return BarsSlow;
        }

        return bpm >= 130 ? BarsFast : BarsMid;
    }

    /// <summary>Weight of each mask wipe: <see cref="TransitionCatalog.MaskFamilyWeight"/> shared by the whole family.</summary>
    private static readonly double CortinillaWeight = TransitionCatalog.MaskFamilyWeight / Math.Max(1, TransitionCatalog.Default.All.Count(x => x.Family == TransitionCatalog.MaskFamily));

    public double WeightOf(TransitionInfo t)
    {
        if (GlobalBans.Contains(t.Name))
        {
            return 0;
        }

        if (t.Family == TransitionCatalog.MaskFamily)
        {
            // Wipes driven by a mask are a pack of ~40: together they weigh as much as one ordinary transition, whatever the style or theme.
            return CortinillaWeight;
        }

        if (NameWeights.TryGetValue(t.Name, out var byName))
        {
            return byName;
        }

        var best = -1.0;
        foreach (var tag in t.Tags)
        {
            if (TagWeights.TryGetValue(tag, out var w))
            {
                if (w <= 0)
                {
                    return 0;
                }

                best = Math.Max(best, w);
            }
        }

        return best < 0 ? DefaultWeight : best;
    }

    private static readonly HashSet<string> GlobalBans = new(StringComparer.Ordinal)
    {
        "cannabisleaf", "CrazyParametricFun", "StereoViewer", "DoomScreenTransition", "Drop_Zone_Flicker",
        "old_tv_lost_signal", "TVStatic", "StaticFade", "static_wipe", "StripDatamoshGlitch", "parametric_glitch",
    };

    public static IReadOnlyList<string> Names => new[] { "soft", "travel", "energetic" };

    public static StyleProfile Get(string name)
    {
        return name.ToLowerInvariant() switch
        {
            "soft" => Soft,
            "travel" => Travel,
            "energetic" => Energetic,
            _ => throw new ArgumentException($"Unknown style '{name}'. Use soft, travel or energetic."),
        };
    }

    public static readonly StyleProfile Soft = new()
    {
        Name = "soft",
        Crossfade = 4.0,
        MaxShot = 9,
        PaceSeconds = 5.5,
        BarsSlow = (2, 4),
        BarsMid = (2, 3),
        BarsFast = (1, 2),
        TransitionBeats = (2, 3),
        TransitionSeconds = (0.8, 1.8),
        ZoomMin = 0.06,
        ZoomMax = 0.12,
        DefaultWeight = 0.3,
        NameWeights = new() { ["fade"] = 6, ["dissolve"] = 3, ["fadecolor"] = 1, ["crosswarp"] = 2, ["Dreamy"] = 2 },
        TagWeights = new()
        {
            ["fade"] = 3, ["blend"] = 2, ["blur"] = 2, ["light-leak"] = 1.5, ["zoom"] = 0.8, ["slide"] = 0.5, ["wipe"] = 0.4,
            ["wave"] = 0.6, ["page"] = 0.4,
            ["glitch"] = 0, ["retro"] = 0, ["psychedelic"] = 0, ["static"] = 0, ["scanlines"] = 0, ["datamosh"] = 0,
            ["shatter"] = 0, ["kaleidoscope"] = 0, ["pixelate"] = 0, ["mosaic"] = 0, ["noise"] = 0.2, ["fire"] = 0,
            ["chromatic"] = 0, ["flicker"] = 0, ["heart"] = 0, ["star"] = 0, ["dots"] = 0, ["cards"] = 0, ["3d"] = 0.2,
            ["flip"] = 0.2, ["distort"] = 0.1, ["melt"] = 0,
        },
    };

    public static readonly StyleProfile Travel = new()
    {
        Name = "travel",
        Crossfade = 3.0,
        MaxShot = 7,
        PaceSeconds = 4.5,
        BarsSlow = (2, 3),
        BarsMid = (1, 3),
        BarsFast = (1, 2),
        TransitionBeats = (1, 2),
        TransitionSeconds = (0.5, 1.3),
        ZoomMin = 0.07,
        ZoomMax = 0.15,
        DefaultWeight = 0.5,
        NameWeights = new() { ["fade"] = 2 },
        TagWeights = new()
        {
            ["slide"] = 3, ["push"] = 2.5, ["zoom"] = 2, ["wipe"] = 1.5, ["fade"] = 1.5, ["blend"] = 1, ["rotate"] = 0.8,
            ["3d"] = 1, ["page"] = 1, ["blur"] = 1, ["light-leak"] = 1, ["flip"] = 0.8, ["split"] = 1.2, ["circle"] = 0.8,
            ["glitch"] = 0, ["retro"] = 0, ["psychedelic"] = 0, ["static"] = 0, ["scanlines"] = 0, ["datamosh"] = 0,
            ["kaleidoscope"] = 0, ["shatter"] = 0, ["heart"] = 0, ["star"] = 0, ["cards"] = 0, ["chromatic"] = 0,
            ["flicker"] = 0, ["fire"] = 0, ["noise"] = 0.2, ["melt"] = 0, ["distort"] = 0.2, ["pixelate"] = 0.2, ["dots"] = 0.2,
        },
    };

    public static readonly StyleProfile Energetic = new()
    {
        Name = "energetic",
        Crossfade = 2.0,
        MaxShot = 5,
        PaceSeconds = 3.0,
        BarsSlow = (1, 2),
        BarsMid = (1, 2),
        BarsFast = (1, 1),
        TransitionBeats = (0.5, 1),
        TransitionSeconds = (0.3, 0.8),
        ZoomMin = 0.08,
        ZoomMax = 0.16,
        DefaultWeight = 0.8,
        NameWeights = new() { ["fade"] = 0.4 },
        TagWeights = new()
        {
            ["zoom"] = 3, ["slide"] = 3, ["rotate"] = 2, ["wipe"] = 2, ["flash"] = 2, ["glitch"] = 1.5, ["distort"] = 1,
            ["shape"] = 1, ["pixelate"] = 1, ["spin"] = 2, ["flip"] = 1.5, ["3d"] = 1.5, ["split"] = 1.5, ["grid"] = 1.2,
            ["fade"] = 0.4, ["blend"] = 0.8, ["psychedelic"] = 0, ["datamosh"] = 0, ["cards"] = 0, ["heart"] = 0, ["star"] = 0.3,
        },
    };
}
