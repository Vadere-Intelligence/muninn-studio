using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Muninn.Core.Processing;

/// <summary>
/// Moves long ffmpeg filter graphs from the command line into files. Every clip with sound adds an input and a filter chain to the audio mix,
/// and the whole command line is limited (32,767 characters on Windows, 128 KiB per argument on Linux). ffmpeg 7 and later read an option's
/// value from a file with <c>-/option file</c>; older versions only have <c>-filter_complex_script</c> and <c>-filter_script</c>.
/// </summary>
internal static partial class FfmpegFilterScripts
{
    /// <summary>Graphs at least this long go to a file; shorter ones stay on the command line, where they are easy to read in a log.</summary>
    internal const int Threshold = 4096;

    private static readonly ConcurrentDictionary<string, bool> ReadsOptionFiles = new(StringComparer.Ordinal);

    /// <summary>Rewrites <paramref name="args"/> in place and returns the files it wrote, which the caller deletes when ffmpeg has exited.</summary>
    internal static List<string> Externalise(List<string> args, string ffmpegPath, int threshold = Threshold)
    {
        var files = new List<string>();
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i + 1].Length < threshold || ScriptOption(args[i], ffmpegPath) is not { } option)
            {
                continue;
            }

            var file = Path.Combine(Path.GetTempPath(), $"muninn-graph-{Guid.NewGuid():N}.txt");
            File.WriteAllText(file, args[i + 1], new UTF8Encoding(false));
            files.Add(file);
            args[i] = option;
            args[i + 1] = file;
            i++;
        }

        return files;
    }

    private static string? ScriptOption(string option, string ffmpegPath)
    {
        var name = option switch
        {
            "-filter_complex" or "-lavfi" => "filter_complex",
            "-vf" or "-filter:v" => "filter:v",
            "-af" or "-filter:a" => "filter:a",
            _ => null,
        };
        if (name is null)
        {
            return null;
        }

        if (ReadsFiles(ffmpegPath))
        {
            return "-/" + name;
        }

        return name == "filter_complex" ? "-filter_complex_script" : "-filter_script:" + name[^1];
    }

    /// <summary>True for ffmpeg 7 or later (and for builds whose version cannot be read, which are git builds or recent ones).</summary>
    internal static bool ReadsFiles(string ffmpegPath)
    {
        return ReadsOptionFiles.GetOrAdd(ffmpegPath, static path =>
        {
            try
            {
                var info = new ProcessStartInfo(path, "-version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                    UseShellExecute = false,
                };
                using var process = Process.Start(info);
                if (process is null)
                {
                    return true;
                }

                process.StandardInput.Close();
                var errors = process.StandardError.ReadToEndAsync();
                var firstLine = process.StandardOutput.ReadLine() ?? string.Empty;
                process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(10_000))
                {
                    process.Kill(entireProcessTree: true);
                }

                _ = errors.Result;
                return MajorVersion(firstLine) is not { } major || major >= 7;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            {
                return true;
            }
        });
    }

    /// <summary>The major version in <c>ffmpeg version n9.0.1 …</c> or <c>ffmpeg version 6.1.1-3ubuntu5 …</c>; null for git builds (<c>N-1234-g…</c>).</summary>
    internal static int? MajorVersion(string versionLine)
    {
        var m = VersionLine().Match(versionLine);
        return m.Success && int.TryParse(m.Groups[1].Value, out var major) ? major : null;
    }

    [GeneratedRegex(@"version\s+n?(\d+)\.", RegexOptions.CultureInvariant)]
    private static partial Regex VersionLine();
}
