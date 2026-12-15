using System.IO.Compression;
using System.Text.Json;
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
        // a step is a whole project, as the app sends it
        var history = new JsonObject { ["version"] = 1, ["past"] = new JsonArray(JsonSerializer.SerializeToNode(project, ProjectJson.Options)), ["future"] = new JsonArray() }.ToJsonString();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = history });

        var moved = Path.Combine(_root, "Moved");
        Directory.Move(_dir, moved);
        var opened = ProjectPackage.Open(Path.Combine(moved, "Trip.muninn"), _cache);
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(Path.Combine(moved, "fotos", Path.GetFileName(source))), opened.HistoryJson);
    }

    // ---- hostile or damaged packages (R1-1, R1-14) ----

    /// <summary>A package made by hand: a manifest that cites <paramref name="entries"/> (name → bytes) as files that are not on this computer.</summary>
    private string HandMadePackage(string name, params (string Entry, byte[] Bytes, string Kind)[] entries)
    {
        var path = Path.Combine(_dir, name);
        var project = TestData.Project(1);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            var files = new JsonArray();
            var results = new JsonArray();
            foreach (var (entry, bytes, kind) in entries)
            {
                using (var stream = zip.CreateEntry(entry).Open())
                {
                    stream.Write(bytes);
                }

                if (kind == "result")
                {
                    results.Add(new JsonObject { ["kind"] = "video-erase", ["clipId"] = "c1", ["entry"] = entry });
                }
                else
                {
                    files.Add(new JsonObject
                    {
                        ["path"] = Path.Combine(_root, "nowhere", Guid.NewGuid().ToString("N")),
                        ["size"] = bytes.Length,
                        ["modified"] = DateTime.UtcNow,
                        ["fingerprint"] = "0",
                        ["entry"] = entry,
                    });
                }
            }

            using (var writer = new StreamWriter(zip.CreateEntry(ProjectPackage.ProjectEntry).Open()))
            {
                writer.Write(ProjectStore.Serialize(project, _dir));
            }

            var manifest = new JsonObject { ["format"] = ProjectPackage.FormatName, ["version"] = 1, ["files"] = files, ["results"] = results };
            using var manifestWriter = new StreamWriter(zip.CreateEntry(ProjectPackage.ManifestEntry).Open());
            manifestWriter.Write(manifest.ToJsonString());
        }

        return path;
    }

    [Theory]
    [InlineData("assets/../../../escaped-asset.txt", "asset")]
    [InlineData("assets/..", "asset")]
    [InlineData("assets/sub/../../x.txt", "asset")]
    [InlineData("assets/..\\..\\x.txt", "asset")]
    [InlineData("media/../../escaped-media.txt", "media")]
    [InlineData("other/x.txt", "media")]
    [InlineData("results/video-erase/../../../x.mp4", "result")]
    public void APackageThatNamesAPlaceOutsideItsFoldersIsRefusedAndWritesNothing(string entry, string kind)
    {
        var before = Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories).ToHashSet();
        var path = HandMadePackage("Hostile.muninn", (entry, "owned"u8.ToArray(), kind));
        Assert.Throws<InvalidDataException>(() => ProjectPackage.Open(path, _cache));
        var written = Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Where(f => !before.Contains(f) && f != path).ToList();
        Assert.Empty(written);
    }

    [Fact]
    public void AMediaEntryWithAnAbsolutePathIsRefused()
    {
        // what the review reproduced: `media/` followed by an absolute path, which Path.Combine returned as it was
        var outside = Path.Combine(_root, "outside", "escaped-media.txt");
        var path = HandMadePackage("Hostile.muninn", ("media/" + outside, "owned"u8.ToArray(), "media"));
        Assert.Throws<InvalidDataException>(() => ProjectPackage.Open(path, _cache));
        Assert.False(File.Exists(outside));
        var asset = Path.Combine(_root, "outside", "escaped-asset.txt");
        path = HandMadePackage("Hostile2.muninn", ("assets/" + asset, "owned"u8.ToArray(), "asset"));
        Assert.Throws<InvalidDataException>(() => ProjectPackage.Open(path, _cache));
        Assert.False(File.Exists(asset));
    }

    [Theory]
    [InlineData("assets/voz.wav", "voz.wav")]
    [InlineData("assets/foto (2).jpg", "foto (2).jpg")]
    public void PlainEntryNamesAreAccepted(string entry, string name)
    {
        Assert.Equal(name, ProjectPackage.SafeEntryName(entry, "assets/"));
        Assert.Equal(Path.Combine(_cache, name), ProjectPackage.Inside(_cache, name));
    }

    [Fact]
    public void AnEntryBiggerThanTheManifestSaysIsNotUnpacked()
    {
        var path = HandMadePackage("Liar.muninn", ("media/a.jpg", new byte[5000], "media"));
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
            node["files"]![0]!["size"] = 10;
            using var writer = new StreamWriter(zip.CreateEntry(ProjectPackage.ManifestEntry).Open());
            writer.Write(node.ToJsonString());
        }

        var opened = ProjectPackage.Open(path, _cache);
        Assert.Empty(opened.Unpacked);
        Assert.Null(opened.MediaFolder);
    }

    [Fact]
    public void APackageWithTooManyEntriesIsRefused()
    {
        var path = Path.Combine(_dir, "Many.muninn");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            for (var i = 0; i <= ProjectPackage.MaxEntries; i++)
            {
                zip.CreateEntry("x" + i, CompressionLevel.NoCompression);
            }
        }

        Assert.Throws<InvalidDataException>(() => ProjectPackage.Open(path, _cache));
    }

    [Fact]
    public void FilesThatMovedAreFoundWithOneWalkOfTheFolder()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        var moved = Path.Combine(_dir, "deep", "er", "renamed");
        Directory.CreateDirectory(moved);
        foreach (var file in Directory.GetFiles(Path.Combine(_dir, "fotos")))
        {
            File.Move(file, Path.Combine(moved, "x-" + Path.GetFileName(file)));
        }

        Directory.Delete(Path.Combine(_dir, "fotos"));
        var opened = ProjectPackage.Open(path, _cache);
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.StartsWith(moved, p, StringComparison.Ordinal));
    }

    // ---- copies, autosaves and the history (R1-8, R1-13, R1-19) ----

    [Fact]
    public void ACopyTakesTheCoverDesignOfTheFilmItCopies()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        File.WriteAllText(ProjectPackage.CoverPathFor(path), "{\"title\":\"Verano\"}");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });

        var copy = Path.Combine(_root, "usb", "Trip (copia).muninn");
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, CopyOf = path });
        using var zip = ZipFile.OpenRead(copy);
        using var reader = new StreamReader(zip.GetEntry(ProjectPackage.CoverEntry)!.Open());
        Assert.Equal("{\"title\":\"Verano\"}", reader.ReadToEnd());
    }

    [Fact]
    public void AutomaticSavesLeaveTheSlowResultsInTheCache()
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
        Assert.True(ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, IncludeResults = false }).ResultsLeftOut);
        using (var zip = ZipFile.OpenRead(path))
        {
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("results/", StringComparison.Ordinal));
        }

        Assert.False(ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache }).ResultsLeftOut);
        using (var zip = ZipFile.OpenRead(path))
        {
            Assert.Contains(zip.Entries, e => e.FullName.StartsWith("results/", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void BackupsOfAPackageLeaveOutTheSlowResults()
    {
        var path = HandMadePackage("Trip.muninn", ("results/video-erase/x.mp4", new byte[] { 1, 2, 3 }, "result"));
        ProjectPackage.Save(TestData.Project(1), path, new PackageSaveOptions { CacheDir = _cache });
        var backup = Assert.Single(ProjectStore.Backups(path));
        using var zip = ZipFile.OpenRead(backup);
        Assert.NotNull(zip.GetEntry(ProjectPackage.ManifestEntry));
        Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("results/", StringComparison.Ordinal));
    }

    [Fact]
    public void FingerprintsOfFilesThatDidNotChangeAreNotReadAgain()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        var source = FirstSource(project);
        var stamp = File.GetLastWriteTimeUtc(source);

        // same size and date, other content: the fingerprint saved before is kept (it was not read again)
        var bytes = File.ReadAllBytes(source);
        bytes[0] ^= 0xFF;
        File.WriteAllBytes(source, bytes);
        File.SetLastWriteTimeUtc(source, stamp);
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        Assert.NotEqual(ProjectPackage.Fingerprint(source), ManifestFile(path, source)["fingerprint"]!.GetValue<string>());

        // a new date: read again
        File.SetLastWriteTimeUtc(source, stamp.AddMinutes(1));
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        Assert.Equal(ProjectPackage.Fingerprint(source), ManifestFile(path, source)["fingerprint"]!.GetValue<string>());
    }

    private static JsonNode ManifestFile(string package, string file)
    {
        using var zip = ZipFile.OpenRead(package);
        using var reader = new StreamReader(zip.GetEntry(ProjectPackage.ManifestEntry)!.Open());
        return JsonNode.Parse(reader.ReadToEnd())!["files"]!.AsArray().First(f => f!["path"]!.GetValue<string>() == file)!;
    }

    [Fact]
    public void AHistoryOlderThanTheProjectOpensWithoutItsRedoSteps()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        const string withFuture = "{\"version\":1,\"past\":[{\"name\":\"a\"}],\"future\":[{\"name\":\"c\"}]}";
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = withFuture });
        Assert.Contains("\"c\"", ProjectPackage.Open(path, _cache).HistoryJson!, StringComparison.Ordinal);

        // a later automatic save without the history (then the app is closed by a power cut)
        ProjectPackage.Save(project with { Name = "Changed" }, path, new PackageSaveOptions { CacheDir = _cache });
        var opened = ProjectPackage.Open(path, _cache);
        var history = JsonNode.Parse(opened.HistoryJson!)!;
        Assert.Empty(history["future"]!.AsArray());
        Assert.Single(history["past"]!.AsArray());
    }

    [Fact]
    public void ACopyWithThePhotosReportsItsProgressAndCanBeCancelled()
    {
        var project = ProjectWithFiles();
        var copy = Path.Combine(_root, "usb", "Trip.muninn");
        var seen = new List<(long Done, long Total)>();
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true, Progress = (d, t) => seen.Add((d, t)) });
        Assert.NotEmpty(seen);
        Assert.Equal(ProjectPackage.MediaBytes(project, _cache), seen[^1].Total);
        Assert.Equal(seen[^1].Total, seen[^1].Done);

        var other = Path.Combine(_root, "usb", "Other.muninn");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => ProjectPackage.Save(project, other, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true, Cancellation = cts.Token }));
        Assert.False(File.Exists(other));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "usb"), "*.tmp"));
    }

    // ---- the cache of unpacked assets (R1-25) ----

    [Fact]
    public void AssetsOfAPackageThatIsGoneAreRemovedAfterAMonth()
    {
        var voiceDir = Path.Combine(_cache, "voice");
        Directory.CreateDirectory(voiceDir);
        var voice = Path.Combine(voiceDir, "take-1.wav");
        File.WriteAllBytes(voice, new byte[] { 1, 2, 3 });
        var project = ProjectWithFiles();
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        clips[0] = clips[0] with { Source = voice };
        project = project with { Films = [film with { Tracks = film.Tracks with { Visual = clips } }] };

        var old = Path.Combine(_dir, "Old.muninn");
        ProjectPackage.Save(project, old, new PackageSaveOptions { CacheDir = _cache });
        File.Delete(voice);
        ProjectPackage.Open(old, _cache);
        var packages = Path.Combine(_cache, ProjectPackage.CacheFolder);
        var oldAssets = Assert.Single(Directory.GetDirectories(packages));
        Assert.True(File.Exists(Path.Combine(oldAssets, ProjectPackage.PackageMarker)));

        // renamed: opening it under its new name unpacks again; the old folder goes once it has been unused for a month
        var renamed = Path.Combine(_dir, "New.muninn");
        File.Move(old, renamed);
        ProjectPackage.Open(renamed, _cache);
        Assert.Equal(2, Directory.GetDirectories(packages).Length);
        File.SetLastWriteTimeUtc(Path.Combine(oldAssets, ProjectPackage.PackageMarker), DateTime.UtcNow - ProjectPackage.OrphanAssetsAfter - TimeSpan.FromDays(1));
        ProjectPackage.Open(renamed, _cache);
        Assert.False(Directory.Exists(oldAssets));
        Assert.Single(Directory.GetDirectories(packages));
    }

    // ---- what a save keeps of the package it replaces (R2-3, R2-4, R2-9, R2-11) ----

    private static List<string> EntryNames(string package)
    {
        using var zip = ZipFile.OpenRead(package);
        return zip.Entries.Select(e => e.FullName).ToList();
    }

    private static JsonArray ManifestFiles(string package)
    {
        using var zip = ZipFile.OpenRead(package);
        using var reader = new StreamReader(zip.GetEntry(ProjectPackage.ManifestEntry)!.Open());
        return JsonNode.Parse(reader.ReadToEnd())!["files"]!.AsArray();
    }

    [Fact]
    public void ASaveWhileTheFilesAreMissingKeepsTheirCopiesInsideTheCopyWithThePhotos()
    {
        // a copy «con las fotos y vídeos»; on the other computer it is saved before (or without) unpacking them: they stay inside it
        var project = ProjectWithFiles();
        var copy = Path.Combine(_root, "usb", "Trip.muninn");
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        var count = ProjectStore.Paths(project).Count;
        Directory.Delete(_dir, true);

        ProjectPackage.Save(project with { Name = "Edited" }, copy, new PackageSaveOptions { CacheDir = _cache });
        Assert.Equal(count, EntryNames(copy).Count(e => e.StartsWith("media/", StringComparison.Ordinal)));
        Assert.Equal(count, ManifestFiles(copy).Count);

        var opened = ProjectPackage.Open(copy, _cache);
        Assert.Equal(count, opened.Unpacked.Count);
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.True(File.Exists(p), p));
        Assert.Equal("Edited", opened.Project.Name);
    }

    [Fact]
    public void FilesOnADiskThatWasUnpluggedDuringASaveAreFoundAgainLater()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        var count = ProjectStore.Paths(project).Count;

        // the disk is unplugged: the film opens with the photos missing and something is changed
        var unplugged = Path.Combine(_root, "unplugged");
        Directory.Move(Path.Combine(_dir, "fotos"), unplugged);
        var opened = ProjectPackage.Open(path, _cache);
        ProjectPackage.Save(opened.Project with { Name = "Edited" }, path, new PackageSaveOptions { CacheDir = _cache });
        Assert.Equal(count, ManifestFiles(path).Count);

        // the photos come back in another folder next to the project: found by their fingerprint
        Directory.Move(unplugged, Path.Combine(_dir, "otra carpeta"));
        var again = ProjectPackage.Open(path, _cache);
        Assert.Equal(count, again.Relocated.Count);
        Assert.All(ProjectStore.Paths(again.Project), p => Assert.True(File.Exists(p), p));
    }

    /// <summary>Photos, videos and songs: where each one was stays in the file whatever is done with the file itself while they are gone (#46).</summary>
    [Theory]
    [InlineData("renamed")]
    [InlineData("moved")]
    [InlineData("copy")]
    [InlineData("damaged")]
    public void ThePlaceOfEveryFileIsRememberedWhileItIsMissing(string what)
    {
        var project = ProjectWithFiles();
        var files = ProjectStore.Paths(project);
        Assert.Contains(project.Films[0].Tracks.Audio.SelectMany(t => t.Songs).First().File, files);
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        var prints = files.ToDictionary(f => f, ProjectPackage.Fingerprint);
        Directory.Delete(Path.Combine(_dir, "fotos"), true);

        var now = path;
        if (what == "damaged")
        {
            // the second save keeps the first as a backup; then the file is cut short and the film opens from the backup
            ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
            File.WriteAllBytes(path, File.ReadAllBytes(path)[..200]);
        }
        else if (what == "copy")
        {
            now = Path.Combine(_root, "copies", "Trip (copy).muninn");
            ProjectPackage.Save(ProjectPackage.Open(path, _cache).Project, now, new PackageSaveOptions { CacheDir = _cache, CopyOf = path });
        }
        else
        {
            now = what == "moved" ? Path.Combine(_root, "elsewhere", "Trip.muninn") : Path.Combine(_dir, "Summer.muninn");
            Directory.CreateDirectory(Path.GetDirectoryName(now)!);
            File.Move(path, now);
        }

        // opened, changed and saved twice with nothing there
        for (var i = 0; i < 2; i++)
        {
            var opened = ProjectPackage.Open(now, _cache);
            Assert.Equal(what == "damaged" && i == 0, opened.RecoveredFrom is not null);
            ProjectPackage.Save(opened.Project with { Name = "Edited " + i }, now, new PackageSaveOptions { CacheDir = _cache });
        }

        var last = ProjectPackage.Open(now, _cache).Project;
        var remembered = ProjectPackage.Remembered(now);
        var places = ProjectStore.Paths(last).Select(p => remembered[p]).ToList();
        Assert.Equal(files.Order(StringComparer.Ordinal), places.Select(r => r.Path).Order(StringComparer.Ordinal));
        Assert.All(places, r => Assert.Equal(prints[r.Path], r.Fingerprint));
    }

    // ---- a package that was moved, saved while its files are missing (R3-2), results of videos that are missing (R3-3), saved elsewhere (R3-4) ----

    /// <summary>The package is copied alone to <c>docs/</c> and its photos are unplugged; it is opened from there and saved: nothing of them is lost.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMovedPackageSavedWhileItsPhotosAreMissingStillKnowsThem(bool withHistory)
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        var count = ProjectStore.Paths(project).Distinct().Count();

        var docs = Path.Combine(_root, "docs", "Trip.muninn");
        Directory.CreateDirectory(Path.GetDirectoryName(docs)!);
        File.Copy(path, docs);
        var unplugged = Path.Combine(_root, "unplugged");
        Directory.Move(Path.Combine(_dir, "fotos"), unplugged);

        var opened = ProjectPackage.Open(docs, _cache);
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.False(File.Exists(p), p));
        // no step of the history names the old place (a package made by the command line, a history with only steps of this session)
        ProjectPackage.Save(opened.Project with { Name = "Edited" }, docs, new PackageSaveOptions { CacheDir = _cache, HistoryJson = withHistory ? History : null });
        Assert.Equal(count, ManifestFiles(docs).Count);

        // the photos come back to where they always were
        Directory.Move(unplugged, Path.Combine(_dir, "fotos"));
        var again = ProjectPackage.Open(docs, _cache);
        Assert.Equal("Edited", again.Project.Name);
        Assert.All(ProjectStore.Paths(again.Project), p => Assert.True(File.Exists(p), p));
    }

    [Fact]
    public void ACopyWithThePhotosMovedWhereTheyCannotBeUnpackedKeepsThemInsideAfterASave()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        var count = ProjectStore.Paths(project).Distinct().Count();

        // taken alone to another computer, where its folder for the photos cannot be made (a file is in the way)
        var other = Path.Combine(_root, "other", "Trip.muninn");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.Copy(path, other);
        File.WriteAllText(Path.Combine(_root, "other", ProjectPackage.MediaFolderName(other)), "in the way");
        Directory.Delete(_dir, true);

        var opened = ProjectPackage.Open(other, _cache);
        Assert.Equal(count, opened.KeptInside);
        ProjectPackage.Save(opened.Project with { Name = "Edited" }, other, new PackageSaveOptions { CacheDir = _cache });
        Assert.Equal(count, EntryNames(other).Count(e => e.StartsWith("media/", StringComparison.Ordinal)));
        Assert.Equal(count, ManifestFiles(other).Count);

        // once there is room, they come out
        File.Delete(Path.Combine(_root, "other", ProjectPackage.MediaFolderName(other)));
        var again = ProjectPackage.Open(other, _cache);
        Assert.Equal(count, again.Unpacked.Count);
        Assert.All(ProjectStore.Paths(again.Project), p => Assert.True(File.Exists(p), p));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PhotosKeptInsideGoIntoACopyOrASaveInAnotherPlace(bool copy)
    {
        var project = ProjectWithFiles();
        var usb = Path.Combine(_root, "usb", "Trip.muninn");
        ProjectPackage.Save(project, usb, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        var count = ProjectStore.Paths(project).Distinct().Count();
        File.WriteAllText(Path.Combine(_root, "usb", ProjectPackage.MediaFolderName(usb)), "in the way");
        Directory.Delete(_dir, true);
        var opened = ProjectPackage.Open(usb, _cache);
        Assert.Equal(count, opened.KeptInside);

        // «Guardar una copia» (without the photos: they are nowhere else) or «Guardar en otro sitio» after a save failed
        var elsewhere = Path.Combine(_root, "elsewhere", "Trip.muninn");
        ProjectPackage.Save(opened.Project, elsewhere, copy ? new PackageSaveOptions { CacheDir = _cache, CopyOf = usb } : new PackageSaveOptions { CacheDir = _cache, From = usb });
        Assert.Equal(count, EntryNames(elsewhere).Count(e => e.StartsWith("media/", StringComparison.Ordinal)));
        Assert.Equal(count, ManifestFiles(elsewhere).Count);
        var again = ProjectPackage.Open(elsewhere, _cache);
        Assert.Equal(count, again.Unpacked.Count);
    }

    private static void AssertPhotosThere(Project project)
    {
        Assert.All(ProjectStore.Paths(project), p => Assert.True(File.Exists(p), p));
    }

    private PackageSaveOptions SaveElsewhere(string source, bool copy, string? history = null)
    {
        return new PackageSaveOptions { CacheDir = _cache, HistoryJson = history, CopyOf = copy ? source : null, From = copy ? null : source };
    }

    /// <summary>The film in <c>Trip/</c> copied alone to <c>docs/</c> and opened there with its photos unplugged; they wait in <c>unplugged/</c>.</summary>
    private (string Docs, Project Opened, string Unplugged) MovedFilmWithoutItsPhotos()
    {
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(ProjectWithFiles(), path, new PackageSaveOptions { CacheDir = _cache });
        var docs = Path.Combine(_root, "docs", "Trip.muninn");
        Directory.CreateDirectory(Path.GetDirectoryName(docs)!);
        File.Copy(path, docs);
        var unplugged = Path.Combine(_root, "unplugged");
        Directory.Move(Path.Combine(_dir, "fotos"), unplugged);
        return (docs, ProjectPackage.Open(docs, _cache).Project, unplugged);
    }

    /// <summary>R4-1: the copy (or the film saved in another place) is in a third folder, so nothing it had named the paths the project cites.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyOfAMovedPackageMadeWhileItsPhotosAreMissingFindsThemWhenTheyComeBack(bool copy)
    {
        var (docs, opened, unplugged) = MovedFilmWithoutItsPhotos();
        var desk = Path.Combine(_root, "desk", "Trip.muninn");
        ProjectPackage.Save(opened, desk, SaveElsewhere(docs, copy));
        // and a copy of that copy, opened and saved once more while they are still missing
        var third = Path.Combine(_root, "third", "Trip.muninn");
        var reopened = ProjectPackage.Open(desk, _cache).Project;
        ProjectPackage.Save(reopened, desk, new PackageSaveOptions { CacheDir = _cache });
        ProjectPackage.Save(reopened, third, SaveElsewhere(desk, copy));

        Directory.Move(unplugged, Path.Combine(_dir, "fotos"));
        AssertPhotosThere(ProjectPackage.Open(docs, _cache).Project);
        AssertPhotosThere(ProjectPackage.Open(desk, _cache).Project);
        AssertPhotosThere(ProjectPackage.Open(third, _cache).Project);
    }

    /// <summary>Saved in a folder above the one it was opened from, the project cites its photos relative to the package; then the package moves again.</summary>
    [Fact]
    public void ACopyAboveTheFolderItCameFromStillFindsItsPhotosAfterMovingAgain()
    {
        var (docs, opened, unplugged) = MovedFilmWithoutItsPhotos();
        var history = new JsonObject { ["past"] = new JsonArray(JsonNode.Parse(ProjectJson.Serialize(opened))), ["future"] = new JsonArray() }.ToJsonString();
        var above = Path.Combine(_root, "Trip.muninn");
        ProjectPackage.Save(opened, above, SaveElsewhere(docs, copy: true, history));
        var far = Path.Combine(_root, "far", "Trip.muninn");
        Directory.CreateDirectory(Path.GetDirectoryName(far)!);
        File.Move(above, far);

        Directory.Move(unplugged, Path.Combine(_dir, "fotos"));
        var again = ProjectPackage.Open(far, _cache);
        AssertPhotosThere(again.Project);
        Assert.DoesNotContain(Path.GetDirectoryName(docs)!, again.HistoryJson!, StringComparison.Ordinal);
    }

    /// <summary>A photo carried to another folder is not taken for one that lives there with the same name in the same subfolder.</summary>
    [Fact]
    public void APhotoCarriedToAnotherFolderIsNotMistakenForOneThere()
    {
        var (docs, opened, unplugged) = MovedFilmWithoutItsPhotos();
        var name = Path.GetFileName(FirstSource(opened));
        var desk = Path.Combine(_root, "desk", "Trip.muninn");
        Directory.CreateDirectory(Path.Combine(_root, "desk", "fotos"));
        File.WriteAllText(Path.Combine(_root, "desk", "fotos", name), "a photo of another trip");
        ProjectPackage.Save(opened, desk, SaveElsewhere(docs, copy: true));

        Assert.False(File.Exists(FirstSource(ProjectPackage.Open(desk, _cache).Project)));
        Directory.Move(unplugged, Path.Combine(_dir, "fotos"));
        Assert.Equal(Path.Combine(_dir, "fotos", name), FirstSource(ProjectPackage.Open(desk, _cache).Project));
    }

    /// <summary>R4-1 with the photos kept inside: they come out of the copy and the film uses them, and the saves after «Guardar en otro sitio» keep them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PhotosKeptInsideAMovedCopyAreUsedOnceSavedInAnotherPlace(bool copy)
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        var count = ProjectStore.Paths(project).Distinct().Count();
        var usb = Path.Combine(_root, "usb", "Trip.muninn");
        Directory.CreateDirectory(Path.GetDirectoryName(usb)!);
        File.Copy(path, usb);
        File.WriteAllText(Path.Combine(_root, "usb", ProjectPackage.MediaFolderName(usb)), "in the way");
        Directory.Delete(_dir, true);
        var opened = ProjectPackage.Open(usb, _cache);
        Assert.Equal(count, opened.KeptInside);

        var elsewhere = Path.Combine(_root, "elsewhere", "Trip.muninn");
        ProjectPackage.Save(opened.Project, elsewhere, SaveElsewhere(usb, copy, History));
        // the next automatic save, of the film as it is open (its photos still missing)
        ProjectPackage.Save(opened.Project with { Name = "Edited" }, elsewhere, new PackageSaveOptions { CacheDir = _cache, HistoryJson = History, IncludeResults = false });
        Assert.Equal(count, EntryNames(elsewhere).Count(e => e.StartsWith("media/", StringComparison.Ordinal)));
        Assert.Equal(count, ManifestFiles(elsewhere).Count);

        var again = ProjectPackage.Open(elsewhere, _cache);
        Assert.Equal(count, again.Unpacked.Count);
        AssertPhotosThere(again.Project);
    }

    [Fact]
    public void AManifestWithStrangeCitedPathsStillOpens()
    {
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(ProjectWithFiles(), path, new PackageSaveOptions { CacheDir = _cache });
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry(ProjectPackage.ManifestEntry)!;
            JsonNode node;
            using (var reader = new StreamReader(entry.Open()))
            {
                node = JsonNode.Parse(reader.ReadToEnd())!;
            }

            entry.Delete();
            node["files"]![0]!["cited"] = new JsonArray(null, "", "./", "./../../x", "./a\0b", "a\0b", "relative");
            using var writer = new StreamWriter(zip.CreateEntry(ProjectPackage.ManifestEntry).Open());
            writer.Write(node.ToJsonString());
        }

        var opened = ProjectPackage.Open(path, _cache).Project;
        AssertPhotosThere(opened);
        ProjectPackage.Save(opened, path, new PackageSaveOptions { CacheDir = _cache });
    }

    private (Project Project, Clip Clip, string Result) FilmWithAVideoErase(string mask = "0,16")
    {
        var project = ProjectWithFiles();
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        var index = clips.FindIndex(c => c.Kind == ClipKind.Video);
        var op = new VideoEraseOp { Id = "e1", Start = 0, End = 2, Keys = [new VideoEraseKey(0.5, 4, 4, mask)] };
        clips[index] = clips[index] with { Video = (clips[index].Video ?? new VideoEdit()) with { Erase = [op] } };
        project = project with { Films = [film with { Tracks = film.Tracks with { Visual = clips } }] };
        var result = VideoEraseResult.FilePath(_cache, VideoEraseResult.Key(clips[index].Source, VideoEraseResult.Active(clips[index])));
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllBytes(result, new byte[] { 9, 9, 9 });
        return (project, clips[index], result);
    }

    private static int ResultEntries(string package)
    {
        return EntryNames(package).Count(e => e.StartsWith("results/", StringComparison.Ordinal));
    }

    [Fact]
    public void TheResultOfAVideoOnAnUnpluggedDiskStaysInThePackage()
    {
        var (project, clip, result) = FilmWithAVideoErase();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        Assert.Equal(1, ResultEntries(path));

        // the disk of the video is unplugged and the cache is emptied (another computer, or its 40 GB limit)
        var unplugged = Path.Combine(_root, "unplugged");
        Directory.Move(Path.GetDirectoryName(clip.Source)!, unplugged);
        File.Delete(result);
        var opened = ProjectPackage.Open(path, _cache);
        ProjectPackage.Save(opened.Project with { Name = "Edited" }, path, new PackageSaveOptions { CacheDir = _cache, IncludeResults = false });
        Assert.Equal(1, ResultEntries(path));
        ProjectPackage.Save(opened.Project with { Name = "Closed" }, path, new PackageSaveOptions { CacheDir = _cache });
        Assert.Equal(1, ResultEntries(path));

        // the disk comes back: the result is given back without running again
        Directory.Move(unplugged, Path.GetDirectoryName(clip.Source)!);
        ProjectPackage.Open(path, _cache);
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(result));
    }

    [Fact]
    public void AKeptResultIsNotGivenToRemovalsThatChangedMeanwhile()
    {
        var (project, clip, result) = FilmWithAVideoErase();
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        var unplugged = Path.Combine(_root, "unplugged");
        Directory.Move(Path.GetDirectoryName(clip.Source)!, unplugged);
        File.Delete(result);

        // the removal is changed while the video is missing: the old result does not belong to it any more
        var film = project.Films[0];
        var changed = film.Tracks.Visual.Select(c => c.Id == clip.Id ? c with { Video = c.Video! with { Erase = [c.Video.Erase![0] with { End = 3 }] } } : c).ToList();
        var edited = project with { Films = [film with { Tracks = film.Tracks with { Visual = changed } }] };
        ProjectPackage.Save(edited, path, new PackageSaveOptions { CacheDir = _cache });
        Assert.Equal(0, ResultEntries(path));

        Directory.Move(unplugged, Path.GetDirectoryName(clip.Source)!);
        ProjectPackage.Open(path, _cache);
        var newClip = edited.Films[0].Tracks.Visual.First(c => c.Id == clip.Id);
        Assert.False(File.Exists(VideoEraseResult.FilePath(_cache, VideoEraseResult.Key(newClip.Source, VideoEraseResult.Active(newClip)))));
    }

    [Fact]
    public void OpeningACopyWithThePhotosSaysThatItIsSavedWithoutThemFromThenOn()
    {
        var project = ProjectWithFiles();
        var copy = Path.Combine(_root, "usb", "Trip.muninn");
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        Assert.True(ProjectPackage.Open(copy, _cache).IncludedMedia);

        Directory.Delete(_dir, true);
        var opened = ProjectPackage.Open(copy, _cache);
        Assert.True(opened.IncludedMedia);
        ProjectPackage.Save(opened.Project, copy, new PackageSaveOptions { CacheDir = _cache });
        Assert.False(ProjectPackage.Open(copy, _cache).IncludedMedia);
    }

    [Fact]
    public void TheVoiceOfARenamedFilmSurvivesTheTidyingOfTheCache()
    {
        var voiceDir = Path.Combine(_cache, "voice");
        Directory.CreateDirectory(voiceDir);
        var voice = Path.Combine(voiceDir, "take-1.wav");
        File.WriteAllBytes(voice, new byte[] { 1, 2, 3 });
        var project = ProjectWithFiles();
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        clips[0] = clips[0] with { Source = voice };
        project = project with { Films = [film with { Tracks = film.Tracks with { Visual = clips } }] };

        // the voice leaves the cache; the film is opened (the voice is unpacked into the cache of packages) and saved
        var old = Path.Combine(_dir, "Old.muninn");
        ProjectPackage.Save(project, old, new PackageSaveOptions { CacheDir = _cache });
        File.Delete(voice);
        var first = ProjectPackage.Open(old, _cache);
        ProjectPackage.Save(first.Project, old, new PackageSaveOptions { CacheDir = _cache });
        var packages = Path.Combine(_cache, ProjectPackage.CacheFolder);
        var oldAssets = Assert.Single(Directory.GetDirectories(packages));

        // renamed, and opened a month later
        var renamed = Path.Combine(_dir, "New.muninn");
        File.Move(old, renamed);
        File.SetLastWriteTimeUtc(Path.Combine(oldAssets, ProjectPackage.PackageMarker), DateTime.UtcNow - ProjectPackage.OrphanAssetsAfter - TimeSpan.FromDays(1));
        var opened = ProjectPackage.Open(renamed, _cache);
        var back = FirstSource(opened.Project);
        Assert.True(File.Exists(back), back);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(back));
        Assert.False(back.StartsWith(oldAssets, StringComparison.Ordinal), back);

        ProjectPackage.Save(opened.Project, renamed, new PackageSaveOptions { CacheDir = _cache });
        Assert.Contains(EntryNames(renamed), e => e.StartsWith("assets/", StringComparison.Ordinal));
    }

    [Fact]
    public void TheTidyingNeverRemovesAFolderTheOpenedFilmUses()
    {
        // a voice the project points at inside the folder of a package that is gone, with no copy in this package
        var orphan = Path.Combine(_cache, ProjectPackage.CacheFolder, "0123456789abcdef");
        Directory.CreateDirectory(orphan);
        var voice = Path.Combine(orphan, "take-1.wav");
        File.WriteAllBytes(voice, new byte[] { 4, 5, 6 });
        File.WriteAllText(Path.Combine(orphan, ProjectPackage.PackageMarker), Path.Combine(_root, "gone.muninn"));
        File.SetLastWriteTimeUtc(Path.Combine(orphan, ProjectPackage.PackageMarker), DateTime.UtcNow - ProjectPackage.OrphanAssetsAfter - TimeSpan.FromDays(1));
        var project = ProjectWithFiles();
        var film = project.Films[0];
        var clips = film.Tracks.Visual.ToList();
        clips[0] = clips[0] with { Source = voice };
        project = project with { Films = [film with { Tracks = film.Tracks with { Visual = clips } }] };
        var path = Path.Combine(_dir, "Trip.muninn");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });

        // the entry of the package is lost (a package written by an older build): the folder it points at stays
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.Entries.First(e => e.FullName.StartsWith("assets/", StringComparison.Ordinal)).Delete();
        }

        var opened = ProjectPackage.Open(path, _cache);
        Assert.True(File.Exists(FirstSource(opened.Project)));
    }

    [UnixFact]
    public void ACopyWithThePhotosOpensFromAFolderThatCannotBeWritten()
    {
        var project = ProjectWithFiles();
        var usb = Path.Combine(_root, "usb");
        var copy = Path.Combine(usb, "Trip.muninn");
        ProjectPackage.Save(project, copy, new PackageSaveOptions { CacheDir = _cache, IncludeMedia = true });
        Directory.Delete(_dir, true);
        var films = Path.Combine(_root, "Muninn");
        File.SetUnixFileMode(usb, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var opened = ProjectPackage.Open(copy, _cache, films);
            Assert.NotNull(opened.MediaFolder);
            Assert.StartsWith(films, opened.MediaFolder, StringComparison.Ordinal);
            Assert.All(ProjectStore.Paths(opened.Project), p => Assert.True(File.Exists(p), p));

            // without anywhere to unpack them, the film still opens: the photos show as missing
            var none = ProjectPackage.Open(copy, Path.Combine(_root, "cache2"), Path.Combine(usb, "no"));
            Assert.All(ProjectStore.Paths(none.Project), p => Assert.False(File.Exists(p), p));
        }
        finally
        {
            File.SetUnixFileMode(usb, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void HistoryStepsAreCheckedLikeTheProjectWhenTheFilmOpens()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        var good = JsonSerializer.SerializeToNode(project with { Name = "good" }, ProjectJson.Options)!;
        var newer = JsonSerializer.SerializeToNode(project with { Name = "newer" }, ProjectJson.Options)!;
        newer["version"] = Project.CurrentVersion + 1;
        var history = new JsonObject { ["version"] = 1, ["past"] = new JsonArray(good, newer, JsonValue.Create("not a project")), ["future"] = new JsonArray() };
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = history.ToJsonString() });

        var opened = JsonNode.Parse(ProjectPackage.Open(path, _cache).HistoryJson!)!;
        var past = opened["past"]!.AsArray();
        Assert.Equal("good", Assert.Single(past)!["name"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("./")]
    [InlineData("../fuera.jpg")]
    [InlineData("./../fuera.jpg")]
    [InlineData("/etc/passwd")]
    public void AManifestWithAStrangeRelativePathStillOpens(string relative)
    {
        var path = HandMadePackage("Odd.muninn", ("media/a.jpg", new byte[10], "media"));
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
            node["files"]![0]!["relative"] = relative;
            using var writer = new StreamWriter(zip.CreateEntry(ProjectPackage.ManifestEntry).Open());
            writer.Write(node.ToJsonString());
        }

        var opened = ProjectPackage.Open(path, _cache);
        Assert.Null(opened.RecoveredFrom);
    }

    [Fact]
    public void ACoverDesignOverItsSizeLimitIsNotWrittenNextToThePackage()
    {
        var project = ProjectWithFiles();
        var path = Path.Combine(_dir, "Trip.muninn");
        var cover = ProjectPackage.CoverPathFor(path);
        File.WriteAllText(cover, "{\"title\":\"" + new string('x', (int)ProjectPackage.MaxCoverBytes) + "\"}");
        ProjectPackage.Save(project, path, new PackageSaveOptions { CacheDir = _cache });
        File.Delete(cover);
        ProjectPackage.Open(path, _cache);
        Assert.False(File.Exists(cover));
    }
}

