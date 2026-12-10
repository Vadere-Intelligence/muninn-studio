using System.Diagnostics;
using Muninn.Analysis.Music;
using Muninn.Core.Beats;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>The structure of a song is worked out once (ffmpeg decodes a synthetic file) and read back from the cache.</summary>
public class SongStructureCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-structure-cache-" + Guid.NewGuid().ToString("N"));

    public SongStructureCacheTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private string Tone(string name, int seconds)
    {
        var path = Path.Combine(_dir, name);
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"sine=frequency=330:duration={seconds}", path })
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return path;
    }

    [Fact]
    public void ASongIsListenedToOnceAndTheSectionsComeBackFromTheCache()
    {
        var file = Tone("tone.wav", 30);
        var cache = Path.Combine(_dir, "cache");
        var beats = BeatAnalysis.Grid(file, 30, 120, 0);

        var first = CachedSongStructure.Get(file, beats, cache, null);
        Assert.NotNull(first);
        Assert.Equal(30, first!.Duration, 0);
        Assert.Single(Directory.GetFiles(Path.Combine(cache, "structure"), "*.structure.json"));

        var second = CachedSongStructure.Get(file, beats, cache, null);
        Assert.Equal(first.Sections, second!.Sections);

        // another beat grid is another set of bars: it gets its own entry
        CachedSongStructure.Get(file, BeatAnalysis.Grid(file, 30, 100, 0), cache, null);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(cache, "structure"), "*.structure.json").Length);
    }

    [Fact]
    public void AnUnreadableFileGivesNoStructureInsteadOfAnError()
    {
        var file = Path.Combine(_dir, "broken.wav");
        File.WriteAllText(file, "not audio");

        Assert.Null(CachedSongStructure.Get(file, BeatAnalysis.Grid(file, 30, 120, 0), Path.Combine(_dir, "cache"), null));
    }
}
