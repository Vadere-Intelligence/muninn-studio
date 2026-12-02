using System.Globalization;
using System.Text;

namespace Muninn.Server;

/// <summary>
/// The server's error log (<c>&lt;cache&gt;/logs/server.log</c>, kept under 2 MB with one older copy). Every failed request is written here with its
/// technical detail (ffmpeg command, .NET exception and stack), so the UI can show a plain sentence and still offer «Ver detalles».
/// </summary>
public static class ServerLog
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    /// <summary>Path of the log; null = not configured (tests), nothing is written.</summary>
    public static string? Path { get; private set; }

    public static void Configure(string cacheDir)
    {
        var dir = System.IO.Path.Combine(cacheDir, "logs");
        try
        {
            Directory.CreateDirectory(dir);
            Path = System.IO.Path.Combine(dir, "server.log");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Path = null;
        }
    }

    public static void Write(string what, string? detail = null, Exception? exception = null)
    {
        var path = Path;
        if (path is null)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)).Append(' ').Append(what).Append('\n');
        if (!string.IsNullOrWhiteSpace(detail))
        {
            sb.Append(detail.TrimEnd()).Append('\n');
        }

        if (exception is not null)
        {
            sb.Append(exception).Append('\n');
        }

        sb.Append('\n');
        lock (Gate)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(path, path + ".1", overwrite: true);
                }

                File.AppendAllText(path, sb.ToString());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a log that cannot be written must never break a request
            }
        }
    }
}
