using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>An action that does more than it says it does is stopped, whoever forgot it.</summary>
[Collection(AgentCollection.Name)]
public sealed class TrueEffectTests : IDisposable
{
    private readonly AgentWorld _world;
    private string _target = string.Empty;
    private Func<AgentContext, CancellationToken, Task> _work = (_, _) => Task.CompletedTask;

    public TrueEffectTests(RulesBundle bundle)
    {
        var effects = Enum.GetValues<AgentEffect>().Where(e => !e.Asks()).Select(e => AgentAction.Create<NoArgs>("test." + e.ToString().ToLowerInvariant(), "x", e, async (context, _, ct) =>
        {
            await _work(context, ct);
            return new AgentReply(new { });
        }));
        var asks = Enum.GetValues<AgentEffect>().Where(e => e.Asks()).Select(e => AgentAction.Planned<NoArgs>("test." + e.ToString().ToLowerInvariant(), "x", e, longJob: false, (context, _, _) => Task.FromResult(new AgentPlan(
            async ct =>
            {
                await _work(context, ct);
                return new AgentReply(new { });
            },
            new[] { Question.Say("mcp.ask.overwrites") })), setting: e.NeedsSetting() ? AgentSetting.Previews : null));
        var early = AgentAction.Planned<NoArgs>("test.early", "x", AgentEffect.Overwrites, longJob: false, async (context, _, ct) =>
        {
            await _work(context, ct);
            return new AgentPlan(_ => Task.FromResult(new AgentReply(new { })), new[] { Question.Say("mcp.ask.overwrites") });
        });
        _world = new AgentWorld(bundle, actions: effects.Concat(asks).Append(early), change: s => s with { Previews = true });
    }

    public sealed record NoArgs;

    public void Dispose()
    {
        _world.Dispose();
    }

    [Theory]
    [InlineData("reads", false)]
    [InlineData("edits", false)]
    [InlineData("stopsjob", false)]
    [InlineData("makesfiles", true)]
    [InlineData("overwrites", true)]
    public async Task OnlyAnActionThatSaysItMakesFilesMakesOne(string effect, bool can)
    {
        _target = Path.Combine(_world.Out, "new.muninn");
        _work = Save;

        await Runs(effect, can);
        Assert.Equal(can, File.Exists(_target));
    }

    [Theory]
    [InlineData("reads", false)]
    [InlineData("makesfiles", false)]
    [InlineData("makesdisc", false)]
    [InlineData("overwrites", true)]
    public async Task OnlyAnActionThatSaysSoWritesOverAFile(string effect, bool can)
    {
        _target = _world.File(_world.Out, "there.muninn");
        _work = Save;

        await Runs(effect, can);
        Assert.Equal(!can, File.ReadAllText(_target) == "x");
    }

    [Theory]
    [InlineData("reads")]
    [InlineData("makesfiles")]
    [InlineData("overwrites")]
    [InlineData("changesoutside")]
    public async Task NobodyWritesWhereThePersonAllowedNothing(string effect)
    {
        _target = Path.Combine(_world.Private, "new.muninn");
        _work = Save;

        await Runs(effect, false);
        Assert.False(File.Exists(_target));
    }

