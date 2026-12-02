namespace Muninn.Core.Processing;

/// <summary>
/// An external tool (ffmpeg, ffprobe...) ended with an error. The message is short; the full command line and the end of its error output
/// are kept apart (<see cref="Command"/>, <see cref="StdErrTail"/>) for the log, never for the person using the app.
/// </summary>
public sealed class ToolFailedException : InvalidOperationException
{
    public ToolFailedException(string tool, int exitCode, string command, string stdErrTail, string? input)
        : base(BuildMessage(tool, exitCode, stdErrTail))
    {
        Tool = tool;
        ExitCode = exitCode;
        Command = command;
        StdErrTail = stdErrTail;
        Input = input;
    }

    public string Tool { get; }

    public int ExitCode { get; }

    public string Command { get; }

    public string StdErrTail { get; }

    /// <summary>The input file of the command (the argument after the first <c>-i</c>, or the last argument that is an existing file), when there is one.</summary>
    public string? Input { get; }

    /// <summary>Everything a developer needs: command and error output.</summary>
    public string Details => $"{Tool} failed with exit code {ExitCode}:\n{Command}\n{StdErrTail}";

    private static string BuildMessage(string tool, int exitCode, string tail)
    {
        var last = tail.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return string.IsNullOrEmpty(last) ? $"{tool} failed with exit code {exitCode}." : $"{tool} failed with exit code {exitCode}: {last}";
    }
}
