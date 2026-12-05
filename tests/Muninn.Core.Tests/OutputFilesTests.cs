using Muninn.Core.Pipeline;

namespace Muninn.Core.Tests;

/// <summary>Finished outputs are written beside the target and renamed; a rename that fails keeps the finished file instead of deleting it.</summary>
public sealed class OutputFilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-output-tests-" + Guid.NewGuid().ToString("N"));

    public OutputFilesTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public void PublishReplacesTheTarget()
    {
        var target = Path.Combine(_dir, "film.mp4");
        File.WriteAllText(target, "old");
        var part = OutputFiles.PartPath(target);
        Assert.Equal(_dir, Path.GetDirectoryName(part));
        Assert.EndsWith(".mp4", part);
        File.WriteAllText(part, "new");
        OutputFiles.Publish(part, target);
        Assert.Equal("new", File.ReadAllText(target));
        Assert.False(File.Exists(part));
    }

    [Fact]
    public void AFailedRenameKeepsTheFinishedFileAndSaysWhere()
    {
        // a target that cannot be replaced (here a folder; on Windows typically a film open in a player)
        var target = Path.Combine(_dir, "film.mp4");
        Directory.CreateDirectory(target);
        var part = OutputFiles.PartPath(target);
        File.WriteAllText(part, "finished");
        var kept = Assert.Throws<OutputKeptException>(() => OutputFiles.Publish(part, target));
        Assert.Equal(part, kept.KeptAt);
        Assert.Equal(target, kept.Target);
        Assert.Equal("finished", File.ReadAllText(part));
    }

    [Fact]
    public void CleanUpNeverThrowsAndRemovesReadOnlyFiles()
    {
        var work = Path.Combine(_dir, "work");
        Directory.CreateDirectory(Path.Combine(work, "sub"));
        var file = Path.Combine(work, "sub", "a.bin");
        File.WriteAllText(file, "x");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        Assert.True(OutputFiles.TryDeleteDirectory(work));
        Assert.False(Directory.Exists(work));
        Assert.True(OutputFiles.TryDelete(Path.Combine(_dir, "never-existed")));
        Assert.True(OutputFiles.TryDeleteDirectory(Path.Combine(_dir, "never-existed")));
    }
}
