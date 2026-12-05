using Muninn.Disc;

namespace Muninn.Disc.Tests;

public class BdmvFolderSafetyTests
{
    private static string Scratch()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "bdmv-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string Authored(string root)
    {
        var src = Path.Combine(root, "authored");
        Directory.CreateDirectory(Path.Combine(src, "BDMV", "STREAM"));
        File.WriteAllText(Path.Combine(src, "BDMV", "index.bdmv"), "new");
        Directory.CreateDirectory(Path.Combine(src, "CERTIFICATE"));
        File.WriteAllText(Path.Combine(src, "CERTIFICATE", "id.bdmv"), "new");
        return src;
    }

    [Fact]
    public void FolderWithUnrelatedFilesIsRefusedAndSurvives()
    {
        var root = Scratch();
        try
        {
            var user = Path.Combine(root, "videos");
            Directory.CreateDirectory(user);
            var file = Path.Combine(user, "holiday.mp4");
            File.WriteAllText(file, "precious");
            Assert.Throws<InvalidOperationException>(() => DiscBuilder.PublishBdmvFolder(Authored(root), user));
            Assert.Throws<InvalidOperationException>(() => DiscBuilder.CheckBdmvTarget(user));
            Assert.Equal("precious", File.ReadAllText(file));
        }
        finally
        {
            TestFiles.DeleteDirectory(root);
        }
    }

    [Fact]
    public void ExistingBdmvIsReplacedAndOtherFilesStay()
    {
        var root = Scratch();
        try
        {
            var user = Path.Combine(root, "out");
            Directory.CreateDirectory(Path.Combine(user, "BDMV"));
            File.WriteAllText(Path.Combine(user, "BDMV", "stale.bin"), "old");
            File.WriteAllText(Path.Combine(user, "notes.txt"), "keep");
            DiscBuilder.PublishBdmvFolder(Authored(root), user);
            Assert.False(File.Exists(Path.Combine(user, "BDMV", "stale.bin")));
            Assert.Equal("new", File.ReadAllText(Path.Combine(user, "BDMV", "index.bdmv")));
            Assert.Equal("new", File.ReadAllText(Path.Combine(user, "CERTIFICATE", "id.bdmv")));
            Assert.Equal("keep", File.ReadAllText(Path.Combine(user, "notes.txt")));
        }
        finally
        {
            TestFiles.DeleteDirectory(root);
        }
    }

    [Fact]
    public void NewFolderReceivesTheDisc()
    {
        var root = Scratch();
        try
        {
            var user = Path.Combine(root, "fresh");
            DiscBuilder.PublishBdmvFolder(Authored(root), user);
            Assert.True(File.Exists(Path.Combine(user, "BDMV", "index.bdmv")));
        }
        finally
        {
            TestFiles.DeleteDirectory(root);
        }
    }
}
