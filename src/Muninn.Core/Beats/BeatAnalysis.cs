using Muninn.Core.Model;

namespace Muninn.Core.Beats;

public sealed record EnergyPoint(double T, double V);

/// <summary>Beat analysis of one song (see BEAT_ANALYSIS.md). Produced by an external tool (Python, beat_this/librosa).</summary>
public sealed record BeatAnalysis
{
    public int Version { get; init; } = 1;
    public string File { get; init; } = "";
    public double Duration { get; init; }
    public double Bpm { get; init; }
    public double[] Beats { get; init; } = Array.Empty<double>();
    public double[] Downbeats { get; init; } = Array.Empty<double>();
    public List<EnergyPoint> Energy { get; init; } = new();

    public const double FallbackBpm = 100;

    /// <summary>Constant 4/4 grid at 100 BPM, used when a song has no analysis.</summary>
    public static BeatAnalysis Fallback(string file, double duration)
    {
        return Grid(file, duration, FallbackBpm, 0);
    }

    /// <summary>The analysis when it can be cut on (a tempo and at least two beats), else the <see cref="Fallback"/> grid: a damaged analysis must not give one photo for the whole song.</summary>
    public static BeatAnalysis Usable(BeatAnalysis? analysis, string file, double duration)
    {
        return analysis is { Bpm: > 0 and < double.PositiveInfinity, Beats.Length: >= 2 } ? analysis : Fallback(file, duration);
    }

    public static BeatAnalysis Grid(string file, double duration, double bpm, double offset)
    {
        var beatLength = 60.0 / bpm;
        var beats = new List<double>();
        var downbeats = new List<double>();
        for (var i = 0; offset + (i * beatLength) < duration; i++)
        {
            var t = Math.Round(offset + (i * beatLength), 4);
            beats.Add(t);
            if (i % 4 == 0)
            {
                downbeats.Add(t);
            }
        }

        return new BeatAnalysis
        {
            File = file,
            Duration = duration,
            Bpm = bpm,
            Beats = beats.ToArray(),
            Downbeats = downbeats.ToArray(),
        };
    }

    public static BeatAnalysis Load(string path)
    {
        var analysis = ProjectJson.Deserialize<BeatAnalysis>(System.IO.File.ReadAllText(path));
        analysis.Validate();
        return analysis;
    }

    public void Validate()
    {
        if (Version != 1)
        {
            throw new InvalidDataException($"Unsupported beat analysis version {Version}.");
        }

        if (Bpm <= 0 || Beats.Length < 2)
        {
            throw new InvalidDataException("Beat analysis needs a positive bpm and at least two beats.");
        }
    }

    /// <summary>Downbeats, derived from every 4th beat when the analysis has none.</summary>
    public double[] EffectiveDownbeats()
    {
        if (Downbeats.Length > 0)
        {
            return Downbeats;
        }

        return Beats.Where((_, i) => i % 4 == 0).ToArray();
    }
}
