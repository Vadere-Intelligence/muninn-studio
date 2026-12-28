using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Muninn.Core.Processing;

/// <summary>
/// Keeps ffmpeg and ffprobe to the file they are given: no addresses of the network, and none of the formats that are a list of other files (DASH, HLS,
/// concat...), which ffmpeg recognises by their content whatever the name of the file, nor a name that stands for others (<c>x%d.tif</c>). Off in the app,
/// where the person chooses every file; the agent server switches it on, because there a file or a project may have been written by somebody else to reach
/// another one.
/// </summary>
public static partial class LocalInputs
{
    /// <summary>The options for each input, separated by spaces. The renderer, which starts its own ffmpeg, reads them from here (<c>host/toolPath.ts</c>).</summary>
    public const string Variable = "MUNINN_INPUT_OPTIONS";

    private const string Protocols = "file,pipe,fd,subfile,data";

    /// <summary>Formats whose content names other files or runs code. An input whose format Muninn itself gives (<c>-f concat</c>) keeps it.</summary>
    private static readonly HashSet<string> Followers = new(StringComparer.Ordinal)
    {
        "applehttp", "avisynth", "concat", "dash", "dvdvideo", "hls", "imf", "lavfi", "rtp", "rtsp", "sap", "sdp", "tty", "vapoursynth", "webm_dash_manifest",
    };

    private static readonly object Gate = new();
    private static string? _formats;

    internal static bool IsOn { get; set; }

    /// <summary>For the whole life of the process and of those it starts.</summary>
    public static void Only()
    {
        IsOn = true;
    }

    /// <summary>Puts the limits in what is about to start: in the arguments of ffmpeg and ffprobe, and in the environment of anything else.</summary>
    internal static void Limit(ProcessStartInfo info)
    {
        if (!IsOn)
        {
            return;
        }

        var tool = new[] { "ffmpeg", "ffprobe" }.FirstOrDefault(t => Is(info.FileName, t));
        if (tool is null)
        {
            info.Environment[Variable] = string.Join(' ', Options(null, null));
            return;
        }

        var limited = Limited(tool, info.ArgumentList.ToList(), Options);
        info.ArgumentList.Clear();
        foreach (var argument in limited)
        {
            info.ArgumentList.Add(argument);
        }
    }

    /// <summary>
    /// The same limits for a file that a filter opens by itself (<c>amovie</c>), which the options of the inputs do not reach: what to put after the
    /// name of the file, written for a filter graph. Empty in the app.
    /// </summary>
    internal static string InGraph(string path)
    {
        if (!IsOn)
        {
            return string.Empty;
        }

        var options = Options(null, path);
        return ":format_opts=" + string.Join(@"\\:", options.Chunk(2).Select(o => $"{o[0][1..]}={o[1].Replace(",", @"\,", StringComparison.Ordinal)}"));
    }

    /// <summary>The arguments with <paramref name="options"/> before each input; it is given the format the input is forced to, if it is, and the input.</summary>
    internal static List<string> Limited(string tool, IReadOnlyList<string> arguments, Func<string?, string?, IReadOnlyList<string>> options)
    {
        var result = new List<string>();
        string? format = null;
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] == "-f" && i + 1 < arguments.Count)
            {
                format = arguments[i + 1];
            }

            if (arguments[i] == "-i" && tool == "ffmpeg")
            {
                result.AddRange(options(format, i + 1 < arguments.Count ? arguments[i + 1] : null));
                format = null;
            }

            result.Add(arguments[i]);
        }

        if (tool == "ffprobe")
        {
            // where the file is among the arguments is not known, and nothing else in them looks like such a name
            result.InsertRange(0, options(format, arguments.FirstOrDefault(IsPattern)));
        }

        return result;
    }

    /// <summary>Whether a program is this tool: by its name, or because the person has said that the tool is that program (<c>MUNINN_FFMPEG</c>).</summary>
    private static bool Is(string program, string tool)
    {
        return string.Equals(Path.GetFileNameWithoutExtension(program), tool, StringComparison.OrdinalIgnoreCase) || program == Platforms.ToolLocator.Resolve(tool);
    }

    /// <summary>A name that ffmpeg takes for a series of pictures (<c>x%d.tif</c>, <c>x%*.tif</c>): it opens the files of the series and not the one that is called so.</summary>
    private static bool IsPattern(string path)
    {
        return Pattern().IsMatch(path);
    }

    [GeneratedRegex(@"%(\d*d|[*?\[{%])", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    private static IReadOnlyList<string> Options(string? forced, string? input)
    {
        var formats = Formats();
        if (forced is null && input is not null && IsPattern(input))
        {
            // the only format that reads names this way
            formats = string.Join(',', formats.Split(',').Where(f => f != "image2"));
        }

        return new[] { "-protocol_whitelist", Protocols, "-format_whitelist", forced is null ? formats : forced + "," + formats };
    }

    /// <summary>Every format this ffmpeg reads but <see cref="Followers"/> and the devices.</summary>
    private static string Formats()
    {
        lock (Gate)
        {
            if (_formats is not null)
            {
                return _formats;
            }

            try
            {
                using var process = Process.Start(new ProcessStartInfo(Platforms.ToolLocator.Resolve("ffmpeg"), new[] { "-v", "quiet", "-nostdin", "-demuxers" })
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                })!;
                process.StandardInput.Close();
                var listed = Allowed(process.StandardOutput.ReadToEnd());
                process.WaitForExit();
                if (listed.Length > 0)
                {
                    return _formats = listed;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // it is missing, and what is about to start says so
            }

            return "none";
        }
    }

    /// <summary>The names in the table of <c>ffmpeg -demuxers</c> (<c> D  mov,mp4,m4a  QuickTime / MOV</c>; newer ones mark a device with a <c>d</c> before its name).</summary>
    internal static string Allowed(string table)
    {
        return string.Join(',', table.Split('\n')
            .SkipWhile(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal)).Skip(1)
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(c => c.Length >= 2 && c[0] == "D" && c[1] != "d")
            .SelectMany(c => c[1].Split(','))
            .Where(n => !Followers.Contains(n))
            .Distinct());
    }
}