    [UnixFact(Needs.Links)]
    public async Task ALinkOutOfTheOutputFolderDoesNotCarryAFileOut()
    {
        Directory.CreateSymbolicLink(Path.Combine(_world.Out, "way"), _world.Private);
        _target = Path.Combine(_world.Out, "way", "new.muninn");
        _work = Save;

        await Runs("makesfiles", false);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_world.Private));
    }

    [Theory]
    [InlineData("library.albumDelete", "reversible", false)]
    [InlineData("library.albumDelete", "changesoutside", false)]
    [InlineData("library.rate", "reads", false)]
    [InlineData("shaders.save", "makesfiles", false)]
    [InlineData("burn.start", "changesoutside", false)]
    [InlineData("disc.cancel", "reads", false)]
    [InlineData("disc.themes", "reads", true)]
    [InlineData("no.such", "reads", false)]
    public async Task EachMethodOfTheEngineAsksForTheEffectItHas(string method, string effect, bool can)
    {
        _work = (context, ct) => context.Engine.CallAsync(method, new { }, null, ct);

        await Runs(effect, can);
    }

    [Theory]
    [InlineData("extras.remove", "changesoutside", false)]
    [InlineData("extras.download", "makesfiles", false)]
    [InlineData("extras.sounds", "deletes", false)]
    [InlineData("power.request", "burns", false)]
    [InlineData("no.such", "reads", false)]
    [InlineData("photobook.pages", "reads", true)]
    public async Task SoDoesEachQuestionToTheCodeOfTheApp(string name, string effect, bool can)
    {
        // nothing of this could do harm if it were let through
        _work = (context, ct) => context.Rules.QueryAsync(name, new { action = "none", fakeFile = Path.Combine(_world.Private, "power"), dir = _world.Private, ids = Array.Empty<string>(), id = "none", format = "square-21" }, ct);

        await Runs(effect, can);
    }

    [Fact]
    public async Task NothingIsDoneBeforeThePersonSaysYes()
    {
        _target = Path.Combine(_world.Out, "new.muninn");
        _work = Save;

        await Runs("early", false);
        Assert.False(File.Exists(_target));
    }

    [Fact]
    public async Task TheDiskIsUsedForWhatTheActionSays()
    {
        var photo = _world.File(_world.In, "photo.jpg");
        var secret = _world.File(_world.Private, "secret.jpg");
        var made = Path.Combine(_world.Out, "folder", "copy.jpg");
        async Task Does(string effect, bool can, Action<AgentFiles> work)
        {
            _work = (context, _) =>
            {
                work(context.Files);
                return Task.CompletedTask;
            };
            await Runs(effect, can);
        }

        await Does("reads", false, f => f.Copy(photo, made));
        await Does("makesfiles", false, f => f.Copy(secret, made));
        await Does("makesfiles", true, f => f.Copy(photo, made));
        await Does("makesfiles", false, f => f.Copy(photo, made));
        await Does("overwrites", true, f => f.Copy(photo, made));
        // the folders of the person are not for new files, unless they are asked
        await Does("makesfiles", false, f => f.Copy(photo, Path.Combine(_world.In, "copy.jpg")));
        await Does("makesfiles", false, f => f.Link(photo, Path.Combine(_world.Out, "link.jpg")));
        await Does("overwrites", false, f => f.DeleteOwn(Path.Combine(_world.Out, "folder")));
        await Does("makesfiles", false, f => f.MoveToNew(made, Path.Combine(_world.Out, "moved.jpg")));
        await Does("reads", false, f => f.FfmpegAsync(new[] { "-i", secret }, Path.Combine(f.NewPictureFolder(), "a.jpg"), CancellationToken.None).GetAwaiter().GetResult());
        await Does("reads", true, f =>
        {
            // its own state is free
            var folder = f.NewPictureFolder();
            f.Copy(photo, Path.Combine(folder, "a.jpg"));
            f.Link(photo, Path.Combine(folder, "sub", "b.jpg"));
            Assert.Equal(new[] { Path.Combine(folder, "a.jpg") }, f.List(folder));
            Assert.True(f.Exists(Path.Combine(folder, "sub", "b.jpg")));
            Assert.False(f.Exists(secret));
            f.DeleteOwn(folder);
            Assert.False(Directory.Exists(folder));
        });
        Assert.Equal(1, new FileInfo(made).Length);
    }

    private Task Save(AgentContext context, CancellationToken ct)
    {
        return context.Engine.CallAsync("project.save", new { path = _target, project = new Project { Name = "a" } }, null, ct);
    }

    private async Task Runs(string effect, bool can)
    {
        Task<PersonAnswer> Yes(string question, CancellationToken ct) => Task.FromResult(PersonAnswer.Yes);
        var error = await Record.ExceptionAsync(() => _world.Run("test." + effect, new { }, ask: Yes));
        if (can)
        {
            Assert.Null(error);
        }
        else
        {
            // a mistake of whoever wrote the action, and not of the agent
            Assert.IsType<InvalidOperationException>(error);
        }
    }
}
