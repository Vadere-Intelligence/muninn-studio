namespace Muninn.Core.Pipeline;

/// <summary>
/// A finished output (film, disc image) was written beside its target but could not take the target's name, usually because the earlier file
/// is open in another program on Windows. The new file is kept at <see cref="KeptAt"/>, never deleted.
/// </summary>
public sealed class OutputKeptException : IOException
{
    public OutputKeptException(string target, string keptAt, Exception inner)
        : base($"Could not replace {target} ({inner.Message}); the finished file is kept as {keptAt}.", inner)
    {
        Target = target;
        KeptAt = keptAt;
    }

    public string Target { get; }

    public string KeptAt { get; }
}

/// <summary>Atomic outputs: write under a temporary name in the target's folder, then replace the target in one rename.</summary>
public static class OutputFiles
{
    /// <summary>
    /// An id from a project (film, clip) made safe for a file name: kept as it is when it is only letters, digits, <c>-</c> and <c>_</c>
    /// (up to 64), otherwise replaced by a short hash. A project received from someone else must never pick the folder a file lands in.
    /// </summary>
    public static string SafeName(string? id)
    {
        var text = id ?? string.Empty;
        if (text.Length is > 0 and <= 64 && text.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_'))
        {
            return text;
        }

        return "id-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    /// <summary>A unique temporary name beside <paramref name="target"/> that keeps its extension (<c>film.1a2b3c4d.part.mp4</c>).</summary>
    public static string PartPath(string target)
    {
        var dir = Path.GetDirectoryName(target) ?? string.Empty;
        return Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(target)}.{Guid.NewGuid().ToString("N")[..8]}.part{Path.GetExtension(target)}");
    }

    /// <summary>
    /// Moves the finished <paramref name="part"/> onto <paramref name="target"/>, replacing it. When that fails and the part is still there it
    /// is kept and <see cref="OutputKeptException"/> says where.
    /// </summary>
    public static void Publish(string part, string target)
    {
        try
        {
            File.Move(part, target, overwrite: true);
        }
        catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(part))
        {
            throw new OutputKeptException(target, part, ex);
        }
    }

    /// <summary>
    /// Brings a finished file made elsewhere (a work folder, maybe on another disk) to <paramref name="target"/>: it is first moved (or copied)
    /// to a temporary name beside the target, then renamed, so a half-copied file never carries the target's name.
    /// </summary>
    public static void PublishFrom(string produced, string target)
    {
        var part = PartPath(target);
        try
        {
            File.Move(produced, part);
        }
        catch (Exception)
        {
            TryDelete(part);
            throw;
        }

        Publish(part, target);
    }

    /// <summary>
    /// Deletes a file, retrying a few times (on Windows a just-killed ffmpeg can hold its output for a moment), and never throws: a clean-up
    /// failure is not a failure of the work.
    /// </summary>
    public static bool TryDelete(string path, int attempts = 4)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < attempts)
                {
                    Thread.Sleep(100 * attempt);
                }
            }
        }

        return !File.Exists(path);
    }

    /// <summary>Writes a small text file beside its target and renames it into place, so a cancel never leaves half a file or replaces a good one.</summary>
    public static void PublishText(string target, string text)
    {
        var part = PartPath(target);
        try
        {
            File.WriteAllText(part, text, new System.Text.UTF8Encoding(false));
            Publish(part, target);
        }
        catch (Exception ex) when (ex is not OutputKeptException)
        {
            TryDelete(part);
            throw;
        }
    }

    /// <summary>
    /// Deletes a folder tree, retrying a few times (on Windows a scanner or a child that has just exited may still hold a file), and never throws.
    /// False when something is left; the caller logs it as a warning.
    /// </summary>
    public static bool TryDeleteDirectory(string path, int attempts = 4)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    ClearReadOnly(path);
                    Directory.Delete(path, true);
                }

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < attempts)
                {
                    Thread.Sleep(100 * attempt);
                }
            }
        }

        return !Directory.Exists(path);
    }

    private static void ClearReadOnly(string path)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
            {
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the delete that follows reports what is left
        }
    }
}
