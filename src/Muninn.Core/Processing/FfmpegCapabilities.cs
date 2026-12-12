namespace Muninn.Core.Processing;

/// <summary>
/// The filters the ffmpeg in use was built with, asked once (<c>ffmpeg -filters</c>). Some builds lack optional libraries (the macOS one has no
/// libvidstab), so a feature that needs one is reported as unavailable instead of failing, or being skipped in silence, half way through an export.
/// </summary>
public static class FfmpegCapabilities
{
    /// <summary>The filters the pipeline uses that are not in every build, by the feature that needs them.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Features = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["stabilize"] = new[] { "vidstabdetect", "vidstabtransform" },
        ["hdr"] = new[] { "zscale", "tonemap" },
        ["voiceDenoise"] = new[] { "arnndn" },
    };

    private static readonly object Sync = new();
    private static HashSet<string>? _filters;
    private static bool _asked;
    private static readonly HashSet<string> Missing = new(StringComparer.Ordinal);

    /// <summary>Replaceable by tests: the names of the filters, or null when ffmpeg cannot be asked (everything is then assumed to be there).</summary>
    public static Func<IReadOnlyCollection<string>?> ListFilters { get; set; } = AskFfmpeg;

    /// <summary>Forgets what was learnt (tests, or after the ffmpeg in use changed).</summary>
    public static void Reset()
    {
        lock (Sync)
        {
            _filters = null;
            _asked = false;
            Missing.Clear();
        }
    }

    /// <summary>True when the filter exists, or when ffmpeg could not be asked (a run will then say what is wrong).</summary>
    public static bool HasFilter(string name)
    {
        lock (Sync)
        {
            if (Missing.Contains(name))
            {
                return false;
            }

            if (!_asked)
            {
                _asked = true;
                var list = ListFilters();
                _filters = list is null ? null : new HashSet<string>(list, StringComparer.Ordinal);
            }

            return _filters is null || _filters.Contains(name);
        }
    }

    /// <summary>A run said the filter does not exist ("Filter not found"): it is not tried again until the app restarts.</summary>
    public static void MarkMissing(string name)
    {
        lock (Sync)
        {
            Missing.Add(name);
        }
    }

    /// <summary>vid.stab is there (both passes).</summary>
    public static bool CanStabilize => Has("stabilize");

    /// <summary>Whether every filter of a feature in <see cref="Features"/> exists.</summary>
    public static bool Has(string feature)
    {
        return Features.TryGetValue(feature, out var filters) && filters.All(HasFilter);
    }

    /// <summary>Feature name to availability, for <c>server.info</c>.</summary>
    public static IReadOnlyDictionary<string, bool> Report()
    {
        return Features.Keys.ToDictionary(k => k, Has, StringComparer.Ordinal);
    }

    /// <summary>
    /// The filter names of an <c>ffmpeg -filters</c> listing (" TSC name  V->V  description"). Only ffmpeg 7 and later put a dashed line under the
    /// legend, so the filter lines are told by their shape: flags, a name and an input-to-output column. The legend lines ("T.. = Timeline support")
    /// have no such column.
    /// </summary>
    public static List<string> ParseFilters(string listing)
    {
        var names = new List<string>();
        foreach (var raw in listing.Split('\n'))
        {
            var line = raw.Trim();
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && parts[2].Contains("->", StringComparison.Ordinal))
            {
                names.Add(parts[1]);
            }
        }

        return names;
    }

    private static IReadOnlyCollection<string>? AskFfmpeg()
    {
        try
        {
            var result = ProcessRunner.RunAsync("ffmpeg", new[] { "-hide_banner", "-filters" }).GetAwaiter().GetResult();
            if (result.ExitCode != 0)
            {
                return null;
            }

            var names = ParseFilters(result.StdOut);
            return names.Count == 0 ? null : names;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }
}
