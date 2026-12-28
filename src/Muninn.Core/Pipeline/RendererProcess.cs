using Muninn.Core.Localization;
using Muninn.Core.Processing;

namespace Muninn.Core.Pipeline;

/// <summary>The renderer was stopped because it had not finished a frame for too long: an effect of the film is too heavy for this computer, or never ends.</summary>
public sealed class RendererStalledException(TimeSpan most) : Exception(Loc.T("core.render.stalled", ("time", most.TotalMinutes >= 2 ? $"{most.TotalMinutes:0} min" : $"{most.TotalSeconds:0} s")));

/// <summary>Runs the renderer, a process of its own, and stops it with everything it started when it is cancelled or no longer gets on.</summary>
public static class RendererProcess
{
    /// <summary>
    /// The longest that some frames for a picture may go without the next one. The first has to wait for the shaders, and one from the end of a long video for all that
    /// goes before it: minutes, where the processor does the work of a graphics card.
    /// </summary>
    internal static readonly TimeSpan MostForAPicture = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The same in a whole film, which may be a night of work: no computer that gets on takes this long for one frame. However long the film is, nothing adds up.
    /// </summary>
    internal static readonly TimeSpan MostInAFilm = TimeSpan.FromMinutes(30);

    /// <summary>The renderer has drawn all there is, and waits for the encoder to close the file. That may take long in a slow disk, and no effect can hold it.</summary>
    internal const string Drawn = "FRAMES_DRAWN";

    /// <summary>How often the time is looked at. A computer that was asleep, or a process that was stopped, counts as one look.</summary>
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MostToCompile = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long the renderer may go without finishing a frame. The app has no limit: there is a person before it, who sees how far it is and can cancel.
    /// </summary>
    private static bool _unattended;

    /// <summary>For the whole life of the process: nobody is watching what is drawn, so the renderer is stopped when it does not get on.</summary>
    public static void Unattended()
    {
        _unattended = true;
    }

    /// <param name="film">A whole film, and not some of its frames.</param>
    /// <param name="line">Each line that the renderer writes.</param>
    internal static async Task RunAsync(RendererLocator.Renderer renderer, IEnumerable<string> args, bool film, Action<string> line, CancellationToken ct)
    {
        await RunAsync(renderer, args, _unattended ? film ? MostInAFilm : MostForAPicture : null, line, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// What the compiler of the graphics card says is wrong with a transition or an effect, put where the renderer puts it when it draws; null when it is fine.
    /// </summary>
    /// <param name="shader">Its code has already been through <see cref="Directing.UserShaders.Check"/>.</param>
    public static async Task<string?> CompileAsync(Directing.UserShader shader, string workDir, CancellationToken ct)
    {
        const string said = "SHADER_PROBLEM ";
        Directory.CreateDirectory(workDir);
        var file = Path.Combine(workDir, $"shader-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(file, Model.ProjectJson.Serialize(shader), ct).ConfigureAwait(false);
        try
        {
            string? answer = null;
            var renderer = RendererLocator.Find();
            await RunAsync(renderer, renderer.BaseArgs.Concat(new[] { "--check-shader", file }), MostToCompile, line => answer = line.StartsWith(said, StringComparison.Ordinal) ? line[said.Length..] : answer, ct).ConfigureAwait(false);
            return System.Text.Json.JsonSerializer.Deserialize<string?>(answer ?? throw new InvalidOperationException("The renderer did not say whether the shader compiles."));
        }
        finally
        {
            File.Delete(file);
        }
    }

    internal static async Task RunAsync(RendererLocator.Renderer renderer, IEnumerable<string> args, TimeSpan? most, Action<string> line, CancellationToken ct)
    {
        string? reason = null;
        var quiet = 0L;
        var drawn = false;
        void Handle(string text)
        {
            if (text.StartsWith("ERROR ", StringComparison.Ordinal) || text.StartsWith("renderer process gone", StringComparison.Ordinal))
            {
                reason ??= text;
            }

            // only a frame counts: the rest of what it says, and what the browser under it does, is no sign that it gets on
            if (text.StartsWith("frame ", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref quiet, 0);
            }
            else if (text.StartsWith(Drawn, StringComparison.Ordinal))
            {
                Volatile.Write(ref drawn, true);
            }

            line(text);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = ProcessRunner.RunAsync(renderer.Executable, args, Handle, Handle, renderer.Environment, cancellationToken: stop.Token);
        var stalled = false;
        if (most is { } limit)
        {
            var look = limit < Look * 4 ? limit / 4 : Look;
            while (await Task.WhenAny(running, Task.Delay(look, CancellationToken.None)).ConfigureAwait(false) != running && !Volatile.Read(ref drawn))
            {
                if (Interlocked.Add(ref quiet, look.Ticks) >= limit.Ticks)
                {
                    stalled = true;
                    await stop.CancelAsync().ConfigureAwait(false);
                    break;
                }
            }
        }

        try
        {
            var result = await running.ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException($"The renderer exited with code {result.ExitCode}{(reason is null ? string.Empty : $": {reason}")}.");
            }
        }
        catch (OperationCanceledException) when (stalled && !ct.IsCancellationRequested)
        {
            throw new RendererStalledException(most!.Value);
        }
    }
}
