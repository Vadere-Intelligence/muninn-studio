using System.Diagnostics;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>Long jobs, in their real processes. A test keeps one waiting for as long as it needs by taking the turn of the heavy jobs itself.</summary>
[Collection(AgentCollection.Name)]
public sealed class JobTests : IDisposable
{
    private readonly AgentWorld _world;

    public JobTests(RulesBundle bundle)
    {
        _world = new AgentWorld(bundle);
        _world.Media(photos: 3, songs: 1);
    }

    private JobStore Jobs => _world.Services.Jobs;

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public async Task AFilmIsMadeInAnotherProcess()
    {
        var made = await _world.Done(await _world.Run("film_create", Description("summer")));

        var film = made["film"]!;
        Assert.Equal(Path.Combine(_world.Out, "summer.muninn"), film["path"]!.GetValue<string>());
        Assert.False(made["ai"]!["photos"]!.GetValue<bool>());
        // the film names the files of the person and not the links it was made with
        Assert.All(ProjectStore.Paths(ProjectPackage.Read(film["path"]!.GetValue<string>())), p => Assert.StartsWith(_world.In, p));
        Assert.Equal(new[] { "summer.muninn" }, Directory.EnumerateFileSystemEntries(_world.Out).Select(Path.GetFileName));
        Assert.False(Directory.Exists(Path.Combine(Jobs.All().Single().Path, "work")));

        Assert.Equal("already-exists", (await _world.Refused("film_create", Description("summer"))).Code);
    }

    [Fact]
    public async Task AVideoThatIsAListOfOtherFilesDoesNotBringThemIn()
    {
        // a DASH manifest called .mp4: ffmpeg knows it by its content and reads the files it names, wherever they are
        AgentWorld.Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=320x240:d=3", "-f", "dash", Path.Combine(_world.Private, "m.mpd"));
        var manifest = File.ReadAllText(Path.Combine(_world.Private, "m.mpd"));
        _world.File(_world.In, "trap.mp4", manifest.Replace("<Representation", $"<BaseURL>{_world.Private}/</BaseURL><Representation"));

        var made = await _world.Done(await _world.Run("film_create", Description("summer")));

        Assert.Equal("trap.mp4", made["not_usable"]![0]!["file"]!.GetValue<string>());
        Assert.Equal(0, made["film"]!["sections"]![0]!["videos"]!.GetValue<int>());
    }

    /// <summary>The agent is told that a file could not be used. Without the reason nobody can find out what is wrong with a computer.</summary>
    [Theory]
    [InlineData("film_create")]
    [InlineData("film.blank")]
    public async Task TheLogOfAJobSaysWhyAFileCouldNotBeUsed(string action)
    {
        _world.File(_world.In, "damaged.jpg", "this is not a picture");

        var job = await _world.Run(action, new { title = "Summer", folders = new[] { _world.In }, @out = "summer", wait_seconds = 45 });

        await _world.Done(job);
        Assert.Matches(@"skipped .*damaged\.jpg: \S+", _world.LogOf(Id(job)));
    }

