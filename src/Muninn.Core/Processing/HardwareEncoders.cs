using System.Diagnostics.CodeAnalysis;

namespace Muninn.Core.Processing;

/// <summary>Which video encoders the machine can really use. NVENC and VAAPI are tried with a one-frame test encode, so a listed but unusable encoder never gets picked.</summary>
public static class HardwareEncoders
{
    public const string Nvenc = "nvenc";
    public const string Vaapi = "vaapi";

    /// <summary>A failed probe is forgotten after a few minutes (a card that was busy or a driver that was still loading may work later); a success stays.</summary>
    internal static TimeSpan NegativeLifetime { get; set; } = TimeSpan.FromMinutes(3);

    private static readonly Dictionary<string, (string? Value, DateTime At)> Cache = new(StringComparer.Ordinal);

    /// <summary>ffmpeg encoder name for a codec ("h264" / "hevc") on a back end (null = software).</summary>
    public static string EncoderName(string codec, string? hardware)
    {
        var hevc = IsHevc(codec);
        return hardware switch
        {
            Nvenc => hevc ? "hevc_nvenc" : "h264_nvenc",
            Vaapi => hevc ? "hevc_vaapi" : "h264_vaapi",
            _ => hevc ? "libx265" : "libx264",
        };
    }

    public static bool IsHevc(string? codec)
    {
        return string.Equals(codec, "hevc", StringComparison.OrdinalIgnoreCase) || string.Equals(codec, "h265", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Turns a request ("auto", "nvenc", "vaapi", "none"/null) into the back end to use: "auto" picks the first one that really encodes
    /// (NVENC, then VAAPI) and falls back to software (null); an explicit back end that is not usable also falls back.
    /// </summary>
    public static string? Resolve(string? requested, string codec, Func<string, string, bool>? works = null)
    {
        works ??= TestEncode;
        var r = (requested ?? string.Empty).Trim().ToLowerInvariant();
        if (r is "" or "none" or "software" or "cpu")
        {
            return null;
        }

        var candidates = r == "auto" ? new[] { Nvenc, Vaapi } : new[] { r };
        foreach (var candidate in candidates)
        {
            if (candidate is Nvenc or Vaapi && works(candidate, codec))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>True when an encoder name appears in the output of <c>ffmpeg -encoders</c>.</summary>
    public static bool IsListed(string encodersOutput, string encoder)
    {
        return encodersOutput.Split('\n').Any(line =>
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && parts[0].StartsWith('V') && parts[1] == encoder;
        });
    }

    /// <summary>One-frame test encode at the real frame size (8K): a card whose encoder stops at 4K says so here instead of in the middle of the film.</summary>
    [SuppressMessage("Design", "CA1031", Justification = "Any failure of the test encode just means the back end is not usable at this size.")]
    public static bool AcceptsSize(string hardware, string codec, int width, int height)
    {
        var key = $"{hardware}|{codec}|{width}x{height}";
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var known) && (known.Value is not null || DateTime.UtcNow - known.At < NegativeLifetime))
            {
                return known.Value is not null;
            }
        }

        var ok = false;
        try
        {
            var args = new List<string> { "-v", "error", "-f", "lavfi", "-i", $"color=c=black:s={width}x{height}:r=25:d=0.2" };
            if (hardware == Vaapi)
            {
                args.InsertRange(0, new[] { "-vaapi_device", Environment.GetEnvironmentVariable("MUNINN_VAAPI_DEVICE") ?? "/dev/dri/renderD128" });
                args.AddRange(new[] { "-vf", "format=nv12,hwupload" });
            }

            args.AddRange(new[] { "-frames:v", "1", "-c:v", EncoderName(codec, hardware), "-f", "null", "-" });
            ok = ProcessRunner.RunAsync("ffmpeg", args).GetAwaiter().GetResult().ExitCode == 0;
        }
        catch (Exception)
        {
            ok = false;
        }

        lock (Cache)
        {
            Cache[key] = (ok ? hardware : null, DateTime.UtcNow);
        }

        return ok;
    }

    [SuppressMessage("Design", "CA1031", Justification = "Any failure of the test encode just means the back end is not usable.")]
    private static bool TestEncode(string hardware, string codec)
    {
        var key = hardware + "|" + codec;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var known) && (known.Value is not null || DateTime.UtcNow - known.At < NegativeLifetime))
            {
                return known.Value is not null;
            }
        }

        var ok = false;
        try
        {
            var encoder = EncoderName(codec, hardware);
            var args = new List<string> { "-v", "error", "-f", "lavfi", "-i", "color=c=black:s=640x360:r=25:d=0.2" };
            if (hardware == Vaapi)
            {
                args.InsertRange(0, new[] { "-vaapi_device", Environment.GetEnvironmentVariable("MUNINN_VAAPI_DEVICE") ?? "/dev/dri/renderD128" });
                args.AddRange(new[] { "-vf", "format=nv12,hwupload" });
            }

            args.AddRange(new[] { "-frames:v", "2", "-c:v", encoder, "-f", "null", "-" });
            var result = ProcessRunner.RunAsync("ffmpeg", args).GetAwaiter().GetResult();
            ok = result.ExitCode == 0;
        }
        catch (Exception)
        {
            ok = false;
        }

        lock (Cache)
        {
            Cache[key] = (ok ? hardware : null, DateTime.UtcNow);
        }

        return ok;
    }
}
