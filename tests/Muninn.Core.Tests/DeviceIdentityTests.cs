using Muninn.Core.Media;

namespace Muninn.Core.Tests;

public sealed class DeviceIdentityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-device-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFiles.DeleteDirectory(_dir);
    }

    [Theory]
    [InlineData("Apple", "iPhone 14 Pro", "Apple iPhone 14 Pro")]
    [InlineData("SAMSUNG", "SM-G991B", "Samsung SM-G991B")]
    [InlineData("samsung", "SM-G991B", "Samsung SM-G991B")]
    [InlineData("NIKON CORPORATION", "NIKON D750", "NIKON D750")]
    [InlineData("Google", "Pixel 8", "Google Pixel 8")]
    [InlineData("OnePlus", "ONEPLUS A6013", "ONEPLUS A6013")]
    [InlineData("  Canon ", "Canon EOS 90D\0\0", "Canon EOS 90D")]
    public void TheNameIsTheMakeAndTheModelWithoutRepeats(string make, string model, string name)
    {
        Assert.Equal(name, DeviceIdentity.FromTags(make, model)!.Name);
    }

    [Fact]
    public void TheKeyIgnoresCaseAndPaddingSoTheSamePhoneIsOneDevice()
    {
        Assert.Equal(DeviceIdentity.FromTags("SAMSUNG", "SM-G991B")!.Key, DeviceIdentity.FromTags(" samsung", "sm-g991b ")!.Key);
        Assert.NotEqual(DeviceIdentity.FromTags("Apple", "iPhone 14")!.Key, DeviceIdentity.FromTags("Apple", "iPhone 15")!.Key);
    }

    [Fact]
    public void TheBodySerialTellsTwoPhonesOfTheSameModelApart()
    {
        var one = DeviceIdentity.FromTags("Google", "Pixel 8", "R5CT12345A")!;
        var two = DeviceIdentity.FromTags("Google", "Pixel 8", "R5CT99999B")!;
        Assert.NotEqual(one.Key, two.Key);
        Assert.EndsWith("345A", one.Name);
        Assert.NotEqual(one.Name, two.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0000000000")]
    [InlineData("unknown")]
    [InlineData("11111111")]
    public void APlaceholderSerialIsNotASerial(string? serial)
    {
        Assert.Equal(DeviceIdentity.FromTags("Apple", "iPhone 14")!.Key, DeviceIdentity.FromTags("Apple", "iPhone 14", serial)!.Key);
    }

    [Fact]
    public void NoMakeAndNoModelIsNoDevice()
    {
        Assert.Null(DeviceIdentity.FromTags(null, null));
        Assert.Null(DeviceIdentity.FromTags("  ", "\0\0"));
    }

    [Fact]
    public void WithoutCameraTagsTheFolderStandsInForTheDevice()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Ana's phone"));
        var file = Path.Combine(_dir, "Ana's phone", "a.jpg");
        File.WriteAllText(file, "x");
        var d = DeviceIdentity.FromFolder(file);
        Assert.True(d.FromFolder);
        Assert.Equal("Ana's phone", d.Name);
        Assert.StartsWith("folder:", d.Key);
    }

    [UnixFact]
    public void AStagedLinkKeepsTheFolderTheFileCameFrom()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "pablo"));
        Directory.CreateDirectory(Path.Combine(_dir, "staged"));
        var real = Path.Combine(_dir, "pablo", "p.jpg");
        File.WriteAllText(real, "x");
        var link = Path.Combine(_dir, "staged", "p.jpg");
        File.CreateSymbolicLink(link, real);
        Assert.Equal(DeviceIdentity.FromFolder(real).Key, DeviceIdentity.FromFolder(link).Key);
        Assert.Equal("pablo", DeviceIdentity.FromFolder(link).Name);
    }
}

