using Muninn.Analysis.Erase.Video;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>The long-lived MiniMax-Remover process, played by a small shell script that answers one job per line.</summary>
public sealed class MiniMaxRunnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-minimax-" + Guid.NewGuid().ToString("N"));
    private readonly string? _root = Environment.GetEnvironmentVariable("MUNINN_VIDEOERASE_ROOT");

    public MiniMaxRunnerTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("MUNINN_VIDEOERASE_ROOT", _root);
        TestFiles.DeleteDirectory(_dir);
    }

    [Fact]
    public async Task ACancelledJobDoesNotLeaveItsAnswerForTheNextOne()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Path.Combine(_dir, "pack");
        var python = Path.Combine(root, "env", "bin", "python");
        Directory.CreateDirectory(Path.GetDirectoryName(python)!);
        Directory.CreateDirectory(Path.Combine(root, "minimax"));
        // the first job of each process takes a second, the others half a second; every job leaves one frame in its "out" folder and answers ok
        File.WriteAllText(python, """
            #!/bin/sh
            echo ready
            n=0
            while read line; do
              n=$((n+1))
              if [ $n -eq 1 ]; then sleep 1; else sleep 0.5; fi
              out=$(printf '%s' "$line" | sed -n 's/.*"out":"\([^"]*\)".*/\1/p')
              touch "$out/00000.png"
              echo '{"status":"ok"}'
            done
            """.Replace("\r\n", "\n"));
        File.SetUnixFileMode(python, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("MUNINN_VIDEOERASE_ROOT", root);

        var runner = new MiniMaxRunner();
        try
        {
            using var soon = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.FillAsync(_dir, _dir, Path.Combine(_dir, "first"), 1, 25, soon.Token));

            // the next job reads its own answer, so its frames are there
            var files = await runner.FillAsync(_dir, _dir, Path.Combine(_dir, "second"), 1, 25, CancellationToken.None);
            Assert.Single(files);
        }
        finally
        {
            await runner.ReleaseAsync();
        }
    }
}
