using System.Globalization;
using Muninn.Core.Model;

namespace Muninn.Core.Pipeline;

/// <summary>ffmpeg filter pieces of the audio editing: noise reduction, voice presets and volume envelopes.</summary>
public static class AudioFx
{
    public const string VoiceClear = "voice-clear";
    public const string Warm = "warm";

    /// <summary>Known voice presets (id, Spanish label).</summary>
    public static IReadOnlyList<(string Id, string Label)> Presets { get; } = new[]
    {
        (VoiceClear, "Voz clara"),
        (Warm, "Voz cálida"),
    };

    /// <summary>Finds the RNNoise model for <c>arnndn</c>. Replaceable by tests; null = not installed (the filter falls back to <c>afftdn</c>).</summary>
    public static Func<string?> RnnoiseModel { get; set; } = FindRnnoiseModel;

    private static string F(double v)
    {
        return v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    public static string? FindRnnoiseModel()
    {
        var dirs = new List<string>();
        var env = Environment.GetEnvironmentVariable("MUNINN_MODELS");
        if (!string.IsNullOrWhiteSpace(env))
        {
            dirs.Add(env);
        }

        dirs.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-tools", "models"));
        foreach (var dir in dirs)
        {
            var path = System.IO.Path.Combine(dir, "rnnoise-bd.rnnn");
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Escapes a path for a filter option (colon, backslash and quote have a meaning in filtergraphs).</summary>
    public static string EscapePath(string path)
    {
        return path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(":", "\\:", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
    }

    /// <summary>Noise reduction: the neural RNNoise filter when its model is installed, a spectral denoiser otherwise.</summary>
    public static string Denoise()
    {
        var model = RnnoiseModel();
        return model is null ? "afftdn=nr=14:nf=-38:tn=1" : $"arnndn=m={EscapePath(model)}:mix=0.95";
    }

    /// <summary>EQ and compression of a voice preset; null for an unknown name.</summary>
    public static string? Preset(string? name)
    {
        return name switch
        {
            VoiceClear => "highpass=f=90,equalizer=f=250:t=q:w=1:g=-2,equalizer=f=3200:t=q:w=1.4:g=3,acompressor=threshold=0.1:ratio=3:attack=15:release=250:makeup=2.5,alimiter=limit=0.89:level=disabled",
            Warm => "highpass=f=70,equalizer=f=160:t=q:w=1:g=2.5,equalizer=f=5500:t=q:w=1.2:g=-2.5,acompressor=threshold=0.12:ratio=2.5:attack=20:release=300:makeup=2,alimiter=limit=0.89:level=disabled",
            _ => null,
        };
    }

    /// <summary>The cleaning chain of a clip or track (noise first, then the preset), or null when there is none.</summary>
    public static string? Clean(bool denoise, string? enhance)
    {
        var parts = new List<string>();
        if (denoise)
        {
            parts.Add(Denoise());
        }

        if (Preset(enhance) is { } preset)
        {
            parts.Add(preset);
        }

        return parts.Count == 0 ? null : string.Join(',', parts);
    }

    /// <summary>
    /// Straight-line volume curve through the keyframes as a <c>volume</c> filter (time in seconds from the start of the stream it is applied to).
    /// Null when there are fewer than two usable points. Before the first and after the last point the gain stays at that point's value.
    /// </summary>
    public static string? Envelope(IReadOnlyList<VolumePoint>? points)
    {
        if (points is null || points.Count < 2)
        {
            return null;
        }

        var p = points.Where(x => double.IsFinite(x.Time) && double.IsFinite(x.Gain)).OrderBy(x => x.Time).Select(x => (T: Math.Max(0, x.Time), G: Math.Clamp(x.Gain, 0, 4))).ToList();
        if (p.Count < 2)
        {
            return null;
        }

        // Nested if(lt(t,t1), line0, if(lt(t,t2), line1, ... last gain)).
        var expr = F(p[^1].G);
        for (var i = p.Count - 2; i >= 0; i--)
        {
            var (t0, g0) = p[i];
            var (t1, g1) = p[i + 1];
            var span = Math.Max(0.001, t1 - t0);
            var segment = i == 0 ? $"if(lt(t,{F(t0)}),{F(g0)},{F(g0)}+({F(g1 - g0)})*(t-{F(t0)})/{F(span)})" : $"{F(g0)}+({F(g1 - g0)})*(t-{F(t0)})/{F(span)}";
            expr = $"if(lt(t,{F(t1)}),{segment},{expr})";
        }

        return $"volume=volume='{expr}':eval=frame";
    }

    /// <summary>Gain of the keyframes at a time (what the filter does), for the app's drawing and for tests.</summary>
    public static double GainAt(IReadOnlyList<VolumePoint> points, double time)
    {
        if (points.Count == 0)
        {
            return 1;
        }

        var p = points.OrderBy(x => x.Time).ToList();
        if (time <= p[0].Time)
        {
            return p[0].Gain;
        }

        for (var i = 0; i < p.Count - 1; i++)
        {
            if (time < p[i + 1].Time)
            {
                var span = Math.Max(0.001, p[i + 1].Time - p[i].Time);
                return p[i].Gain + ((p[i + 1].Gain - p[i].Gain) * (time - p[i].Time) / span);
            }
        }

        return p[^1].Gain;
    }

    /// <summary>Fade in and out as filters. The fade out needs the played length (<paramref name="length"/> &gt; 0).</summary>
    public static IEnumerable<string> Fades(double fadeIn, double fadeOut, double length)
    {
        if (fadeIn > 0.005)
        {
            yield return $"afade=t=in:d={F(fadeIn)}";
        }

        if (fadeOut > 0.005 && length > 0)
        {
            var d = Math.Min(fadeOut, length);
            yield return $"afade=t=out:st={F(Math.Max(0, length - d))}:d={F(d)}";
        }
    }

    /// <summary>Attribution lines of everything in the film that asks for one (CC BY music and sounds), without repeats, in order of appearance.</summary>
    public static List<string> Credits(Film film)
    {
        var lines = new List<string>();
        void Add(string? credit)
        {
            if (!string.IsNullOrWhiteSpace(credit) && !lines.Contains(credit, StringComparer.Ordinal))
            {
                lines.Add(credit);
            }
        }

        foreach (var track in film.Tracks.Audio)
        {
            foreach (var song in track.Songs)
            {
                Add(song.Credit);
            }

            foreach (var clip in track.Clips.OrderBy(c => c.Start))
            {
                Add(clip.Credit);
            }
        }

        return lines;
    }
}
