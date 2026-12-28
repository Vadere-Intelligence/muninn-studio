using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>Finding the missing files of a film in another folder: the right file, also when phones repeat names, and none rather than a wrong one.</summary>
public sealed class MediaRelinkerTests : IDisposable
{
    private static readonly DateTime Taken = new(2026, 8, 10, 10, 0, 0, DateTimeKind.Utc);
    private static readonly HashSet<string> NoneInUse = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "muninn-relink-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string Put(string relative, string content, DateTime? modified = null)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, modified ?? Taken.AddDays(1));
        return path;
    }

    /// <summary>A file the package remembers with this content, missing now.</summary>
    private WantedMedia Remembered(string relative, string content)
    {
        var path = Put(relative, content, Taken);
        var known = new PackageFile(path, null, new FileInfo(path).Length, Taken, ProjectPackage.Fingerprint(path), null);
        File.Delete(path);
        return new WantedMedia(path, known);
    }

    private WantedMedia OldProject(string relative)
    {
        return new WantedMedia(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));
    }

    private Task<RelinkResult> Find(params WantedMedia[] wanted)
    {
        return MediaRelinker.FindAsync(wanted, Path.Combine(_root, "new"), NoneInUse, Path.Combine(_root, "cache"));
    }

    [Fact]
    public async Task AnotherPhotoWithTheSameNameIsNotTakenAndTheRightOneIs()
    {
        var a = Remembered("old/IMG_0001.JPG", "photo of the beach");
        // same folder name and same length, another photo; the right one is deeper and in a folder with another name
        Put("new/old/IMG_0001.JPG", "photo of the house");
        var right = Put("new/phone/backup/IMG_0001.JPG", "photo of the beach");
        var result = await Find(a);
        Assert.Equal(right, result.Found[a.Path]);
        Assert.Empty(result.Doubts);
    }

    [Fact]
    public async Task OnlyAnotherPhotoWithTheSameNameStaysMissingAndSaysWhy()
    {
        var a = Remembered("old/IMG_0001.JPG", "photo of the beach");
        Put("new/old/IMG_0001.JPG", "photo of the house");
        var result = await Find(a);
        Assert.Empty(result.Found);
        Assert.Equal(RelinkDoubt.Different, result.Doubts[a.Path]);
    }

    [Fact]
    public async Task ARenamedFileIsFoundByItsContent()
    {
        var a = Remembered("old/IMG_0001.JPG", "photo of the beach");
        var renamed = Put("new/beach.jpg", "photo of the beach");
        Assert.Equal(renamed, (await Find(a)).Found[a.Path]);
    }

    [Fact]
    public async Task AFileWhoseTagsWereEditedKeepingItsDateIsTheSame()
    {
        var a = Remembered("old/IMG_0001.JPG", "photo of the beach");
        var tagged = Put("new/IMG_0001.JPG", "photo of the beach, with five stars", Taken.AddSeconds(1));
        Assert.Equal(tagged, (await Find(a)).Found[a.Path]);
    }

    [Fact]
    public async Task TwoPhonesWithTheSameNamesGetEachTheirOwn()
    {
        var a = Remembered("phoneA/IMG_0001.JPG", "photo of Ana");
        var b = Remembered("phoneB/IMG_0001.JPG", "photo of Luis");
        var ofA = Put("new/one/IMG_0001.JPG", "photo of Ana");
        var ofB = Put("new/two/IMG_0001.JPG", "photo of Luis");
        var result = await Find(a, b);
        Assert.Equal(ofA, result.Found[a.Path]);
        Assert.Equal(ofB, result.Found[b.Path]);
    }

    [Fact]
    public async Task AnOldProjectTakesTheFileWhoseFoldersMatchBestAndLeavesADrawToThePerson()
    {
        var a = OldProject("trip/day1/IMG_0001.JPG");
        var day1 = Put("new/day1/IMG_0001.JPG", "one");
        Put("new/day2/IMG_0001.JPG", "two");
        Assert.Equal(day1, (await Find(a)).Found[a.Path]);

        var b = OldProject("trip/other/IMG_0001.JPG");
        var draw = await Find(b);
        Assert.Empty(draw.Found);
        Assert.Equal(RelinkDoubt.Several, draw.Doubts[b.Path]);
    }

    [Fact]
    public async Task InAnOldProjectOneFileIsNotGivenToTwoScenes()
    {
        var a = OldProject("trip/phoneA/IMG_0001.JPG");
        var b = OldProject("trip/phoneB/IMG_0001.JPG");
        var only = Put("new/phoneA/IMG_0001.JPG", "one");
        var result = await Find(a, b);
        Assert.Equal(only, Assert.Single(result.Found).Value);
        Assert.True(result.Found.ContainsKey(a.Path));
        Assert.Equal(RelinkDoubt.Different, result.Doubts[b.Path]);
    }

    [Fact]
    public async Task AFileTheFilmAlreadyUsesIsNotTakenForAnother()
    {
        var a = OldProject("trip/phoneB/IMG_0001.JPG");
        var used = Put("new/phoneA/IMG_0001.JPG", "one");
        var result = await MediaRelinker.FindAsync([a], Path.Combine(_root, "new"), new HashSet<string> { used }, Path.Combine(_root, "cache"));
        Assert.Empty(result.Found);
        Assert.Equal(RelinkDoubt.Different, result.Doubts[a.Path]);
    }

    [Fact]
    public void FoldersAreComparedWithTheSeparatorsOfAnySystem()
    {
        Assert.Equal(2, MediaRelinker.SharedTail(@"C:\trip\day1\IMG_0001.JPG", @"D:\new\day1\img_0001.jpg"));
        Assert.Equal(2, MediaRelinker.SharedTail(@"C:\trip\day1\IMG_0001.JPG", "/new/day1/IMG_0001.JPG"));
    }

    [Fact]
    public async Task ASearchCanBeCancelled()
    {
        Put("new/IMG_0001.JPG", "one");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MediaRelinker.FindAsync([OldProject("trip/IMG_0001.JPG")], Path.Combine(_root, "new"), NoneInUse, Path.Combine(_root, "cache"), ct: new CancellationToken(true)));
    }
}
