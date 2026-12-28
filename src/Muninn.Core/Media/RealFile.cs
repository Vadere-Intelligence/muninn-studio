namespace Muninn.Core.Media;

/// <summary>
/// The file behind a link. The library and the agent server put the files of a new film together in one folder as links, and the size and the time .NET gives of a
/// link are its own: on Unix the length of its text, on Windows zero. Whoever decides something by them (an empty file, the date of a photo that has none
/// inside) has to ask here. Opening a link needs nothing: the system follows it.
/// </summary>
public static class RealFile
{
    /// <summary>The path of the file a link leads to in the end; any other path as it is, and so is that of a link that leads nowhere.</summary>
    public static string PathOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { Exists: true } target)
            {
                return target.FullName;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // whoever opens it says what is wrong with it
        }

        return path;
    }

    /// <summary>The size and the times of the file and not of the link.</summary>
    public static FileInfo Info(string path)
    {
        return new FileInfo(PathOf(path));
    }

    /// <summary>When the file was last written, in UTC, wherever the link was made.</summary>
    public static DateTimeOffset Modified(string path)
    {
        return new DateTimeOffset(File.GetLastWriteTimeUtc(PathOf(path)), TimeSpan.Zero);
    }
}
