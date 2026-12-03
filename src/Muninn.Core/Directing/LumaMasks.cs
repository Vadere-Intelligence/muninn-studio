using System.Reflection;

namespace Muninn.Core.Directing;

/// <summary>
/// The grayscale masks of the luma ("Cortinillas") and displacement transitions. They are embedded in this assembly (so the CLI, the server and the
/// packaged app all carry them) and extracted once to <c>~/.cache/muninn/lumas</c> (or <c>MUNINN_LUMAS</c>), because the renderer reads them as files.
/// </summary>
public static class LumaMasks
{
    public static string Folder => Environment.GetEnvironmentVariable("MUNINN_LUMAS") is { Length: > 0 } env
        ? env
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "muninn", "lumas");

    /// <summary>Absolute path of an embedded mask (<c>lumas/spiral.png</c>), or null when this build does not carry it.</summary>
    public static string? Extract(string resource)
    {
        var name = Path.GetFileName(resource);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("lumas/" + name);
        if (stream is null)
        {
            return null;
        }

        var target = Path.Combine(Folder, name);
        if (File.Exists(target) && new FileInfo(target).Length == stream.Length)
        {
            return target;
        }

        Directory.CreateDirectory(Folder);
        var temp = target + "." + Environment.ProcessId + ".tmp";
        using (var file = File.Create(temp))
        {
            stream.CopyTo(file);
        }

        File.Move(temp, target, true);
        return target;
    }
}
