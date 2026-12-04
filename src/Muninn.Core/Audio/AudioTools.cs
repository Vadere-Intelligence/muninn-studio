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
        var path = Path.Combine(PiperDirectory(), "piper", "piper" + Muninn.Core.Platforms.Platform.ExeSuffix);
        return File.Exists(path) ? path : Muninn.Core.Platforms.ToolLocator.Find("piper");
    }

    public static string WhisperDirectory()
    {
        return Environment.GetEnvironmentVariable("MUNINN_WHISPER") ?? Path.Combine(Root(), "whisper");
    }

    public static string? WhisperExecutable()
    {
        var path = Path.Combine(WhisperDirectory(), "whisper-cli" + Muninn.Core.Platforms.Platform.ExeSuffix);
        return File.Exists(path) ? path : Muninn.Core.Platforms.ToolLocator.Find("whisper-cli");
    }

    /// <summary>
    /// The CUDA build of whisper.cpp (<c>whisper-cuda/whisper-cli</c> next to the CPU one, see tools/setup-whisper-gpu.sh) with the library folders it needs
    /// in <c>LD_LIBRARY_PATH</c>. Null when it is not installed or <c>MUNINN_WHISPER_GPU=0</c>.
    /// </summary>
    public static (string Executable, IDictionary<string, string> Environment)? WhisperGpu()
    {
        if (Environment.GetEnvironmentVariable("MUNINN_WHISPER_GPU") is "0" or "false")
        {
            return null;
        }

        var dir = Environment.GetEnvironmentVariable("MUNINN_WHISPER_CUDA") ?? Path.Combine(Root(), "whisper-cuda");
        var exe = Path.Combine(dir, "whisper-cli" + Muninn.Core.Platforms.Platform.ExeSuffix);
        if (!File.Exists(exe))
        {
            return null;
        }

        // Windows finds the CUDA DLLs through PATH (the toolkit installer sets CUDA_PATH); Linux through LD_LIBRARY_PATH.
        var windows = OperatingSystem.IsWindows();
        var key = windows ? "PATH" : "LD_LIBRARY_PATH";
        var defaultLibs = windows
            ? (Environment.GetEnvironmentVariable("CUDA_PATH") is { Length: > 0 } cuda ? Path.Combine(cuda, "bin") : null)
            : Path.Combine(Root(), "cuda13-root", "lib");
        var libs = Environment.GetEnvironmentVariable("MUNINN_CUDA_LIBS") ?? defaultLibs;
        var path = string.Join(Path.PathSeparator, new[] { dir, libs, Environment.GetEnvironmentVariable(key) }.Where(p => !string.IsNullOrEmpty(p)));
        return (exe, new Dictionary<string, string> { [key] = path });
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
        // MUNINN_LIBRARY also names the photo library's database file: it only counts here when it is the folder of the sound library.
        var own = Environment.GetEnvironmentVariable("MUNINN_AUDIO_LIBRARY");
        if (!string.IsNullOrWhiteSpace(own))
        {
            return own;
        }

        var shared = Environment.GetEnvironmentVariable("MUNINN_LIBRARY");
        return !string.IsNullOrWhiteSpace(shared) && File.Exists(Path.Combine(shared, "manifest.json")) ? shared : Path.Combine(Root(), "library");
    }
}
