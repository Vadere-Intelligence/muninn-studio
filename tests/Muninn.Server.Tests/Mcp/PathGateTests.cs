using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>What the agent can reach on the disk. Links are the way out that is easy to forget.</summary>
public sealed class PathGateTests : IDisposable
{
    private readonly AgentWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public void AFileInsideIsItsRealPathAndOneOutsideIsRefusedWithoutSayingIfItExists()
    {
        var song = _world.File(_world.In, "a/song.mp3");
        var secret = _world.File(_world.Private, "song.mp3");

        Assert.Equal(song, _world.Gate.Song(song));
        Assert.Equal(song, _world.Gate.Song(Path.Combine(_world.In, "b", "..", "a", "song.mp3")));
        Refused("path-not-allowed", () => _world.Gate.Song(secret));
        Refused("path-not-allowed", () => _world.Gate.Song(Path.Combine(_world.Private, "nothing.mp3")));
        Refused("path-not-allowed", () => _world.Gate.Song(Path.Combine(_world.In, "..", "private", "song.mp3")));
        Refused("path-not-allowed", () => _world.Gate.Song("song.mp3"));
        // the same letters at the start are not the same folder
        Refused("path-not-allowed", () => _world.Gate.InputFolder(Directory.CreateDirectory(_world.In + "side").FullName));
    }

    [Fact]
    public void APictureThatOpensIntoTooManyPixelsIsNotOpened()
    {
        _ = _world.Services;
        var huge = _world.HugePicture(_world.In, "huge.png");
        foreach (var role in new[] { PathRole.Picture, PathRole.Photo, PathRole.Media })
        {
            Refused("picture-too-big", () => _world.Gate.Check(role, huge));
        }

        // it is under what a person can open and over what ffmpeg reads, that would call it a damaged file
        Refused("picture-too-big", () => _world.Gate.Picture(_world.HugePicture(_world.In, "larger.png", 17_300)));
        var large = _world.HugePicture(_world.In, "large.png", 12_000);
        Assert.Equal(large, _world.Gate.Picture(large));
    }

    [UnixFact(Needs.Links)]
    public void AFilmWhoseFileBecomesALinkIsNotAReasonToAllowAnotherFolder()
    {
        var link = Path.Combine(_world.In, "photo.jpg");
        File.CreateSymbolicLink(link, _world.File(_world.Private, "photo.jpg"));

        var error = Assert.Throws<AgentException>(() => _world.Gate.CheckFiles(new[] { link }));

        Assert.Equal("media-outside-link", error.Code);
        Assert.DoesNotContain("--allow", error.Message);
        Assert.Equal("media-outside", Assert.Throws<AgentException>(() => _world.Gate.CheckFiles(new[] { Path.Combine(_world.Private, "photo.jpg") })).Code);
    }

    [UnixFact(Needs.Links)]
    public void ALinkDoesNotLeadOut()
    {
        var secret = _world.File(_world.Private, "deep/song.mp3");
        File.CreateSymbolicLink(Path.Combine(_world.In, "file.mp3"), secret);
        Directory.CreateSymbolicLink(Path.Combine(_world.In, "folder"), _world.Private);
        File.CreateSymbolicLink(Path.Combine(_world.In, "relative.mp3"), "../private/deep/song.mp3");
        File.CreateSymbolicLink(Path.Combine(_world.In, "loop.mp3"), "loop.mp3");

        foreach (var way in new[] { "file.mp3", "folder/deep/song.mp3", "relative.mp3", "loop.mp3" })
        {
            Refused("path-not-allowed", () => _world.Gate.Song(Path.Combine(_world.In, way)));
        }

        Refused("path-not-allowed", () => _world.Gate.InputFolder(Path.Combine(_world.In, "folder", "deep")));
    }

    [UnixFact(Needs.Links)]
    public void AnAllowedFolderThatIsALinkWorks()
    {
        var song = _world.File(_world.Private, "song.mp3");
        var link = Path.Combine(_world.Root, "music");
        Directory.CreateSymbolicLink(link, _world.Private);
        _world.Settings = _world.Settings with { Allowed = new[] { link } };

        Assert.Equal(song, _world.Gate.Song(Path.Combine(link, "song.mp3")));
    }

