using System.Diagnostics;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Cache writers never share a temporary file and identical jobs run once (BE-03).</summary>
public class CacheConcurrencyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-cacheconc-" + Guid.NewGuid().ToString("N"));

    public CacheConcurrencyTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static bool HasFfmpeg()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("ffmpeg", "-version") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false });
            p?.WaitForExit();
            return p is not null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public async Task The_same_photo_normalised_eight_times_at_once_is_written_once_and_leaves_no_temporary_file()
    {
        // A TIFF goes through ffmpeg (Skia does not read it): the slow path, where two writers used to race for the same entry.
        var photo = Path.Combine(_dir, "same.tif");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=640x480", "-frames:v", "1", photo });
        var cache = Path.Combine(_dir, "cache");
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => PhotoNormalizer.NormalizeAsync(photo, 320, cache))));
        Assert.Single(results.Select(r => r.Path).Distinct());
        Assert.Single(Directory.GetFiles(Path.Combine(cache, "photos")));
        Assert.Empty(Directory.GetFiles(cache, "*.part*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Commit_waits_for_whoever_is_looking_at_the_file_just_written()
    {
        // only Windows refuses to move an open file; elsewhere this passes at once
        var output = Path.Combine(_dir, "looked-at.png");
        var partial = CacheFile.TempPath(output);
        File.WriteAllText(partial, "mine");
        var antivirus = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read);
        // a thread of its own: the ones of the pool are busy with the other tests (Commit itself sleeps on one), and the file was let go seconds later
        var left = false;
        var leaves = new Thread(() =>
        {
            Thread.Sleep(300);
            Volatile.Write(ref left, true);
            antivirus.Dispose();
        });
        leaves.Start();
        CacheFile.Commit(partial, output);
        Assert.True(Volatile.Read(ref left) || !OperatingSystem.IsWindows(), "the file was moved while something was looking at it: nothing was waited for");
        leaves.Join();
        Assert.Equal("mine", File.ReadAllText(output));
        Assert.False(File.Exists(partial));
    }

    [Fact]
    public void Commit_keeps_the_entry_that_is_already_there_when_the_move_fails()
    {
        var output = Path.Combine(_dir, "entry.png");
        File.WriteAllText(output, "first");
        var partial = CacheFile.TempPath(output);
        File.WriteAllText(partial, "second");
        CacheFile.Commit(partial, output);
        Assert.False(File.Exists(partial));
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void TempPath_is_unique_per_call_and_keeps_the_extension()
    {
        var a = CacheFile.TempPath("/c/x.mp4");
        var b = CacheFile.TempPath("/c/x.mp4");
        Assert.NotEqual(a, b);
        Assert.EndsWith(".part.mp4", a);
        Assert.Contains($".{Environment.ProcessId}.", a);
    }

    [Fact]
    public async Task SingleFlight_runs_identical_jobs_once()
    {
        var runs = 0;
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CacheFile.SingleFlightAsync("k", async ct =>
        {
            Interlocked.Increment(ref runs);
            await Task.Delay(200, ct);
            return 7;
        }, CancellationToken.None)));
        Assert.All(results, r => Assert.Equal(7, r));
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task SingleFlight_waiter_survives_the_owner_being_cancelled()
    {
        using var cts = new CancellationTokenSource();
        var owner = CacheFile.SingleFlightAsync("k2", async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 1;
        }, cts.Token);
        var waiter = CacheFile.SingleFlightAsync("k2", _ => Task.FromResult(2), CancellationToken.None);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);
        Assert.Equal(2, await waiter);
    }

    [Fact]
    public async Task Concurrent_normalizations_of_the_same_clip_produce_one_valid_file()
    {
        if (!HasFfmpeg())
        {
            return;
        }

        var video = Path.Combine(_dir, "src.mp4");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", video });
        var clip = new Clip { Id = "v", Kind = ClipKind.Video, Source = video, SourceWidth = 320, SourceHeight = 180, Duration = 2, HasAudio = false };
        var settings = new OutputSettings { Width = 160, Height = 90, Fps = new Fps(25) };
        var cache = Path.Combine(_dir, "cache");

        var assets = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => VideoNormalizer.NormalizeAsync(clip, settings, 25, cache)));
        Assert.Single(assets.Select(a => a.Path).Distinct());
        Assert.Equal(160, assets[0].Width);
        Assert.Single(Directory.GetFiles(Path.Combine(cache, "videos")));

        var proxies = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PreviewBuilder.VideoProxyAsync(clip, settings, 25, cache, CancellationToken.None)));
        Assert.Single(proxies.Select(a => a.Path).Distinct());
        Assert.Single(Directory.GetFiles(Path.Combine(cache, "video-proxies"), "*.mp4"));
        Assert.DoesNotContain(Directory.GetFiles(cache, "*", SearchOption.AllDirectories), f => f.Contains(".part"));
    }

    [Fact]
    public async Task TwoMissingClipsOnAFirstPreviewMakeTheirPlaceholdersSideBySide()
    {
        var cache = Path.Combine(_dir, "placeholders-cache");
        var photos = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => MediaGuard.PlaceholderPhotoAsync(cache, CancellationToken.None))));
        Assert.All(photos, p => Assert.True(File.Exists(p)));
        if (HasFfmpeg())
        {
            var videos = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => MediaGuard.PlaceholderVideoAsync(photos[0], cache, CancellationToken.None))));
            Assert.All(videos, v => Assert.True(File.Exists(v)));
        }

        Assert.Empty(Directory.GetFiles(Path.Combine(cache, "placeholders"), "*.part*"));
    }

    [Fact]
    public void A_preview_cache_is_pruned_oldest_first_and_keeps_files_being_written()
    {
        var dir = Path.Combine(_dir, "preview");
        Directory.CreateDirectory(dir);
        var start = DateTime.UtcNow.AddHours(-1);
        for (var i = 0; i < 10; i++)
        {
            var file = Path.Combine(dir, $"p{i}.png");
            File.WriteAllBytes(file, new byte[1000]);
            File.SetLastWriteTimeUtc(file, start.AddMinutes(i));
            // "used" is the later of written and read (CacheFile.Touch marks a hit by its access time)
            File.SetLastAccessTimeUtc(file, start.AddMinutes(i));
        }

        var stills = Path.Combine(dir, "still-folder");
        Directory.CreateDirectory(stills);
        File.WriteAllBytes(Path.Combine(stills, "best.jpg"), new byte[1000]);
        File.SetLastWriteTimeUtc(Path.Combine(stills, "best.jpg"), start.AddMinutes(-5));
        File.SetLastAccessTimeUtc(Path.Combine(stills, "best.jpg"), start.AddMinutes(-5));
        File.WriteAllBytes(Path.Combine(dir, "p99.png.123.abc.part.png"), new byte[1000]);
        // eleven entries of 1 kB against a bound of 8: back under three quarters (6), the oldest first, the folder (oldest of all) included
        CacheFile.Prune(dir, 1_000_000, 8);
        Assert.False(Directory.Exists(stills));
        Assert.False(File.Exists(Path.Combine(dir, "p0.png")));
        Assert.True(File.Exists(Path.Combine(dir, "p9.png")));
        Assert.True(File.Exists(Path.Combine(dir, "p99.png.123.abc.part.png")));
        Assert.Equal(6, Directory.GetFileSystemEntries(dir).Count(e => !e.Contains(".part", StringComparison.Ordinal)));
        // within bounds: nothing goes
        CacheFile.Prune(dir, 1_000_000, 8);
        Assert.Equal(6, Directory.GetFileSystemEntries(dir).Count(e => !e.Contains(".part", StringComparison.Ordinal)));
    }
}
