using System.Text.Json;
using Muninn.Core.Audio;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Localization;

namespace Muninn.Core.Media;

/// <summary>A run of neighbouring photos that overlap like the frames of one panorama (indices into the list that was asked about).</summary>
public sealed record PanoramaGroup(IReadOnlyList<int> Indices);

public sealed record StitchResult(bool Ok, int Width, int Height, string? Error);

/// <summary>
/// "Unir en panorámica": finds bursts of overlapping shots and joins them with OpenCV's stitcher (SIFT features, RANSAC, bundle adjustment,
/// seam blending), through <c>tools/stitch/stitch.py</c> run by the python of <c>&lt;tools&gt;/stitch-env</c> (<c>pip install opencv-python-headless</c>).
/// Without that environment the feature is simply not offered.
/// </summary>
public static class PanoramaStitcher
{
    public static string? Python()
    {
        var env = Environment.GetEnvironmentVariable("MUNINN_STITCH_PYTHON");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return env;
        }

        var venv = System.IO.Path.Combine(AudioTools.Root(), "stitch-env", "bin", "python");
        return File.Exists(venv) ? venv : null;
    }

    public static string? Script()
    {
        var candidates = new List<string> { System.IO.Path.Combine(AppContext.BaseDirectory, "tools", "stitch", "stitch.py") };
        try
        {
            candidates.Add(System.IO.Path.Combine(RendererLocator.FindRepoRoot(), "tools", "stitch", "stitch.py"));
        }
        catch (DirectoryNotFoundException)
        {
            // no repository around: the packaged app has MUNINN_ROOT
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool Available => Python() is not null && Script() is not null;

    /// <summary>Groups of neighbouring photos (in the order given) that overlap enough, and moved enough, to be one panorama.</summary>
    public static async Task<IReadOnlyList<PanoramaGroup>> DetectAsync(IReadOnlyList<string> photos, CancellationToken cancellationToken = default)
    {
        if (photos.Count < 2 || !Available)
        {
            return Array.Empty<PanoramaGroup>();
        }

        var args = new List<string> { Script()!, "detect" };
        args.AddRange(photos.Select(RawDeveloper.Resolve));
        var result = await ProcessRunner.RunCheckedAsync(Python()!, args, cancellationToken: cancellationToken).ConfigureAwait(false);
        using var json = JsonDocument.Parse(result.StdOut);
        return json.RootElement.GetProperty("groups").EnumerateArray().Select(g => new PanoramaGroup(g.EnumerateArray().Select(i => i.GetInt32()).ToList())).ToList();
    }

    /// <summary>Joins the photos (left to right, or in any order: the stitcher finds the layout) into one JPEG.</summary>
    public static async Task<StitchResult> StitchAsync(IReadOnlyList<string> photos, string output, CancellationToken cancellationToken = default)
    {
        if (!Available)
        {
            return new StitchResult(false, 0, 0, Loc.T("core.panorama.noOpenCv"));
        }

        var args = new List<string> { Script()!, "stitch" };
        args.AddRange(photos.Select(RawDeveloper.Resolve));
        args.Add("--out");
        args.Add(output);
        var result = await ProcessRunner.RunAsync(Python()!, args, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return new StitchResult(false, 0, 0, result.StdErr.Split('\n').LastOrDefault(l => l.Trim().Length > 0));
        }

        using var json = JsonDocument.Parse(result.StdOut);
        var root = json.RootElement;
        return root.GetProperty("ok").GetBoolean()
            ? new StitchResult(true, root.GetProperty("width").GetInt32(), root.GetProperty("height").GetInt32(), null)
            : new StitchResult(false, 0, 0, root.TryGetProperty("error", out var e) ? e.GetString() : Loc.T("core.panorama.failed"));
    }
}