    [UnixFact(Needs.Links)]
    public void AFolderGivesOnlyTheFilesThatStayInside()
    {
        var photo = _world.File(_world.In, "photo.jpg");
        var other = _world.File(_world.Out, "other.jpg");
        File.CreateSymbolicLink(Path.Combine(_world.In, "allowed.jpg"), other);
        File.CreateSymbolicLink(Path.Combine(_world.In, "secret.jpg"), _world.File(_world.Private, "secret.jpg"));
        _world.File(_world.In, "line\nbreak.jpg");

        var contents = _world.Gate.Contents(new[] { _world.In });

        Assert.Equal(new[] { other, photo }.Order(StringComparer.Ordinal), contents.Files.Select(f => f.Real).Order(StringComparer.Ordinal));
        Assert.Equal(1, contents.Outside);
        Assert.Equal(1, contents.Unusable);
    }

    [UnixFact(Needs.Pipe)]
    public void OneFileThatCannotBeReadDoesNotSpoilItsFolder()
    {
        var photo = _world.File(_world.In, "photo.jpg");
        File.CreateSymbolicLink(Path.Combine(_world.In, "loop.jpg"), "loop.jpg");
        Pipe(Path.Combine(_world.In, "endless.mp3"));
        _world.File(_world.In, "empty.jpg", string.Empty);

        var contents = _world.Gate.Contents(new[] { _world.In });

        // an empty photo is told as such by whoever reads it
        Assert.Equal(new[] { "empty.jpg", "photo.jpg" }, contents.Files.Select(f => Path.GetFileName(f.Real)).Order(StringComparer.Ordinal));
        Assert.Equal(photo, contents.Files.Single(f => f.Path == photo).Real);
        Assert.Equal(1, contents.Outside);
        Assert.Equal(1, contents.Unusable);
    }

    [UnixFact(Needs.Pipe)]
    public void WhatIsNotAFileIsNotOpened()
    {
        // reading a pipe nobody writes in waits for ever
        var song = Pipe(Path.Combine(_world.In, "song.mp3"));
        var film = Pipe(Path.Combine(_world.In, "film.muninn"));

        Refused("file-missing", () => _world.Gate.Song(song));
        Refused("file-missing", () => _world.Gate.Film(film));
        Assert.False(_world.Gate.MayLook(song));
        Refused("media-outside", () => _world.Gate.CheckMedia(With(song)));
    }

    [Fact]
    public void TheStateOfTheServerIsNoMaterialForAFilm()
    {
        var sheet = _world.File(_world.Settings.StateDir, "jobs/job-1/kept/film.jpg");
        var recording = _world.File(_world.Settings.CacheDir, "packages/1/voice.wav");

        Refused("media-outside", () => _world.Gate.CheckMedia(With(sheet)));
        Assert.False(_world.Gate.MayLook(sheet));
        _world.Gate.CheckMedia(With(recording));
        Assert.True(_world.Gate.MayLook(recording));
        // of a job that nobody can tell under which settings it was made, nothing is shown
        Assert.False(_world.Gate.CanBeShown(sheet));
        new JobFolder(Path.Combine(_world.Settings.StateDir, "jobs", "job-1")).Request = new JobRequest("job-1", "test", System.Text.Json.JsonSerializer.SerializeToElement(new { }), string.Empty, _world.Settings, "en", DateTimeOffset.UtcNow);
        Assert.True(_world.Gate.CanBeShown(sheet));
    }

    [UnixFact(Needs.Links)]
    public void WhatAFileNamesIsLookedAtOnlyInTheAllowedFolders()
    {
        var photo = _world.File(_world.In, "photo.jpg");
        var secret = _world.File(_world.Private, "secret.jpg");
        File.CreateSymbolicLink(Path.Combine(_world.In, "way.jpg"), secret);

        Assert.True(_world.Gate.MayLook(photo));
        Assert.True(_world.Gate.MayLook(Path.Combine(_world.In, "not-there.jpg")));
        foreach (var other in new[] { secret, Path.Combine(_world.In, "way.jpg"), Path.Combine(_world.In, "..", "private", "secret.jpg"), "photo.jpg", "http://127.0.0.1/a.jpg", "//host/share/a.jpg", string.Empty })
        {
            Assert.False(_world.Gate.MayLook(other), other);
        }
    }

    [Theory]
    [InlineData(@"\\host\share\a.jpg", true)]
    [InlineData("//host/share/a.jpg", true)]
    [InlineData(@"\/host\share\a.jpg", true)]
    [InlineData(@"\\?\UNC\host\share\a.jpg", true)]
    [InlineData(@"\??\UNC\host\share\a.jpg", true)]
    [InlineData(@"C:\Users\a.jpg", false)]
    [InlineData(@"\Users\a.jpg", false)]
    [InlineData("a", false)]
    public void APathOfAnotherComputerIsKnownByItsText(string path, bool network)
    {
        Assert.Equal(network, PathGate.IsNetwork(path, windows: true));
        Assert.False(PathGate.IsNetwork(path, windows: false));
    }

