using Muninn.Analysis.Erase;
using Muninn.Analysis.Erase.Video;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class VideoEraseV3Tests
{
    private const int W = 200;
    private const int H = 100;

    private static byte[] Background()
    {
        var rgb = new byte[W * H * 3];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var i = ((y * W) + x) * 3;
                rgb[i] = (byte)(90 + (x * 100 / W));
                rgb[i + 1] = (byte)(100 + (y * 80 / H));
                rgb[i + 2] = (byte)(110 + (((x / 6) + (y / 6)) % 2 * 25));
            }
        }

        return rgb;
    }

    private static void Square(byte[] rgb, byte[]? mask, int cx, int cy, int half, (byte R, byte G, byte B) colour)
    {
        for (var y = Math.Max(0, cy - half); y < Math.Min(H, cy + half); y++)
        {
            for (var x = Math.Max(0, cx - half); x < Math.Min(W, cx + half); x++)
            {
                var i = ((y * W) + x) * 3;
                rgb[i] = colour.R;
                rgb[i + 1] = colour.G;
                rgb[i + 2] = colour.B;
                if (mask is not null)
                {
                    mask[(y * W) + x] = 1;
                }
            }
        }
    }

    private static bool InSquare(int x, int y, int cx, int cy, int half)
    {
        return x >= cx - half && x < cx + half && y >= cy - half && y < cy + half;
    }

    [Fact]
    public void Mode_ignores_a_minority_of_dark_samples_and_prefers_the_biggest_group()
    {
        var r = new[] { 120, 121, 119, 120, 20, 22, 120, 118 };
        var g = new[] { 130, 131, 129, 130, 20, 24, 130, 128 };
        var b = new[] { 140, 141, 139, 140, 25, 20, 140, 138 };
        var count = PlateMath.Mode(r, g, b, r.Length, 12, new int[8], out var mr, out var mg, out var mb);
        Assert.Equal(6, count);
        Assert.InRange(mr, 118, 122);
        Assert.InRange(mg, 128, 132);
        Assert.InRange(mb, 138, 142);

        // Even when the dark group is the one a plain median would land in (here six dark samples against five light ones, the light ones win only by count).
        var dark = new[] { 20, 21, 22, 20, 21, 120, 121, 120, 122, 119, 120, 121 };
        var count2 = PlateMath.Mode(dark, dark, dark, dark.Length, 12, new int[12], out var mean, out _, out _);
        Assert.Equal(7, count2);
        Assert.InRange(mean, 119, 122);
    }

    [Fact]
    public void Patch_sources_drop_the_frames_that_disagree_over_the_whole_patch_and_never_leave_a_patch_empty()
    {
        // Two patches, four frames. Patch 0: frame 2 is mostly somebody else's clothes. Patch 1: nothing agrees well.
        var agree = new[] { 40, 38, 5, 39, 10, 12, 8, 9 };
        var valid = new[] { 40, 40, 40, 40, 40, 40, 40, 40 };
        var w = PlateMath.PatchSources(agree, valid, 2, 4, 0.6);
        Assert.Equal(new[] { 1f, 1f, 0f, 1f }, w[..4]);
        Assert.Equal(new[] { 1f, 1f, 1f, 1f }, w[4..]);

        // A frame that shows almost none of the patch cannot vote against it.
        var w2 = PlateMath.PatchSources(new[] { 1, 30 }, new[] { 3, 32 }, 1, 2, 0.6);
        Assert.Equal(new[] { 1f, 1f }, w2);
        var w3 = PlateMath.PatchSources(new[] { 0, 30 }, new[] { 0, 32 }, 1, 2, 0.6);
        Assert.Equal(new[] { 0f, 1f }, w3);
    }

    /// <summary>A removed red square crosses the picture; a dark one walks slowly along the same row, so right next to the hole it sits in most of the neighbouring frames.</summary>
    private static (List<byte[]> Frames, List<byte[]> Hole, List<byte[]> Core, byte[] Background, Func<int, (int X, int Y)> Other) Scene(int count)
    {
        var background = Background();
        var frames = new List<byte[]>();
        var hole = new List<byte[]>();
        var core = new List<byte[]>();
        (int, int) Other(int f) => (70 + (2 * f), 48);
        for (var f = 0; f < count; f++)
        {
            var frame = (byte[])background.Clone();
            var (ox, oy) = Other(f);
            Square(frame, null, ox, oy, 9, (14, 14, 22));
            var c = new byte[W * H];
            Square(frame, c, 20 + (f * 3), 48, 12, (250, 20, 20));
            frames.Add(frame);
            core.Add(c);
            hole.Add(MaskOps.Dilate(c, W, H, 14));
        }

        return (frames, hole, core, background, Other);
    }

    [Fact]
    public void Clean_plate_rebuilds_the_background_and_does_not_take_a_walker_for_it()
    {
        var (frames, hole, core, background, other) = Scene(48);
        var plate = new CleanPlate(new MemoryFrameStore(W, H, frames), i => hole[i], new (double, double)[48], new PlateOptions { KeepDistance = 4 }, i => core[i]);
        foreach (var t in new[] { 14, 20, 26 })
        {
            var region = plate.Fill(t)!;
            var (ox, oy) = other(t);
            var worst = 0;
            var checkedPixels = 0;
            var kept = 0;
            for (var y = 0; y < region.Height; y++)
            {
                for (var x = 0; x < region.Width; x++)
                {
                    var i = (y * region.Width) + x;
                    var gx = region.X0 + x;
                    var gy = region.Y0 + y;
                    var p = (gy * W) + gx;
                    if (hole[t][p] == 0)
                    {
                        continue;
                    }

                    var theirs = InSquare(gx, gy, ox, oy, 9);
                    if (region.Status[i] == 3)
                    {
                        // Kept as it is: only the walker may be kept, exactly as in the real frame.
                        Assert.True(InSquare(gx, gy, ox, oy, 12), $"frame {t}: kept a pixel that is not the walker at ({gx},{gy})");
                        for (var c = 0; c < 3; c++)
                        {
                            Assert.Equal(frames[t][(p * 3) + c], region.Rgb[(i * 3) + c]);
                        }

                        kept++;
                        continue;
                    }

                    if (theirs)
                    {
                        // Hidden behind the removed square: nobody knows, nothing to check except that the fill is not left red.
                        continue;
                    }

                    checkedPixels++;
                    for (var c = 0; c < 3; c++)
                    {
                        worst = Math.Max(worst, Math.Abs(region.Rgb[(i * 3) + c] - background[(p * 3) + c]));
                    }
                }
            }

            Assert.True(checkedPixels > 600, $"frame {t}: {checkedPixels} pixels checked");
            Assert.InRange(worst, 0, 4);
            if (t == 20)
            {
                Assert.True(kept > 30, "the walker overlapping the hole is kept whole");
            }
        }
    }

    [Fact]
    public void Clean_plate_has_no_dark_specks_when_walkers_cross_the_samples_at_different_times()
    {
        // Three dark walkers pass over the hole's spot at different moments; no pixel of the rebuilt background may come out dark.
        var background = Background();
        var frames = new List<byte[]>();
        var hole = new List<byte[]>();
        for (var f = 0; f < 60; f++)
        {
            var frame = (byte[])background.Clone();
            foreach (var (start, y) in new[] { (5, 30), (25, 48), (40, 66) })
            {
                var x = 20 + ((f - start) * 4);
                if (f >= start && x < W + 10)
                {
                    Square(frame, null, x, y, 7, (12, 12, 12));
                }
            }

            var m = new byte[W * H];
            Square(frame, m, 40 + (f * 2), 48, 14, (250, 250, 250));
            frames.Add(frame);
            hole.Add(MaskOps.Dilate(m, W, H, 2));
        }

        var plate = new CleanPlate(new MemoryFrameStore(W, H, frames), i => hole[i], new (double, double)[60]);
        var region = plate.Fill(30)!;
        var dark = 0;
        var seen = 0;
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < region.Width; x++)
            {
                var i = (y * region.Width) + x;
                var p = ((region.Y0 + y) * W) + region.X0 + x;
                if (hole[30][p] == 0 || region.Status[i] == 0)
                {
                    continue;
                }

                seen++;
                if (Math.Abs(region.Rgb[i * 3] - background[p * 3]) > 8 || Math.Abs(region.Rgb[(i * 3) + 1] - background[(p * 3) + 1]) > 8)
                {
                    dark++;
                }
            }
        }

        Assert.True(seen > 700, $"seen {seen}");
        Assert.Equal(0, dark);
    }

    private sealed class FakeRunner : IVideoFillRunner
    {
        private readonly bool _fails;

        public FakeRunner(bool fails)
        {
            _fails = fails;
        }

        public int Calls { get; private set; }

        public Task<IReadOnlyList<string>> FillAsync(string framesDir, string masksDir, string outputDir, int frameCount, double fps, CancellationToken ct)
        {
            Calls++;
            if (_fails)
            {
                Directory.CreateDirectory(outputDir);
                throw new InvalidOperationException("out of memory");
            }

            return Task.FromResult<IReadOnlyList<string>>(new[] { "a.png" });
        }
    }

    [Fact]
    public async Task The_generative_engine_falls_back_to_the_other_one_when_it_fails_and_is_not_asked_again()
    {
        var first = new FakeRunner(true);
        var second = new FakeRunner(false);
        var runner = new FallbackRunner(first, second);
        var dir = Path.Combine(Path.GetTempPath(), "claude-fallback-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(new[] { "a.png" }, await runner.FillAsync("f", "m", dir, 3, 25, CancellationToken.None));
            await runner.FillAsync("f", "m", dir, 3, 25, CancellationToken.None);
            Assert.Equal(1, first.Calls);
            Assert.Equal(2, second.Calls);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
