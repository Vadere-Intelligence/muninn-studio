using Muninn.Core.Model;

namespace Muninn.Core.Tests;

public class MaskRasterTests
{
    [Fact]
    public void RoundTripsAQuantisedPlane()
    {
        var plane = new byte[40 * 30];
        for (var i = 0; i < plane.Length; i++)
        {
            plane[i] = (i % 40) < 15 ? (byte)255 : (i % 40) < 18 ? (byte)128 : (byte)0;
        }

        var back = MaskRaster.Encode(plane, 40, 30).Decode()!;
        Assert.Equal(plane.Length, back.Length);
        for (var i = 0; i < plane.Length; i++)
        {
            Assert.InRange(Math.Abs(plane[i] - back[i]), 0, 5);
        }
    }

    [Fact]
    public void FixedVectorMatchesTheRenderer()
    {
        // 4x2: left half inside. Shared with renderer/test/develop.test.ts.
        var r = MaskRaster.Encode([255, 255, 0, 0, 255, 255, 0, 0], 4, 2);
        Assert.Equal("HwIAAh8CAAI=", r.Data);
        Assert.Equal([255, 255, 0, 0, 255, 255, 0, 0], r.Decode());
    }

    [Fact]
    public void BadDataDecodesToNull()
    {
        Assert.Null(new MaskRaster(4, 2, "!!!").Decode());
        Assert.Null(new MaskRaster(4, 2, Convert.ToBase64String([31, 3])).Decode());
        Assert.Null(new MaskRaster(0, 2, "").Decode());
    }

    [Fact]
    public void SizeFollowsTheAspectAndCoverageIsAShare()
    {
        Assert.Equal((768, 512), MaskRaster.SizeFor(1.5));
        Assert.Equal((512, 768), MaskRaster.SizeFor(2.0 / 3));
        Assert.Equal(0.5, MaskRaster.Coverage([255, 0, 255, 0]), 3);
    }

    [Fact]
    public void AiMasksSurviveTheProjectJson()
    {
        var look = new Look { Masks = [new LocalMask { Id = "m1", Kind = "sky", Raster = new MaskRaster(4, 2, "Hx4A"), Adjust = new LocalAdjust { Exposure = -0.3 } }] };
        var clip = new Clip { Id = "a", Kind = ClipKind.Photo, Source = "a.jpg", Duration = 4, Look = look };
        var json = ProjectJson.Serialize(new Project { Films = [new Film { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = [clip] } }] });
        Assert.Contains("\"raster\"", json);
        var back = ProjectJson.Deserialize<Project>(json).Films[0].Tracks.Visual[0].Look!.Masks![0];
        Assert.Equal("sky", back.Kind);
        Assert.Equal(new MaskRaster(4, 2, "Hx4A"), back.Raster);
    }
}