    private static string Pipe(string path)
    {
        using var made = System.Diagnostics.Process.Start("mkfifo", new[] { path })!;
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
        return path;
    }

    [Fact]
    public void ANewFileGoesInTheOutputFolderAndNeverOverAnother()
    {
        Directory.CreateDirectory(Path.Combine(_world.Out, "discs"));
        var taken = _world.File(_world.Out, "taken.iso");

        Assert.Equal(Path.Combine(_world.Out, "summer.iso"), _world.Gate.NewFile("summer", ".iso"));
        Assert.Equal(Path.Combine(_world.Out, "discs", "summer.ISO"), _world.Gate.NewFile(Path.Combine(_world.Out, "discs", "summer.ISO"), ".iso"));
        Refused("already-exists", () => _world.Gate.NewFile("taken.iso", ".iso"));
        Refused("already-exists", () => _world.Gate.NewFile("taken", ".iso"));
        Refused("outside-output", () => _world.Gate.NewFile(Path.Combine(_world.In, "summer.iso"), ".iso"));
        Refused("outside-output", () => _world.Gate.NewFile("../summer.iso", ".iso"));
        Refused("folder-missing", () => _world.Gate.NewFile("nowhere/summer.iso", ".iso"));
        foreach (var name in new[] { "", ".hidden", "a:b", "line\nbreak", new string('a', 300) })
        {
            Refused("bad-name", () => _world.Gate.NewFile(name, ".iso"));
        }

        Assert.Equal("x", File.ReadAllText(taken));
    }

    [Theory]
    [InlineData(@"C:\Films\summer.iso", true)]
    [InlineData("C:/Films/summer.iso", true)]
    [InlineData("discs/summer.iso", true)]
    [InlineData("console.iso", true)]
    [InlineData("common/com10.iso", true)]
    [InlineData("a:b", false)]
    [InlineData("a:b.iso", false)]
    [InlineData("C:summer.iso", false)]
    [InlineData(@"C:\Films\summer.iso:hidden", false)]
    [InlineData("nul", false)]
    [InlineData("discs/CON.iso", false)]
    [InlineData(@"C:\Films\aux .txt", false)]
    [InlineData("lpt1.iso", false)]
    public void ANameThatWindowsTakesForSomethingElseIsNoName(string path, bool isName)
    {
        Assert.Equal(isName, PathGate.IsWindowsName(path));
    }

