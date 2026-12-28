using Muninn.Core.Directing;
using Muninn.Core.Media;

namespace Muninn.Core.Tests;

/// <summary>A picture says how big it is before it is opened.</summary>
public sealed class PictureSizeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("muninn-picture-size-").FullName;

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public void TheSizeIsReadFromTheFirstBytes()
    {
        Assert.Equal(900_000_000, PictureSize.PixelsOf(Bmp(30_000, 30_000)));
        File.WriteAllText(Path.Combine(_dir, "text.png"), "not a picture");
        Assert.Null(PictureSize.PixelsOf(Path.Combine(_dir, "text.png")));
    }

    [Fact]
    public void AnEnormousPictureIsNoMaskHoweverSmallItsFileIs()
    {
        var huge = Bmp(30_000, 30_000);
        Assert.True(new FileInfo(huge).Length < 100);

        var error = Assert.Throws<ArgumentException>(() => UserShaders.SaveMask(huge, "Wipe"));

        Assert.Equal(Muninn.Core.Localization.Loc.T("core.shader.image.tooBig"), error.Message);
    }

    /// <summary>The header of a bitmap, without its pixels.</summary>
    private string Bmp(int width, int height)
    {
        var path = Path.Combine(_dir, $"{width}.bmp");
        using var w = new BinaryWriter(File.Create(path));
        w.Write((byte)'B');
        w.Write((byte)'M');
        w.Write(0);
        w.Write(0);
        w.Write(54);
        w.Write(40);
        w.Write(width);
        w.Write(height);
        w.Write((short)1);
        w.Write((short)24);
        for (var i = 0; i < 6; i++)
        {
            w.Write(0);
        }

        return path;
    }
}
