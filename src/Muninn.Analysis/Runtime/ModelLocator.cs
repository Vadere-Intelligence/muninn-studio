namespace Muninn.Analysis.Runtime;

/// <summary>Finds model files and the optional CUDA 13 libraries on disk.</summary>
public static class ModelLocator
{
    public const string ModelsEnv = "MUNINN_MODELS";
    public const string CudaLibsEnv = "MUNINN_CUDA_LIBS";

    public static string ModelsDirectory()
    {
        var env = (Environment.GetEnvironmentVariable(ModelsEnv) ?? Environment.GetEnvironmentVariable(ModelsEnv.Replace("MUNINN_", "PHOTOSTORY_")));
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            Path.Combine(home, ".local", "share", "photostory", "models"),
            Path.Combine(home, "projects", "photostory-tools", "models"),
        };
        foreach (var c in candidates)
        {
            if (Directory.Exists(c))
            {
                return c;
            }
        }

        return candidates[0];
    }

    public static string Model(string fileName)
    {
        var path = Path.Combine(ModelsDirectory(), fileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Model '{fileName}' not found in '{ModelsDirectory()}'. See tools/export-models/MODELS.md to regenerate it.", path);
        }

        return path;
    }

    public static bool HasModel(string fileName) => File.Exists(Path.Combine(ModelsDirectory(), fileName));

    /// <summary>Directories that may contain libcudart.so.13, libcublas.so.13, libcudnn.so.9 ...</summary>
    public static IEnumerable<string> CudaLibraryDirectories()
    {
        var env = (Environment.GetEnvironmentVariable(CudaLibsEnv) ?? Environment.GetEnvironmentVariable(CudaLibsEnv.Replace("MUNINN_", "PHOTOSTORY_")));
        if (!string.IsNullOrWhiteSpace(env))
        {
            // ';' on Windows (C:\ has a colon), ':' elsewhere
            foreach (var d in env.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                yield return d;
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new[]
        {
            Path.Combine(home, ".local", "share", "photostory", "cuda13-libs"),
            Path.Combine(home, "projects", "photostory-tools", "cuda13-libs"),
        };
        foreach (var r in roots)
        {
            yield return Path.Combine(r, "nvidia", "cu13", "lib");
            yield return Path.Combine(r, "nvidia", "cudnn", "lib");
        }

        yield return "/opt/cuda/lib64";
        yield return "/usr/local/cuda/lib64";
    }
}
