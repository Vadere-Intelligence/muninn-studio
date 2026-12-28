using System.Text;
using System.Text.Json;

namespace Muninn.Server.Mcp;

/// <summary>The files where the agent server keeps its state: several processes (servers and jobs) read and write them.</summary>
internal static class StateFiles
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private const int Attempts = 5;

    /// <summary>Writes the file whole or not at all, readable only by its owner.</summary>
    public static void Write(string path, string text)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < Attempts && OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
            {
                // Windows does not replace a file while somebody reads it
                Thread.Sleep(20 * attempt);
            }
        }
    }

    public static void Write<T>(string path, T value)
    {
        Write(path, JsonSerializer.Serialize(value, Json));
    }

    public static T? Read<T>(string path)
        where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return JsonSerializer.Deserialize<T>(stream, Json);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
            {
                return null;
            }
            catch (Exception ex) when (attempt < Attempts && OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
            {
                // Windows does not open a file while another one takes its name
                Thread.Sleep(20 * attempt);
            }
        }
    }

    /// <summary>A folder only its owner can look into: names of files and films, and permissions waiting for an answer.</summary>
    public static string PrivateFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    /// <summary>
    /// Makes a file that was not there. Of all that try at once, in this process or in others, one gets true: it is what every system promises of a file made only if
    /// it is new. To take a file away promises less: on Windows two calls can move or delete the same one, and both are told that they did.
    /// </summary>
    public static bool TryClaim(string path)
    {
        try
        {
            using var made = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The lock of a file, held until it is disposed or the process ends; null when another process has it.</summary>
    public static FileStream? TryLock(string path)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            return null;
        }
    }

    public static async Task<FileStream> LockAsync(string path, CancellationToken ct)
    {
        while (true)
        {
            if (TryLock(path) is { } held)
            {
                return held;
            }

            await Task.Delay(50, ct).ConfigureAwait(false);
        }
    }
}
