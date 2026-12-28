using System.Diagnostics;
using Muninn.Core.Directing;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Tests;

/// <summary>The renderer is a process of its own that may never end: an effect of a film can be too heavy, or written to go on for ever.</summary>
[Collection(Mcp.AgentCollection.Name)]
public sealed class RendererProcessTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "muninn-renderer-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    [UnixFact(Needs.Script)]
    public async Task ARendererThatNoLongerFinishesAFrameIsStoppedWithWhatItStarted()
    {
        var child = Path.Combine(_folder, "child");
        using var fake = new FakeRenderer(_folder, $"sleep 60 & echo $! > '{child}'\necho 'frame 1 -> a.png'\nwhile true; do echo 'ERROR of the browser under it'; sleep 0.1; done");
        var stopped = await Assert.ThrowsAsync<RendererStalledException>(() => Run(TimeSpan.FromSeconds(1)));
        Assert.Contains("1", stopped.Message);
        Assert.Equal(ErrorCatalog.ProcessingFailed, Assert.IsType<ErrorData>(ErrorCatalog.Translate(stopped).Data).Code);
        var id = int.Parse(await File.ReadAllTextAsync(child));
        for (var i = 0; i < 50 && Runs(id); i++)
        {
            await Task.Delay(100);
        }

        Assert.False(Runs(id));
    }

    [UnixFact(Needs.Script)]
    public async Task ARendererThatGetsOnHasAllTheTimeItNeeds()
    {
        using var fake = new FakeRenderer(_folder, "for i in 1 2 3 4 5 6 7 8; do echo \"frame $i -> a.png\"; sleep 0.3; done");
        await Run(TimeSpan.FromSeconds(1.5));
    }

    [UnixFact(Needs.Script)]
    public async Task AFilmThatIsDrawnHasAllTheTimeItNeedsToBeWritten()
    {
        using var fake = new FakeRenderer(_folder, "echo 'frame 1/1  2.0 fps'; echo FRAMES_DRAWN; sleep 3");
        await Run(TimeSpan.FromSeconds(1));
        Assert.Contains($"log('{RendererProcess.Drawn}');", await File.ReadAllTextAsync(Path.Combine(RendererLocator.FindRepoRoot(), "renderer", "src", "host", "page.ts")));
    }

    [Fact]
    public void TheLimitIsForOneFrameAndFarFromWhatAnyOneTakes()
    {
        Assert.True(RendererProcess.MostForAPicture >= TimeSpan.FromMinutes(10));
        Assert.True(RendererProcess.MostInAFilm >= TimeSpan.FromMinutes(30));
    }

    [UnixFact(Needs.Script)]
    public async Task WhoCancelsIsToldSo()
    {
        using var fake = new FakeRenderer(_folder, "sleep 60");
        using var cancel = new CancellationTokenSource(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(TimeSpan.FromSeconds(30), cancel.Token));
    }

    [UnixFact(Needs.Script)]
    public async Task TheCompilerSaysWhatIsWrongAndNothingIsLeftBehind()
    {
        using var fake = FakeRenderer.Compiler(_folder);
        var work = Path.Combine(_folder, "work");
        Assert.Null(await RendererProcess.CompileAsync(new UserShader("user:a", "effect", "a", "vec4 effect(vec2 uv) { return getColor(uv); }"), work, default));
        Assert.Contains("undeclared identifier", await RendererProcess.CompileAsync(new UserShader("user:a", "effect", "a", "vec4 effect(vec2 uv) { return missing_name; }"), work, default));
        Assert.Empty(Directory.GetFiles(work));
    }

    [UnixFact(Needs.Script)]
    public async Task ARendererThatSaysNothingIsNoYes()
    {
        using var fake = new FakeRenderer(_folder, "exit 0");
        await Assert.ThrowsAsync<InvalidOperationException>(() => RendererProcess.CompileAsync(new UserShader("user:a", "effect", "a", "x"), _folder, default));
    }

    private static Task Run(TimeSpan most, CancellationToken ct = default)
    {
        return RendererProcess.RunAsync(RendererLocator.Find(), Array.Empty<string>(), most, _ => { }, ct);
    }

    private static bool Runs(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
