using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Erase.Video;
using Muninn.Core.Media;
using Muninn.Core.Model;
using SkiaSharp;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class VideoEraseTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "video-erase-" + Guid.NewGuid().ToString("N")[..8]);

    public VideoEraseTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            TestFiles.DeleteDirectory(_dir);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    // ---- chunking ----

    [Theory]
    [InlineData(10, 48, 8)]
    [InlineData(48, 48, 8)]
    [InlineData(49, 48, 8)]
    [InlineData(200, 48, 8)]
    [InlineData(1000, 32, 6)]
    public void Chunks_cover_every_frame_and_overlap(int total, int length, int overlap)
    {
        var chunks = VideoChunks.Plan(total, length, overlap);
        Assert.Equal(0, chunks[0].Start);
        Assert.Equal(total, chunks[^1].End);
        Assert.All(chunks, c => Assert.InRange(c.Length, 1, length));
        for (var i = 1; i < chunks.Count; i++)
        {
            Assert.True(chunks[i].Start >= chunks[i - 1].Start + 1, "chunks move forward");
            Assert.True(chunks[i].Start <= chunks[i - 1].End - Math.Min(overlap, chunks[i - 1].Length - 1), "neighbouring chunks overlap");
        }

        for (var f = 0; f < total; f++)
        {
            Assert.NotEmpty(VideoChunks.Weights(chunks, f));
        }
    }

    [Fact]
    public void Chunk_weights_add_up_to_one_and_fade_across_the_overlap()
    {
        var chunks = VideoChunks.Plan(100, 40, 10);
        var previous = 1.0;
        for (var f = 0; f < 100; f++)
        {
            var weights = VideoChunks.Weights(chunks, f);
            Assert.Equal(1.0, weights.Sum(w => w.Weight), 6);
            if (chunks.Count > 1 && f >= chunks[1].Start && f < chunks[0].End)
            {
                var first = weights.First(w => w.Chunk == 0).Weight;
                Assert.True(first <= previous + 1e-9, "the earlier chunk only fades out");
                previous = first;
            }
        }
    }

    [Fact]
    public void A_chunk_without_a_masked_frame_is_skipped()
    {
        var chunks = VideoChunks.Plan(100, 40, 10);
        var masked = Enumerable.Range(0, 100).Select(i => i >= 80).ToList();
        Assert.False(VideoChunks.HasMask(chunks[0], masked));
        Assert.True(VideoChunks.HasMask(chunks[^1], masked));
    }

    // ---- paste back ----

    [Fact]
    public void Paste_back_changes_only_the_masked_region()
    {
        const int Fw = 640;
        const int Fh = 360;
        const int W = 64;
        const int H = 40;
        var mask = new byte[W * H];
        for (var y = 10; y < 25; y++)
        {
            for (var x = 20; x < 40; x++)
            {
                mask[(y * W) + x] = 1;
            }
        }

        var frame = new byte[Fw * Fh * 3];
        Array.Fill(frame, (byte)100);
        var original = (byte[])frame.Clone();
        var filled = new byte[W * H * 3];
        Array.Fill(filled, (byte)230);
        var prepared = VideoPasteBack.Prepare(mask, W, H, 3)!;
        var changed = VideoPasteBack.Blend(frame, Fw, Fh, filled, prepared);
        Assert.True(changed > 0);

        // Inside, away from the soft edge, the fill is fully in; more than one working pixel outside the mask nothing moved.
        var scale = Fw / (double)W;
        var cx = (int)(30 * scale);
        var cy = (int)(17 * scale);
        Assert.Equal(230, frame[((cy * Fw) + cx) * 3]);
        for (var y = 0; y < Fh; y++)
        {
            for (var x = 0; x < Fw; x++)
            {
                var wx = x / scale;
                var wy = y / scale;
                var outside = wx < 20 - 2 || wx > 40 + 2 || wy < 10 - 2 || wy > 25 + 2;
                if (outside)
                {
                    Assert.Equal(original[((y * Fw) + x) * 3], frame[((y * Fw) + x) * 3]);
                }
            }
        }
    }

    // ---- cache key and result lookup ----

    private static VideoEraseOp Op(string id, string mask = "0,100,0", double start = 0, double end = 2)
    {
        return new VideoEraseOp { Id = id, Start = start, End = end, Keys = new List<VideoEraseKey> { new(0.5, 10, 10, mask) } };
    }

    [Fact]
    public void Cache_key_follows_the_masks_and_range_but_not_the_ids()
    {
        var file = Path.Combine(_dir, "a.bin");
        File.WriteAllText(file, "x");
        var key = VideoEraseResult.Key(file, new[] { Op("one") });
        Assert.Equal(key, VideoEraseResult.Key(file, new[] { Op("two") }));
        Assert.NotEqual(key, VideoEraseResult.Key(file, new[] { Op("one", mask: "0,50,50") }));
        Assert.NotEqual(key, VideoEraseResult.Key(file, new[] { Op("one", end: 3) }));
        Assert.NotEqual(key, VideoEraseResult.Key(file, new[] { Op("one") with { Grow = 12 } }));
        File.WriteAllText(file, "changed contents");
        Assert.NotEqual(key, VideoEraseResult.Key(file, new[] { Op("one") }));
    }

    [Fact]
    public void Switched_off_removals_do_not_count()
    {
        var active = VideoEraseResult.Active(new[] { Op("a"), Op("b") with { Enabled = false }, Op("c") with { Keys = new List<VideoEraseKey>() } });
        Assert.Single(active);
        Assert.Equal("a", active[0].Id);
    }

    [Fact]
    public void A_clip_reads_the_cleaned_file_only_when_it_exists_and_covers_the_clip()
    {
        var source = Path.Combine(_dir, "clip.mp4");
        File.WriteAllText(source, "x");
        var op = Op("a", start: 2, end: 8);
        var clip = new Clip { Id = "c", Kind = ClipKind.Video, Source = source, In = 3, Duration = 4, Video = new VideoEdit { Erase = new List<VideoEraseOp> { op } } };
        Assert.Null(VideoEraseResult.Find(clip, _dir));

        var file = VideoEraseResult.FilePath(_dir, VideoEraseResult.Key(source, new[] { op }));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "cleaned");
        var found = VideoEraseResult.Find(clip, _dir);
        Assert.NotNull(found);
        Assert.Equal(file, found!.File);
        Assert.Equal(1.0, found.Offset, 6);

        // The clip now runs past what was cleaned: the original is used instead of a file that is too short.
        Assert.Null(VideoEraseResult.Find(clip with { Duration = 9 }, _dir));
        // ffmpeg reads the cleaned file from the right place.
        var args = VideoFx.InputArgs(clip, 100, new Fps(25), new VideoPrep(false, null, found));
        Assert.Equal("1.000", args[1]);
        Assert.Equal(file, args[^1]);
        Assert.Equal(source, VideoFx.InputArgs(clip, 100, new Fps(25))[^1]);
    }

    // ---- orchestration with a fake runner ----

    /// <summary>A fill that paints the hole green and remembers what it was asked.</summary>
    private sealed class FakeRunner : IVideoFillRunner
    {
        public List<int> ChunkSizes { get; } = new();

        public Task<IReadOnlyList<string>> FillAsync(string framesDir, string masksDir, string outputDir, int frameCount, double fps, CancellationToken ct)
        {
            ChunkSizes.Add(frameCount);
            Directory.CreateDirectory(outputDir);
            var files = new List<string>();
            foreach (var jpg in Directory.GetFiles(framesDir, "*.jpg").OrderBy(f => f, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                using var frame = SKBitmap.Decode(jpg);
                using var mask = SKBitmap.Decode(Path.Combine(masksDir, Path.GetFileNameWithoutExtension(jpg) + ".png"));
                using var result = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
                for (var y = 0; y < frame.Height; y++)
                {
                    for (var x = 0; x < frame.Width; x++)
                    {
                        result.SetPixel(x, y, mask.GetPixel(x, y).Red > 127 ? new SKColor(0, 255, 0) : frame.GetPixel(x, y));
                    }
                }

                var path = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(jpg) + ".png");
                using var data = SKImage.FromBitmap(result).Encode(SKEncodedImageFormat.Png, 100);
                using var stream = File.Create(path);
                data.SaveTo(stream);
                files.Add(path);
            }

            return Task.FromResult<IReadOnlyList<string>>(files);
        }
    }

    private async Task<string> MakeVideoAsync()
    {
        var path = Path.Combine(_dir, "source.mp4");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x192:rate=10:duration=3", "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", path })
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
        return path;
    }

    private static byte[] RectangleMask(int w, int h)
    {
        var mask = new byte[w * h];
        for (var y = h / 4; y < h / 2; y++)
        {
            for (var x = w / 4; x < w / 2; x++)
            {
                mask[(y * w) + x] = 1;
            }
        }

        return mask;
    }

    private async Task<(int Width, int Height, byte[] Rgb)> FrameAsync(string video, int index)
    {
        var png = Path.Combine(_dir, $"f{Path.GetFileNameWithoutExtension(video)}{index}.png");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-i", video, "-vf", $"select=eq(n\\,{index})", "-frames:v", "1", png })
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        await p.WaitForExitAsync();
        using var bitmap = SKBitmap.Decode(png);
        using var rgba = bitmap.Copy(SKColorType.Rgba8888);
        var bytes = new byte[bitmap.Width * bitmap.Height * 4];
        Marshal.Copy(rgba.GetPixels(), bytes, 0, bytes.Length);
        var rgb = new byte[bitmap.Width * bitmap.Height * 3];
        for (int i = 0, s = 0, d = 0; i < bitmap.Width * bitmap.Height; i++, s += 4, d += 3)
        {
            rgb[d] = bytes[s];
            rgb[d + 1] = bytes[s + 1];
            rgb[d + 2] = bytes[s + 2];
        }

        return (bitmap.Width, bitmap.Height, rgb);
    }

    [Fact]
    public async Task A_run_fills_only_the_hole_keeps_the_sound_and_is_cached()
    {
        var source = await MakeVideoAsync();
        var runner = new FakeRunner();
        var segmented = 0;
        var eraser = new VideoEraser(
            runner,
            (path, points, box) =>
            {
                segmented++;
                using var bitmap = SKBitmap.Decode(path);
                return (RectangleMask(bitmap.Width, bitmap.Height), bitmap.Width, bitmap.Height);
            },
            chunkLength: 12,
            chunkOverlap: 4,
            videoTracker: false);
        var (w, h) = VideoEraser.WorkSize(320, 192);
        var key = new VideoEraseKey(0.5, w, h, MaskOps.Encode(RectangleMask(w, h)));
        var op = new VideoEraseOp { Id = "a", Start = 0, End = 2.5, Keys = new List<VideoEraseKey> { key }, Grow = 2 };
        var progress = new List<VideoEraseProgress>();

        var outcome = await eraser.RunAsync(source, new[] { op }, _dir, progress.Add, CancellationToken.None);

        Assert.False(outcome.Cached);
        Assert.True(File.Exists(outcome.File));
        Assert.True(runner.ChunkSizes.Count >= 2, "a 25 frame range is filled in several chunks");
        Assert.All(runner.ChunkSizes, n => Assert.True(n <= 12));
        Assert.True(segmented > 0, "the object was followed through the frames");
        Assert.Contains(progress, p => p.Fraction >= 1);
        Assert.False(Directory.Exists(Path.Combine(_dir, "video-erase", "work-" + VideoEraseResult.Key(source, new[] { op }))), "temporary frames are removed");

        var probe = await VideoEraser.ProbeAsync(outcome.File, CancellationToken.None);
        Assert.Equal(320, probe.Width);
        Assert.Equal(192, probe.Height);
        Assert.Equal(25, (int)Math.Round(probe.Fps * probe.Duration));
        Assert.NotNull(probe.AudioCodec);

        var before = await FrameAsync(source, 10);
        var after = await FrameAsync(outcome.File, 10);
        var inside = (((192 * 3 / 8) * 320) + (320 * 3 / 8)) * 3;
        Assert.True(after.Rgb[inside + 1] > 200 && after.Rgb[inside] < 80, "the hole is filled (green)");
        var outsidePixel = ((10 * 320) + 300) * 3;
        Assert.InRange(Math.Abs(after.Rgb[outsidePixel] - before.Rgb[outsidePixel]), 0, 12);

        runner.ChunkSizes.Clear();
        var again = await eraser.RunAsync(source, new[] { op }, _dir, null, CancellationToken.None);
        Assert.True(again.Cached);
        Assert.Empty(runner.ChunkSizes);
    }

    [Fact]
    public async Task Cancelling_a_run_leaves_no_result_and_no_temporary_files()
    {
        var source = await MakeVideoAsync();
        using var cts = new CancellationTokenSource();
        var eraser = new VideoEraser(
            new CancellingRunner(cts),
            (path, points, box) =>
            {
                using var bitmap = SKBitmap.Decode(path);
                return (RectangleMask(bitmap.Width, bitmap.Height), bitmap.Width, bitmap.Height);
            });
        var (w, h) = VideoEraser.WorkSize(320, 192);
        var op = new VideoEraseOp { Id = "a", Start = 0, End = 2, Keys = new List<VideoEraseKey> { new(0.5, w, h, MaskOps.Encode(RectangleMask(w, h))) } };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => eraser.RunAsync(source, new[] { op }, _dir, null, cts.Token));

        var key = VideoEraseResult.Key(source, new[] { op });
        Assert.False(File.Exists(VideoEraseResult.FilePath(_dir, key)));
        // The caller is released at once; the job unwinds and cleans up a moment later.
        var work = Path.Combine(_dir, "video-erase", "work-" + key);
        for (var i = 0; i < 100 && Directory.Exists(work); i++)
        {
            await Task.Delay(50);
        }

        Assert.False(Directory.Exists(work));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "video-erase"), "*.mp4"));
    }

    private sealed class CancellingRunner : IVideoFillRunner
    {
        private readonly CancellationTokenSource _cts;

        public CancellingRunner(CancellationTokenSource cts)
        {
            _cts = cts;
        }

        public Task<IReadOnlyList<string>> FillAsync(string framesDir, string masksDir, string outputDir, int frameCount, double fps, CancellationToken ct)
        {
            _cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }
    }

    [Fact]
    public async Task The_frame_count_comes_from_the_video_stream_not_a_longer_audio_track()
    {
        // 2 s of video and 3 s of sound in one MKV: the container says 3 s, the picture has 20 frames.
        var path = Path.Combine(_dir, "longer-audio.mkv");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=160x96:rate=10:duration=2", "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", path })
        {
            info.ArgumentList.Add(a);
        }

        using (var p = Process.Start(info)!)
        {
            await p.WaitForExitAsync();
            Assert.Equal(0, p.ExitCode);
        }

        var probe = await VideoEraser.ProbeAsync(path, CancellationToken.None);
        Assert.Equal(20, await VideoEraser.CountVideoFramesAsync(path, CancellationToken.None));
        Assert.True(VideoEraser.FrameCountOf(0, 99, probe.Fps, probe.Duration) > 20, "the container's duration overestimates");
        Assert.Equal(20, await VideoEraser.FramesInRangeAsync(path, probe, 0, 99, CancellationToken.None));
        Assert.Equal(10, await VideoEraser.FramesInRangeAsync(path, probe, 1, 99, CancellationToken.None));
        Assert.Equal(5, await VideoEraser.FramesInRangeAsync(path, probe, 0, 0.5, CancellationToken.None));
    }

    [Fact]
    public async Task An_odd_sized_source_encodes_to_even_sides()
    {
        var source = await MakeVideoAsync();
        var probe = new VideoProbe(321, 193, "10/1", 10, 3, "h264", 0, null, null, null, null, null);
        var output = Path.Combine(_dir, "odd.mp4");
        var args = VideoEraser.EncodeArguments(probe, source, 0, 0.3, 321, 193, output);
        Assert.Contains("crop=trunc(iw/2)*2:trunc(ih/2)*2", args);
        Assert.DoesNotContain("-vf", VideoEraser.EncodeArguments(probe, source, 0, 0.3, 320, 192, output));
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        using var process = Process.Start(info)!;
        var err = process.StandardError.ReadToEndAsync();
        var frame = new byte[321 * 193 * 3];
        for (var i = 0; i < 3; i++)
        {
            await process.StandardInput.BaseStream.WriteAsync(frame);
        }

        process.StandardInput.Close();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await err);
        var size = await VideoEraser.ProbeAsync(output, CancellationToken.None);
        Assert.Equal((320, 192), (size.Width, size.Height));
    }

    [Fact]
    public void A_range_longer_than_a_removal_can_cover_is_refused_before_any_work()
    {
        var probe = new VideoProbe(1920, 1080, "30/1", 30, 60, "h264", 0, null, null, null, null, null);
        VideoEraser.EnsureCanRun(probe, 300, _dir);
        var ex = Assert.Throws<InvalidOperationException>(() => VideoEraser.EnsureCanRun(probe, 30 * 60, _dir));
        Assert.DoesNotContain("analysis.erase", ex.Message, StringComparison.Ordinal);
        Assert.Contains("15", ex.Message, StringComparison.Ordinal);
        // a high frame rate reaches the frame limit before the time limit
        Assert.Throws<InvalidOperationException>(() => VideoEraser.EnsureCanRun(probe with { Fps = 120, FrameRate = "120/1" }, 700, _dir));
    }

    [Fact]
    public void Orphaned_work_folders_and_half_written_files_are_swept_but_not_the_one_in_use_or_a_young_one()
    {
        var root = Path.Combine(_dir, "video-erase");
        var old = Path.Combine(root, "work-old");
        var keep = Path.Combine(root, "work-keep");
        var young = Path.Combine(root, "work-young");
        foreach (var d in new[] { old, keep, young })
        {
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "full.rgb"), "x");
        }

        var part = Path.Combine(root, "abc.mp4.999999999.2.part.mp4");
        var done = Path.Combine(root, "abc.mp4");
        File.WriteAllText(part, "x");
        File.WriteAllText(done, "x");
        var past = DateTime.UtcNow.AddHours(-3);
        File.SetLastWriteTimeUtc(Path.Combine(old, "full.rgb"), past);
        File.SetLastWriteTimeUtc(Path.Combine(keep, "full.rgb"), past);
        File.SetLastWriteTimeUtc(part, past);

        VideoEraser.SweepOrphans(_dir, keep: "keep", minAge: TimeSpan.FromHours(1));
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(keep));
        Assert.True(Directory.Exists(young));
        Assert.False(File.Exists(part));
        Assert.True(File.Exists(done));

        VideoEraser.SweepOrphans(_dir);
        Assert.False(Directory.Exists(young));
        Assert.False(Directory.Exists(keep));
    }

    [Fact]
    public void Sweep_leaves_the_running_job_of_another_window_alone()
    {
        var root = Path.Combine(_dir, "video-erase");
        var theirs = Path.Combine(root, "work-theirs");
        var gone = Path.Combine(root, "work-gone");
        Directory.CreateDirectory(theirs);
        Directory.CreateDirectory(gone);
        using var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sleep", "30") { UseShellExecute = false })!;
        try
        {
            File.WriteAllText(Path.Combine(theirs, "owner.pid"), other.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.WriteAllText(Path.Combine(gone, "owner.pid"), "999999999");
            var part = Path.Combine(root, $"x.mp4.{other.Id}.abc.part.mp4");
            var stale = Path.Combine(root, "y.mp4.999999999.abc.part.mp4");
            File.WriteAllText(part, "x");
            File.WriteAllText(stale, "x");

            // the dialog of this window closes: no minimum age, as videoErase.cleanup sweeps
            VideoEraser.SweepOrphans(_dir);
            Assert.True(Directory.Exists(theirs));
            Assert.True(File.Exists(part));
            Assert.False(Directory.Exists(gone));
            Assert.False(File.Exists(stale));
        }
        finally
        {
            other.Kill();
        }
    }

    [Fact]
    public void Encoding_keeps_the_codec_family_frame_rate_and_copies_compatible_sound()
    {
        var probe = new VideoProbe(1920, 1080, "30000/1001", 29.97, 10, "hevc", 8_000_000, "aac", "bt709", "bt709", "bt709", "tv");
        var args = VideoEraser.EncodeArguments(probe, "in.mov", 2, 5, 1920, 1080, "out.mp4");
        Assert.Contains("libx265", args);
        Assert.Equal("30000/1001", args[args.IndexOf("-r") + 1]);
        Assert.Equal("copy", args[args.IndexOf("-c:a") + 1]);
        Assert.Equal("bt709", args[args.IndexOf("-colorspace") + 1]);

        var opus = VideoEraser.EncodeArguments(probe with { Codec = "vp9", AudioCodec = "opus" }, "in.webm", 0, 1, 640, 360, "out.mp4");
        Assert.Contains("libx264", opus);
        Assert.Equal("aac", opus[opus.IndexOf("-c:a") + 1]);
        Assert.DoesNotContain("-c:a", VideoEraser.EncodeArguments(probe with { AudioCodec = null }, "in.mov", 0, 1, 640, 360, "out.mp4"));
    }

    [Fact]
    public void Tracking_follows_the_object_with_boxes_and_keeps_the_marked_frames()
    {
        const int W = 64;
        const int H = 48;
        // A 10x10 square that moves 1 pixel to the right on every frame; the fake segmenter finds the square inside the box it is given.
        byte[] SquareAt(int frame)
        {
            var m = new byte[W * H];
            for (var y = 20; y < 30; y++)
            {
                for (var x = 5 + frame; x < 15 + frame; x++)
                {
                    m[(y * W) + x] = 1;
                }
            }

            return m;
        }

        (byte[], int, int) Segment(string path, IReadOnlyList<ErasePoint> points, Rect? box)
        {
            var frame = int.Parse(Path.GetFileNameWithoutExtension(path), CultureInfo.InvariantCulture);
            Assert.NotNull(box);
            var truth = SquareAt(frame);
            var bounds = MaskOps.Bounds(truth, W, H)!.Value;
            Assert.True(box!.X * W <= bounds.X0 + 1 && (box.X + box.W) * W >= bounds.X1, $"the box holds the object on frame {frame}");
            return (truth, W, H);
        }

        var paths = Enumerable.Range(0, 8).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        var userMark = SquareAt(0);
        var masks = MaskTracker.Track(paths, W, H, new[] { (0, userMark) }, Segment);
        Assert.Equal(8, masks.Length);
        Assert.Equal(userMark, masks[0]);
        for (var i = 1; i < 8; i++)
        {
            Assert.Equal(SquareAt(i), masks[i]);
        }
    }
}
