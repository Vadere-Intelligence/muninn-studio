using System.Diagnostics;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>A project is a file somebody else may have written: a motion photo's stored hash and paths never decide where anything is written, and a crafted XMP cannot hang the scan.</summary>
public sealed class MotionPhotoSecurityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-motion-security-" + Guid.NewGuid().ToString("N"));

    public MotionPhotoSecurityTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Theory]
    [InlineData("../../escaped")]
    [InlineData("..\\..\\escaped")]
    [InlineData("/etc/passwd")]
    [InlineData("abc")]
    [InlineData("ABCDEF0123456789ABCDEF01")]
    [InlineData("0123456789abcdef0123456g")]
    [InlineData("")]
    public void OnlyAHashOfTheRightShapeIsAccepted(string hash)
    {
        Assert.False(MotionPhotos.IsValidHash(hash));
    }

    [Fact]
    public void TheHashThatTheCodeMakesIsAccepted()
    {
        var file = Path.Combine(_dir, "photo.jpg");
        File.WriteAllBytes(file, new byte[5000]);
        Assert.True(MotionPhotos.IsValidHash(MotionPhotos.HashOf(file)));
    }

    [Fact]
    public void TheSanitizerDropsAHashThatIsNotOneAndKeepsAGoodOne()
    {
        var bad = new MotionSpec { Kind = MotionKinds.Samsung, Hash = "../../escaped" };
        Assert.Null(ProjectSanitizer.SanitizeMotion(bad)!.Hash);

        var good = new MotionSpec { Kind = MotionKinds.Samsung, Hash = "0123456789abcdef01234567" };
        Assert.Equal(good.Hash, ProjectSanitizer.SanitizeMotion(good)!.Hash);
    }

    [Fact]
    public async Task AMaliciousProjectWritesNothingOutsideTheCache()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var jpeg = await MotionSamples.JpegAsync(_dir);
        var mp4 = File.ReadAllBytes(await MotionSamples.VideoAsync(_dir));
        var photo = Path.Combine(_dir, "evil.jpg");
        File.WriteAllBytes(photo, MotionSamples.Samsung(jpeg, mp4));
        var cache = Path.Combine(_dir, "cache");
        var spec = (await MotionPhotos.ProbeAsync(photo, cache))!;

        var before = Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories).ToHashSet();
        var evil = spec with { Hash = "../../escaped", Video = Path.Combine(_dir, "elsewhere", "motion", "x.mp4") };
        var result = MotionPhotos.EnsureVideo(photo, evil, cache);

        Assert.NotNull(result);
        Assert.StartsWith(Path.GetFullPath(Path.Combine(cache, "motion")) + Path.DirectorySeparatorChar, Path.GetFullPath(result!), StringComparison.Ordinal);
        Assert.Equal(MotionPhotos.HashOf(photo), Path.GetFileNameWithoutExtension(result));
        var created = Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories).Where(f => !before.Contains(f)).ToList();
        Assert.All(created, f => Assert.StartsWith(Path.GetFullPath(cache) + Path.DirectorySeparatorChar, Path.GetFullPath(f), StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(_dir, "escaped.mp4")));
        Assert.False(File.Exists(Path.Combine(_dir, "..", "escaped.mp4")));
        Assert.False(Directory.Exists(Path.Combine(_dir, "elsewhere")));

        // without a cache of its own nothing is written at all (the old behaviour took the folder from the stored clip path)
        Assert.Null(MotionPhotos.EnsureVideo(photo, evil, null));
        Assert.False(Directory.Exists(Path.Combine(_dir, "elsewhere")));
    }

    [Fact]
    public void ACraftedXmpIsReadInLinearTime()
    {
        var xmp = "<x:xmpmeta><GCamera:MotionPhotoPresentationTimestampUs>" + new string(' ', 20_000);
        var watch = Stopwatch.StartNew();
        Assert.Null(MotionPhotos.AttributeOf(xmp, "GCamera:MotionPhotoPresentationTimestampUs"));
        Assert.Equal(-1, MotionPhotos.KeyTimeOf(xmp));
        var many = string.Concat(Enumerable.Repeat("<Container:Item ", 30_000));
        Assert.Null(MotionPhotos.AttributeOf(many, "Item:Semantic"));
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Fact]
    public void AttributesAndElementsAreStillRead()
    {
        Assert.Equal("1", MotionPhotos.AttributeOf("<rdf GCamera:MotionPhoto = \"1\" x='y'>", "GCamera:MotionPhoto"));
        Assert.Equal("42", MotionPhotos.AttributeOf("<GCamera:Key>  42 \n</GCamera:Key>", "GCamera:Key"));
        Assert.Equal("7", MotionPhotos.AttributeOf("<a Item:Length='7'/>", "Item:Length"));
        Assert.Null(MotionPhotos.AttributeOf("<GCamera:Key><b/></GCamera:Key>", "GCamera:Key"));
    }

    [Fact]
    public void ALivePhotoSiblingIsFoundWithoutListingTheFolderAgain()
    {
        File.WriteAllBytes(Path.Combine(_dir, "IMG_1.HEIC"), new byte[10]);
        File.WriteAllBytes(Path.Combine(_dir, "img_1.Mov"), new byte[10]);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_2.jpg"), new byte[10]);
        Assert.Equal(Path.Combine(_dir, "img_1.Mov"), LivePhotos.FindSibling(Path.Combine(_dir, "IMG_1.HEIC")));
        Assert.Null(LivePhotos.FindSibling(Path.Combine(_dir, "IMG_2.jpg")));
        File.WriteAllBytes(Path.Combine(_dir, "IMG_2.MOV"), new byte[10]);
        Assert.Equal(Path.Combine(_dir, "IMG_2.MOV"), LivePhotos.FindSibling(Path.Combine(_dir, "IMG_2.jpg")));
    }
}