public sealed class DeviceClockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-clock-tests-" + Guid.NewGuid().ToString("N"));

    public DeviceClockTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static readonly DateTimeOffset Noon = new(2026, 7, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnOffsetMovesTheTimeAndLeavesTheOriginalAlone()
    {
        var clock = new DeviceClock("a", "A", 7200);
        Assert.Equal(Noon.AddHours(2), clock.Correct(Noon));
        Assert.Equal(Noon, Noon);
    }

    [Fact]
    public void ADriftGrowsWithTheTimeSinceTheAnchor()
    {
        var anchor = Noon.ToUnixTimeSeconds();
        var clock = new DeviceClock("a", "A", 60, 120, anchor);
        Assert.Equal(60, clock.CorrectionSeconds(anchor));
        Assert.Equal(60 + 240, clock.CorrectionSeconds(anchor + 2 * 86400));
        Assert.Equal(60 - 120, clock.CorrectionSeconds(anchor - 86400));
    }

    [Fact]
    public void ADeviceWithoutAClockKeepsItsTime()
    {
        var set = new DeviceClockSet(new[] { new DeviceClock("a", "A", 3600) });
        Assert.Equal(Noon.AddHours(1), set.Correct("a", Noon));
        Assert.Equal(Noon, set.Correct("other", Noon));
        Assert.Null(set.Correct("a", null));
        Assert.Equal(Noon, DeviceClockSet.Empty.Correct("a", Noon));
    }

    [Fact]
    public void TheSidecarOfAStagedFolderRoundTripsAndAMissingOrDamagedOneIsEmpty()
    {
        Assert.Empty(DeviceClockSet.Load(_dir).All);
        DeviceClockSet.Save(_dir, new[] { new DeviceClock("a", "A", 3600, 0, 0, true, "manual"), new DeviceClock("b", "B") });
        var back = DeviceClockSet.Load(_dir);
        Assert.Equal(2, back.All.Count);
        Assert.Equal(3600, back.Find("a")!.OffsetSeconds);
        Assert.Equal("manual", back.Find("a")!.Origin);
        Assert.True(back.Any);
        File.WriteAllText(Path.Combine(_dir, DeviceClockSet.SidecarName), "{ nonsense");
        Assert.Empty(DeviceClockSet.Load(_dir).All);
    }

    [Fact]
    public void TwoStretchesOfOneDevicePickTheClockByCaptureTime()
    {
        var morning = Noon.AddHours(-4).ToUnixTimeSeconds();
        var set = new DeviceClockSet(new[]
        {
            new DeviceClock("a", "A", 3600, 0, 0, false, "auto", morning - 3600, morning + 3600),
            new DeviceClock("a", "A", 0, 0, 0, false, "manual", Noon.ToUnixTimeSeconds() - 600, Noon.ToUnixTimeSeconds() + 600),
        });
        Assert.Equal(Noon.AddHours(-3), set.Correct("a", Noon.AddHours(-4)));
        Assert.Equal(Noon, set.Correct("a", Noon));
        // outside both stretches: no correction
        Assert.Equal(Noon.AddDays(3), set.Correct("a", Noon.AddDays(3)));
        // a clock without bounds (an older project) covers everything
        Assert.Equal(Noon.AddDays(3).AddHours(1), new DeviceClockSet(new[] { new DeviceClock("a", "A", 3600) }).Correct("a", Noon.AddDays(3)));
    }

    [Fact]
    public void TheSidecarNamesTheDeviceOfEachStagedFileAndAnOlderOneStillReads()
    {
        var bounded = new DeviceClock("a", "A", 3600, 0, 0, false, "auto", 100, 200);
        DeviceClockSet.Save(_dir, new[] { bounded, new DeviceClock("b", "B") }, new Dictionary<string, string> { ["IMG_1.jpg"] = "a", ["../evil.jpg"] = "b" });
        var back = DeviceClockSet.Load(_dir);
        Assert.Equal("a", back.KeyOf(Path.Combine(_dir, "IMG_1.jpg")));
        Assert.Null(back.KeyOf(Path.Combine(_dir, "other.jpg")));
        Assert.Equal("read", back.KeyOf(Path.Combine(_dir, "other.jpg"), _ => "read"));
        Assert.Single(back.Files);
        Assert.Equal((100L, 200L), (back.Find("a")!.FromUnix!.Value, back.Find("a")!.ToUnix!.Value));
        File.WriteAllText(Path.Combine(_dir, DeviceClockSet.SidecarName), """[{ "key": "a", "name": "A", "offsetSeconds": 60 }]""");
        var old = DeviceClockSet.Load(_dir);
        Assert.Equal(60, old.Find("a")!.OffsetSeconds);
        Assert.Empty(old.Files);
    }

    [Fact]
    public void AnAbsurdClockIsIgnoredInsteadOfThrowing()
    {
        // a hand-edited project or sidecar: an offset of millennia, a NaN drift
        var huge = new DeviceClock("a", "A", long.MaxValue / 4);
        Assert.Equal(Noon, huge.Correct(Noon));
        var nan = new DeviceClock("a", "A", 60, double.NaN, 0);
        Assert.Equal(Noon.AddSeconds(60), nan.Correct(Noon));
        var wild = new DeviceClock("a", "A", 0, 1e12, 0);
        Assert.Equal(DeviceClock.MaxDriftSecondsPerDay, wild.Sanitized().DriftSecondsPerDay);
        var project = Muninn.Core.Model.ProjectSanitizer.Sanitize(new Muninn.Core.Model.Project { Devices = { huge, nan } });
        Assert.All(project.Devices, d => Assert.True(Math.Abs(d.OffsetSeconds) <= DeviceClock.MaxOffsetSeconds && double.IsFinite(d.DriftSecondsPerDay)));
    }

    [Fact]
    public void TheClocksTravelInsideTheProjectFile()
    {
        var project = new Muninn.Core.Model.Project { Devices = { new DeviceClock("a", "A", 5400, 0, 0, false, "auto") } };
        var path = Path.Combine(_dir, "p.muninn.json");
        project.Save(path);
        var loaded = Muninn.Core.Model.Project.Load(path);
        var clock = Assert.Single(loaded.Devices);
        Assert.Equal(5400, clock.OffsetSeconds);
        Assert.Equal("A", clock.Name);
        Assert.Empty(new Muninn.Core.Model.Project().Devices);
    }
}

[Collection("Language")]
public sealed class DeviceReasonTests : IDisposable
{
    private readonly string _old = Muninn.Core.Localization.Loc.Current;

    public void Dispose()
    {
        Muninn.Core.Localization.Loc.Current = _old;
    }

    [Fact]
    public void AGroupOfTwoDevicesIsListedAsTheSameMomentOnAnotherPhoneAndPointsAtTheKeptPhoto()
    {
        Muninn.Core.Localization.Loc.Current = Muninn.Core.Localization.Loc.Spanish;
        var d = Muninn.Core.Directing.ExcludedReasons.Describe("excluded: burst-device of IMG_0042.jpg (g3), lower score");
        Assert.Equal("burst-device", d.Code);
        Assert.Equal("IMG_0042.jpg", d.DuplicateOf);
        Assert.Contains("móvil", d.Text);
        Muninn.Core.Localization.Loc.Current = Muninn.Core.Localization.Loc.English;
        Assert.Contains("device", Muninn.Core.Directing.ExcludedReasons.Describe("excluded: burst-device of a.jpg (g1), lower score").Text);
    }
}