/// <summary>A save that carries GB of photos kept inside a package says at once that the disk has no room for them (R3-4).</summary>
[Collection("DiskSpace")]
public sealed class ProjectPackageSpaceTests : IDisposable
{
    private readonly Func<string, (string Volume, long Free)?> _probe = Muninn.Core.Processing.DiskSpace.Probe;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "muninn-package-space-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Muninn.Core.Processing.DiskSpace.Probe = _probe;
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void PhotosKeptInsideThatDoNotFitAreRefusedBeforeAnythingIsWritten()
    {
        var media = Path.Combine(_root, "Trip", "fotos");
        Directory.CreateDirectory(media);
        var cache = Path.Combine(_root, "cache");
        var project = ProjectStore.MapPaths(TestData.Project(2), p =>
        {
            var target = Path.Combine(media, Path.GetFileName(p));
            File.WriteAllBytes(target, new byte[4096]);
            return target;
        });
        var usb = Path.Combine(_root, "usb", "Trip.muninn");
        ProjectPackage.Save(project, usb, new PackageSaveOptions { CacheDir = cache, IncludeMedia = true });
        File.WriteAllText(Path.Combine(_root, "usb", ProjectPackage.MediaFolderName(usb)), "in the way");
        Directory.Delete(Path.Combine(_root, "Trip"), true);
        var opened = ProjectPackage.Open(usb, cache);
        Assert.True(opened.KeptInside > 0);
        var before = File.ReadAllBytes(usb);

        Muninn.Core.Processing.DiskSpace.Probe = p => p.StartsWith(_root, StringComparison.Ordinal) ? ("/usb", 1024) : null;
        Assert.Throws<Muninn.Core.Processing.NotEnoughSpaceException>(() => ProjectPackage.Save(opened.Project with { Name = "Edited" }, usb, new PackageSaveOptions { CacheDir = cache }));
        Assert.Equal(before, File.ReadAllBytes(usb));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "usb"), "*.tmp"));
    }
    [Fact]
    public void PhotosUnpackedIntoTwoFoldersNameBoth()
    {
        var media = Path.Combine(_root, "Trip", "fotos");
        Directory.CreateDirectory(media);
        var cache = Path.Combine(_root, "cache");
        var n = 0;
        var project = ProjectStore.MapPaths(TestData.Project(3), p =>
        {
            var target = Path.Combine(media, Path.GetFileName(p));
            File.WriteAllBytes(target, Enumerable.Range(0, 4096 + n++).Select(i => (byte)(i + n)).ToArray());
            return target;
        });
        var usb = Path.Combine(_root, "usb", "Trip.muninn");
        ProjectPackage.Save(project, usb, new PackageSaveOptions { CacheDir = cache, IncludeMedia = true });
        Directory.Delete(Path.Combine(_root, "Trip"), true);

        // the folder next to the copy has room for one photo only; the rest go to the folder of films
        var films = Path.Combine(_root, "Muninn");
        var asked = 0;
        Muninn.Core.Processing.DiskSpace.Probe = p => p.StartsWith(Path.Combine(_root, "usb"), StringComparison.Ordinal) ? ("/usb", asked++ == 0 ? 1L << 40 : 0) : ("/home", 1L << 40);
        var opened = ProjectPackage.Open(usb, cache, films);
        Assert.Equal(2, opened.MediaFolders.Count);
        Assert.StartsWith(Path.Combine(_root, "usb"), opened.MediaFolders[0], StringComparison.Ordinal);
        Assert.StartsWith(films, opened.MediaFolders[1], StringComparison.Ordinal);
        Assert.Equal(opened.MediaFolders[0], opened.MediaFolder);
        Assert.All(ProjectStore.Paths(opened.Project), p => Assert.True(File.Exists(p), p));
    }
}
