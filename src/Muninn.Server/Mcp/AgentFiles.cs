using System.Text;
using Muninn.Core.Media;
using Muninn.Core.Processing;

namespace Muninn.Server.Mcp;

/// <summary>
/// The disk as an action may use it. Everything read is in the allowed folders or is Muninn's own; everything written goes through
/// <see cref="PathGate.RequireWritable"/>, which compares it with the effect the action declares. The code of the areas uses this and not <c>File</c>,
/// <c>Directory</c> or a process: a test looks for them (<c>AreaCodeTests</c>), and what cannot be done with this is discussed there.
/// </summary>
public sealed class AgentFiles
{
    private static readonly TimeSpan PicturesKept = TimeSpan.FromDays(7);

    private readonly McpSettings _settings;
    private readonly PathGate _gate;

    internal AgentFiles(McpSettings settings, PathGate gate)
    {
        _settings = settings;
        _gate = gate;
    }

    /// <summary>Whether there is a file. One that may not be read is not there.</summary>
    public bool Exists(string path)
    {
        return _gate.MayRead(path) && File.Exists(path);
    }

    public long Length(string path)
    {
        return RealFile.Info(Readable(path)).Length;
    }

    /// <summary>Its size and time, to know later whether it is still the same.</summary>
    public string Stamp(string path)
    {
        var file = RealFile.Info(Readable(path));
        return $"{file.Length} {file.LastWriteTimeUtc.Ticks}";
    }

    /// <summary>The files right inside a folder, in order.</summary>
    public IReadOnlyList<string> List(string folder)
    {
        return Directory.EnumerateFiles(Readable(folder)).Where(_gate.MayRead).Order(StringComparer.Ordinal).ToList();
    }

    /// <param name="mostBytes">A file that is bigger is refused, whoever wrote it.</param>
    public async Task<string> ReadTextAsync(string path, long mostBytes, CancellationToken ct)
    {
        return Length(path) <= mostBytes ? await File.ReadAllTextAsync(path, ct).ConfigureAwait(false) : throw new InvalidDataException($"{Path.GetFileName(path)} is too big.");
    }

    public async Task WriteAsync(string path, string text, CancellationToken ct)
    {
        await File.WriteAllTextAsync(Writable(path, nameof(WriteAsync)), text, new UTF8Encoding(false), ct).ConfigureAwait(false);
        Wrote(path);
    }

    public async Task WriteAsync(string path, byte[] bytes, CancellationToken ct)
    {
        await File.WriteAllBytesAsync(Writable(path, nameof(WriteAsync)), bytes, ct).ConfigureAwait(false);
        Wrote(path);
    }

    public void Copy(string from, string to)
    {
        File.Copy(Readable(from), Writable(to, nameof(Copy)), overwrite: true);
        Wrote(to);
    }

    /// <summary>A link to a file in a folder of Muninn's own; a copy where links cannot be made.</summary>
    public void Link(string from, string link)
    {
        if (!_gate.IsState(link))
        {
            throw new InvalidOperationException($"{nameof(Link)}: links are made only in the state of the agent server.");
        }

        AppMethods.LinkOrCopy(Readable(from), Writable(link, nameof(Link)));
    }

    /// <summary>Gives a finished file or folder its name; one that has that name stays, and this fails with <c>already-exists</c>.</summary>
    public void MoveToNew(string from, string to)
    {
        if (!_gate.IsState(from) && !Path.GetRelativePath(_gate.OutputFolder(), from).StartsWith(JobFolder.StagingPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{nameof(MoveToNew)}: only what the job has made is moved.");
        }

        Writable(to, nameof(MoveToNew));
        if (Directory.Exists(from) && !PathGate.Exists(to))
        {
            Directory.Move(from, to);
            Wrote(to);
        }
        else
        {
            FilmSessions.MoveToNew(from, to);
        }
    }

    /// <summary>Makes a folder, with those above it.</summary>
    public string Folder(string path)
    {
        _gate.RequireWritable(Path.Combine(path, "x"), nameof(Folder));
        return Directory.CreateDirectory(path).FullName;
    }

    /// <summary>A new folder for pictures that are made to be looked at, in the state of the server. Those of a week ago go.</summary>
    public string NewPictureFolder()
    {
        var all = StateFiles.PrivateFolder(Path.Combine(_settings.StateDir, "pictures"));
        foreach (var old in new DirectoryInfo(all).EnumerateFileSystemInfos().Where(f => DateTime.UtcNow - f.LastWriteTimeUtc > PicturesKept))
        {
            AppMethods.DeleteQuietly(old.FullName);
        }

        return StateFiles.PrivateFolder(Path.Combine(all, $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid().ToString("N")[..4]}"));
    }

    /// <summary>Removes something of the server's own state. Anything else that is deleted is an action of its own, through the engine.</summary>
    public void DeleteOwn(string path)
    {
        AppMethods.DeleteQuietly(_gate.IsState(path) ? path : throw new InvalidOperationException($"{nameof(DeleteOwn)}: only the state of the agent server is deleted this way."));
    }

    /// <summary>Runs ffmpeg to make one file.</summary>
    /// <param name="args">Without the file it makes, which goes at the end by itself. Every input is a <c>-i</c> of its own.</param>
    public async Task FfmpegAsync(IReadOnlyList<string> args, string output, CancellationToken ct)
    {
        for (var i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == "-i")
            {
                Readable(args[i + 1]);
            }
        }

        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y" }.Concat(args).Append(Writable(output, nameof(FfmpegAsync))).ToArray(), cancellationToken: ct).ConfigureAwait(false);
        Wrote(output);
    }

    /// <summary>What stays of the person's is remembered; the server's own files, and what is not finished, are not.</summary>
    private void Wrote(string path)
    {
        if (!_gate.IsState(path) && !JobFolder.IsStaging(path))
        {
            RunningAction.Did(path);
        }
    }

    private string Readable(string path)
    {
        return _gate.MayRead(path) ? path : throw new InvalidOperationException($"{Untrusted.Text(path, 300)} is not in the allowed folders nor is Muninn's own.");
    }

    /// <summary>The path, that may be written, in a folder that exists.</summary>
    private string Writable(string path, string what)
    {
        _gate.RequireWritable(path, what);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }
}
