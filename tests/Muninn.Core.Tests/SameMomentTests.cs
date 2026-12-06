using Muninn.Core.Library;

namespace Muninn.Core.Tests;

public sealed class SameMomentTests
{
    private static float[] Scene(int seed)
    {
        var rng = new Random(seed);
        return Enumerable.Range(0, 64).Select(_ => (float)(rng.NextDouble() * 2 - 1)).ToArray();
    }

    private static float[] Near(float[] v, int seed)
    {
        var rng = new Random(seed);
        return v.Select(x => x + (float)((rng.NextDouble() - 0.5) * 0.06)).ToArray();
    }

    [Fact]
    public void TheSameSceneAtTheSameMomentOnTwoDevicesIsOneGroupAndTheBestStays()
    {
        var s = Scene(1);
        var items = new List<MomentItem>
        {
            new(1, "a", 1000, Near(s, 1), 5.1),
            new(2, "b", 1030, Near(s, 2), 6.4),
            new(3, "a", 5000, Near(Scene(2), 3), 5.0),
        };
        var g = Assert.Single(SameMoment.Group(items));
        Assert.Equal(new long[] { 1, 2 }, g.Members.Order().ToArray());
        Assert.Equal(2, g.Kept);
    }

    [Fact]
    public void OutOfTheWindowOrAnotherSceneOrTheSameDeviceIsNotAGroup()
    {
        var s = Scene(1);
        var items = new List<MomentItem>
        {
            new(1, "a", 1000, Near(s, 1), 5),
            new(2, "b", 1000 + 600, Near(s, 2), 5), // ten minutes later
            new(3, "b", 1010, Near(Scene(9), 3), 5), // another scene
            new(4, "a", 1015, Near(s, 4), 5), // the same device: the analysis deals with bursts
        };
        Assert.Empty(SameMoment.Group(items));
    }

    [Fact]
    public void TheClocksDecideWhetherTwoPhotosAreTheSameMoment()
    {
        var s = Scene(4);
        // b wrote 7200 s too little: as written they are two hours apart, corrected they are 20 s apart
        var written = new List<MomentItem> { new(1, "a", 10_000, Near(s, 1), 5), new(2, "b", 10_020 - 7200, Near(s, 2), 5) };
        Assert.Empty(SameMoment.Group(written));
        var corrected = new List<MomentItem> { written[0], written[1] with { Taken = written[1].Taken + 7200 } };
        Assert.Single(SameMoment.Group(corrected));
    }

    [Fact]
    public void ThreeDevicesInOneGroupKeepOnePhoto()
    {
        var s = Scene(6);
        var items = Enumerable.Range(0, 3).Select(i => new MomentItem(10 + i, "dev" + i, 500 + i * 20, Near(s, i), i == 1 ? 7 : 5)).ToList();
        var g = Assert.Single(SameMoment.Group(items));
        Assert.Equal(3, g.Members.Count);
        Assert.Equal(11, g.Kept);
    }
}
