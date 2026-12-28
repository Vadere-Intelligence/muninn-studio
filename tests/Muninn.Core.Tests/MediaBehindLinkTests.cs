using Muninn.Core.Media;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>
/// A film made from the library or by an agent reads its files through links. A link has a size and a time of its own: those of its text on Unix, and no size at all
/// on Windows, where every file of such a film was taken for an empty one.
/// </summary>
public class MediaBehindLinkTests : IDisposable
{
    private static readonly DateTime Taken = new(2019, 7, 14, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-behind-" + Guid.NewGuid().ToString("N"));

    public MediaBehindLinkTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public async Task A_photo_is_what_the_link_leads_to()
    {
        var photo = await PhotoAsync();
        if (Link(photo) is not { } link)
        {
            return;
        }

        var probed = await MediaProbe.ProbeAsync(link, _dir);

        // the film names what it was given, and the date of a photo without one of its own is that of the file
        Assert.Equal(link, probed.Path);
        Assert.Equal((320, 240), (probed.Width, probed.Height));
        Assert.Equal(new DateTimeOffset(Taken), probed.Modified);
    }

    [Fact]
    public async Task An_empty_file_is_empty_behind_a_link_too()
    {
        var empty = Path.Combine(_dir, "empty.jpg");
        File.WriteAllBytes(empty, Array.Empty<byte>());
        if (Link(empty) is not { } link)
        {
            return;
        }

        var error = await Assert.ThrowsAsync<UnusableMediaException>(() => MediaProbe.ProbeAsync(link, _dir));

        Assert.Equal(UnusableMediaException.Empty, error.Reason);
    }

    [Fact]
    public async Task A_photo_that_changes_behind_its_link_is_read_again()
    {
        var photo = await PhotoAsync();
        if (Link(photo) is not { } link)
        {
            return;
        }

        await MediaProbe.ProbeAsync(link, _dir);
        Save("photo.jpg", await MotionSamples.JpegAsync(_dir, 200, 100));

        Assert.Equal(200, (await MediaProbe.ProbeAsync(link, _dir)).Width);
    }

    [Fact]
    public async Task The_video_of_a_motion_photo_is_found_behind_a_link()
    {
        var bytes = MotionSamples.GoogleMicroVideo(await MotionSamples.JpegAsync(_dir), await File.ReadAllBytesAsync(await MotionSamples.VideoAsync(_dir)));
        if (Link(Save("motion.jpg", bytes)) is not { } link)
        {
            return;
        }

        Assert.NotNull(MotionPhotos.Detect(link));
    }

    private async Task<string> PhotoAsync()
    {
        var photo = Save("photo.jpg", await MotionSamples.JpegAsync(_dir));
        File.SetLastWriteTimeUtc(photo, Taken);
        return photo;
    }

    private string Save(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Null where links cannot be made (Windows without Developer Mode): there the files are copied and there is nothing to follow.</summary>
    private string? Link(string file)
    {
        var link = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "staged")).FullName, Path.GetFileName(file));
        try
        {
            File.CreateSymbolicLink(link, file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return link;
    }
}
