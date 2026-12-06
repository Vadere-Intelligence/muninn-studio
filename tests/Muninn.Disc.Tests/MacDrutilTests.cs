using Muninn.Disc.Burning;
using Xunit;

namespace Muninn.Disc.Tests;

/// <summary>Sample outputs written from the drutil(1) man page and the output people post for it; the parsers must cope with them on any OS.</summary>
public class MacDrutilTests
{
    private const string List = """
           Vendor   Product           Rev   Bus       SupportLevel
        1  HL-DT-ST BD-RE  BU40N      1.03  USB       Unsupported
        2  MATSHITA DVD-R   UJ-857E   ZA0C  ATAPI     Apple Shipping
        """;

    private const string InfoBd = """
         Vendor   Product           Rev
         HL-DT-ST BD-RE  BU40N      1.03

           Interconnect: USB
           SupportLevel: Unsupported
                  Cache: 4096k
               CD-Write: -R, -RW, BUFE, Test, IndexPts, ISRC
              DVD-Write: -R, -RDL, -RW, +R, +RDL, +RW, BUFE, Test
               BD-Write: -R, -RE, BUFE
            Strategies: CD-TAO, CD-SAO, DVD-DAO
        """;

    private const string InfoDvdOnly = """
         Vendor   Product           Rev
         MATSHITA DVD-R   UJ-857E   ZA0C

               CD-Write: -R, -RW, BUFE, Test, IndexPts, ISRC
              DVD-Write: -R, -RDL, -RW, +R, +RDL, +RW, BUFE, Test
               BD-Write: None
        """;

    private const string StatusBlankBd = """
         Vendor   Product           Rev
         HL-DT-ST BD-RE  BU40N      1.03

                   Type: BD-R                 Name: /dev/disk4
               Sessions: 1                  Tracks: 1
           Overwritable:   00:00:00         blocks:        0 /   0.00MB /   0.00MiB
             Space Free: 713:00:00          blocks:  12219392 /  25.03GB /  23.31GiB
             Space Used:   00:00:00         blocks:        0 /   0.00MB /   0.00MiB
            Writability: blank, appendable
        """;

    private const string StatusUsedDvd = """
         Vendor   Product           Rev
         MATSHITA DVD-R   UJ-857E   ZA0C

                   Type: DVD-R                Name: /dev/disk2
               Sessions: 1                  Tracks: 1
           Overwritable:   00:00:00         blocks:        0 /   0.00MB /   0.00MiB
             Space Free:   00:00:00         blocks:        0 /   0.00MB /   0.00MiB
             Space Used: 29:34:21         blocks:  133071 / 272.54MB / 259.91MiB
            Writability:
        """;

    private const string StatusEmpty = """
         Vendor   Product           Rev
         HL-DT-ST BD-RE  BU40N      1.03

                   Type: No Media Inserted
        """;

    [Fact]
    public void ListGivesNumberAndCleanName()
    {
        var drives = DrutilParser.ParseList(List);
        Assert.Equal(2, drives.Count);
        Assert.Equal(1, drives[0].Index);
        Assert.Equal("HL-DT-ST BD-RE BU40N", drives[0].Name);
        Assert.Equal(2, drives[1].Index);
        Assert.Equal("MATSHITA DVD-R UJ-857E", drives[1].Name);
    }

    [Fact]
    public void InfoTellsBluRayWriters()
    {
        Assert.True(DrutilParser.WritesBluRay(InfoBd));
        Assert.False(DrutilParser.WritesBluRay(InfoDvdOnly));
        Assert.False(DrutilParser.WritesBluRay("nothing here"));
    }

    [Fact]
    public void BlankBluRayHasRealCapacity()
    {
        var media = DrutilParser.ParseStatus(StatusBlankBd);
        Assert.NotNull(media);
        Assert.Equal("BD-R", media!.Kind);
        Assert.True(media.IsBlank);
        Assert.True(media.IsBluRay);
        Assert.Equal(12_219_392L * 2048, media.CapacityBytes);
        Assert.False(media.CapacityIsNominal);
        Assert.Equal("/dev/disk4", DrutilParser.BsdName(StatusBlankBd));
    }

    [Fact]
    public void UsedDiscIsCompleteWithNominalCapacity()
    {
        var media = DrutilParser.ParseStatus(StatusUsedDvd);
        Assert.NotNull(media);
        Assert.Equal("DVD-R", media!.Kind);
        Assert.Equal("complete", media.State);
        Assert.Equal(UdevParser.NominalDvd, media.CapacityBytes);
        Assert.True(media.CapacityIsNominal);
    }

    [Fact]
    public void EmptyTrayHasNoMedia()
    {
        Assert.Null(DrutilParser.ParseStatus(StatusEmpty));
        Assert.Null(DrutilParser.BsdName(StatusEmpty));
    }

    [Fact]
    public void DrutilCommandAndProgress()
    {
        var command = BurnCommands.Build("drutil", "1", "/tmp/x.iso", 4);
        Assert.Equal("drutil", command.FileName);
        Assert.Equal(new[] { "-drive", "1", "burn", "-noverify", "-mount", "-speed", "4", "/tmp/x.iso" }, command.Arguments);
        Assert.Equal(0.45, BurnCommands.ParseProgress("Burning Track 1: [=====     ] 45%"));
        Assert.Null(BurnCommands.ParseProgress("Preparing..."));
        Assert.Equal("drutil", new BurnTools(false, false, false, Drutil: true).Preferred);
    }

    [Fact]
    public void HybridImageArguments()
    {
        var args = MacIso.Args("/w/avchd", "/o/disc.iso", "HOLIDAY", "2.50");
        Assert.Equal(new[] { "makehybrid", "-iso", "-udf", "-udf-version", "2.50", "-default-volume-name", "HOLIDAY", "-o", "/o/disc.iso", "/w/avchd" }, args);
        Assert.Contains("-udf", AvchdBuilder.IsoArgs("/usr/bin/hdiutil", false, "V", "/o/d.iso", "/w/f"));
    }
}
