using System.Text.Json;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Xunit;

namespace Muninn.Disc.Tests;

[CollectionDefinition("DiskSpace", DisableParallelization = true)]
public sealed class DiskSpaceCollection
{
}

/// <summary>Disc rebuilds reuse the encoded films, the cache key sees every input, and a build that does not fit on a disk is refused first.</summary>
[Collection("DiskSpace")]
public sealed class DiscStreamReuseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-streams-" + Guid.NewGuid().ToString("N"));
    private readonly Func<string, (string Volume, long Free)?> _probe = DiskSpace.Probe;

    public DiscStreamReuseTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        DiskSpace.Probe = _probe;
        TestFiles.DeleteDirectory(_dir);
    }

    private static (Project Project, Film Film) Film(string? lut = null)
    {
        var clip = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/m/a.jpg", Duration = 60, Look = lut is null ? null : new Look { Lut = lut } };
        var film = new Film { Id = "f1", Name = "Verano", Tracks = new FilmTracks { Visual = new List<Clip> { clip } } };
        return (new Project { Name = "Verano", Output = new OutputSettings { Fps = new Fps(25, 1) }, Films = new List<Film> { film } }, film);
    }

    [Fact]
    public void TheStreamKeySeesTheRenderQualityTheEncoderTheDvdSystemAndTheLuts()
    {
        var (project, film) = Film();
        var bd = new DiscOptions { OutputIso = "x.iso" };
        var key = DiscBuilder.StreamKey(project, film, bd);
        Assert.NotEqual(key, DiscBuilder.StreamKey(project, film, bd with { Crf = 20 }));
        Assert.NotEqual(key, DiscBuilder.StreamKey(project, film, bd with { X264Preset = "slow" }));
        Assert.NotEqual(key, DiscBuilder.StreamKey(project, film, bd with { Hardware = "nvenc" }));

        var dvd = bd with { Format = DiscFormat.Dvd };
        Assert.NotEqual(DiscBuilder.StreamKey(project, film, dvd with { DvdSystem = "pal" }), DiscBuilder.StreamKey(project, film, dvd with { DvdSystem = "ntsc" }));

        var lut = Path.Combine(_dir, "warm.cube");
        File.WriteAllText(lut, "LUT_3D_SIZE 2\n");
        var (withLut, lutFilm) = Film(lut);
        var before = DiscBuilder.StreamKey(withLut, lutFilm, bd);
        File.AppendAllText(lut, "0 0 0\n");
        Assert.NotEqual(before, DiscBuilder.StreamKey(withLut, lutFilm, bd));
    }

    [Fact]
    public async Task ASecondBuildWithAnotherWorkFolderReusesTheEncodedFilm()
    {
        var (project, film) = Film();
        var streams = Path.Combine(_dir, "disc-streams");
        var first = new DiscOptions { OutputIso = Path.Combine(_dir, "a.iso"), WorkDirectory = Path.Combine(_dir, "work-1"), StreamsDirectory = streams, VideoCapKbps = 20000 };
        var key = DiscBuilder.StreamKey(project, film, first);
        // What the first build left: the finished encode of film1.
        var (dir, done) = DiscBuilder.StreamDir(first, first.WorkDirectory!, "film1", key);
        Assert.False(done);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "meta.json"), JsonSerializer.Serialize(new { Duration = 60.0, Format = "25", FakeInterlaced = true, Gop = 25, Label = "1080i50", HasOriginal = false }));

        // A menu edit later: a new build, a new work folder, the same streams.
        var second = first with { WorkDirectory = Path.Combine(_dir, "work-2"), Title = "Otro título" };
        var lines = new List<string>();
        var (discFilm, renderSeconds, _) = await DiscBuilder.PrepareFilmAsync(new DiscBuilder.FilmSource(project, film), "film1", second.WorkDirectory!, second, lines.Add, CancellationToken.None);

        Assert.Contains(lines, l => l.Contains("reusing the encode", StringComparison.Ordinal));
        Assert.Equal(0, renderSeconds);
        Assert.StartsWith(streams, discFilm.VideoStream, StringComparison.Ordinal);
    }

    [Fact]
    public void StreamsNoBuildUsedForAMonthArePruned()
    {
        var root = Path.Combine(_dir, "disc-streams");
        var old = Directory.CreateDirectory(Path.Combine(root, "film1-old")).FullName;
        var oldButKept = Directory.CreateDirectory(Path.Combine(root, "film1-kept")).FullName;
        var recent = Directory.CreateDirectory(Path.Combine(root, "film2-new")).FullName;
        var longAgo = DateTime.UtcNow - TimeSpan.FromDays(40);
        Directory.SetLastWriteTimeUtc(old, longAgo);
        Directory.SetLastWriteTimeUtc(oldButKept, longAgo);

        DiscBuilder.PruneStreams(root, new[] { oldButKept }, TimeSpan.FromDays(30));

        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(oldButKept));
        Assert.True(Directory.Exists(recent));
    }

    [Fact]
    public void ABuildThatDoesNotFitOnTheCacheDiskIsRefusedBeforeRendering()
    {
        var (project, film) = Film();
        var sources = new[] { new DiscBuilder.FilmSource(project, film) };
        var options = new DiscOptions { OutputIso = Path.Combine(_dir, "a.iso"), WorkDirectory = Path.Combine(_dir, "work"), StreamsDirectory = Path.Combine(_dir, "streams") };
        var plan = DiscBuilder.PlanFor(sources, options);
        // One disk with 1 GB free: a Blu-ray of a minute needs the render, the stream and the image on it.
        DiskSpace.Probe = p => p.StartsWith(_dir, StringComparison.Ordinal) ? ("/", 1L << 30) : null;
        var shortage = Assert.Throws<NotEnoughSpaceException>(() => DiscBuilder.EnsureSpace(sources, options, plan, options.WorkDirectory!, options.OutputIso));
        Assert.Equal("/", shortage.Volume);
        Assert.True(shortage.Needed > shortage.Free);

        DiskSpace.Probe = p => p.StartsWith(_dir, StringComparison.Ordinal) ? ("/", 1L << 40) : null;
        DiscBuilder.EnsureSpace(sources, options, plan, options.WorkDirectory!, options.OutputIso);
    }

    [Fact]
    public void TheDisksAreCountedApartAndEachHasItsOwnNeed()
    {
        DiskSpace.Probe = p => p.StartsWith("/big", StringComparison.Ordinal) ? ("/big", 10L << 30) : p.StartsWith("/small", StringComparison.Ordinal) ? ("/small", 3L << 30) : null;
        DiskSpace.Ensure(new[] { ("/big/a", 4L << 30), ("/big/b", 4L << 30), ("/small/c", 2L << 30) });
        var error = Assert.Throws<NotEnoughSpaceException>(() => DiskSpace.Ensure(new[] { ("/big/a", 6L << 30), ("/big/b", 4L << 30) }));
        Assert.Equal("/big", error.Volume);
    }
}
