using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>The cache is bounded and what crashed jobs left is swept (review 02 I-12 and M-11, review 03 #20).</summary>
public sealed class CacheJanitorTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "muninn-janitor-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime LongAgo = DateTime.UtcNow - TimeSpan.FromDays(3);

    public CacheJanitorTests()
    {
        Directory.CreateDirectory(_cache);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_cache);
    }

    private string File(string relative, int bytes = 10, DateTime? when = null)
    {
        var path = Path.Combine(_cache, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        System.IO.File.SetLastWriteTimeUtc(path, when ?? DateTime.UtcNow);
        System.IO.File.SetLastAccessTimeUtc(path, when ?? DateTime.UtcNow);
        return path;
    }

    private string Folder(string relative, DateTime when)
    {
        var path = Path.Combine(_cache, relative);
        Directory.SetLastWriteTimeUtc(path, when);
        return path;
    }

    [Fact]
    public void LeftoversOfDeadJobsGoAndRunningOnesStay()
    {
        File("work/dead/film.video.mp4", when: LongAgo);
        var dead = Folder("work/dead", LongAgo);
        // A long encode writes one growing file: the folder's own time is old, the file's is not.
        File("render-work/running/film.video.mp4");
        var running = Folder("render-work/running", LongAgo);
        File("frames-1a2b3c4d/f.png", when: LongAgo);
        var frames = Folder("frames-1a2b3c4d", LongAgo);
        var extra = File("extra-1a2b3c4d.mp4", when: LongAgo);
        var oldPart = File("videos/abc.mp4.123.0f0f.part.mp4", when: LongAgo);
        var newPart = File("photos/abc.png.123.0f0f.part.png");
        var deepPart = File("analysis/photos-sr/x.png.part", when: LongAgo);
        var keep = File("videos/abc.mp4", when: LongAgo);

        CacheJanitor.SweepStale(_cache, TimeSpan.FromHours(12));

        Assert.False(Directory.Exists(dead));
        Assert.True(Directory.Exists(running));
        Assert.False(Directory.Exists(frames));
        Assert.False(System.IO.File.Exists(extra));
        Assert.False(System.IO.File.Exists(oldPart));
        Assert.False(System.IO.File.Exists(deepPart));
        Assert.True(System.IO.File.Exists(newPart));
        Assert.True(System.IO.File.Exists(keep));
    }

    [Fact]
    public void WhatIsUsedWhileTheCacheIsBeingCleanedStays()
    {
        var used = File("photos/a.png", 400, LongAgo - TimeSpan.FromDays(2));
        var inStream = File("disc-streams/film1-abc/film1.264", 400, LongAgo - TimeSpan.FromDays(1));
        var unused = File("videos/b.mp4", 400, LongAgo);

        // a film is opened between the listing and the removal
        CacheJanitor.PruneDerived(_cache, 500, TimeSpan.FromHours(24), () =>
        {
            CacheFile.Touch(used);
            CacheFile.Touch(inStream);
        });

        Assert.True(System.IO.File.Exists(used));
        Assert.True(System.IO.File.Exists(inStream));
        Assert.False(System.IO.File.Exists(unused));
    }

    [Fact]
    public void TheDerivedFoldersAreBoundedOldestFirstAndNothingElseIsTouched()
    {
        var oldest = File("videos/a.mp4", 400, LongAgo - TimeSpan.FromDays(2));
        var older = File("photos/b.png", 400, LongAgo - TimeSpan.FromDays(1));
        var old = File("thumbs/c.jpg", 400, LongAgo);
        var recent = File("videos/d.mp4", 400);
        File("disc-streams/film1-abc/film1.264", 400, LongAgo - TimeSpan.FromDays(5));
        var stream = Path.Combine(_cache, "disc-streams", "film1-abc");
        var analysis = File("analysis/x.photo.json", 5000, LongAgo - TimeSpan.FromDays(9));
        var erased = File("video-erase/y.mp4", 5000, LongAgo - TimeSpan.FromDays(9));

        // 2,000 bytes of derived media, bound 1,200: down to 900 at most, the oldest first (the disc stream, then two files).
        CacheJanitor.PruneDerived(_cache, 1200, TimeSpan.FromHours(24));

        Assert.False(Directory.Exists(stream));
        Assert.False(System.IO.File.Exists(oldest));
        Assert.False(System.IO.File.Exists(older));
        Assert.True(System.IO.File.Exists(old));
        Assert.True(System.IO.File.Exists(recent));
        Assert.True(System.IO.File.Exists(analysis));
        Assert.True(System.IO.File.Exists(erased));
    }

    [Fact]
    public void EntriesUsedTodayStayEvenWhenTheCacheIsOverItsBound()
    {
        var today = File("videos/today.mp4", 5000, DateTime.UtcNow - TimeSpan.FromHours(2));
        CacheJanitor.PruneDerived(_cache, 100, TimeSpan.FromHours(24));
        Assert.True(System.IO.File.Exists(today));
    }

    [Fact]
    public void TheBoundFollowsTheRoomOfTheDisk()
    {
        const long gb = 1024L * 1024 * 1024;

        // plenty of room, or a system that cannot tell: the usual bound
        Assert.Equal(CacheJanitor.DefaultMaxBytes, CacheJanitor.Bound(10 * gb, 500 * gb));
        Assert.Equal(CacheJanitor.DefaultMaxBytes, CacheJanitor.Bound(10 * gb, null));

        // a disk that is nearly full: a third of what would be free without the cache, and never too little to work with
        Assert.Equal(20 * gb, CacheJanitor.Bound(35 * gb, 25 * gb));
        Assert.Equal(CacheJanitor.MinBytes, CacheJanitor.Bound(1 * gb, 2 * gb));
    }

    [Fact]
    public void ACacheUnderItsBoundIsLeftAlone()
    {
        var a = File("videos/a.mp4", 100, LongAgo);
        CacheJanitor.PruneDerived(_cache, 1000, TimeSpan.FromHours(24));
        Assert.True(System.IO.File.Exists(a));
    }

    [Fact]
    public async Task ACacheHitMarksTheEntryAsUsed()
    {
        var source = Path.Combine(_cache, "src.png");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=gray:s=320x240", "-frames:v", "1", source });
        var first = await PhotoNormalizer.NormalizeAsync(source, 160, _cache);
        System.IO.File.SetLastWriteTimeUtc(first.Path, LongAgo);
        System.IO.File.SetLastAccessTimeUtc(first.Path, LongAgo);
        var second = await PhotoNormalizer.NormalizeAsync(source, 160, _cache);
        Assert.Equal(first.Path, second.Path);
        Assert.True(System.IO.File.GetLastAccessTimeUtc(second.Path) > DateTime.UtcNow - TimeSpan.FromMinutes(5));
        // The write time is part of the keys of what is made from the photo (styles, restoration...): it must not move.
        Assert.Equal(LongAgo, System.IO.File.GetLastWriteTimeUtc(second.Path));

        var video = Path.Combine(_cache, "src.mp4");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=gray:s=160x90:r=25:d=1", "-c:v", "libx264", "-pix_fmt", "yuv420p", video });
        var clip = new Clip { Id = "c1", Kind = ClipKind.Video, Source = video, SourceWidth = 160, SourceHeight = 90, Duration = 0.4 };
        var output = new OutputSettings { Width = 160, Height = 90, Fps = new Fps(25, 1) };
        var asset = await VideoNormalizer.NormalizeAsync(clip, output, 10, _cache);
        System.IO.File.SetLastWriteTimeUtc(asset.Path, LongAgo);
        System.IO.File.SetLastAccessTimeUtc(asset.Path, LongAgo);
        await VideoNormalizer.NormalizeAsync(clip, output, 10, _cache);
        Assert.True(System.IO.File.GetLastAccessTimeUtc(asset.Path) > DateTime.UtcNow - TimeSpan.FromMinutes(5));
        Assert.Equal(LongAgo, System.IO.File.GetLastWriteTimeUtc(asset.Path));
    }
}
