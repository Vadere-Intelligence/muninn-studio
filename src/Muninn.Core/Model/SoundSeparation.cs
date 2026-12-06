namespace Muninn.Core.Model;

/// <summary>
/// «Separar sonido» of a video scene: the levels of the three parts the scene's own sound is split into (voices, music, and noise and ambience).
/// 1 is the sound as filmed, 0 removes the part, up to <see cref="SoundSeparationSettings.MaxGain"/> raises it. At 1 / 1 / 1 the scene is not processed at all.
/// The split itself is made once per source file and range (see <c>Muninn.Core.Media.SoundStems</c>) and the stems are mixed back at these levels.
/// </summary>
public sealed record SoundSeparation
{
    public double Voices { get; init; } = 1;

    public double Music { get; init; } = 1;

    /// <summary>Everything that is neither voice nor music: wind, traffic, crowd hum, room noise.</summary>
    public double Noise { get; init; } = 1;

    /// <summary>True when the three levels are 1: the sound plays as it is, with no processing and the same ffmpeg arguments as a scene without this record.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsIdentity => SoundSeparationSettings.IsOne(Voices) && SoundSeparationSettings.IsOne(Music) && SoundSeparationSettings.IsOne(Noise);

    /// <summary>The levels inside 0..<see cref="SoundSeparationSettings.MaxGain"/> (not a number counts as 1), rounded to the step of the sliders.</summary>
    public SoundSeparation Clamped()
    {
        return new SoundSeparation { Voices = SoundSeparationSettings.Clamp(Voices), Music = SoundSeparationSettings.Clamp(Music), Noise = SoundSeparationSettings.Clamp(Noise) };
    }
}

/// <summary>One of the quick settings next to the sliders.</summary>
public sealed record SoundSeparationPreset(string Id, double Voices, double Music, double Noise);

/// <summary>Fixed tuning of the sound separation. <see cref="Version"/> is part of the cache key, so a new model or a new split never serves old stems.</summary>
public static class SoundSeparationSettings
{
    /// <summary>Version of the model and of the music / noise split. «sep1» = HTDemucs 4 stems (voices = vocals, the rest split by stationarity).</summary>
    public const string Version = "sep1";

    public const double MaxGain = 1.5;

    /// <summary>Step of the sliders (percent points / 100).</summary>
    public const double Step = 0.01;

    public static IReadOnlyList<SoundSeparationPreset> Presets { get; } = new[]
    {
        new SoundSeparationPreset("voices-only", 1, 0, 0),
        new SoundSeparationPreset("no-music", 1, 0, 1),
        new SoundSeparationPreset("no-noise", 1, 1, 0),
        new SoundSeparationPreset("original", 1, 1, 1),
    };

    public static bool IsOne(double v)
    {
        return Math.Abs(v - 1) < 0.0005;
    }

    public static double Clamp(double v)
    {
        if (!double.IsFinite(v))
        {
            return 1;
        }

        return Math.Round(Math.Clamp(v, 0, MaxGain) / Step) * Step;
    }

    /// <summary>The id of the preset that has these levels, or null.</summary>
    public static string? PresetOf(SoundSeparation? s)
    {
        if (s is null)
        {
            return "original";
        }

        return Presets.FirstOrDefault(p => Math.Abs(p.Voices - s.Voices) < 0.0005 && Math.Abs(p.Music - s.Music) < 0.0005 && Math.Abs(p.Noise - s.Noise) < 0.0005)?.Id;
    }
}
