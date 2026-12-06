using System.Text;
using Muninn.Core.Media;
using Muninn.Core.Processing;
using SkiaSharp;

namespace Muninn.Core.Tests;

/// <summary>Photos (EXIF wall clock), videos (UTC creation_time or QuickTime local date) and GPX (UTC) end on one clock: the wall clock of the shot.</summary>
public sealed class CaptureClockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-clock-tests-" + Guid.NewGuid().ToString("N"));

    public CaptureClockTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private static readonly DateTimeOffset TwoPastFiveMadrid = CaptureClock.Wall(new DateTime(2025, 7, 14, 14, 5, 0));

    [Fact]
    public async Task A_phone_photo_and_video_taken_at_the_same_moment_get_the_same_time()
    {
        // Madrid in July is UTC+2. The phone writes 14:05 and +02:00 in the photo's EXIF and 12:05Z in the video's creation_time.
        var photo = WriteExifJpeg("IMG_0001.jpg", "2025:07:14 14:05:00", "+02:00");
        var video = await MakeVideoAsync("VID_0002.mp4", "-metadata", "creation_time=2025-07-14T12:05:00Z");
        var probedPhoto = await MediaProbe.ProbeAsync(photo, _dir);
        var probedVideo = await MediaProbe.ProbeAsync(video, _dir);
        Assert.Equal(TwoPastFiveMadrid, probedPhoto.CapturedAt);
        Assert.Equal(TimeSpan.FromHours(2), probedPhoto.CaptureOffset);
        Assert.Equal(new DateTimeOffset(2025, 7, 14, 12, 5, 0, TimeSpan.Zero), probedVideo.CapturedUtc);

        var both = CaptureClock.Harmonise(new[] { probedVideo, probedPhoto });
        Assert.Equal(TwoPastFiveMadrid, both[0].CapturedAt);
        Assert.Equal(TwoPastFiveMadrid, both[1].CapturedAt);

        // and the film sorts them as one moment: a photo at 13:50 comes first, one at 14:20 after the video
        var before = await MediaProbe.ProbeAsync(WriteExifJpeg("IMG_0003.jpg", "2025:07:14 13:50:00", null), _dir);
        var after = await MediaProbe.ProbeAsync(WriteExifJpeg("IMG_0004.jpg", "2025:07:14 14:20:00", null), _dir);
        var order = CaptureClock.Harmonise(new[] { after, probedVideo, before, probedPhoto })
            .OrderBy(m => CaptureClock.OrFileTime(m.CapturedAt, m.Modified)).ThenBy(m => m.Path, StringComparer.Ordinal)
            .Select(m => Path.GetFileName(m.Path)).ToList();
        Assert.Equal(new[] { "IMG_0003.jpg", "IMG_0001.jpg", "VID_0002.mp4", "IMG_0004.jpg" }, order);
    }

    [Fact]
    public async Task An_iphone_video_keeps_its_own_local_time()
    {
        var video = await MakeVideoAsync(
            "IMG_0005.mov",
            "-metadata", "com.apple.quicktime.creationdate=2025-07-14T14:05:00+0200",
            "-metadata", "creation_time=2025-07-14T12:05:00Z",
            "-movflags", "use_metadata_tags");
        var probed = await MediaProbe.ProbeAsync(video, _dir);
        Assert.Equal(TwoPastFiveMadrid, probed.CapturedAt);
        Assert.Equal(TimeSpan.FromHours(2), probed.CaptureOffset);
        Assert.Null(probed.CapturedUtc);
    }

    [Fact]
    public void Without_an_offset_in_the_import_the_zone_of_the_machine_at_that_date_is_used()
    {
        var madrid = TimeZoneInfo.CreateCustomTimeZone(
            "test-madrid",
            TimeSpan.FromHours(1),
            "Madrid",
            "CET",
            "CEST",
            new[]
            {
                TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                    DateTime.MinValue.Date,
                    DateTime.MaxValue.Date,
                    TimeSpan.FromHours(1),
                    TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                    TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
            });
        Assert.Equal(TwoPastFiveMadrid, CaptureClock.FromUtc(new DateTimeOffset(2025, 7, 14, 12, 5, 0, TimeSpan.Zero), null, madrid));
        Assert.Equal(CaptureClock.Wall(new DateTime(2025, 1, 14, 13, 5, 0)), CaptureClock.FromUtc(new DateTimeOffset(2025, 1, 14, 12, 5, 0, TimeSpan.Zero), null, madrid));

        // a shot with an offset too far away in time (another trip) lends nothing
        var far = new ProbedMedia("/a.jpg", Model.ClipKind.Photo, 1, 1, 0, false, CaptureClock.Wall(new DateTime(2025, 1, 1, 10, 0, 0)), DateTimeOffset.UnixEpoch, false, 0, 1, TimeSpan.FromHours(-5));
        var utc = new DateTimeOffset(2025, 7, 14, 12, 5, 0, TimeSpan.Zero);
        var video = new ProbedMedia("/v.mp4", Model.ClipKind.Video, 1, 1, 2, false, CaptureClock.FromUtc(utc), DateTimeOffset.UnixEpoch, false, 25, 1, null, utc);
        Assert.Equal(CaptureClock.FromUtc(utc), CaptureClock.Harmonise(new[] { far, video })[1].CapturedAt);
    }

    [Theory]
    [InlineData("+02:00", 120)]
    [InlineData("-05:30", -330)]
    [InlineData("+0100", 60)]
    [InlineData("   ", null)]
    [InlineData("garbage", null)]
    public void Exif_offsets_are_read(string text, int? minutes)
    {
        Assert.Equal(minutes is { } m ? TimeSpan.FromMinutes(m) : null, CaptureClock.ParseExifOffset(text));
    }

    [Fact]
    public void Container_dates_tell_utc_from_local()
    {
        var utc = CaptureClock.ParseContainerDate("2025-07-14T12:05:00.000000Z");
        Assert.NotNull(utc);
        Assert.Null(utc!.Value.Offset);
        Assert.Equal(new DateTimeOffset(2025, 7, 14, 12, 5, 0, TimeSpan.Zero), utc.Value.Instant);

        var local = CaptureClock.ParseContainerDate("2025-07-14T14:05:00+0200");
        Assert.NotNull(local);
        Assert.Equal(TimeSpan.FromHours(2), local!.Value.Offset);
        Assert.Equal(new DateTime(2025, 7, 14, 14, 5, 0), local.Value.Instant.DateTime);

        Assert.Null(CaptureClock.ParseContainerDate("not a date"));
    }

    private async Task<string> MakeVideoAsync(string name, params string[] metadata)
    {
        var path = Path.Combine(_dir, name);
        var args = new List<string> { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=1", "-c:v", "libx264", "-pix_fmt", "yuv420p" };
        args.AddRange(metadata);
        args.Add(path);
        await ProcessRunner.RunCheckedAsync("ffmpeg", args);
        return path;
    }

    /// <summary>A small JPEG with an EXIF block holding DateTimeOriginal and, optionally, OffsetTimeOriginal (written by hand: no exiv2 on the runners).</summary>
    private string WriteExifJpeg(string name, string dateTimeOriginal, string? offsetTimeOriginal)
    {
        byte[] jpeg;
        using (var bmp = new SKBitmap(64, 48))
        {
            bmp.Erase(SKColors.SteelBlue);
            using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 90);
            jpeg = data.ToArray();
        }

        var entries = new List<(ushort Tag, byte[] Value)> { (0x9003, Encoding.ASCII.GetBytes(dateTimeOriginal + "\0")) };
        if (offsetTimeOriginal is not null)
        {
            entries.Add((0x9011, Encoding.ASCII.GetBytes(offsetTimeOriginal + "\0")));
        }

        // TIFF (little endian): header, IFD0 with the Exif pointer, the Exif IFD, then the strings
        var tiff = new MemoryStream();
        var w = new BinaryWriter(tiff);
        w.Write((byte)'I');
        w.Write((byte)'I');
        w.Write((ushort)42);
        w.Write(8u);
        const int Ifd0Size = 2 + 12 + 4;
        var exifIfd = 8 + Ifd0Size;
        w.Write((ushort)1);
        w.Write((ushort)0x8769);
        w.Write((ushort)4);
        w.Write(1u);
        w.Write((uint)exifIfd);
        w.Write(0u);
        var dataAt = exifIfd + 2 + (12 * entries.Count) + 4;
        w.Write((ushort)entries.Count);
        foreach (var (tag, value) in entries)
        {
            w.Write(tag);
            w.Write((ushort)2);
            w.Write((uint)value.Length);
            w.Write((uint)dataAt);
            dataAt += value.Length;
        }

        w.Write(0u);
        foreach (var (_, value) in entries)
        {
            w.Write(value);
        }

        w.Flush();
        var payload = Encoding.ASCII.GetBytes("Exif\0\0").Concat(tiff.ToArray()).ToArray();
        var length = payload.Length + 2;
        var app1 = new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF) }.Concat(payload);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, jpeg.Take(2).Concat(app1).Concat(jpeg.Skip(2)).ToArray());
        return path;
    }
}
