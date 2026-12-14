using System.IO.Compression;
using System.Text.Json.Nodes;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>The <c>.muninn</c> project file: a film closed and opened again (here, moved, on another computer) comes back with everything it had.</summary>
public sealed class ProjectPackageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "muninn-package-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _dir;
    private readonly string _cache;

    public ProjectPackageTests()
    {
        _dir = Path.Combine(_root, "Trip");
        _cache = Path.Combine(_root, "cache");
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_cache);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    /// <summary>A generated film whose photos, videos and songs are real (small) files in <c>Trip/fotos</c>.</summary>
    private Project ProjectWithFiles(string folder = "fotos")
    {
        var project = TestData.Project(3);
        var media = Path.Combine(_dir, folder);
        Directory.CreateDirectory(media);
        var n = 0;
        return ProjectStore.MapPaths(project, path =>
        {
            var target = Path.Combine(media, Path.GetFileName(path));
            if (!File.Exists(target))
            {
                // different content per file, so their fingerprints differ
                File.WriteAllBytes(target, Enumerable.Range(0, 1000 + n++).Select(i => (byte)(i * 7 + n)).ToArray());
            }

            return target;
        });
    }

    private static string FirstSource(Project project)
    {
        return project.Films[0].Tracks.Visual[0].Source;
    }

    private const string History = "{\"past\":[{\"name\":\"before\"}],\"future\":[]}";

    [Fact]
    public void AProjectComesBackAsItWasSaved()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = History });

        Assert.True(ProjectPackage.LooksLikePackage(path));
        var opened = ProjectPackage.Open(path, _cache);
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(opened.Project));
        Assert.Equal("before", JsonNode.Parse(opened.HistoryJson!)!["past"]![0]!["name"]!.GetValue<string>());
        Assert.Empty(opened.Relocated);
        Assert.Null(opened.RecoveredFrom);
        Assert.Null(opened.MediaFolder);

        // the photos are referred to, not copied
        using var zip = ZipFile.OpenRead(path);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("media/", StringComparison.Ordinal));
        Assert.NotNull(zip.GetEntry(ProjectPackage.ProjectEntry));
        Assert.NotNull(zip.GetEntry(ProjectPackage.ManifestEntry));
    }

    [Fact]
    public void TheRetouchStackOfAPhotoComesBackAsItWas()
    {
        // the stack of lot C (clip.retouches, pair.retouches) is opaque JSON: the package carries it untouched
        const string stack = "{\"steps\":[{\"id\":\"s1\",\"kind\":\"look\",\"label\":\"Filtro\",\"params\":{\"preset\":\"warm\",\"intensity\":0.7},\"at\":1765756800000},{\"id\":\"s2\",\"kind\":\"look\",\"label\":\"Luz\",\"params\":{\"exposure\":0.3},\"at\":1765756860000}],\"position\":1}";
        var retouches = System.Text.Json.JsonDocument.Parse(stack).RootElement.Clone();
        var project = ProjectWithFiles();
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        var index = clips.FindIndex(c => c.Kind == ClipKind.Photo);
        clips[index] = clips[index] with { Retouches = retouches };
        project = project with { Films = [film with { Tracks = film.Tracks with { Visual = clips } }] };

        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        var opened = ProjectPackage.Open(path, _cache);
        var back = opened.Project.Films[0].Tracks.Visual[index].Retouches;
        Assert.NotNull(back);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(JsonNode.Parse(stack), JsonNode.Parse(back!.Value.GetRawText())));
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(opened.Project));
    }

    [Fact]
    public void AFilmMadeFromScratchComesBackAsItWas()
    {
        // lot D: «Empezar desde cero» makes a manual film, which may still have no scenes at all
        var project = ProjectWithFiles();
        var film = project.Films[0];
        project = project with { Films = [film with { Manual = true, Tracks = film.Tracks with { Visual = [] } }] };

        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = History });
        var opened = ProjectPackage.Open(path, _cache);
        Assert.True(opened.Project.Films[0].Manual);
        Assert.Empty(opened.Project.Films[0].Tracks.Visual);
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(opened.Project));
    }

    [Fact]
    public void TheProjectJsonInsideIsTheSameAsAMuninnJsonFile()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry(ProjectPackage.ProjectEntry)!.Open());
        Assert.Equal(ProjectStore.Serialize(project, _dir), reader.ReadToEnd());
    }

    [Fact]
    public void ASaveWithoutHistoryKeepsTheOneThePackageHad()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = History });
        ProjectPackage.Save(project with { Name = "Renamed" }, path, new PackageSaveOptions { CacheDir = _cache });

        var opened = ProjectPackage.Open(path, _cache);
        Assert.Equal("Renamed", opened.Project.Name);
        Assert.Contains("before", opened.HistoryJson);
    }

    [Fact]
    public void OldMuninnJsonProjectsStillOpenAndSaveAsTheyWere()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn.json");
        ProjectStore.Save(project, path);
        Assert.False(ProjectPackage.OpensAsPackage(path));
        Assert.StartsWith("{", File.ReadAllText(path).TrimStart(), StringComparison.Ordinal);
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(ProjectStore.LoadWithRecovery(path).Project));
    }

    [Fact]
    public void AnOldProjectRenamedToMuninnStillOpensAsText()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        File.WriteAllText(path, ProjectStore.Serialize(project, _dir));
        Assert.False(ProjectPackage.OpensAsPackage(path));
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(ProjectStore.LoadWithRecovery(path).Project));
    }

    [Fact]
    public void ProjectStoreSavesAMuninnPathAsAPackage()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectStore.Save(project, path);
        Assert.True(ProjectPackage.LooksLikePackage(path));
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(ProjectStore.Load(path)));
    }

    [Fact]
    public void PhotosMovedWithTheProjectFolderAreFoundByTheirRelativePath()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });

        var moved = Path.Combine(_root, "Moved");
        Directory.Move(_dir, moved);
        var opened = ProjectPackage.Open(Path.Combine(moved, "Trip.muninn"), _cache);
        Assert.Equal(Path.Combine(moved, "fotos", Path.GetFileName(FirstSource(project))), FirstSource(opened.Project));
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.True(File.Exists(p), p));
    }

    [Fact]
    public void PhotosMovedToAnotherFolderAreFoundByTheirFingerprint()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });

        var other = Path.Combine(_dir, "2026", "verano");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        Directory.Move(Path.Combine(_dir, "fotos"), other);
        // one file renamed too: found by its size and fingerprint
        var first = Path.GetFileName(FirstSource(project));
        File.Move(Path.Combine(other, first), Path.Combine(other, "renamed-" + first));

        var opened = ProjectPackage.Open(path, _cache);
        Assert.Equal(Path.Combine(other, "renamed-" + first), FirstSource(opened.Project));
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.True(File.Exists(p), p));
        Assert.Equal(ProjectStore.Paths(project).Count, opened.Relocated.Count);
    }

    [Fact]
    public void AFileThatIsNowhereKeepsItsPathAndShowsAsMissing()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        File.Delete(FirstSource(project));

        var opened = ProjectPackage.Open(path, _cache);
        Assert.Equal(FirstSource(project), FirstSource(opened.Project));
        Assert.Contains(FirstSource(project), Muninn.Core.Pipeline.MediaGuard.Missing(opened.Project));
    }

    [Fact]
    public void FilesThatLiveInTheCacheTravelInsideThePackage()
    {
        var voiceDir = Path.Combine(_cache, "voice");
        Directory.CreateDirectory(voiceDir);
        var voice = Path.Combine(voiceDir, "take-1.wav");
        File.WriteAllBytes(voice, new byte[] { 1, 2, 3, 4, 5 });
        var project = ProjectWithFiles();
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        clips[0] = clips[0] with { Source = voice };
        project = project with { Films = [film with { Tracks = film.Tracks with { Visual = clips } }] };

        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        File.Delete(voice);

        var opened = ProjectPackage.Open(path, _cache);
        var back = FirstSource(opened.Project);
        Assert.StartsWith(Path.Combine(_cache, ProjectPackage.CacheFolder), back, StringComparison.Ordinal);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, File.ReadAllBytes(back));
    }

    [Fact]
    public void ACopyWithThePhotosOpensOnAComputerThatHasNoneOfThem()
    {
        var project = ProjectWithFiles();
        var copy = Path.Combine(_root, "usb", "Trip.muninn");
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        Directory.Delete(_dir, true);

        var opened = ProjectPackage.Open(copy, _cache);
        Assert.NotNull(opened.MediaFolder);
        Assert.StartsWith(Path.Combine(_root, "usb", "Trip ("), opened.MediaFolder, StringComparison.Ordinal);
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.StartsWith(opened.MediaFolder!, p, StringComparison.Ordinal));
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.True(File.Exists(p), p));
        Assert.Equal(ProjectStore.Paths(project).Count, opened.Unpacked.Count);

        // opened again, the unpacked copies are used as they are
        var again = ProjectPackage.Open(copy, _cache);
        Assert.Equal(ProjectJson.Serialize(opened.Project), ProjectJson.Serialize(again.Project));
    }

    [Fact]
    public void ACopyWithThePhotosKeepsNoBackupOfItself()
    {
        var project = ProjectWithFiles();
        var copy = Path.Combine(_root, "usb", "Trip.muninn");
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        Assert.Empty(ProjectStore.Backups(copy));
    }

    [Fact]
    public void AnObjectRemovedFromAVideoComesBackWithoutRunningAgain()
    {
        var project = ProjectWithFiles();
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        var index = clips.FindIndex(c => c.Kind == ClipKind.Video);
        var op = new VideoEraseOp { Id = "e1", Start = 0, End = 2, Keys = [new VideoEraseKey(0.5, 4, 4, "0,16")] };
        clips[index] = clips[index] with { Video = (clips[index].Video ?? new VideoEdit()) with { Erase = [op] } };
        project = project with { Films = [film with { Tracks = film.Tracks with { Visual = clips } }] };

        var result = VideoEraseResult.FilePath(_cache, VideoEraseResult.Key(clips[index].Source, VideoEraseResult.Active(clips[index])));
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllBytes(result, new byte[] { 9, 9, 9 });

        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        File.Delete(result);

        ProjectPackage.Open(path, _cache);
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(result));
    }

    [Fact]
    public void TheCoverDesignTravelsWithThePackage()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        File.WriteAllText(ProjectPackage.CoverPathFor(path), "{\"title\":\"Verano\"}");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });

        var elsewhere = Path.Combine(_root, "elsewhere", "Trip.muninn");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        File.Copy(path, elsewhere);
        ProjectPackage.Open(elsewhere, _cache);
        Assert.Equal("{\"title\":\"Verano\"}", File.ReadAllText(ProjectPackage.CoverPathFor(elsewhere)));
    }

    [Fact]
    public void CoverPathsOfBothKindsOfProject()
    {
        Assert.Equal(Path.Combine(_dir, "Trip.cover.json"), ProjectPackage.CoverPathFor(Path.Combine(_dir, "Trip.muninn")));
        Assert.Equal(Path.Combine(_dir, "Trip.cover.json"), ProjectPackage.CoverPathFor(Path.Combine(_dir, "Trip.muninn.json")));
    }

    [Fact]
    public void ADamagedPackageOpensFromItsNewestBackup()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project with { Name = "First" }, path, new PackageSaveOptions { CacheDir = _cache });
        ProjectPackage.Save(project with { Name = "Second" }, path, new PackageSaveOptions { CacheDir = _cache });
        Assert.NotEmpty(ProjectStore.Backups(path));

        // cut short by a full disk
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 3)]);

        var opened = ProjectPackage.Open(path, _cache);
        Assert.Equal("First", opened.Project.Name);
        Assert.NotNull(opened.RecoveredFrom);
        Assert.Equal("First", ProjectStore.LoadWithRecovery(path).Project.Name);
    }

    [Fact]
    public void AnEmptiedPackageIsNotTakenForAnOldProject()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project with { Name = "First" }, path, new PackageSaveOptions { CacheDir = _cache });
        ProjectPackage.Save(project with { Name = "Second" }, path, new PackageSaveOptions { CacheDir = _cache });
        File.WriteAllBytes(path, Array.Empty<byte>());

        Assert.True(ProjectPackage.OpensAsPackage(path));
        Assert.Equal("First", ProjectStore.LoadWithRecovery(path).Project.Name);
    }

    [Fact]
    public void ADamagedPackageWithoutBackupsSaysSo()
    {
        var path = Path.Combine(_dir, "Trip.muninn");
        File.WriteAllBytes(path, "PK\u0003\u0004 not really a zip"u8.ToArray());
        Assert.Throws<InvalidDataException>(() => ProjectPackage.Open(path, _cache));
    }

    [Fact]
    public void AZipThatIsNotAMuninnProjectIsRefused()
    {
        var path = Path.Combine(_dir, "Other.muninn");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            zip.CreateEntry("readme.txt");
        }

        Assert.Throws<InvalidDataException>(() => ProjectPackage.Open(path, _cache));
    }

    [Fact]
    public void APackageFromANewerMuninnIsRefusedAndNeverReplacedByABackup()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry(ProjectPackage.ManifestEntry)!;
            string text;
            using (var reader = new StreamReader(entry.Open()))
            {
                text = reader.ReadToEnd();
            }

            entry.Delete();
            var node = JsonNode.Parse(text)!;
            node["version"] = ProjectPackage.CurrentVersion + 1;
            using var writer = new StreamWriter(zip.CreateEntry(ProjectPackage.ManifestEntry).Open());
            writer.Write(node.ToJsonString());
        }

        var ex = Assert.Throws<InvalidDataException>(() => ProjectPackage.Open(path, _cache));
        Assert.True(ProjectStore.IsNewerVersion(ex));
    }

    [Fact]
    public void FingerprintsTellFilesApartAndIgnoreTheirName()
    {
        var a = Path.Combine(_dir, "a.bin");
        var b = Path.Combine(_dir, "b.bin");
        var big = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        File.WriteAllBytes(a, big);
        File.WriteAllBytes(b, big);
        Assert.Equal(ProjectPackage.Fingerprint(a), ProjectPackage.Fingerprint(b));
        big[^1] ^= 0xFF;
        File.WriteAllBytes(b, big);
        Assert.NotEqual(ProjectPackage.Fingerprint(a), ProjectPackage.Fingerprint(b));
    }

    [Fact]
    public void PathsInTheHistoryFollowTheFilesThatMoved()
    {
        var project = ProjectWithFiles();
        var source = FirstSource(project);
        var history = "{\"past\":[{\"films\":[{\"tracks\":{\"visual\":[{\"source\":" + System.Text.Json.JsonSerializer.Serialize(source) + "}]}}]}],\"future\":[]}";
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = history });

        var moved = Path.Combine(_root, "Moved");
        Directory.Move(_dir, moved);
        var opened = ProjectPackage.Open(Path.Combine(moved, "Trip.muninn"), _cache);
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(Path.Combine(moved, "fotos", Path.GetFileName(source))), opened.HistoryJson);
    }
}