    [WindowsTheory]
    [InlineData(@"\\host\share\a~1\a.jpg")]
    [InlineData("//host/share/a~1/a.jpg")]
    [InlineData(@"\\?\UNC\host\share\a.jpg")]
    [InlineData(@"\??\UNC\host\share\a.jpg")]
    public void ThePathOfAnotherComputerIsRefusedByItsText(string path)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Refused("path-not-allowed", () => _world.Gate.Picture(path));
        Refused("path-not-allowed", () => _world.Gate.InputFolder(path));
        Refused("outside-output", () => _world.Gate.NewFile(path, ".jpg"));
        Refused("outside-output", () => _world.Gate.OutputFile(path, ".jpg"));
        Refused("bad-folder-name", () => _world.Gate.NewFolder(path));
        // to look for the computer takes seconds
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 1);
    }

    [Fact]
    public void WhatMuninnMadeItselfIsJudgedByWhereItComesFrom()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_world.Root, "selection")).FullName;
        var (mine, theirs) = (_world.File(_world.In, "a.jpg"), _world.File(_world.Private, "b.jpg"));
        foreach (var file in new[] { mine, theirs })
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        var contents = _world.Gate.Contents(folder, new[] { ("a.jpg", mine), ("b.jpg", theirs) });

        Assert.Equal(mine, Assert.Single(contents.Files).Real);
        Assert.Equal(1, contents.Outside);
        // a name that hides something cannot be handed to the agent, wherever the file comes from
        var hidden = _world.File(_world.In, "a\u202Egpj.jpg");
        contents = _world.Gate.Contents(folder, new[] { ("a.jpg", mine), ("c.jpg", hidden) });
        Assert.Equal(mine, Assert.Single(contents.Files).Real);
        Assert.Equal((0, 1), (contents.Outside, contents.Unusable));
        // the same files without the word of the one who made them are what they always were
        Assert.Empty(_world.Gate.Contents(new[] { folder }).Files);
    }

    [UnixFact(Needs.Links)]
    public void AFileToWriteOverIsAFileOfTheOutputFolderAndNotALink()
    {
        var taken = _world.File(_world.Out, "taken.iso");
        File.CreateSymbolicLink(Path.Combine(_world.Out, "link.iso"), _world.File(_world.Private, "mine.iso"));
        Directory.CreateDirectory(Path.Combine(_world.Out, "folder.iso"));

        Assert.Equal(taken, _world.Gate.OutputFile("taken", ".iso"));
        Refused("already-exists", () => _world.Gate.OutputFile("link", ".iso"));
        Refused("already-exists", () => _world.Gate.OutputFile("folder", ".iso"));
        Refused("outside-output", () => _world.Gate.OutputFile(Path.Combine(_world.Private, "mine.iso"), ".iso"));
    }

    [UnixFact(Needs.Links)]
    public void ANewFileDoesNotFollowALinkOutNorLandOnABrokenOne()
    {
        Directory.CreateSymbolicLink(Path.Combine(_world.Out, "way"), _world.Private);
        File.CreateSymbolicLink(Path.Combine(_world.Out, "broken.iso"), Path.Combine(_world.Private, "new.iso"));

        Refused("outside-output", () => _world.Gate.NewFile("way/summer.iso", ".iso"));
        Refused("already-exists", () => _world.Gate.NewFile("broken.iso", ".iso"));
    }

    [Fact]
    public void WithoutConfigurationNothingCanBeReadOrWritten()
    {
        var gate = new PathGate(new McpSettings { CacheDir = _world.Settings.CacheDir });

        Refused("nothing-allowed", () => gate.InputFolder(_world.In));
        Refused("no-output", () => gate.NewFile("a", ".iso"));
    }

    [Fact]
    public void AFilmThatNamesAFileOutsideIsRefused()
    {
        // a project is text: anybody can write in it the path of any picture of the computer
        _world.Gate.CheckMedia(With(_world.File(_world.In, "photo.jpg")));
        _world.Gate.CheckMedia(With(Path.Combine(_world.Settings.CacheDir, "silence", "a.flac")));
        Refused("media-outside", () => _world.Gate.CheckMedia(With(_world.File(_world.Private, "secret.jpg"))));
    }

    [Theory]
    [InlineData("../../../../../../../../private/secret.jpg")]
    [InlineData("secret.jpg")]
    [InlineData("http://127.0.0.1:8899/x.mp3")]
    [InlineData("file:///etc/hostname")]
    [InlineData("subfile,,start,0,end,0,,:/etc/hostname")]
    [InlineData("concat:/etc/hostname")]
    [InlineData("sticker:../../secret")]
    [InlineData("data:text/plain,x")]
    public void AFilmThatNamesAFileWithSomethingElseThanItsFullPathIsRefused(string source)
    {
        Refused("media-not-a-path", () => _world.Gate.CheckMedia(With(source)));
    }

    [UnixFact(Needs.Links)]
    public void TheFolderAboveALinkIsNotTheOneItSeems()
    {
        // read as text it is in/secret.jpg; the system opens private/secret.jpg
        _world.File(_world.Private, "secret.jpg");
        Directory.CreateSymbolicLink(Path.Combine(_world.In, "way"), Directory.CreateDirectory(Path.Combine(_world.Private, "deep")).FullName);

        Refused("media-not-a-path", () => _world.Gate.CheckMedia(With(_world.In + "/way/../secret.jpg")));
    }

    [Fact]
    public void WhatMuninnDrawsItselfIsNotAFile()
    {
        var film = With(_world.File(_world.In, "photo.jpg"));
        Project Over(string source)
        {
            return film with { Films = new List<Film> { film.Films[0] with { Overlays = new List<OverlayItem> { new() { Id = "o", Source = source } } } } };
        }

        foreach (var drawn in new[] { "", "sticker:heart", "blur:mosaic", "particles:snow" })
        {
            _world.Gate.CheckMedia(Over(drawn));
        }

        Refused("media-not-a-path", () => _world.Gate.CheckMedia(Over("sticker:/etc/hostname")));
        Refused("media-not-a-path", () => _world.Gate.CheckMedia(Over("blur:http://a")));
        Refused("media-outside", () => _world.Gate.CheckMedia(Over(_world.File(_world.Private, "secret.jpg"))));
    }

    [Fact]
    public void EveryTextOfTheProjectIsClassified()
    {
        // a field was added to the model (or taken away): say in ProjectFiles whether Muninn opens the file it names. Until then, no film that uses it is opened for the agent
        Assert.Empty(ProjectFiles.Unclassified());
    }

    [Fact]
    public void EveryFileTheAppFindsInAProjectIsChecked()
    {
        // every field the app itself treats as a path, filled in at once: none may be missing here
        var project = With("/m/source") is var p ? p with
        {
            DeviceFiles = new List<Muninn.Core.Media.DeviceFile> { new("/m/device", "k") },
            Films = new List<Film>
            {
                p.Films[0] with
                {
                    Look = new Look { Lut = "/m/film.cube" },
                    Intro = new Intro { Backdrop = "/m/backdrop" },
                    Chapters = new List<Chapter> { new("a", 0, "/m/chapter") },
                    Excluded = new List<ExcludedMedia> { new("/m/excluded", ClipKind.Photo, new List<string>()) },
                    Overlays = new List<OverlayItem> { new() { Id = "o", Source = "/m/overlay" } },
                    Tracks = new FilmTracks
                    {
                        Visual = new List<Clip>
                        {
                            p.Films[0].Tracks.Visual[0] with
                            {
                                Look = new Look { Lut = "/m/clip.cube" },
                                Collage = new CollageSpec { Cells = new List<CollageCell> { new() { Source = "/m/cell" } } },
                                Pair = new PairSpec { Source = "/m/pair" },
                                Motion = new MotionSpec { Kind = "apple", Companion = "/m/companion", Video = "/m/video" },
                            },
                        },
                        Audio = new List<AudioTrack>
                        {
                            new() { Id = "m", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "/m/song", Duration = 1 } }, Clips = new List<AudioClip> { new() { File = "/m/voice", Start = 0 } } },
                        },
                    },
                },
            },
        } : p;

        Assert.Equal(14, ProjectFiles.Of(project).Count);
        Assert.Empty(ProjectStore.Paths(project).Except(ProjectFiles.Of(project)));
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("  two\r\n lines\t", "two lines")]
    [InlineData("a\u202Egpj.exe\u200B", "agpj.exe")]
    [InlineData("\u001b[31mred", "[31mred")]
    [InlineData("👨‍👩‍👧", "👨‍👩‍👧")]
    public void WrittenByOthersTextIsLeftAsPlainText(string text, string shown)
    {
        Assert.Equal(shown, Untrusted.Text(text));
    }

    [Fact]
    public void ALongTextIsCut()
    {
        Assert.Equal(new string('a', Untrusted.MaxLength - 1) + "…", Untrusted.Text(new string('a', 5000)));
        Assert.Equal("aaaa", Untrusted.Text("aaaa", 4));
        Assert.Equal("aaa…", Untrusted.Text("aaaaa", 4));
        Assert.Equal("aa…", Untrusted.Text("aa bbb", 4));
        // half of a character is none
        Assert.Equal("aa…", Untrusted.Text("aa😀😀", 4));
    }

    private static Project With(string source)
    {
        return new Project { Name = "a", Films = new List<Film> { new() { Id = "f", Name = "a", Tracks = new FilmTracks { Visual = new List<Clip> { new() { Id = "c", Kind = ClipKind.Photo, Source = source, Duration = 3 } } } } } };
    }

    private static void Refused(string code, Action action)
    {
        Assert.Equal(code, Assert.Throws<AgentException>(action).Code);
    }

    [Fact]
    public void AnInputFileIsOfTheKindAskedFor()
    {
        var photo = _world.File(_world.In, "photo.jpg");
        var lut = _world.File(_world.In, "warm.CUBE");

        Assert.Equal(photo, _world.Gate.Check(PathRole.Picture, photo, null));
        Assert.Equal(lut, _world.Gate.Check(PathRole.InputFile, lut, ".cube"));
        Refused("not-a-picture", () => _world.Gate.Picture(lut));
        Refused("wrong-kind-of-file", () => _world.Gate.InputFile(photo, ".cube"));
        Refused("file-missing", () => _world.Gate.Picture(Path.Combine(_world.In, "none.jpg")));
        Refused("path-not-allowed", () => _world.Gate.InputFile(_world.File(_world.Private, "a.cube"), ".cube"));
    }
}
