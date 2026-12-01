namespace Muninn.Core.Audio;

/// <summary>Where the optional audio parts live: the Piper voice, Whisper, the noise model and the sound library. All are optional; the app says what is missing.</summary>
public static class AudioTools
{
    public static string Root()
    {
        var root = Environment.GetEnvironmentVariable("MUNINN_TOOLS") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_TOOLS");
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "photostory-tools");
        }

        return root;
    }

    public static string PiperDirectory()
    {
        return Environment.GetEnvironmentVariable("MUNINN_PIPER") ?? Path.Combine(Root(), "piper");
    }

    public static string? PiperExecutable()
    {
        var path = Path.Combine(PiperDirectory(), "piper", "piper");
        return File.Exists(path) ? path : null;
    }

    public static string WhisperDirectory()
    {
        return Environment.GetEnvironmentVariable("MUNINN_WHISPER") ?? Path.Combine(Root(), "whisper");
    }

    public static string? WhisperExecutable()
    {
        var path = Path.Combine(WhisperDirectory(), "whisper-cli");
        return File.Exists(path) ? path : null;
    }

    /// <summary>A Whisper model file (<c>ggml-small.bin</c>, <c>ggml-medium.bin</c>, <c>ggml-base.bin</c>), null when it is not installed.</summary>
    public static string? WhisperModel(string name)
    {
        var path = Path.Combine(WhisperDirectory(), $"ggml-{name}.bin");
        return File.Exists(path) ? path : null;
    }

    public static IReadOnlyList<string> WhisperModels()
    {
        var dir = WhisperDirectory();
        if (!Directory.Exists(dir))
        {
            return Array.Empty<string>();
        }

        return Directory.GetFiles(dir, "ggml-*.bin").Select(f => Path.GetFileNameWithoutExtension(f)["ggml-".Length..]).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    public static string LibraryDirectory()
    {
        return Environment.GetEnvironmentVariable("MUNINN_LIBRARY") ?? Path.Combine(Root(), "library");
    }
}
