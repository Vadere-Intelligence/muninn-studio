using Muninn.Analysis.Erase;
using Muninn.Analysis.Erase.Video;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class VideoEraseV4Tests
{
    private const int W = 200;
    private const int H = 100;

    /// <summary>A smooth texture of the reference picture (no resampling error however it is warped).</summary>
    private static (double R, double G, double B) Texture(double x, double y)
    {
        return (
            128 + (60 * Math.Sin(x / 7.0) * Math.Cos(y / 11.0)),
            120 + (50 * Math.Cos((x + y) / 9.0)),
            110 + (45 * Math.Sin(y / 6.0 + (x / 25.0))));
    }

    private static byte Clamp(double v)
    {
        return (byte)Math.Clamp((int)Math.Round(v), 0, 255);
    }

    private static void Square(byte[] rgb, byte[] mask, int cx, int cy, int half, (byte R, byte G, byte B) colour)
    {
        for (var y = Math.Max(0, cy - half); y < Math.Min(H, cy + half); y++)
        {
            for (var x = Math.Max(0, cx - half); x < Math.Min(W, cx + half); x++)
            {
                var i = ((y * W) + x) * 3;
                rgb[i] = colour.R;
                rgb[i + 1] = colour.G;
                rgb[i + 2] = colour.B;
                mask[(y * W) + x] = 1;
            }
        }
    }

    [Fact]
    public void Homography_warp_inverts_itself_and_scales_with_the_picture()
    {
        var m = new[] { 1.1, 0.05, 12.0, -0.04, 1.08, -7.0, 0.0001, -0.00005, 1.0 };
        var warp = new HomographyWarp(new[] { m });
        var (fx, fy) = warp.ToFrame(0, 40, 30);
        var (rx, ry) = warp.ToReference(0, fx, fy);
        Assert.Equal(40, rx, 6);
        Assert.Equal(30, ry, 6);

        // The same model for pictures twice as big maps twice the point to twice the place.
        var big = warp.Scaled(2);
        var (bx, by) = big.ToFrame(0, 80, 60);
        Assert.Equal(fx * 2, bx, 6);
        Assert.Equal(fy * 2, by, 6);
    }

    [Fact]
    public void Plate_follows_a_zoom_with_a_homography_where_a_translation_cannot()
    {
        // A camera that zooms in by 20 % over 40 frames while a square walks across the picture.
        const int n = 40;
        var frames = new List<byte[]>();
        var hole = new List<byte[]>();
        var matrices = new List<double[]>();
        for (var f = 0; f < n; f++)
        {
            var z = 1.0 + (0.2 * f / (n - 1));
            var rgb = new byte[W * H * 3];
            for (var y = 0; y < H; y++)
            {
                for (var x = 0; x < W; x++)
                {
                    var (r, g, b) = Texture(100 + ((x - 100) / z), 50 + ((y - 50) / z));
                    var i = ((y * W) + x) * 3;
                    rgb[i] = Clamp(r);
                    rgb[i + 1] = Clamp(g);
                    rgb[i + 2] = Clamp(b);
                }
            }

            var mask = new byte[W * H];
            Square(rgb, mask, 25 + (4 * f), 15, 8, (230, 20, 20));
            frames.Add(rgb);
            hole.Add(MaskOps.Dilate(mask, W, H, 2));
            // reference -> frame: p = centre + z (r - centre)
            matrices.Add(new[] { z, 0, 100 - (100 * z), 0, z, 50 - (50 * z), 0, 0, 1 });
        }

        double Error(IFrameWarp warp, out double trusted)
        {
            var plate = new CleanPlate(new MemoryFrameStore(W, H, frames), i => hole[i], warp, new PlateOptions { KeepDistance = 0, Samples = 40 });
            var region = plate.Fill(30)!;
            double sum = 0;
            var count = 0;
            var all = 0;
            for (var y = 0; y < region.Height; y++)
            {
                for (var x = 0; x < region.Width; x++)
                {
                    var gx = region.X0 + x;
                    var gy = region.Y0 + y;
                    if (hole[30][(gy * W) + gx] == 0)
                    {
                        continue;
                    }

                    all++;
                    var i = (y * region.Width) + x;
                    if (region.Status[i] != 1)
                    {
                        continue;
                    }

                    var z = 1.0 + (0.2 * 30 / (n - 1));
                    var (r, g, b) = Texture(100 + ((gx - 100) / z), 50 + ((gy - 50) / z));
                    sum += (Math.Abs(region.Rgb[i * 3] - r) + Math.Abs(region.Rgb[(i * 3) + 1] - g) + Math.Abs(region.Rgb[(i * 3) + 2] - b)) / 3;
                    count++;
                }
            }

            trusted = all == 0 ? 0 : count / (double)all;
            return count == 0 ? 999 : sum / count;
        }

        var withHomography = Error(new HomographyWarp(matrices), out var trustedHomography);
        var withTranslation = Error(new TranslationWarp(new (double, double)[n]), out var trustedTranslation);
        Assert.True(trustedHomography > 0.8, $"the plate trusts {trustedHomography:P0} of the hole with the homography");
        Assert.InRange(withHomography, 0, 5);
        Assert.True(withTranslation > 2 * withHomography || trustedTranslation < trustedHomography - 0.3, $"translation {withTranslation:0.0} (trusted {trustedTranslation:P0}) vs homography {withHomography:0.0}");
    }

    [Fact]
    public void Plate_never_samples_a_slow_second_mover_that_is_left_out_by_the_detector()
    {
        // The removed square crosses the picture quickly; another person, dark red, creeps through the same spot for most of the clip.
        const int n = 48;
        var frames = new List<byte[]>();
        var hole = new List<byte[]>();
        var persons = new List<byte[]>();
        var background = new byte[W * H * 3];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var (r, g, b) = Texture(x, y);
                var i = ((y * W) + x) * 3;
                background[i] = Clamp(r);
                background[i + 1] = Clamp(g);
                background[i + 2] = Clamp(b);
            }
        }

        for (var f = 0; f < n; f++)
        {
            var rgb = (byte[])background.Clone();
            var person = new byte[W * H];
            // the slow person: 22 px wide, moves 0.6 px per frame, around x = 100
            Square(rgb, person, 92 + (f * 6 / 10), 50, 11, (120, 20, 30));
            var mask = new byte[W * H];
            Square(rgb, mask, 20 + (4 * f), 50, 8, (30, 200, 30));
            frames.Add(rgb);
            hole.Add(MaskOps.Dilate(mask, W, H, 2));
            persons.Add(MaskOps.Dilate(person, W, H, 3));
        }

        var shift = new (double, double)[n];
        double Contamination(bool detected)
        {
            var plate = new CleanPlate(new MemoryFrameStore(W, H, frames), i => hole[i], new TranslationWarp(shift), new PlateOptions { KeepDistance = 0 }, null, detected ? (i => persons[i]) : null);
            // The target frame's hole is where the walker is at frame 21: x about 104, right on the slow person's path.
            var region = plate.Fill(21)!;
            var worst = 0.0;
            for (var y = 0; y < region.Height; y++)
            {
                for (var x = 0; x < region.Width; x++)
                {
                    var gx = region.X0 + x;
                    var gy = region.Y0 + y;
                    var i = (y * region.Width) + x;
                    if (hole[21][(gy * W) + gx] == 0 || region.Status[i] is 0 or 3)
                    {
                        continue;
                    }

                    var p = ((gy * W) + gx) * 3;
                    for (var c = 0; c < 3; c++)
                    {
                        worst = Math.Max(worst, Math.Abs(region.Rgb[(i * 3) + c] - background[p + c]));
                    }
                }
            }

            return worst;
        }

        Assert.InRange(Contamination(detected: true), 0, 6);
    }

    [Fact]
    public void Plate_finds_a_background_that_only_a_few_frames_of_the_whole_clip_show()
    {
        // 100 frames to clean (a square sits on the spot) and 150 extra frames of the rest of the clip in which a person covers the spot, except for 6 frames.
        const int targets = 100;
        const int total = 250;
        var background = new byte[W * H * 3];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var (r, g, b) = Texture(x, y);
                var i = ((y * W) + x) * 3;
                background[i] = Clamp(r);
                background[i + 1] = Clamp(g);
                background[i + 2] = Clamp(b);
            }
        }

        var frames = new List<byte[]>();
        var hole = new List<byte[]>();
        var persons = new List<byte[]>();
        for (var f = 0; f < total; f++)
        {
            var rgb = (byte[])background.Clone();
            var mask = new byte[W * H];
            var person = new byte[W * H];
            if (f < targets)
            {
                Square(rgb, mask, 100, 50, 10, (30, 200, 30));
            }
            else if (f is < 160 or > 165)
            {
                Square(rgb, person, 100, 50, 18, (200, 120, 20));
            }

            frames.Add(rgb);
            hole.Add(f < targets ? MaskOps.Dilate(mask, W, H, 2) : new byte[W * H]);
            persons.Add(MaskOps.Dilate(person, W, H, 3));
        }

        var plate = new CleanPlate(new MemoryFrameStore(W, H, frames), i => hole[i], new TranslationWarp(new (double, double)[total]), new PlateOptions { KeepDistance = 0, Samples = 32 }, null, i => persons[i], null, targets);
        var region = plate.Fill(10)!;
        var good = 0;
        var inHole = 0;
        double worst = 0;
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < region.Width; x++)
            {
                var gx = region.X0 + x;
                var gy = region.Y0 + y;
                if (hole[10][(gy * W) + gx] == 0)
                {
                    continue;
                }

                inHole++;
                var i = (y * region.Width) + x;
                if (region.Status[i] == 1)
                {
                    good++;
                    var p = ((gy * W) + gx) * 3;
                    worst = Math.Max(worst, Math.Abs(region.Rgb[i * 3] - background[p]));
                }
            }
        }

        Assert.True(good > 0.9 * inHole, $"only {good} of {inHole} pixels rebuilt from the few frames that show the spot");
        Assert.InRange(worst, 0, 4);
    }

    [Fact]
    public void Extra_frames_are_spread_outside_the_range_and_capped()
    {
        var extras = SceneExtras.Plan(100, 50, 400, 20);
        Assert.InRange(extras.Count, 15, 20);
        Assert.All(extras, f => Assert.False(f >= 100 && f < 150));
        Assert.Equal(extras.OrderBy(f => f).ToList(), extras);
        Assert.Contains(extras, f => f < 100);
        Assert.Contains(extras, f => f >= 150);
        Assert.Empty(SceneExtras.Plan(0, 400, 400));
    }

    [Fact]
    public void Quality_gate_prefers_the_first_fill_unless_another_is_clearly_better()
    {
        Assert.Equal(0, FillQuality.Choose(new[] { 0.4, 0.2, 0.5 }));
        Assert.Equal(1, FillQuality.Choose(new[] { 1.6, 0.3, 0.55 }));
        Assert.Equal(2, FillQuality.Choose(new[] { 2.4, 1.8, 0.55 }));
        // A bad fill gives way even to a slightly better one.
        Assert.Equal(1, FillQuality.Choose(new[] { 1.5, 1.2 }));
        // Ties stay with the earlier candidate.
        Assert.Equal(0, FillQuality.Choose(new[] { 0.5, 0.5 }));
    }

    private static PlateRegion Region(int size, Func<int, int, (byte, byte, byte, byte)> pixel)
    {
        var rgb = new byte[size * size * 3];
        var status = new byte[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var (r, g, b, s) = pixel(x, y);
                var i = (y * size) + x;
                rgb[i * 3] = r;
                rgb[(i * 3) + 1] = g;
                rgb[(i * 3) + 2] = b;
                status[i] = s;
            }
        }

        return new PlateRegion(0, 0, size, size, rgb, status, new double[3]);
    }

    [Fact]
    public void Colours_that_do_not_occur_around_the_hole_are_outliers_and_the_soft_fill_is_not()
    {
        // A grey wall around a hole; the engine filled it dark red (the torn patch of v3).
        bool InHole(int x, int y) => x is >= 16 and < 48 && y is >= 16 and < 48;
        var torn = Region(64, (x, y) => InHole(x, y) ? ((byte)120, (byte)20, (byte)30, (byte)0) : ((byte)170, (byte)172, (byte)168, (byte)3));
        var palette = FillQuality.Palette(torn, 64, null);
        var stats = FillQuality.Stats(torn, palette, 64, 64);
        var cell = ((24 / FillQuality.Cell) * stats.CellsX) + (24 / FillQuality.Cell);
        Assert.True(stats.Count[cell] >= FillQuality.MinCellPixels);
        Assert.Equal(stats.Count[cell], stats.Outliers[cell]);
        Assert.True(FillQuality.Score(stats.Count[cell], stats.Outliers[cell], 0, stats.Local[cell]) > FillQuality.BadScore);

        var soft = FillQuality.SoftFill(torn);
        var softStats = FillQuality.Stats(soft, palette, 64, 64);
        Assert.Equal(0, softStats.Outliers[cell]);
        Assert.InRange(soft.Rgb[((32 * 64) + 32) * 3], 165, 175);
        // The real picture is untouched.
        Assert.Equal(170, soft.Rgb[0]);
    }

    [Fact]
    public void Gate_swaps_a_bad_cell_for_the_soft_fill_and_keeps_a_good_one()
    {
        bool InHole(int x, int y) => x is >= 16 and < 48 && y is >= 16 and < 48;
        PlateRegion Make(bool torn)
        {
            return Region(64, (x, y) => InHole(x, y) ? (torn && x < 32 ? ((byte)120, (byte)20, (byte)30, (byte)0) : ((byte)168, (byte)170, (byte)166, (byte)0)) : ((byte)170, (byte)172, (byte)168, (byte)3));
        }

        var frames = new[] { Make(true), Make(true), Make(true) };
        var source = new GateSource
        {
            Frames = 3,
            Width = 64,
            Height = 64,
            Warp = new TranslationWarp(new (double, double)[3]),
            Current = f => frames[f],
            Alternate = _ => null,
            RunAlternate = _ => Task.FromResult(false),
        };
        var selection = FillGateRunner.RunAsync(source, CancellationToken.None).GetAwaiter().GetResult();
        var sel = selection[1];
        Assert.NotNull(sel);
        Assert.True(sel!.Changed);
        Assert.False(sel.Flagged);

        var region = Make(true);
        var soft = FillQuality.SoftFill(region);
        FillGateRunner.Apply(region, null, soft, sel, 64, 64);
        // The dark red left half of the hole is gone, the grey right half stays what it was.
        var left = region.Rgb[((32 * 64) + 20) * 3];
        var right = region.Rgb[((32 * 64) + 44) * 3];
        Assert.InRange(left, 150, 175);
        Assert.InRange(right, 160, 175);
    }

    [Fact]
    public void Gate_reports_a_frame_whose_hole_is_mostly_the_soft_fill()
    {
        bool InHole(int x, int y) => x is >= 16 and < 48 && y is >= 16 and < 48;
        PlateRegion Torn()
        {
            return Region(64, (x, y) => InHole(x, y) ? ((byte)120, (byte)20, (byte)30, (byte)0) : ((byte)170, (byte)172, (byte)168, (byte)3));
        }

        var frames = new[] { Torn(), Torn(), Torn() };
        var source = new GateSource
        {
            Frames = 3,
            Width = 64,
            Height = 64,
            Warp = new TranslationWarp(new (double, double)[3]),
            Current = f => frames[f],
            Alternate = _ => null,
            RunAlternate = _ => Task.FromResult(false),
        };
        var selection = FillGateRunner.RunAsync(source, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(selection[1]!.Flagged, "a hole that is nearly all soft fill is not a natural picture: the user is told");
    }

    [Fact]
    public void Seam_match_takes_a_pale_ring_out_of_a_generative_fill()
    {
        // A mid-grey picture whose hole was filled 25 levels too pale.
        bool InHole(int x, int y) => x is >= 20 and < 80 && y is >= 20 and < 80;
        var region = Region(100, (x, y) => InHole(x, y) ? ((byte)145, (byte)145, (byte)145, (byte)0) : ((byte)120, (byte)120, (byte)120, (byte)3));
        var weight = new float[100 * 100];
        for (var i = 0; i < weight.Length; i++)
        {
            weight[i] = region.Status[i] == 0 ? 1f : 0f;
        }

        var real = new byte[100 * 100 * 3];
        Array.Fill(real, (byte)120);
        VideoFinish.MatchSeam(region, weight, real, 100, 100, new double[3]);
        // Next to the edge the step is gone; far inside the fill keeps most of its own tone.
        Assert.InRange(region.Rgb[((50 * 100) + 22) * 3], 118, 128);
        Assert.InRange(region.Rgb[((50 * 100) + 50) * 3], 128, 146);
    }
}
