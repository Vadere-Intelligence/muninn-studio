using Muninn.Core.Model;

namespace Muninn.Core.Tests;

public class PhotoEditLookTests
{
    private static Look Edited()
    {
        return new Look
        {
            Exposure = 0.3,
            Clarity = 0.4,
            Texture = -0.2,
            Curve = new ToneCurve
            {
                Master = [new CurvePoint(0, 0), new CurvePoint(0.25, 0.2), new CurvePoint(1, 1)],
                Blue = [new CurvePoint(0, 0.05), new CurvePoint(1, 0.95)],
            },
            Hsl = new HslMix { Orange = new HslBand { H = 0.2, S = -0.3, L = 0.1 }, Aqua = new HslBand { S = 0.5 } },
            Grading = new ColorGrading
            {
                Shadows = new GradeWheel { Hue = 220, Sat = 0.5, Lum = -0.1 },
                Global = new GradeWheel { Hue = 30, Sat = 0.2 },
                Blending = 0.6,
                Balance = -0.2,
            },
            Masks =
            [
                new LocalMask { Id = "m1", Kind = "radial", Cx = 0.4, Cy = 0.5, Rx = 0.2, Ry = 0.3, Angle = 15, Feather = 0.6, Invert = true, Adjust = new LocalAdjust { Exposure = 0.5, Clarity = 0.3 } },
                new LocalMask
                {
                    Id = "m2",
                    Kind = "brush",
                    Strokes = [new BrushStroke { Size = 0.1, Feather = 0.5, Flow = 0.8, Erase = false, Points = [new CurvePoint(0.1, 0.2), new CurvePoint(0.3, 0.4)] }],
                    Adjust = new LocalAdjust { Saturation = -0.5 },
                },
            ],
        };
    }

    private static Project ProjectWith(Look look)
    {
        var clip = new Clip { Id = "a", Kind = ClipKind.Photo, Source = "a.jpg", Duration = 4, Look = look };
        return new Project { Films = [new Film { Id = "f", Name = "t", Tracks = new FilmTracks { Visual = [clip] } }] };
    }

    [Fact]
    public void ManualEditingFieldsSurviveTheProjectJson()
    {
        var json = ProjectJson.Serialize(ProjectWith(Edited()));
        foreach (var key in new[] { "\"curve\"", "\"master\"", "\"hsl\"", "\"orange\"", "\"grading\"", "\"clarity\"", "\"texture\"", "\"masks\"", "\"strokes\"", "\"cx\"", "\"invert\"" })
        {
            Assert.Contains(key, json);
        }

        var back = ProjectJson.Deserialize<Project>(json);
        var look = back.Films[0].Tracks.Visual[0].Look!;
        Assert.Equal(0.25, look.Curve!.Master![1].X);
        Assert.Equal(0.95, look.Curve.Blue![1].Y);
        Assert.Equal(0.2, look.Hsl!.Orange!.H);
        Assert.Equal(220, look.Grading!.Shadows!.Hue);
        Assert.Equal(0.6, look.Grading.Blending);
        Assert.Equal(2, look.Masks!.Count);
        Assert.Equal("radial", look.Masks[0].Kind);
        Assert.True(look.Masks[0].Invert);
        Assert.Equal(0.4, look.Masks[1].Strokes![0].Points[1].Y);
        Assert.Equal(-0.5, look.Masks[1].Adjust!.Saturation);
        Assert.Equal(json, ProjectJson.Serialize(back));
    }

    [Fact]
    public void OldProjectsWithoutTheNewFieldsLoadUnchanged()
    {
        var json = ProjectJson.Serialize(ProjectWith(new Look { Exposure = 0.2, Preset = "cine" }));
        foreach (var key in new[] { "curve", "hsl", "grading", "clarity", "texture", "masks" })
        {
            Assert.DoesNotContain($"\"{key}\"", json);
        }

        var look = ProjectJson.Deserialize<Project>(json).Films[0].Tracks.Visual[0].Look!;
        Assert.Null(look.Curve);
        Assert.Null(look.Masks);
        Assert.Equal("cine", look.Preset);
    }
}