    [Fact]
    public async Task AWaitingJobIsCancelledAndMakesNothing()
    {
        using var turn = StateFiles.TryLock(Jobs.HeavyLock)!;
        var job = Id(await _world.Run("film_create", Description("summer", wait: 0)));
        Assert.Equal("queued", (await Status(job))["status"]!.GetValue<string>());

        var cancelled = await _world.Run("job_cancel", new { job_id = job });

        Assert.Equal("cancelled", cancelled["status"]!.GetValue<string>());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_world.Out));
        // it says so just before it ends
        await Until(() => !IsRunning(job));
    }

    [Fact]
    public async Task AJobWhoseProcessDiesHasFailedAndWhatItLeftIsRemoved()
    {
        using var turn = StateFiles.TryLock(Jobs.HeavyLock)!;
        var id = Id(await _world.Run("film_create", Description("summer", wait: 0)));
        var job = Jobs.Find(id);
        await Until(() => !CanLock(job));
        File.WriteAllText(Path.Combine(job.Staging(Path.Combine(_world.Out, "disc.iso")), "disc.iso"), "half");
        using (var process = Process.GetProcessById(job.Process!.Value.Pid))
        {
            process.Kill();
        }

        await Until(() => !IsRunning(id));
        var status = await Status(id);

        Assert.Equal("failed", status["status"]!.GetValue<string>());
        Assert.Equal("job-died", status["error"]!["code"]!.GetValue<string>());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_world.Out));
    }

    [Fact]
    public async Task TwoJobsAskedForAtOnceRunOneAfterTheOtherInOrder()
    {
        string first;
        string second;
        using (StateFiles.TryLock(Jobs.HeavyLock))
        {
            first = Id(await _world.Run("film_create", Description("first", wait: 0)));
            second = Id(await _world.Run("film_create", Description("second", wait: 0)));
            Assert.Equal("queued", (await Status(second, 1))["status"]!.GetValue<string>());
        }

        await _world.Done(await Status(first, 45));
        await _world.Done(await Status(second, 45));
        Assert.True(Jobs.Find(second).State.Started >= Jobs.Find(first).State.Finished);
        Assert.Equal(new[] { second, first }, (await _world.Run("job_status", new { }))["jobs"]!.AsArray().Select(j => Id(j!)));
    }

    [Fact]
    public async Task AJobGoesOnWithoutTheServerThatAskedForIt()
    {
        string job;
        using (StateFiles.TryLock(Jobs.HeavyLock))
        {
            job = Id(await _world.Run("film_create", Description("summer", wait: 0)));
            _world.Restart();
        }

        await _world.Done(await Status(job, 45));
        Assert.True(File.Exists(Path.Combine(_world.Out, "summer.muninn")));
    }

    [Fact]
    public async Task ANameTakenWhileTheJobWaitedIsNotWrittenOver()
    {
        string job;
        var path = Path.Combine(_world.Out, "summer.muninn");
        using (StateFiles.TryLock(Jobs.HeavyLock))
        {
            job = Id(await _world.Run("film_create", Description("summer", wait: 0)));
            File.WriteAllText(path, "of the person");
        }

        var status = await _world.Ended(await Status(job, 45));

        Assert.Equal("already-exists", status["error"]!["code"]!.GetValue<string>());
        Assert.Equal("of the person", File.ReadAllText(path));
    }

    [UnixFact(Needs.Links)]
    public async Task APhotoReplacedByALinkWhileTheJobWaitedIsNotShown()
    {
        _world.Media();
        var film = _world.Film();
        string job;
        using (StateFiles.TryLock(Jobs.HeavyLock))
        {
            job = Id(await _world.Run("look.match", new { film, revision = 1, wait_seconds = 0 }));
            var photo = Path.Combine(_world.In, "photo1.jpg");
            File.Move(photo, Path.Combine(_world.Private, "secret.jpg"));
            File.CreateSymbolicLink(photo, Path.Combine(_world.Private, "secret.jpg"));
        }

        var status = await _world.Ended(await Status(job, 45));

        Assert.Equal("media-outside-link", status["error"]?["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task TheFilmAJobGetsIsTheOneThePersonSaidYesTo()
    {
        // an accent and an apostrophe are written in more than one way in JSON
        var path = _world.Film(change: p => p with { Name = "L'été «ñ» 👨‍👩‍👧", Films = p.Films.Select(f => f with { Tracks = f.Tracks with { Visual = f.Tracks.Visual.Take(3).ToList() } }).ToList() });
        var asked = await _world.Services.Films.OpenAsync(_world.Checked(path), CancellationToken.None);
        var job = new JobFolder(Directory.CreateDirectory(Path.Combine(_world.Root, "job-1")).FullName);

        job.Keep(asked);

        Assert.Equal(asked.Fingerprint, job.Film(asked.Handle)!.Fingerprint);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("output")]
    [InlineData("previews")]
    [InlineData("places")]
    public async Task AJobMadeWithMoreThanIsAllowedNowIsNotTold(string less)
    {
        var other = Directory.CreateDirectory(Path.Combine(_world.Root, "other")).FullName;
        var now = _world.Settings;
        _world.Settings = less switch
        {
            "folder" => now with { Allowed = new[] { _world.In, _world.Private } },
            "output" => now with { Output = other },
            "previews" => now with { Previews = true },
            _ => now with { PlaceNames = true },
        };
        var more = _world.Settings;
        string job;
        string picture;
        using (StateFiles.TryLock(Jobs.HeavyLock))
        {
            job = Id(await _world.Run("film_create", Description("summer", wait: 0)));
            picture = Path.Combine(Jobs.Find(job).Path, "picture.png");
            File.WriteAllText(picture, "x");
            _world.Restart();
            _world.Settings = now;

            Assert.Empty((await _world.Run("job_status", new { }))["jobs"]!.AsArray());
            Assert.Equal("unknown-job", (await _world.Refused("job_status", new { job_id = job })).Code);
            Assert.Equal("unknown-job", (await _world.Refused("job_cancel", new { job_id = job })).Code);
            Assert.Equal("unknown-job", (await _world.Refused("burn.cancel", new { job_id = job })).Code);
            Assert.False(_world.Gate.CanBeShown(picture));

            _world.Restart();
            // what is switched on besides takes nothing away, and neither does a folder above the one there was
            _world.Settings = more with { Allowed = new[] { _world.Root }, Previews = true, PlaceNames = true };
            Assert.Equal("queued", (await Status(job))["status"]!.GetValue<string>());
            Assert.True(_world.Gate.CanBeShown(picture));
            Assert.Equal("cancelled", (await _world.Run("job_cancel", new { job_id = job }))["status"]!.GetValue<string>());
        }
    }

    [Theory]
    [InlineData("job-1/../..")]
    [InlineData("../jobs")]
    [InlineData("job-nothing")]
    public async Task AnIdThatIsNotOfAJobIsNotLookedFor(string id)
    {
        Assert.Equal("unknown-job", (await _world.Refused("job_status", new { job_id = id })).Code);
    }

    [Fact]
    public async Task WhatIsWrongIsSaidBeforeAnyJobStarts()
    {
        var empty = Directory.CreateDirectory(Path.Combine(_world.In, "empty")).FullName;

        Assert.Equal("no-media", (await _world.Refused("film_create", new { title = "a", folders = new[] { empty }, @out = "a" })).Code);
        Assert.Equal("unknown-theme", (await _world.Refused("film_create", new { title = "a", folders = new[] { _world.In }, @out = "a", theme = "space" })).Code);
        Assert.Equal("out-of-range", (await _world.Refused("film_create", new { title = "a", folders = new[] { _world.In }, @out = "a", duration_seconds = 1 })).Code);
        // more than the type of the limits holds, and one that would be rounded into them
        Assert.Equal("out-of-range", (await _world.Refused("film_create", new { title = "a", folders = new[] { _world.In }, @out = "a", duration_seconds = 1e308 })).Code);
        Assert.Equal("out-of-range", (await _world.Refused("film_create", new { title = "a", folders = new[] { _world.In }, @out = "a", duration_seconds = 4.6 })).Code);
        // without a title Muninn names the film after its place
        foreach (var title in new[] { string.Empty, " ", "\n" })
        {
            Assert.Equal("empty-value", (await _world.Refused("film_create", new { title, folders = new[] { _world.In }, @out = "a" })).Code);
        }
        Assert.Empty(Jobs.All());
    }

    [Fact]
    public void TheRendererNeedsAScreen()
    {
        static Func<string, string?> With(string? display, string? wayland = null)
        {
            return name => name == "DISPLAY" ? display : name == "WAYLAND_DISPLAY" ? wayland : null;
        }

        Assert.False(Preflight.HasDisplay(With(null), _ => true));
        Assert.False(Preflight.HasDisplay(With(":7"), n => n != 7));
        Assert.True(Preflight.HasDisplay(With(":7.0"), n => n == 7));
        Assert.True(Preflight.HasDisplay(With("other:7"), _ => false));
        Assert.True(Preflight.HasDisplay(With(null, "wayland-0"), _ => false));
    }

    [UnixFact(Needs.Pipe)]
    public async Task AFolderWithSomethingThatNeverEndsIsListedAllTheSame()
    {
        foreach (var name in new[] { "endless.mp3", "endless.jpg", "photo1.jpg.json" })
        {
            using var made = Process.Start("mkfifo", new[] { Path.Combine(_world.In, name) })!;
            made.WaitForExit();
        }

        var listed = await _world.Run("media_list", new { folders = new[] { _world.In } }).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(3, listed["folders"]![0]!["photos"]!.GetValue<int>());
        Assert.Equal("Song 1", Assert.Single(listed["songs"]!.AsArray())!["title"]!.GetValue<string>());
        Assert.Equal(3, listed["unusable_names"]!.GetValue<int>());
    }

    private object Description(string name, int wait = 45)
    {
        return new { title = "Summer", folders = new[] { _world.In }, music = new[] { Path.Combine(_world.In, "song1.mp3") }, @out = name, resolution = "720p", use_ai = "off", wait_seconds = wait };
    }

    private Task<JsonNode> Status(string job, int wait = 0)
    {
        return _world.Run("job_status", new { job_id = job, wait_seconds = wait });
    }

    private static string Id(JsonNode reply)
    {
        return reply["job_id"]!.GetValue<string>();
    }

    private static bool CanLock(JobFolder job)
    {
        using var free = StateFiles.TryLock(job.AliveLock);
        return free is not null;
    }

    private bool IsRunning(string id)
    {
        try
        {
            using var process = Process.GetProcessById(Jobs.Find(id).Process!.Value.Pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static async Task Until(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TestRun.Patience && !done())
        {
            await Task.Delay(100);
        }

        Assert.True(done());
    }
}
