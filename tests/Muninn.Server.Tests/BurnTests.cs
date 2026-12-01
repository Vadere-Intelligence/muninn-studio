using Muninn.Core.Processing;
using Muninn.Disc.Burning;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class BurnTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-burn-" + Guid.NewGuid().ToString("N"));

    public BurnTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private string Iso(int bytes = 3_000_000)
    {
        var path = Path.Combine(_dir, "disc.iso");
        var data = new byte[bytes];
        new Random(5).NextBytes(data);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static BurnService Service(OpticalDrive drive, DryRunBurnRunner? runner = null, BurnTools? tools = null, bool dry = true)
    {
        return new BurnService(new FakeDriveProbe(drive), () => tools ?? new BurnTools(true, false, false), dry, () => runner ?? new DryRunBurnRunner { Step = TimeSpan.Zero });
    }

    [Fact]
    public async Task DryRunNeverRunsAProgramAndVerifiesAgainstTheImageItself()
    {
        var runner = new DryRunBurnRunner { Step = TimeSpan.Zero };
        var service = Service(FakeDriveProbe.BlankBluRay(), runner);
        var stages = new List<string>();
        var result = await service.BurnAsync(new BurnStartParams(Iso(), "/dev/sr0", 4, true, DryRun: false), (s, _) => stages.Add(s), CancellationToken.None);
        Assert.True(result.DryRun);
        Assert.True(result.Verified);
        var command = Assert.Single(runner.Commands);
        Assert.Equal("growisofs", command.FileName);
        Assert.Contains("-speed=4", command.Arguments);
        Assert.Contains("-Z", command.Arguments);
        Assert.Equal(new[] { "burning", "verifying", "done" }, stages.Distinct());
    }

    [Fact]
    public async Task ADeviceCheckRefusesBadMediaWithAPlainMessage()
    {
        var iso = Iso();
        var rom = new OpticalDrive("/dev/sr0", "Fake", true, new DriveMedia("BD-ROM", "complete", null, true));
        Assert.Contains("viene grabado", Service(rom).Check("/dev/sr0", iso));
        var dvd = new OpticalDrive("/dev/sr0", "Fake", true, new DriveMedia("DVD-R", "blank", UdevParser.NominalDvd, true));
        Assert.Contains("no es un Blu-ray", Service(dvd).Check("/dev/sr0", iso));
        var empty = new OpticalDrive("/dev/sr0", "Fake", true, null);
        Assert.Contains("ningún disco", Service(empty).Check("/dev/sr0", iso));
        var noBd = new OpticalDrive("/dev/sr0", "Fake", false, new DriveMedia("BD-R", "blank", UdevParser.NominalBluRay, true));
        Assert.Contains("no graba Blu-ray", Service(noBd).Check("/dev/sr0", iso));
        var used = new OpticalDrive("/dev/sr0", "Fake", true, new DriveMedia("BD-R", "complete", UdevParser.NominalBluRay, true));
        Assert.Contains("ya tiene datos", Service(used).Check("/dev/sr0", iso));
        var tiny = new OpticalDrive("/dev/sr0", "Fake", true, new DriveMedia("BD-R", "blank", 1_000_000, true));
        Assert.Contains("al disco le caben", Service(tiny).Check("/dev/sr0", iso));
        var rewritable = new OpticalDrive("/dev/sr0", "Fake", true, new DriveMedia("BD-RE", "complete", UdevParser.NominalBluRay, true));
        Assert.Null(Service(rewritable).Check("/dev/sr0", iso));
        Assert.Null(Service(FakeDriveProbe.BlankBluRay()).Check("/dev/sr0", iso));
        await Assert.ThrowsAsync<RpcException>(() => Service(rom).BurnAsync(new BurnStartParams(iso, "/dev/sr0"), (_, _) => { }, CancellationToken.None));
    }

    [Fact]
    public async Task WithoutAnyToolARealBurnExplainsHowToInstallOne()
    {
        var service = Service(FakeDriveProbe.BlankBluRay(), tools: new BurnTools(false, false, false), dry: false);
        var ex = await Assert.ThrowsAsync<RpcException>(() => service.BurnAsync(new BurnStartParams(Iso(), "/dev/sr0"), (_, _) => { }, CancellationToken.None));
        Assert.Contains("sudo pacman -S dvd+rw-tools", ex.Message);
        var info = service.Devices().ToString();
        Assert.NotNull(info);
    }

    [Fact]
    public async Task AFailedVerificationIsAnError()
    {
        var service = new BurnService(new FakeDriveProbe(FakeDriveProbe.BlankBluRay()), () => new BurnTools(true, false, false), forceDryRun: false, null, (_, _) => new MemoryStream(new byte[3_000_000]));
        // A real runner is never used here: swap in the dry runner through a custom burner to read back wrong data.
        var burner = new DiscBurner(new DryRunBurnRunner { Step = TimeSpan.Zero }, new BurnTools(true, false, false), (_, _) => new MemoryStream(new byte[3_000_000]));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => burner.BurnAsync(new BurnRequest(Iso(), FakeDriveProbe.BlankBluRay()), (_, _) => { }, CancellationToken.None));
        Assert.Contains("no coincide", ex.Message);
        Assert.NotNull(service);
    }

    [Fact]
    public async Task CancellingStopsTheBurn()
    {
        var runner = new DryRunBurnRunner { Step = TimeSpan.FromMilliseconds(50) };
        var service = Service(FakeDriveProbe.BlankBluRay(), runner);
        using var cts = new CancellationTokenSource();
        var task = service.BurnAsync(new BurnStartParams(Iso(), "/dev/sr0"), (_, p) => cts.Cancel(), cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(service.Cancel());
    }

    [Fact]
    public void ProgramsAreFoundInPathAndTheHintNamesTheArchPackage()
    {
        File.WriteAllText(Path.Combine(_dir, "xorriso"), "");
        var tools = BurnTools.Detect(new[] { _dir });
        Assert.False(tools.Growisofs);
        Assert.True(tools.Xorriso);
        Assert.Equal("xorriso", tools.Preferred);
        File.WriteAllText(Path.Combine(_dir, "growisofs"), "");
        Assert.Equal("growisofs", BurnTools.Detect(new[] { _dir }).Preferred);
        Assert.Null(new BurnTools(false, false, false).Preferred);
    }

    [Fact]
    public void CommandsAndProgressLines()
    {
        var grow = BurnCommands.Build("growisofs", "/dev/sr0", "/x/a.iso", 0);
        Assert.Equal(new[] { "-dvd-compat", "-Z", "/dev/sr0=/x/a.iso" }, grow.Arguments);
        var xorriso = BurnCommands.Build("xorriso", "/dev/sr1", "/x/a.iso", 6);
        Assert.Equal(new[] { "-as", "cdrecord", "-v", "dev=/dev/sr1", "speed=6", "-eject", "/x/a.iso" }, xorriso.Arguments);
        Assert.Equal(0.261, BurnCommands.ParseProgress("  1234567890/4723449856 (26.1%) @4.0x, remaining 5:10 RBU 100.0% UBU 99.8%")!.Value, 3);
        Assert.Equal(0.03, BurnCommands.ParseProgress("Track 01:  120 of 4000 MB written (fifo 100%) [buf  99%]  12.0x.")!.Value, 3);
        Assert.Null(BurnCommands.ParseProgress("Starting to write CD/DVD/BD at speed 4.0"));
        Assert.Throws<ArgumentException>(() => BurnCommands.Build("dd", "/dev/sr0", "x", 0));
    }

    [Fact]
    public void UdevPropertiesBecomeADriveWithItsMedia()
    {
        const string blank = "ID_CDROM=1\nID_CDROM_BD_R=1\nID_CDROM_BD_RE=1\nID_CDROM_MEDIA=1\nID_CDROM_MEDIA_BD_R=1\nID_CDROM_MEDIA_STATE=blank\nID_MODEL=BW-16D1HT\n";
        var drive = UdevParser.ToDrive("/dev/sr0", "ASUS BW-16D1HT", UdevParser.Properties(blank));
        Assert.True(drive.WritesBluRay);
        Assert.Equal("BD-R", drive.Media!.Kind);
        Assert.True(drive.Media.IsBlank);
        Assert.Equal(UdevParser.NominalBluRay, drive.Media.CapacityBytes);

        const string re = "ID_CDROM=1\nID_CDROM_BD_R=1\nID_CDROM_MEDIA=1\nID_CDROM_MEDIA_BD_RE=1\nID_CDROM_MEDIA_BD_R=1\nID_CDROM_MEDIA_STATE=complete\n";
        var reDrive = UdevParser.ToDrive("/dev/sr0", null, UdevParser.Properties(re));
        Assert.Equal("BD-RE", reDrive.Media!.Kind);
        Assert.True(reDrive.Media.IsRewritable);

        Assert.Null(UdevParser.ToDrive("/dev/sr0", null, UdevParser.Properties("ID_CDROM=1\n")).Media);
        Assert.Equal(12219392L * 2048, UdevParser.FreeBytesFromMediaInfo(" Free Blocks:     12219392*2KB\n"));
        Assert.Null(UdevParser.FreeBytesFromMediaInfo("nothing"));
    }

    [Fact]
    public void ProbeNeverNeedsADevice()
    {
        // The real probe only reads /sys and the udev database; it must work (and return a list) on a machine without a drive.
        var list = new UdevDriveProbe().List();
        Assert.NotNull(list);
    }
}
