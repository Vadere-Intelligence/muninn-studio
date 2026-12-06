using Muninn.Core.Library;

namespace Muninn.Core.Tests;

/// <summary>The videos of a camera join the device of its photos, so the camera's clock moves them too.</summary>
public sealed class VideoDevicesTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "muninn-video-devices");

    private static DeviceItem Item(long id, string folder, string name, string kind, string device)
    {
        return new DeviceItem(id, Path.Combine(Root, folder, name), kind, device, 1_780_000_000 + id, null, null, null, null, 100, 80);
    }

    private static string FolderKey(string folder) => "folder:" + Path.Combine(Root, folder).ToLowerInvariant();

    [Fact]
    public void AVideoWithoutCameraTagsJoinsTheCameraThatTookThePhotosOfItsFolder()
    {
        var items = new List<DeviceItem>
        {
            Item(1, "nikon", "a.jpg", "photo", "nikon|nikon d750|3001234"),
            Item(2, "nikon", "b.jpg", "photo", "nikon|nikon d750|3001234"),
            Item(3, "nikon", "c.mov", "video", FolderKey("nikon")),
            Item(4, "phone", "d.jpg", "photo", "apple|iphone 14"),
        };
        var owners = VideoDevices.Owners(items);
        Assert.Equal("nikon|nikon d750|3001234", Assert.Single(owners).Value);
        Assert.Equal(3, owners.Single().Key);
    }

    [Fact]
    public void AVideoTaggedWithMakeAndModelJoinsTheOnlyBodyOfThatModel()
    {
        var items = new List<DeviceItem>
        {
            Item(1, "a", "a.jpg", "photo", "sony|ilce-7m3|1234567"),
            Item(2, "b", "b.mp4", "video", "sony|ilce-7m3"),
        };
        Assert.Equal("sony|ilce-7m3|1234567", VideoDevices.Owners(items)[2]);
        // two bodies of that model: only the one of its folder, otherwise nothing
        items.Add(Item(3, "c", "c.jpg", "photo", "sony|ilce-7m3|7654321"));
        Assert.Empty(VideoDevices.Owners(items));
        items.Add(Item(4, "c", "d.mp4", "video", "sony|ilce-7m3"));
        Assert.Equal("sony|ilce-7m3|7654321", VideoDevices.Owners(items)[4]);
    }

    [Fact]
    public void AMixedFolderOrAPhoneVideoIsLeftAlone()
    {
        var items = new List<DeviceItem>
        {
            // a shared folder: two cameras half and half, so a video without tags there is nobody's for sure
            Item(1, "shared", "a.jpg", "photo", "nikon|d750|1111"),
            Item(2, "shared", "b.jpg", "photo", "canon|eos r|2222"),
            Item(3, "shared", "c.mov", "video", FolderKey("shared")),
            // a phone: the video already has the key of the photos
            Item(4, "phone", "d.jpg", "photo", "apple|iphone 14"),
            Item(5, "phone", "e.mov", "video", "apple|iphone 14"),
        };
        Assert.Empty(VideoDevices.Owners(items));
    }
}
