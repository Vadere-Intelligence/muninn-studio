using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>An action that fails after its work: the film is as it was, or the error says what is there. The agent never repeats what is done.</summary>
[Collection(AgentCollection.Name)]
public sealed class LateFailureTests : IDisposable
{
    private readonly AgentWorld _world;

    public LateFailureTests(RulesBundle bundle)
    {
        _world = new AgentWorld(bundle, actions: AgentRegistry.Default().All.Concat(new[]
        {
            Edit("test.throws", _ => throw new InvalidOperationException("the answer has a mistake")),
            Edit("test.refused", film => new AgentReply(new { lat = 43.5, film = film.Handle })),
            AgentAction.Create<FilmEditArgs>("test.twice", "Two edits.", AgentEffect.Edits, async (c, a, ct) =>
            {
                var first = await Reorder(c, a, a.Revision, ct);
                var again = await c.Films.OpenAsync(a.Film, ct);
                Assert.Equal(first.Revision, again.Revision);
                var second = await Reorder(c, a, first.Revision, ct);
                return new AgentReply(new { second.Revision });
            }),
            AgentAction.Create<SaveArgs>("test.file", "A file and a mistake.", AgentEffect.MakesFiles, async (c, a, ct) =>
            {
                await c.Films.SaveAsAsync(a.Film, a.Copy, ct);
                if (a.Remove)
                {
                    File.Delete(a.Copy);
                }

                throw new InvalidOperationException("the answer has a mistake");
            }),
        }));
        _world.Media();
    }

    public sealed record SaveArgs
    {
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [AgentPath(PathRole.NewFile, ".muninn")]
        public required CheckedPath Copy { get; init; }

        public bool Remove { get; init; }
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    private static AgentAction Edit(string name, Func<OpenFilm, AgentReply> answer)
    {
        return AgentAction.Create<FilmEditArgs>(name, "An edit and a mistake.", AgentEffect.Edits, async (c, a, ct) => answer(await Reorder(c, a, a.Revision, ct)));
    }

    private static async Task<OpenFilm> Reorder(AgentContext context, FilmEditArgs args, long revision, CancellationToken ct)
    {
        var (_, film, changed) = await context.Films.EditAsync(args.Film, revision, null, "music.reorder", JsonSerializer.SerializeToElement(new { order = new[] { 2, 1 } }), ct);
        Assert.True(changed);
        return film;
    }

    private async Task<JsonNode> View(string film)
    {
        return (await _world.Run("film_view", new { film }))["film"]!;
    }

    [Theory]
    [InlineData("test.throws")]
    [InlineData("test.refused")]
    public async Task AnEditWhoseAnswerFailsHasNotHappened(string action)
    {
        var film = _world.Film();
        var before = await View(film);
        var steps = Directory.GetFiles(Path.Combine(_world.Settings.StateDir, "films"), "*", SearchOption.AllDirectories).Order().ToList();

        await _world.Refused(action, new { film, revision = 1 });

        Assert.Equal(before.ToJsonString(), (await View(film)).ToJsonString());
        Assert.Equal(steps, Directory.GetFiles(Path.Combine(_world.Settings.StateDir, "films"), "*", SearchOption.AllDirectories).Order());
        // and it can be done after all, for the same revision
        var edited = await _world.Run("music.reorder", new { film, revision = 1, order = new[] { 2, 1 } });
        Assert.Equal(2, edited["film"]!["revision"]!.GetValue<long>());
        Assert.Equal(1, edited["film"]!["undo_steps"]!.GetValue<int>());
    }

    [Fact]
    public async Task AnActionWithTwoEditsSeesTheFirstAndKeepsBoth()
    {
        var film = _world.Film();

        await _world.Run("test.twice", new { film, revision = 1 });

        _world.Restart();
        Assert.Equal(3, (await View(film))["revision"]!.GetValue<long>());
        Assert.Equal(2, (await View(film))["undo_steps"]!.GetValue<int>());
    }

    [Fact]
    public async Task AFileThatIsWrittenIsToldInTheError()
    {
        var film = _world.Film();

        var error = await _world.Refused("test.file", new { film, copy = "copy.muninn" });

        var copy = Path.Combine(_world.Out, "copy.muninn");
        Assert.True(File.Exists(copy));
        Assert.Equal("already-done", error.Code);
        Assert.Contains(copy, error.Message);
        // as the agent gets it
        Assert.Contains(copy, JsonSerializer.SerializeToNode(_world.Services.Runner.Answer(error).Data)!["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task AFileThatIsTakenAwayAgainIsNotToldAsDone()
    {
        var error = await _world.Refused("test.file", new { film = _world.Film(), copy = "copy.muninn", remove = true });

        Assert.NotEqual("already-done", error.Code);
    }

    [Theory]
    [InlineData("devices.apply", AgentEffect.ChangesOutside)]
    [InlineData("devices.reset", AgentEffect.ChangesOutside)]
    [InlineData("import.start", AgentEffect.ChangesOutside)]
    [InlineData("scan.start", AgentEffect.ChangesOutside)]
    [InlineData("library.scan", AgentEffect.ChangesOutside)]
    [InlineData("library.joinPeople", AgentEffect.Deletes)]
    [InlineData("library.rate", AgentEffect.Reversible)]
    [InlineData("burn.start", AgentEffect.Burns)]
    public void WhatChangesTheLibraryOrADiscIsDoneWhenItEnds(string method, AgentEffect effect)
    {
        // an error of the answer after this is told as already-done
        using var running = RunningAction.Enter("test", effect);
        var needs = EngineMethods.Check(method, JsonSerializer.SerializeToElement(new { }), _world.Gate);
        Assert.False(running.HasDone);

        EngineMethods.Done(needs, _world.Gate);

        Assert.True(running.HasDone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AJobThatIsStoppedAfterItsFileIsThereSaysSo(bool cancelled)
    {
        var file = _world.File(_world.Out, "film.iso");
        var late = AgentException.AlreadyDone(new[] { file }, new OperationCanceledException());

        var state = JobProcess.Failed(new JobState(JobStatus.Running), late, cancelled, stopped: true);

        Assert.Equal(JobStatus.Failed, state.Status);
        Assert.Equal("already-done", state.Error!.Code);
        Assert.Contains(file, state.Error.Message);
        Assert.Equal(cancelled ? JobStatus.Cancelled : JobStatus.Failed, JobProcess.Failed(new JobState(JobStatus.Running), new OperationCanceledException(), cancelled, stopped: true).Status);
    }

    [Fact]
    public async Task AnEditThatLeavesTheFilmAsItWasIsNoStep()
    {
        // two times the same song: the rule writes them in the other order, and the film is the same
        var film = _world.Film(change: p => p with
        {
            Films = p.Films.Select(f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t with { Songs = new List<Song> { t.Songs[0], t.Songs[0] } }).ToList() } }).ToList(),
        });

        var edited = await _world.Run("music.reorder", new { film, revision = 1, order = new[] { 2, 1 } });

        Assert.False(edited["changed"]!.GetValue<bool>());
        Assert.Equal(1, edited["film"]!["revision"]!.GetValue<long>());
        Assert.Equal(0, edited["film"]!["undo_steps"]!.GetValue<int>());
    }
}
