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
        TestFiles.DeleteDirectory(_dir);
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
        var tiny = new OpticalDrive("/dev/sr0", "Fake", true, new DriveMedia("BD-R", "blank", 1_000_000, false));
        Assert.Contains("al disco le caben", Service(tiny).Check("/dev/sr0", iso));
        var rewritable = new OpticalDrive("/dev/sr0", "Fake", true, new DriveMedia("BD-RE", "complete", UdevParser.NominalBluRay, true));
        Assert.Null(Service(rewritable).Check("/dev/sr0", iso));
        Assert.Null(Service(FakeDriveProbe.BlankBluRay()).Check("/dev/sr0", iso));
        await Assert.ThrowsAsync<RpcException>(() => Service(rom).BurnAsync(new BurnStartParams(iso, "/dev/sr0"), (_, _) => { }, CancellationToken.None));
    }

    /// <summary>A minimal ISO 9660 image whose root holds the given folders (enough for the image-kind check).</summary>
    private string IsoWithRoot(string name, params string[] folders)
    {
        const int Sector = 2048;
        var image = new byte[Sector * 24];
        // primary volume descriptor at sector 16, terminator at 17, root directory at 18
        image[16 * Sector] = 1;
        System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(image, (16 * Sector) + 1);
        image[17 * Sector] = 255;
        System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(image, (17 * Sector) + 1);
        var records = new List<byte[]>();
        byte[] Record(byte[] id)
        {
            var length = 33 + id.Length + (id.Length % 2 == 0 ? 1 : 0);
            var r = new byte[length];
            r[0] = (byte)length;
            BitConverter.GetBytes(18u).CopyTo(r, 2);
            BitConverter.GetBytes((uint)Sector).CopyTo(r, 10);
            r[25] = 2;
            r[32] = (byte)id.Length;
            id.CopyTo(r, 33);
            return r;
        }

        records.Add(Record(new byte[] { 0 }));
        records.Add(Record(new byte[] { 1 }));
        records.AddRange(folders.Select(f => Record(System.Text.Encoding.ASCII.GetBytes(f))));
        Record(new byte[] { 0 }).CopyTo(image, (16 * Sector) + 156);
        var pos = 18 * Sector;
        foreach (var r in records)
        {
            r.CopyTo(image, pos);
            pos += r.Length;
        }

        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, image);
        return path;
    }

    [Fact]
    public async Task ADvdImageGoesOnADvdAndIsRefusedOnABluRay()
    {
        var dvdIso = IsoWithRoot("dvd.iso", "AUDIO_TS", "VIDEO_TS");
        Assert.Equal(DiscImageKind.Dvd, DiscImage.Resolve(dvdIso));
        Assert.Equal(DiscImageKind.BluRay, DiscImage.Resolve(IsoWithRoot("bd.iso", "BDMV", "CERTIFICATE")));
        Assert.Equal(DiscImageKind.BluRay, DiscImage.Resolve(Iso()));
        var blankDvd = new OpticalDrive("/dev/sr0", "Fake", false, new DriveMedia("DVD-R", "blank", UdevParser.NominalDvd, true));
        Assert.Null(Service(blankDvd).Check("/dev/sr0", dvdIso));
        Assert.Contains("DVD virgen", Service(FakeDriveProbe.BlankBluRay()).Check("/dev/sr0", dvdIso));
        var cd = new OpticalDrive("/dev/sr0", "Fake", false, new DriveMedia("CD-R", "blank", UdevParser.NominalCd, true));
        Assert.Contains("no es un DVD grabable", Service(cd).Check("/dev/sr0", dvdIso));
        var usedDvd = new OpticalDrive("/dev/sr0", "Fake", false, new DriveMedia("DVD+R", "complete", UdevParser.NominalDvd, true));
        Assert.Contains("DVD-R o DVD+R virgen", Service(usedDvd).Check("/dev/sr0", dvdIso));

        // AVCHD (named by the app) goes on a DVD or a Blu-ray, never on a CD
        var avchd = Iso();
        Assert.Null(Service(blankDvd).Check("/dev/sr0", avchd, "avchd"));
        Assert.Null(Service(FakeDriveProbe.BlankBluRay()).Check("/dev/sr0", avchd, "avchd"));
        Assert.Contains("no sirve para esta imagen", Service(cd).Check("/dev/sr0", avchd, "avchd"));

        // the whole burn takes the DVD (a simulation: no program runs and no device is opened)
        var runner = new DryRunBurnRunner { Step = TimeSpan.Zero };
        var result = await Service(blankDvd, runner).BurnAsync(new BurnStartParams(dvdIso, "/dev/sr0"), (_, _) => { }, CancellationToken.None);
        Assert.True(result.Verified);
        Assert.Single(runner.Commands);
        await Assert.ThrowsAsync<RpcException>(() => Service(FakeDriveProbe.BlankBluRay()).BurnAsync(new BurnStartParams(dvdIso, "/dev/sr0"), (_, _) => { }, CancellationToken.None));
    }

    [Fact]
    public void ImapiTakesTheDvdSpeedForADvd()
    {
        Assert.Equal(4 * ImapiMapping.DvdSectorsPerSecondAt1x, ImapiMapping.WriteSpeed(4, 9));
        Assert.Equal(4 * ImapiMapping.BluRaySectorsPerSecondAt1x, ImapiMapping.WriteSpeed(4, 18));
        Assert.Equal(-1, ImapiMapping.WriteSpeed(0, 9));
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
        Assert.Equal(new[] { "-as", "cdrecord", "-v", "dev=/dev/sr1", "speed=6", "/x/a.iso" }, xorriso.Arguments);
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

    [Fact]
    public void RealCapacityOfADualLayerDiscIsReadFromMediaInfo()
    {
        var nominal = FakeDriveProbe.BlankBluRay();
        var real = UdevParser.WithRealCapacity(nominal.Media!, "Mounted Media: 41h, BD-R SRM\n Free Blocks:    24307712*2KB\n");
        Assert.False(real.CapacityIsNominal);
        Assert.Equal(24307712L * 2048, real.CapacityBytes);
        var drive = nominal with { Media = real };
        Assert.Null(DiscBurner.CheckMedia(drive, 40_000_000_000));
        Assert.Null(DiscBurner.CheckMediaWarning(drive, 40_000_000_000));
        Assert.NotNull(DiscBurner.CheckMedia(drive, 60_000_000_000));
    }

    [Fact]
    public void NominalCapacityWarnsInsteadOfBlocking()
    {
        var drive = FakeDriveProbe.BlankBluRay();
        Assert.Null(DiscBurner.CheckMedia(drive, 40_000_000_000));
        Assert.Contains("capacidad real", DiscBurner.CheckMediaWarning(drive, 40_000_000_000));
        Assert.Null(DiscBurner.CheckMediaWarning(drive, 20_000_000_000));
        Assert.Same(drive.Media, UdevParser.WithRealCapacity(drive.Media!, "nothing useful"));
    }

    [UnixFact]
    public void ServiceReadsTheRealCapacityThroughTheMediaInfoReader()
    {
        var iso = Path.Combine(_dir, "big.iso");
        using (var f = File.Create(iso))
        {
            f.SetLength(40_000_000_000);
        }

        var service = new BurnService(new FakeDriveProbe(FakeDriveProbe.BlankBluRay()), () => new BurnTools(true, false, false), true, null, null, _ => "Free Blocks: 24307712*2KB");
        Assert.Null(service.Check("/dev/sr0", iso));
        var small = new BurnService(new FakeDriveProbe(FakeDriveProbe.BlankBluRay()), () => new BurnTools(true, false, false), true, null, null, _ => "Free Blocks: 12219392*2KB");
        Assert.NotNull(small.Check("/dev/sr0", iso));
    }

    [Fact]
    public async Task VerifyWaitsForTheMediumAndEjectsOnlyAtTheEnd()
    {
        var iso = Iso();
        var opens = 0;
        var order = new List<string>();
        var burner = new DiscBurner(
            new DryRunBurnRunner { Step = TimeSpan.Zero },
            new BurnTools(false, true, false),
            (_, _) =>
            {
                opens++;
                order.Add("open");
                return opens < 3 ? throw new IOException("Medium not present - tray open") : (Stream)File.OpenRead(iso);
            },
            (_, _) =>
            {
                order.Add("eject");
                return Task.CompletedTask;
            })
        {
            OpenRetryDelay = TimeSpan.Zero,
        };
        var result = await burner.BurnAsync(new BurnRequest(iso, FakeDriveProbe.BlankBluRay()), (_, _) => { }, CancellationToken.None);
        Assert.True(result.Verified);
        Assert.Equal(3, opens);
        Assert.Equal("eject", order[^1]);
        Assert.Equal(1, order.Count(x => x == "eject"));
    }

    [Fact]
    public async Task ADriveThatNeverComesBackIsAReadableError()
    {
        var iso = Iso();
        var service = new BurnService(new FakeDriveProbe(FakeDriveProbe.BlankBluRay()), () => new BurnTools(true, false, false), forceDryRun: false, () => new DryRunBurnRunner { Step = TimeSpan.Zero }, (_, _) => throw new IOException("Medium not present - tray open"));
        // The dry flag is off, so the burn would use the real runner: go through the burner directly with the same stream factory.
        var burner = new DiscBurner(new DryRunBurnRunner { Step = TimeSpan.Zero }, new BurnTools(true, false, false), (_, _) => throw new IOException("tray open")) { OpenAttempts = 2, OpenRetryDelay = TimeSpan.Zero };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => burner.BurnAsync(new BurnRequest(iso, FakeDriveProbe.BlankBluRay()), (_, _) => { }, CancellationToken.None));
        Assert.Contains("se ha grabado", ex.Message);
        Assert.NotNull(service);
    }
}
