using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>Exports and discs never lose a finished file, and work folders that could not be removed are swept later.</summary>
public sealed class OutputSafetyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-output-safety-" + Guid.NewGuid().ToString("N"));

    public OutputSafetyTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public async Task StartUpSweepsOnlyStaleWorkFolders()
    {
        var cache = Path.Combine(_dir, "sweep-cache");
        var oldDisc = Directory.CreateDirectory(Path.Combine(cache, "disc-work-aaaa1111")).FullName;
        var newDisc = Directory.CreateDirectory(Path.Combine(cache, "disc-work-bbbb2222")).FullName;
        var oldRender = Directory.CreateDirectory(Path.Combine(cache, "render-work", "0123")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(cache, "analysis")).FullName;
        File.WriteAllText(Path.Combine(oldDisc, "a.m2ts"), "x");
        var longAgo = DateTime.UtcNow - AppMethods.StaleWorkAge - TimeSpan.FromHours(1);
        File.SetLastWriteTimeUtc(Path.Combine(oldDisc, "a.m2ts"), longAgo);
        Directory.SetLastWriteTimeUtc(oldDisc, longAgo);
        Directory.SetLastWriteTimeUtc(oldRender, longAgo);
        Directory.SetLastWriteTimeUtc(other, longAgo);
        await AppMethods.SweepStaleWork(cache);
        Assert.False(Directory.Exists(oldDisc));
        Assert.False(Directory.Exists(oldRender));
        Assert.True(Directory.Exists(newDisc));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public void AFinishedFileThatCouldNotTakeItsNameIsReportedWithWhereItIs()
    {
        var kept = Path.Combine(_dir, "film.1a2b3c4d.part.mp4");
        var error = ErrorCatalog.Translate(new Muninn.Core.Pipeline.OutputKeptException(Path.Combine(_dir, "film.mp4"), kept, new IOException("in use")));
        var data = Assert.IsType<ErrorData>(error.Data);
        Assert.Equal(ErrorCatalog.OutputKept, data.Code);
        Assert.Equal(kept, data.File);
        Assert.Contains("film.1a2b3c4d.part.mp4", error.Message);
    }

    [Fact]
    public void AnExportOverAFileHeldByAnotherProgramIsRefusedBeforeRendering()
    {
        var target = Path.Combine(_dir, "held.mp4");
        File.WriteAllText(target, "earlier film");
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Assert.Throws<RpcException>(() => AppMethods.CheckWritable(target));
            Assert.Equal(ErrorCatalog.OutputInUse, Assert.IsType<ErrorData>(error.Data).Code);
        }

        AppMethods.CheckWritable(target);
    }
}
