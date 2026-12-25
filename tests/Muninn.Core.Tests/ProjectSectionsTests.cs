using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>A project with several sections (films) is written, opened, recovered and undone whole; one with a single film is written as it always was.</summary>
public sealed class ProjectSectionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "muninn-sections-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _dir;
    private readonly string _cache;
    private readonly string _path;

    public ProjectSectionsTests()
    {
        _dir = Path.Combine(_root, "Trip");
        _cache = Path.Combine(_root, "cache");
        _path = Path.Combine(_dir, "Trip.muninn");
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

    /// <summary>A generated film whose files are real ones in <paramref name="folder"/>, as one section.</summary>
    private Film Section(string id, string name, string folder, long seed, string? style = null)
    {
        var media = Path.Combine(_dir, folder);
        Directory.CreateDirectory(media);
        var project = ProjectStore.MapPaths(TestData.Project(seed), path =>
        {
            var target = Path.Combine(media, Path.GetFileName(path));
            if (!File.Exists(target))
            {
                File.WriteAllText(target, folder + "/" + Path.GetFileName(path) + new string('x', 200));
            }

            return target;
        });
        return project.Films[0] with { Id = id, Name = name, Style = style };
    }

    private Project TwoSections()
    {
        return TestData.Project(3) with { Name = "Our year", Version = Project.SectionsVersion, Films = [Section("film-1", "The wedding", "boda", 3, "soft"), Section("film-2", "The trip", "viaje", 4, "energetic")] };
    }

    private void Save(Project project, string? history = null, bool results = true)
    {
        ProjectPackage.Save(project, _path, new PackageSaveOptions { CacheDir = _cache, HistoryJson = history, IncludeResults = results });
    }

    private JsonNode Entry(string name)
    {
        using var zip = ZipFile.OpenRead(_path);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return JsonNode.Parse(reader.ReadToEnd())!;
    }

    [Fact]
    public void EverySectionComesBackWithItsMediaMusicAndStyle()
    {
        var project = TwoSections();
        Save(project);
        var opened = ProjectPackage.Open(_path, _cache).Project;

        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(opened));
        Assert.Equal(["The wedding", "The trip"], opened.Films.Select(f => f.Name));
        Assert.Equal(["soft", "energetic"], opened.Films.Select(f => f.Style));
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(ProjectStore.Load(_path)));
    }

    [Fact]
    public void OnlyAProjectWithSeveralSectionsAsksForANewerMuninn()
    {
        var project = TwoSections();
        Save(project);
        Assert.Equal(2, Entry(ProjectPackage.ProjectEntry)["version"]!.GetValue<int>());

        // with one film the file is the one Muninn 1.2 wrote: version 1, no style in the film
        Save(ProjectSections.View(project, project.Films[1]));
        var alone = Entry(ProjectPackage.ProjectEntry);
        Assert.Equal(1, alone["version"]!.GetValue<int>());
        Assert.Equal("energetic", alone["style"]!.GetValue<string>());
        Assert.Null(alone["films"]![0]!["style"]);
    }

    [Fact]
    public void AVersionIsWrittenForWhatTheProjectHasWhateverItSays()
    {
        // a caller that forgot the version must not make a file an older Muninn opens as if it had one section
        var project = TwoSections() with { Version = 1 };
        Assert.Equal(2, JsonNode.Parse(ProjectStore.Serialize(project, _dir))!["version"]!.GetValue<int>());
        var single = project with { Version = 2, Films = [project.Films[0]] };
        Assert.Equal(1, JsonNode.Parse(ProjectStore.Serialize(single, _dir))!["version"]!.GetValue<int>());
    }

    [Fact]
    public void TheSceneOfEverySectionKeepsItsOwnSlowResult()
    {
        // both sections number their scenes from c001, and both have an object removed from the scene with the same number
        var project = TwoSections();
        var films = new List<Film>();
        var results = new List<(string File, byte[] Bytes)>();
        foreach (var film in project.Films)
        {
            var clips = film.Tracks.Visual.ToList();
            var index = clips.FindIndex(c => c.Kind == ClipKind.Video);
            var op = new VideoEraseOp { Id = "e1", Start = 0, End = 2, Keys = [new VideoEraseKey(0.5, 4, 4, "0,16")] };
            clips[index] = clips[index] with { Id = "c001", Video = (clips[index].Video ?? new VideoEdit()) with { Erase = [op] } };
            var file = VideoEraseResult.FilePath(_cache, VideoEraseResult.Key(clips[index].Source, VideoEraseResult.Active(clips[index])));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var bytes = new[] { (byte)(films.Count + 1) };
            File.WriteAllBytes(file, bytes);
            results.Add((file, bytes));
            films.Add(film with { Tracks = film.Tracks with { Visual = [clips[index]] } });
        }

        project = project with { Films = films };
        Assert.NotEqual(results[0].File, results[1].File);
        Save(project);
        results.ForEach(r => File.Delete(r.File));
        ProjectPackage.Open(_path, _cache);
        Assert.All(results, r => Assert.Equal(r.Bytes, File.ReadAllBytes(r.File)));

        // the disks of the videos are unplugged and the cache emptied: both stay in the file
        results.ForEach(r => File.Delete(r.File));
        Directory.Move(Path.Combine(_dir, "boda"), Path.Combine(_root, "boda"));
        Directory.Move(Path.Combine(_dir, "viaje"), Path.Combine(_root, "viaje"));
        Save(project with { Name = "Edited" }, results: false);
        // and the sections change places meanwhile
        Save(project with { Films = [films[1], films[0]] });
        Directory.Move(Path.Combine(_root, "boda"), Path.Combine(_dir, "boda"));
        Directory.Move(Path.Combine(_root, "viaje"), Path.Combine(_dir, "viaje"));
        ProjectPackage.Open(_path, _cache);
        Assert.All(results, r => Assert.Equal(r.Bytes, File.ReadAllBytes(r.File)));
    }

    [Fact]
    public void ASceneMovedToAnotherSectionTakesItsSlowResultWithIt()
    {
        var project = TwoSections();
        var (first, second) = (project.Films[0], project.Films[1]);
        var clips = first.Tracks.Visual.ToList();
        var index = clips.FindIndex(c => c.Kind == ClipKind.Video);
        var op = new VideoEraseOp { Id = "e1", Start = 0, End = 2, Keys = [new VideoEraseKey(0.5, 4, 4, "0,16")] };
        clips[index] = clips[index] with { Video = (clips[index].Video ?? new VideoEdit()) with { Erase = [op] } };
        var clip = clips[index];
        var file = VideoEraseResult.FilePath(_cache, VideoEraseResult.Key(clip.Source, VideoEraseResult.Active(clip)));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, [7]);
        first = first with { Tracks = first.Tracks with { Visual = clips } };
        Save(project with { Films = [first, second] });

        File.Delete(file);
        Directory.Move(Path.Combine(_dir, "boda"), Path.Combine(_root, "boda"));
        var moved = second with { Tracks = second.Tracks with { Visual = [.. second.Tracks.Visual, clip with { Id = "moved" }] } };
        Save(project with { Films = [first with { Tracks = first.Tracks with { Visual = clips.Where(c => c != clip).ToList() } }, moved] });
        Directory.Move(Path.Combine(_root, "boda"), Path.Combine(_dir, "boda"));
        ProjectPackage.Open(_path, _cache);
        Assert.Equal(new byte[] { 7 }, File.ReadAllBytes(file));
    }

    [Fact]
    public void TakingASectionOutAlwaysKeepsABackupWithIt()
    {
        var project = TwoSections();
        Save(project);
        Save(project with { Name = "a" });
        var before = ProjectStore.Backups(_path).Count;

        // an edit a moment later makes no new backup (one every two minutes)...
        Save(project with { Name = "b" });
        Assert.Equal(before, ProjectStore.Backups(_path).Count);

        // ...but the save without a section does, and it has both
        Thread.Sleep(1100); // the name of a backup has the second it was made in
        Save(ProjectSections.View(project, project.Films[0]));
        var backups = ProjectStore.Backups(_path);
        Assert.Equal(before + 1, backups.Count);
        Assert.Equal(2, ProjectPackage.Read(backups[0]).Films.Count);
    }

    [Fact]
    public void ADamagedFileOpensFromABackupWithAllItsSections()
    {
        var project = TwoSections();
        Save(project);
        Save(project with { Name = "Later" });
        var bytes = File.ReadAllBytes(_path);
        File.WriteAllBytes(_path, bytes[..(bytes.Length / 3)]);
        var opened = ProjectPackage.Open(_path, _cache);
        Assert.NotNull(opened.RecoveredFrom);
        Assert.Equal(ProjectJson.Serialize(project), ProjectJson.Serialize(opened.Project));

        // the old text file too
        var text = Path.Combine(_dir, "Old.muninn.json");
        ProjectStore.Save(project, text);
        ProjectStore.Save(project with { Name = "Later" }, text);
        File.WriteAllText(text, File.ReadAllText(text)[..500]);
        Assert.Equal(2, ProjectStore.LoadWithRecovery(text).Project.Films.Count);
    }

    [Fact]
    public void TheUndoStepsKeepTheirSections()
    {
        var project = TwoSections();
        var single = ProjectSections.View(project, project.Films[0]);
        var steps = new JsonArray(Step(single), Step(project), Step(project with { Version = 3 }));
        Save(project, new JsonObject { ["version"] = 1, ["past"] = steps, ["future"] = new JsonArray() }.ToJsonString());
        var past = JsonNode.Parse(ProjectPackage.Open(_path, _cache).HistoryJson!)!["past"]!.AsArray();

        // the step of a version this Muninn does not know is left out, as always
        Assert.Equal([1, 2], past.Select(s => s!["films"]!.AsArray().Count));
        Assert.Equal([1, 2], past.Select(s => s!["version"]!.GetValue<int>()));

        static JsonNode Step(Project p) => JsonSerializer.SerializeToNode(p, ProjectJson.Options)!;
    }

    [Fact]
    public void TheFilesOfEverySectionAreFoundAgainAfterMoving()
    {
        var project = TwoSections();
        Save(project);
        var moved = Path.Combine(_root, "Elsewhere");
        Directory.Move(_dir, moved);
        var opened = ProjectPackage.Open(Path.Combine(moved, "Trip.muninn"), _cache).Project;
        Assert.All(opened.Films, f => Assert.All(f.Tracks.Visual, c => Assert.True(File.Exists(c.Source), c.Source)));
    }

    [Fact]
    public void SectionsWithTheSameIdGetOneEach()
    {
        var project = TwoSections();
        var (a, b) = (project.Films[0], project.Films[1]);
        var fixedUp = ProjectSections.Normalize(project with { Films = [a with { Id = "film-1" }, b with { Id = "film-1" }, a with { Id = " " }, b with { Id = "film-2" }] });
        Assert.Equal(["film-1", "film-3", "film-4", "film-2"], fixedUp.Films.Select(f => f.Id));
        Assert.Same(project, ProjectSections.Normalize(project));
    }

    [Fact]
    public void ASectionIsSeenAsAProjectOfItsOwn()
    {
        var project = TwoSections();
        var view = ProjectSections.View(project, project.Films[1]);
        Assert.Equal("energetic", view.Style);
        Assert.Null(view.Films.Single().Style);
        Assert.Equal(1, view.Version);
        Assert.Equal(project.Output, view.Output);
        var single = TestData.Project(3);
        Assert.Same(single, ProjectSections.View(single, single.Films[0]));
    }

    [Fact]
    public async Task AChangeOfTheWholeFilmReachesEverySectionAndKeepsWhatEachOneHas()
    {
        var project = TwoSections();
        var seen = new List<string>();
        var changed = await ProjectSections.ChangeEachAsync(project, view =>
        {
            Assert.Single(view.Films);
            seen.Add(view.Style);
            return Task.FromResult(view with { Reframe = "smart", Films = [view.Films[0] with { Chapters = [new Chapter("x", 0)] }] });
        });
        Assert.Equal(["soft", "energetic"], seen);
        Assert.Equal((project.Name, project.Style, Project.SectionsVersion, "smart"), (changed.Name, changed.Style, changed.Version, changed.Reframe));
        Assert.Equal(["The wedding", "The trip"], changed.Films.Select(f => f.Name));
        Assert.Equal(["soft", "energetic"], changed.Films.Select(f => f.Style));
        Assert.All(changed.Films, f => Assert.Equal("x", f.Chapters.Single().Title));

        // a project of one film goes through as it is, not as a view of itself
        var single = TestData.Project(3);
        Assert.Same(single, await ProjectSections.ChangeEachAsync(single, view => Task.FromResult(view)));
    }

    [Fact]
    public void JoinedSectionsKeepTheirChaptersAndSubtitlesAtTheirNewTime()
    {
        var wedding = new Film { Id = "a", Name = "The wedding", Chapters = [new Chapter("Church", 0), new Chapter("Dance", 40), new Chapter("After the end", 90)] };
        var trip = new Film
        {
            Id = "b",
            Name = "The trip",
            Chapters = [new Chapter("The trip", 0), new Chapter("Lisbon", 12.5)],
            Subtitles = new SubtitleTrack { Cues = [new SubtitleCue { Start = 2, End = 4, Text = "hello", Words = [new SubtitleWord("hello", 2, 3)] }] },
        };
        var painted = trip with { Id = "c", Name = "Christmas", Chapters = [], Subtitles = trip.Subtitles with { Burn = true } };
        var joined = Muninn.Core.Pipeline.RenderPipeline.JoinedFilm("Our year", [(wedding, 60), (trip, 30.5), (painted, 20)]);
        Assert.Equal("Our year", joined.Name);
        Assert.Equal([("The wedding · Church", 0.0), ("Dance", 40.0), ("The trip", 60.0), ("Lisbon", 72.5), ("Christmas", 90.5)], joined.Chapters.Select(c => (c.Title, c.Time)));
        var cue = Assert.Single(joined.Subtitles!.Cues);
        Assert.Equal((62.0, 64.0, 62.0, 63.0), (cue.Start, cue.End, cue.Words[0].Start, cue.Words[0].End));
    }

    [Fact]
    public void TheCoversAreOfTheWholeFilmAndListItsSections()
    {
        var project = TwoSections();
        var covers = Muninn.Core.Covers.CoverContent.From(project, "en");
        var one = Muninn.Core.Covers.CoverContent.From(ProjectSections.View(project, project.Films[0]), "en");
        Assert.Equal("Our year", covers.Title);
        Assert.NotEqual(one.Duration, covers.Duration);
        Assert.Equal(["The wedding", "The trip"], covers.Chapters.Select(c => c.Title));
    }
}
