using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Tests;

/// <summary>Finding the clip of Samsung and Google motion photos: synthetic samples glued the way the phones do it, and every way a file can be wrong.</summary>
public sealed class MotionPhotoParserTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-motion-tests-" + Guid.NewGuid().ToString("N"));

    public MotionPhotoParserTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<(byte[] Jpeg, byte[] Mp4)> PartsAsync(string kind = "moving")
    {
        return (await MotionSamples.JpegAsync(_dir), File.ReadAllBytes(await MotionSamples.VideoAsync(_dir, kind)));
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task SamsungTrailerGivesTheClip()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var file = Write("samsung.jpg", MotionSamples.Samsung(jpeg, mp4));
        var found = MotionPhotos.Detect(file);
        Assert.NotNull(found);
        Assert.Equal(MotionKinds.Samsung, found!.Kind);
        Assert.Equal(mp4.Length, found.Length);
        Assert.Equal(mp4, File.ReadAllBytes(file).Skip((int)found.Offset).Take((int)found.Length).ToArray());
        Assert.Equal(-1, found.KeyTime);
    }

    [Fact]
    public async Task SamsungWithoutTheDirectoryStillFindsTheMarker()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        // a damaged SEF directory: the MotionPhoto_Data text and the MP4 behind it are still there
        var (jpeg, mp4) = await PartsAsync();
        var bytes = MotionSamples.Samsung(jpeg, mp4);
        var broken = bytes.ToArray();
        broken[^8] ^= 0x55; // the length of the directory is wrong, SEFT is intact
        var found = MotionPhotos.Detect(Write("marker.jpg", broken));
        Assert.NotNull(found);
        Assert.Equal(mp4.Length, found!.Length);
    }

    [Fact]
    public async Task SamsungTrailerBytesAfterTheClipAreNotPartOfIt()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var file = Write("trailer.jpg", MotionSamples.Samsung(jpeg, mp4, extraEntries: true));
        Assert.Equal(mp4.Length, MotionPhotos.Detect(file)!.Length);
    }

    [Fact]
    public async Task GoogleMicroVideoGivesTheClipAndTheKeyMoment()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var found = MotionPhotos.Detect(Write("MVIMG_20200101_120000.jpg", MotionSamples.GoogleMicroVideo(jpeg, mp4, 1_250_000)));
        Assert.NotNull(found);
        Assert.Equal(MotionKinds.Google, found!.Kind);
        Assert.Equal(mp4.Length, found.Length);
        Assert.Equal(1.25, found.KeyTime, 3);
    }

    [Fact]
    public async Task GoogleMotionPhotoContainerGivesTheClip()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var file = Write("PXL_20240101_120000.MP.jpg", MotionSamples.GoogleContainer(jpeg, mp4, 2_000_000));
        var found = MotionPhotos.Detect(file);
        Assert.NotNull(found);
        Assert.Equal(mp4.Length, found!.Length);
        Assert.Equal(2.0, found.KeyTime, 3);
        Assert.Equal(mp4, File.ReadAllBytes(file).Skip((int)found.Offset).ToArray());
    }

    [Fact]
    public async Task ANewerSamsungFileHasTheContainerAndTheTrailerAndIsTheSamsungKind()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var samsung = MotionSamples.Samsung(jpeg, mp4);
        var marker = System.Text.Encoding.ASCII.GetBytes("MotionPhoto_Data");
        var videoStart = samsung.AsSpan().IndexOf(marker) + marker.Length;

        string Xmp(long length)
        {
            return MotionSamples.XmpPacket(
                "<rdf:Description xmlns:GCamera=\"http://ns.google.com/photos/1.0/camera/\" xmlns:Container=\"http://ns.google.com/photos/1.0/container/\" xmlns:Item=\"http://ns.google.com/photos/1.0/container/item/\" GCamera:MotionPhoto=\"1\" GCamera:MotionPhotoPresentationTimestampUs=\"1200000\"><Container:Directory><rdf:Seq>"
                + "<rdf:li><Container:Item Item:Mime=\"image/jpeg\" Item:Semantic=\"Primary\" Item:Length=\"0\"/></rdf:li>"
                + $"<rdf:li><Container:Item Item:Mime=\"video/mp4\" Item:Semantic=\"MotionPhoto\" Item:Length=\"{length:D10}\"/></rdf:li></rdf:Seq></Container:Directory></rdf:Description>");
        }

        // the container of a Samsung file measures from the clip to the end of the file, trailer included: the box walk finds the true end
        var added = MotionSamples.WithXmp(samsung, Xmp(0)).Length - samsung.Length;
        var bytes = MotionSamples.WithXmp(samsung, Xmp(samsung.Length - videoStart));
        var found = MotionPhotos.Detect(Write("both.jpg", bytes));
        Assert.NotNull(found);
        Assert.Equal(MotionKinds.Samsung, found!.Kind);
        Assert.Equal(mp4.Length, found.Length);
        Assert.Equal(videoStart + added, found.Offset);
        Assert.Equal(1.2, found.KeyTime, 3);
    }

    [Fact]
    public async Task APlainPhotoIsNotAMotionPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, _) = await PartsAsync();
        Assert.Null(MotionPhotos.Detect(Write("plain.jpg", jpeg)));
        Assert.False(MotionPhotos.LooksLikeMotionPhoto(Path.Combine(_dir, "plain.jpg")));
    }

    [Fact]
    public async Task AnMp4ThatIsNotThereIsAPlainPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();

        // the XMP claims a clip but the bytes at that place are not an MP4 (ftyp missing)
        var garbage = new byte[mp4.Length];
        new Random(5).NextBytes(garbage);
        Assert.Null(MotionPhotos.Detect(Write("noftyp.jpg", MotionSamples.GoogleMicroVideo(jpeg, garbage))));
        Assert.Null(MotionPhotos.Detect(Write("noftyp-container.jpg", MotionSamples.GoogleContainer(jpeg, garbage))));
        Assert.Null(MotionPhotos.Detect(Write("noftyp-samsung.jpg", MotionSamples.Samsung(jpeg, garbage))));
    }

    [Fact]
    public async Task OffsetsThatPointOutsideTheFileAreIgnored()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        Assert.Null(MotionPhotos.Detect(Write("far.jpg", MotionSamples.GoogleMicroVideo(jpeg, mp4, 0, offsetOverride: 999_999_999))));
        Assert.Null(MotionPhotos.Detect(Write("negative.jpg", MotionSamples.GoogleMicroVideo(jpeg, mp4, 0, offsetOverride: -5))));
        Assert.Null(MotionPhotos.Detect(Write("longer.jpg", MotionSamples.GoogleContainer(jpeg, mp4, 0, lengthOverride: 50_000_000))));
        Assert.Null(MotionPhotos.Detect(Write("zero.jpg", MotionSamples.GoogleContainer(jpeg, mp4, 0, lengthOverride: 0))));

        // an offset that lands in the middle of the clip is not an MP4 either
        Assert.Null(MotionPhotos.Detect(Write("middle.jpg", MotionSamples.GoogleMicroVideo(jpeg, mp4, 0, offsetOverride: mp4.Length - 1000))));
    }

    [Fact]
    public async Task ATruncatedClipOrFileNeverCrashes()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var whole = MotionSamples.GoogleContainer(jpeg, mp4);
        foreach (var keep in new[] { 0, 1, 3, 10, 200, whole.Length / 2, whole.Length - 1, whole.Length - 500 })
        {
            var path = Write($"cut-{keep}.jpg", whole.Take(keep).ToArray());
            var exception = Record.Exception(() => MotionPhotos.Detect(path));
            Assert.Null(exception);
        }

        // a clip cut short: the mdat claims more than the file has and the moov never arrived, so it is not usable
        Assert.Null(MotionPhotos.Detect(Write("half.jpg", whole.Take(whole.Length - mp4.Length / 2).ToArray())));

        // Samsung trailer with entries that lie
        var samsung = MotionSamples.Samsung(jpeg, mp4);
        var lying = samsung.ToArray();
        for (var i = lying.Length - 8 - 12 - 12 - 12 + 4; i < lying.Length - 8; i += 4)
        {
            lying[i] = 0xFF;
        }

        Assert.Null(Record.Exception(() => MotionPhotos.Detect(Write("lying.jpg", lying))));
        Assert.Null(MotionPhotos.Detect(Path.Combine(_dir, "does-not-exist.jpg")));
        Assert.Null(MotionPhotos.Detect(Write("empty.jpg", Array.Empty<byte>())));
        Assert.Null(MotionPhotos.Detect(Write("text.jpg", System.Text.Encoding.UTF8.GetBytes(new string('x', 5000)))));
    }

    [Fact]
    public async Task APhotoWithJunkAfterItIsAPlainPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, _) = await PartsAsync();
        var junk = new byte[40_000];
        new Random(9).NextBytes(junk);
        Assert.Null(MotionPhotos.Detect(Write("junk.jpg", MotionSamples.Appended(jpeg, junk))));
    }

    [Fact]
    public async Task Mp4LengthStopsAtTheLastGoodBox()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (_, mp4) = await PartsAsync();
        var padded = mp4.Concat(Enumerable.Repeat((byte)0, 100)).Concat(new byte[] { 1, 2, 3 }).ToArray();
        using var stream = new MemoryStream(padded);
        Assert.Equal(mp4.Length, MotionPhotos.Mp4Length(stream, 0, padded.Length));
        using var notMp4 = new MemoryStream(new byte[5000]);
        Assert.Equal(0, MotionPhotos.Mp4Length(notMp4, 0, 5000));
    }

    [Fact]
    public async Task TheProbeMeasuresTheClipWithoutExtractingIt()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var file = Write("probe.jpg", MotionSamples.GoogleContainer(jpeg, mp4, 1_000_000));
        var cache = Path.Combine(_dir, "cache");
        var spec = await MotionPhotos.ProbeAsync(file, cache);
        Assert.NotNull(spec);
        Assert.Equal(320, spec!.Width);
        Assert.Equal(240, spec.Height);
        Assert.InRange(spec.Seconds, 2.8, 3.2);
        Assert.InRange(spec.Fps, 14.9, 15.1);
        Assert.True(spec.HasAudio);
        Assert.Equal(1.0, spec.KeyTime, 3);
        Assert.False(Directory.Exists(Path.Combine(cache, "motion")));

        var probed = await MediaProbe.ProbeAsync(file, cache);
        Assert.NotNull(probed.Motion);
        Assert.Equal(spec.Length, probed.Motion!.Length);
        Assert.Equal(320, probed.Width);
    }

    [Fact]
    public async Task TheClipIsExtractedOnceAndNamedAfterTheHash()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var file = Write("extract.jpg", MotionSamples.Samsung(jpeg, mp4));
        var cache = Path.Combine(_dir, "cache");
        var spec = (await MotionPhotos.ProbeAsync(file, cache))!;
        var first = MotionPhotos.EnsureVideo(file, spec, cache);
        Assert.NotNull(first);
        Assert.Equal(mp4, File.ReadAllBytes(first!));
        Assert.Equal(MotionPhotos.HashOf(file), Path.GetFileNameWithoutExtension(first));

        var stamp = File.GetLastWriteTimeUtc(first!);
        Thread.Sleep(30);
        Assert.Equal(first, MotionPhotos.EnsureVideo(file, spec, cache));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(first!));

        // the cache was cleared: it is cut out again from the offset and the length
        File.Delete(first!);
        Assert.Equal(first, MotionPhotos.EnsureVideo(file, spec with { Video = null }, cache));
        Assert.Equal(mp4, File.ReadAllBytes(first!));

        // the photo changed under the project: the clip it remembers is not there any more
        File.WriteAllBytes(file, jpeg);
        File.Delete(first!);
        Assert.Null(MotionPhotos.EnsureVideo(file, spec with { Video = null }, cache));
    }

    [Fact]
    public async Task ThePlayerCanReadTheClipStraightFromThePhotoFile()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        var (jpeg, mp4) = await PartsAsync();
        var file = Write("subfile.jpg", MotionSamples.Samsung(jpeg, mp4));
        var spec = (await MotionPhotos.ProbeAsync(file, _dir))!;
        Assert.Equal(mp4.Length, spec.Length);
        var url = MotionPhotos.SubfileUrl(file, spec.Offset, spec.Length);
        Assert.StartsWith("subfile,,start,", url);
    }

    [Fact]
    public async Task AMotionPhotoWithAClipWithoutPictureIsAPlainPhoto()
    {
        if (!MotionSamples.HasFfmpeg())
        {
            return;
        }

        // a valid MP4 with only sound
        var sound = Path.Combine(_dir, "sound.mp4");
        await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=f=440:d=3", "-c:a", "aac", "-movflags", "+faststart", sound });
        var (jpeg, _) = await PartsAsync();
        var file = Write("audio-only.jpg", MotionSamples.GoogleContainer(jpeg, File.ReadAllBytes(sound)));
        Assert.Null(await MotionPhotos.ProbeAsync(file, Path.Combine(_dir, "cache")));
        var probed = await MediaProbe.ProbeAsync(file, Path.Combine(_dir, "cache"));
        Assert.Null(probed.Motion);
        Assert.Equal(ClipKind.Photo, probed.Kind);
    }

    /// <summary>Real files from the public domain test assets of Immich (see docs/APP_API.md); set MUNINN_MOTION_SAMPLES to the folder that holds them.</summary>
    [Theory]
    [InlineData("pixel-6-pro.jpg", MotionKinds.Google, 0.0)]
    [InlineData("pixel-8a.jpg", MotionKinds.Google, 0.760601)]
    [InlineData("samsung-one-ui-5.jpg", MotionKinds.Samsung, 2.89971)]
    [InlineData("samsung-one-ui-6.jpg", MotionKinds.Samsung, 2.498848)]
    [InlineData("samsung-one-ui-6.heic", MotionKinds.Samsung, 3.0)]
    public async Task RealPhonesFilesAreRecognised(string name, string kind, double key)
    {
        var folder = Environment.GetEnvironmentVariable("MUNINN_MOTION_SAMPLES");
        var path = folder is null ? null : Path.Combine(folder, name);
        if (path is null || !File.Exists(path) || !MotionSamples.HasFfmpeg())
        {
            return;
        }

        var found = MotionPhotos.Detect(path);
        Assert.NotNull(found);
        Assert.Equal(kind, found!.Kind);
        Assert.Equal(key, found.KeyTime, 4);
        var spec = await MotionPhotos.ProbeAsync(path, _dir);
        Assert.NotNull(spec);
        Assert.InRange(spec!.Seconds, 1.0, 6.0);
        Assert.True(spec.Width > 100);
        var cache = Path.Combine(_dir, "real-cache");
        var video = MotionPhotos.EnsureVideo(path, spec, cache);
        Assert.NotNull(video);
        Assert.Equal(found.Length, new FileInfo(video!).Length);
    }
}
