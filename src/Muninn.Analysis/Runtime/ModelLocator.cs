namespace Muninn.Analysis.Runtime;

/// <summary>A model file that is not installed. A <see cref="FileNotFoundException"/> so the callers that fall back to a plain way keep working; the server turns it into a sentence that points to the downloader.</summary>
public sealed class ModelMissingException : FileNotFoundException
{
    public ModelMissingException(string fileName, string directory, string path)
        : base($"Model '{fileName}' not found in '{directory}'. Download it in Muninn preferences, under Extras, or see tools/export-models/MODELS.md.", path)
    {
        ModelFile = fileName;
    }

    /// <summary>The file name inside the models folder.</summary>
    public string ModelFile { get; }
}

/// <summary>Finds model files and the optional CUDA 13 libraries on disk.</summary>
public static class ModelLocator
{
    public const string ModelsEnv = "MUNINN_MODELS";
    public const string CudaLibsEnv = "MUNINN_CUDA_LIBS";
    public const string ToolsEnv = "MUNINN_TOOLS";

    public static string ModelsDirectory()
    {
        var env = (Environment.GetEnvironmentVariable(ModelsEnv) ?? Environment.GetEnvironmentVariable(ModelsEnv.Replace("MUNINN_", "PHOTOSTORY_")));
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env;
        }

        // the folder the setup scripts fill (<tools>/models)
        var tools = Environment.GetEnvironmentVariable(ToolsEnv);
        if (!string.IsNullOrWhiteSpace(tools))
        {
            return Path.Combine(tools, "models");
        }

        // Older installs keep the models where they were downloaded; new ones go to <data>/models.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var older = Path.Combine(home, ".local", "share", "photostory", "models");
        var current = Muninn.Core.Platforms.PlatformPaths.DefaultModelsDirectory(Muninn.Core.Platforms.Platform.Current, Environment.GetEnvironmentVariable, home);
        return !Directory.Exists(current) && Directory.Exists(older) ? older : current;
    }

    public static string Model(string fileName)
    {
        var path = Path.Combine(ModelsDirectory(), fileName);
        if (!File.Exists(path))
        {
            throw new ModelMissingException(fileName, ModelsDirectory(), path);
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
            Path.Combine(Muninn.Core.Platforms.PlatformPaths.ToolsRoot(), "cuda13-libs"),
            Path.Combine(home, ".local", "share", "photostory", "cuda13-libs"),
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
