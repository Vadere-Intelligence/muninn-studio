using System.Text.RegularExpressions;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Platforms;
using Muninn.Core.Processing;
using Muninn.Disc;

namespace Muninn.Server.Mcp;

/// <summary>What is missing on this computer for a job, found before it starts and said with how to put it right.</summary>
internal static class Preflight
{
    public static readonly IReadOnlyList<string> Formats = new[] { "bd", "dvd", "uhd", "avchd" };

    private static readonly ISystemProbe Probe = new RealSystemProbe();
    private static readonly Regex LocalDisplay = new(@"^(unix)?:(\d+)(\.\d+)?$", RegexOptions.Compiled);

    public static DiscFormat Format(string format)
    {
        return format switch
        {
            "bd" => DiscFormat.Bd,
            "dvd" => DiscFormat.Dvd,
            "uhd" => DiscFormat.Uhd,
            "avchd" => DiscFormat.Avchd,
            _ => throw AgentException.Say("unknown-format", ("format", Untrusted.Text(format)), ("known", string.Join(", ", Formats))),
        };
    }

    public static string NameOf(DiscFormat format)
    {
        return format switch
        {
            DiscFormat.Dvd => "DVD",
            DiscFormat.Uhd => "Ultra HD Blu-ray",
            DiscFormat.Avchd => "AVCHD",
            _ => "Blu-ray",
        };
    }

    /// <summary>For reading photos and videos.</summary>
    public static IReadOnlyList<string> Media()
    {
        return new[] { "ffmpeg", "ffprobe" }.Where(c => !Probe.CommandWorks(c)).Select(c => Loc.T("mcp.missing.tool", ("tool", c))).ToList();
    }

    /// <summary>For drawing the film.</summary>
    public static IReadOnlyList<string> Rendering()
    {
        var missing = new List<string>(Media());
        if (Probe.RendererProblem() is { } renderer)
        {
            missing.Add(Loc.T("mcp.missing.renderer", ("detail", renderer)));
        }

        if (OperatingSystem.IsLinux() && !HasDisplay(Environment.GetEnvironmentVariable, IsListening))
        {
            missing.Add(Loc.T("mcp.missing.display"));
        }

        return missing;
    }

    public static IReadOnlyList<string> Disc(DiscFormat format)
    {
        var missing = new List<string>(Rendering());
        string? fonts = null;
        try
        {
            fonts = OpenBdAuthTools.Locate(format: format).OpenBdAuthDir;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidOperationException)
        {
            missing.Add(Loc.T("mcp.missing.discTools", ("format", NameOf(format)), ("detail", ex.Message), ("page", Remedies.Guide)));
        }

        if (format == DiscFormat.Dvd && DvdTools.TryLocate() is null)
        {
            missing.Add(Loc.T("mcp.missing.discTools", ("format", NameOf(format)), ("detail", DvdTools.InstallHint), ("page", Remedies.Guide)));
        }

        if (format != DiscFormat.Avchd)
        {
            missing.AddRange(MenuFont(format == DiscFormat.Dvd ? null : fonts));
        }

        return missing;
    }

    /// <summary>For painting the pages of a menu.</summary>
    public static IReadOnlyList<string> MenuFont(string? openBdAuthDir = null)
    {
        try
        {
            MenuPainter.FindFont(null, false, openBdAuthDir);
            return Array.Empty<string>();
        }
        catch (FileNotFoundException)
        {
            return new[] { Loc.T("server.disc.noMenuFont") };
        }
    }

    /// <summary>What does not stop the disc, but leaves it unchecked.</summary>
    public static IReadOnlyList<string> DiscNotes(DiscFormat format)
    {
        return DiscNoteKeys(format).Select(k => Loc.T(k)).ToList();
    }

    /// <summary>The same, by its name in the catalogue.</summary>
    public static IReadOnlyList<string> DiscNoteKeys(DiscFormat format)
    {
        var note = format switch
        {
            DiscFormat.Avchd => "mcp.note.avchdNotChecked",
            DiscFormat.Dvd => !DvdVerifier.CanRunAsync(CancellationToken.None).GetAwaiter().GetResult() ? "mcp.note.dvdNotChecked" : null,
            _ => OperatingSystem.IsLinux() && ToolLocator.Find("udisksctl") is null ? "mcp.note.bdNotChecked" : null,
        };
        return note is null ? Array.Empty<string>() : new[] { note };
    }

    /// <summary>Stops with everything that is missing, not only the first thing.</summary>
    public static void Require(IReadOnlyList<string> missing)
    {
        if (missing.Count > 0)
        {
            throw new AgentException("not-ready", Loc.T("mcp.error.not-ready") + " " + string.Join(" ", missing)) { Details = new { missing = missing.Select(Out.Say) } };
        }
    }

    /// <summary>The photos, videos and songs of a film that are not where they were.</summary>
    public static void RequireMedia(OpenFilm film)
    {
        var missing = MediaGuard.Missing(film.Project);
        if (missing.Count > 0)
        {
            throw AgentException.Say("media-missing", ("film", Untrusted.Text(film.Project.Name)), ("count", missing.Count), ("file", Untrusted.Text(missing[0], 300)));
        }

        // it may have been put in the film with the app, or changed since. What was left out is not opened, and that may be the reason why it was
        RequireSize(ProjectFiles.Of(Drawn(film.Project)));
    }

    /// <summary>No picture is opened that would fill the memory, or that nothing here can draw.</summary>
    public static void RequireSize(IEnumerable<string> files)
    {
        if (files.FirstOrDefault(f => MediaProbe.IsPhoto(f) && PictureSize.IsTooBig(f)) is { } big)
        {
            throw AgentException.Say("picture-too-big", ("path", Untrusted.Text(big, 300)));
        }
    }

    /// <summary>The film without the files that it only remembers.</summary>
    private static Project Drawn(Project project)
    {
        return project with { DeviceFiles = new List<DeviceFile>(), Films = project.Films.Select(f => f with { Excluded = new List<ExcludedMedia>() }).ToList() };
    }

    /// <summary>Whether the renderer has a screen, real or not: Electron does not start without one, also when it shows nothing.</summary>
    internal static bool HasDisplay(Func<string, string?> env, Func<int, bool> listening)
    {
        if (!string.IsNullOrEmpty(env("WAYLAND_DISPLAY")))
        {
            return true;
        }

        var display = env("DISPLAY");
        if (string.IsNullOrEmpty(display))
        {
            return false;
        }

        // that of another computer cannot be told from here
        return LocalDisplay.Match(display) is not { Success: true } local || listening(int.Parse(local.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static bool IsListening(int display)
    {
        var socket = $"/tmp/.X11-unix/X{display}";
        try
        {
            return File.Exists(socket) || File.ReadAllText("/proc/net/unix").Contains("@" + socket, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
