using System.Text.Json.Nodes;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

/// <summary>Odd project files (hand-edited, damaged, from a newer version) open safely, never start an endless job and never lose the newer file.</summary>
public sealed class ProjectFileRobustnessTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-project-file-tests-" + Guid.NewGuid().ToString("N"));

    public ProjectFileRobustnessTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static JsonObject Node()
    {
        return JsonNode.Parse(ProjectJson.Serialize(TestData.Project(3)))!.AsObject();
    }

    private string Write(JsonObject node, string name = "film.muninn")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, node.ToJsonString());
        return path;
    }

    private static JsonObject Film(JsonObject node)
    {
        return node["films"]![0]!.AsObject();
    }

    private static RenderPlan Plan(Project project)
    {
        return TimelineResolver.Resolve(project.Films[0], project.Output, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
    }

    [Fact]
    public void NullListsAndNullItemsOpenAsWhatIsThere()
    {
        var node = Node();
        var film = Film(node);
        film["chapters"] = null;
        film["titles"] = null;
        film["excluded"] = null;
        film["tracks"]!["audio"]![0]!["songs"] = null;
        var clips = film["tracks"]!["visual"]!.AsArray();
        clips[0]!["why"] = null;
        var count = clips.Count;
        clips.Add(null);

        var project = ProjectStore.Load(Write(node));

        Assert.Equal(count, project.Films[0].Tracks.Visual.Count);
        Assert.Empty(project.Films[0].Chapters);
        Assert.NotNull(project.Films[0].Tracks.Visual[0].Why);
        Assert.True(Plan(project).TotalFrames > 0);
    }

    [Fact]
    public void NullTracksAndNullFilmsOpenAsEmpty()
    {
        var node = Node();
        Film(node)["tracks"] = null;
        Assert.Empty(ProjectStore.Load(Write(node, "a.muninn")).Films[0].Tracks.Visual);

        var none = Node();
        none["films"] = null;
        Assert.Empty(ProjectStore.Load(Write(none, "b.muninn")).Films);
    }

    [Fact]
    public void AnImpossibleOutputIsBroughtBackToASaneOne()
    {
        // 0x0 at 25/0 fps made a plan of 2 147 483 647 frames: the endless job the sanitizer exists to prevent.
        var node = Node();
        node["output"] = new JsonObject { ["width"] = 0, ["height"] = 0, ["fps"] = new JsonObject { ["num"] = 25, ["den"] = 0 } };

        var project = ProjectStore.Load(Write(node));

        Assert.True(project.Output.Width >= 16 && project.Output.Height >= 16);
        Assert.True(project.Output.Fps.Den >= 1);
        var plan = Plan(project);
        Assert.InRange(plan.TotalFrames, 1, 100_000);
    }

    [Fact]
    public void ASaneOutputIsLeftExactlyAsItIs()
    {
        var node = Node();
        node["output"] = new JsonObject { ["width"] = 3840, ["height"] = 2160, ["fps"] = new JsonObject { ["num"] = 30000, ["den"] = 1001 } };

        var project = ProjectStore.Load(Write(node));

        Assert.Equal(3840, project.Output.Width);
        Assert.Equal(new Fps(30000, 1001), project.Output.Fps);
    }

    [Fact]
    public void ATransitionNeverTakesMoreThanHalfOfANeighbour()
    {
        // A transition as long as the next clip put the following clips at the same start.
        var node = Node();
        var clips = Film(node)["tracks"]!["visual"]!.AsArray();
        clips[0]!["duration"] = 10;
        clips[1]!["duration"] = 2;
        clips[0]!["transition"]!["duration"] = 2;

        var project = ProjectStore.Load(Write(node));

        Assert.True(project.Films[0].Tracks.Visual[0].Transition!.Duration <= 1.0);
        var starts = TimelineResolver.ClipStarts(project.Films[0]);
        Assert.True(starts.Zip(starts.Skip(1)).All(p => p.Second > p.First), string.Join(" ", starts.Take(4)));
    }

    [Fact]
    public void ANegativePhotoTimeReadsAsAutomatic()
    {
        var node = Node();
        Film(node)["timing"] = new JsonObject { ["photoSeconds"] = -1, ["transitionSeconds"] = "nonsense" };

        var project = ProjectStore.Load(Write(node));

        Assert.True(project.Films[0].Timing.PhotoSeconds.IsAuto);
        Assert.True(project.Films[0].Timing.TransitionSeconds.IsAuto);
    }

    [Fact]
    public void AProjectFromANewerVersionIsNeverReplacedByAnOldBackup()
    {
        var path = Path.Combine(_dir, "film.muninn.json");
        ProjectStore.Save(TestData.Project(3), path);
        ProjectStore.Save(TestData.Project(4), path);
        Assert.NotEmpty(ProjectStore.Backups(path));

        var newer = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        newer["version"] = Project.CurrentVersion + 1;
        Film(newer)["tracks"]!["visual"]![0]!["kind"] = "hologram";
        File.WriteAllText(path, newer.ToJsonString());

        var ex = Assert.Throws<InvalidDataException>(() => ProjectStore.LoadWithRecovery(path));
        Assert.True(ProjectStore.IsNewerVersion(ex));
    }

    [Fact]
    public void ADamagedProjectStillOpensFromItsBackup()
    {
        var path = Path.Combine(_dir, "film.muninn.json");
        ProjectStore.Save(TestData.Project(3), path);
        ProjectStore.Save(TestData.Project(4), path);
        var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Film(node)["tracks"]!["visual"] = new JsonArray(new JsonObject { ["kind"] = "hologram" });
        File.WriteAllText(path, node.ToJsonString());

        var loaded = ProjectStore.LoadWithRecovery(path);

        Assert.NotNull(loaded.RecoveredFrom);
    }

    [Fact]
    public void TheSongOfAChapterIsWrittenRelativeToTheProject()
    {
        // Chapter.Song kept the absolute path, so a project moved to another computer carried the old home folder.
        var music = Path.Combine(_dir, "music");
        Directory.CreateDirectory(music);
        var song = Path.Combine(music, "a.mp3");
        File.WriteAllText(song, "x");
        var project = TestData.Project(3);
        project = project with { Films = project.Films.Select(f => f with { Chapters = new List<Chapter> { new("Uno", 0, song) } }).ToList() };

        var text = ProjectStore.Serialize(project, _dir);

        Assert.Equal("./music/a.mp3", JsonNode.Parse(text)!["films"]![0]!["chapters"]![0]!["song"]!.GetValue<string>());
        var back = ProjectStore.Parse(text, _dir);
        Assert.Equal(song, back.Films[0].Chapters[0].Song);
    }
}
