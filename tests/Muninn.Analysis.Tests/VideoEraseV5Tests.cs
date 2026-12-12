using Muninn.Analysis.Erase;
using Muninn.Analysis.Erase.Video;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class VideoEraseV5Tests
{
    private const int W = 120;
    private const int H = 80;

    private static byte[] Square(int cx, int cy, int half)
    {
        var m = new byte[W * H];
        for (var y = Math.Max(0, cy - half); y < Math.Min(H, cy + half); y++)
        {
            for (var x = Math.Max(0, cx - half); x < Math.Min(W, cx + half); x++)
            {
                m[(y * W) + x] = 1;
            }
        }

        return m;
    }

    [Fact]
    public void Given_up_frames_carry_the_nearest_accepted_mask_grown_so_the_person_never_comes_back()
    {
        var good = Square(40, 40, 8);
        var masks = new List<byte[]>();
        var flagged = new bool[12];
        for (var f = 0; f < 12; f++)
        {
            // Frames 0 to 3 accepted, 4 to 11 given up (the checker emptied them), as when the object hides behind somebody.
            masks.Add(f < 4 ? good : new byte[W * H]);
            flagged[f] = f >= 4;
        }

        var bridged = IdentityGuard.Bridge(masks, flagged, W, H);
        for (var f = 0; f < 4; f++)
        {
            Assert.Equal(MaskOps.Count(good), MaskOps.Count(bridged[f]));
        }

        for (var f = 4; f < 12; f++)
        {
            Assert.True(MaskOps.Count(bridged[f]) > MaskOps.Count(good), $"frame {f} must still be erased");
            // The mask still sits on the last accepted place.
            Assert.Equal(1, bridged[f][(40 * W) + 40]);
        }

        // The farther from the last accepted frame the more it is grown, within the limit.
        Assert.True(MaskOps.Count(bridged[11]) >= MaskOps.Count(bridged[4]));
    }

    [Fact]
    public void The_trackers_own_cut_out_is_used_where_it_is_still_where_the_object_was_and_ignored_where_it_jumped()
    {
        // The object hides behind somebody (the check distrusts it) but the tracker keeps following it: 3 px a frame. Then at frame 8 it jumps to another person.
        var accepted = Square(30, 40, 8);
        var masks = new List<byte[]>();
        var raw = new List<byte[]>();
        var flagged = new bool[12];
        for (var f = 0; f < 12; f++)
        {
            masks.Add(f < 2 ? accepted : new byte[W * H]);
            raw.Add(f < 2 ? accepted : f == 8 ? Square(100, 40, 8) : Square(30 + (3 * (f - 1)), 40, 8));
            flagged[f] = f >= 2;
        }

        var bridged = IdentityGuard.Bridge(masks, flagged, W, H, raw);
        // Frame 5: the tracker's mask (centre 42) is used: it covers its own place and not the old one's far side.
        Assert.Equal(1, bridged[5][(40 * W) + 42]);
        Assert.Equal(MaskOps.Count(MaskOps.Dilate(raw[5], W, H, 2)), MaskOps.Count(bridged[5]));
        // Frame 8: the jump to x = 100 is not believed; the previous mask is carried over instead.
        Assert.Equal(0, bridged[8][(40 * W) + 100]);
        Assert.True(MaskOps.Count(bridged[8]) > 0);
    }

    [Fact]
    public void A_short_run_of_empty_masks_between_accepted_frames_is_bridged_but_a_long_one_is_not()
    {
        var good = Square(40, 40, 8);
        var shortGap = new List<byte[]> { good, new byte[W * H], new byte[W * H], good };
        var bridged = IdentityGuard.Bridge(shortGap, new bool[4], W, H);
        Assert.True(MaskOps.Count(bridged[1]) > 0);
        Assert.True(MaskOps.Count(bridged[2]) > 0);

        var longGap = new List<byte[]> { good };
        for (var i = 0; i < 20; i++)
        {
            longGap.Add(new byte[W * H]);
        }

        longGap.Add(good);
        var kept = IdentityGuard.Bridge(longGap, new bool[22], W, H);
        Assert.Equal(0, MaskOps.Count(kept[10]));
    }

    private static PlateRegion Fill(Func<int, int, byte> luma)
    {
        const int s = 80;
        var rgb = new byte[s * s * 3];
        var status = new byte[s * s];
        for (var y = 0; y < s; y++)
        {
            for (var x = 0; x < s; x++)
            {
                var i = (y * s) + x;
                var inHole = x is >= 8 and < 72 && y is >= 8 and < 72;
                var v = inHole ? luma(x, y) : (byte)150;
                rgb[i * 3] = rgb[(i * 3) + 1] = rgb[(i * 3) + 2] = v;
                status[i] = inHole ? (byte)0 : (byte)3;
            }
        }

        return new PlateRegion(0, 0, s, s, rgb, status, new double[3]);
    }

    [Fact]
    public void A_dark_fleck_in_a_calm_fill_is_a_speck_and_texture_is_not()
    {
        var fleck = Fill((x, y) => x is >= 30 and < 38 && y is >= 30 and < 38 ? (byte)40 : (byte)150);
        var palette = FillQuality.Palette(fleck, 80, null);
        var stats = FillQuality.Stats(fleck, palette, 80, 80, null, true);
        Assert.True(stats.Specks.Sum() >= FillQuality.SpeckMin, $"{stats.Specks.Sum()} speck pixels");
        // Leaves, graffiti: a busy fill has no calm ring around its blobs.
        var texture = Fill((x, y) => (byte)(((x / 3) + (y / 3)) % 2 == 0 ? 60 : 200));
        var tStats = FillQuality.Stats(texture, FillQuality.Palette(texture, 80, null), 80, 80, null, true);
        Assert.Equal(0, tStats.Specks.Sum());
    }

    [Fact]
    public void The_gate_paints_a_speck_over_without_replacing_the_whole_cell()
    {
        var region = Fill((x, y) => x is >= 30 and < 38 && y is >= 30 and < 38 ? (byte)40 : (byte)150);
        var source = new GateSource
        {
            Frames = 1,
            Width = 80,
            Height = 80,
            Warp = new TranslationWarp(new (double, double)[1]),
            Current = _ => region,
            Alternate = _ => null,
            RunAlternate = _ => Task.FromResult(false),
            FindSpecks = true,
        };
        var selection = FillGateRunner.RunAsync(source, CancellationToken.None).GetAwaiter().GetResult();
        Assert.NotNull(selection[0]);
        Assert.True(selection[0]!.Changed);
        Assert.NotNull(selection[0]!.SpeckPixels);
        Assert.All(selection[0]!.Soft, v => Assert.Equal(0f, v));
        FillGateRunner.RemoveSpecks(region, selection[0]!.SpeckPixels!);
        Assert.InRange(region.Rgb[((34 * 80) + 34) * 3], 130, 160);
    }

    [Fact]
    public void Specks_of_the_plate_that_few_frames_agree_on_are_found_and_painted_over_from_their_surroundings()
    {
        var region = Fill((x, y) => x is >= 30 and < 38 && y is >= 30 and < 38 ? (byte)40 : (byte)150);
        // The fleck was rebuilt by the plate (status 1) from a handful of frames: thin agreement.
        for (var i = 0; i < region.Status.Length; i++)
        {
            if (region.Status[i] == 0)
            {
                region.Status[i] = 1;
            }
        }

        var share = Enumerable.Repeat((byte)60, region.Status.Length).ToArray();
        var thin = region with { Share = share };
        var stats = FillQuality.Stats(thin, FillQuality.Palette(thin, 80, null), 80, 80, null, true);
        Assert.NotNull(stats.SpeckPixels);
        FillGateRunner.RemoveSpecks(thin, stats.SpeckPixels!);
        Assert.InRange(thin.Rgb[((34 * 80) + 34) * 3], 140, 160);
    }

    private static (double R, double G, double B) Tex(double x, double y)
    {
        return (128 + (60 * Math.Sin(x / 5.0) * Math.Cos(y / 7.0)), 120 + (50 * Math.Cos((x + y) / 6.0)), 110 + (45 * Math.Sin((y / 4.0) + (x / 9.0))));
    }

    [Fact]
    public void Tile_alignment_takes_out_the_error_of_a_camera_model_that_is_a_couple_of_pixels_off()
    {
        // The camera pans 1 px per frame; the model says 1 px per frame too, but its every frame is 2 px off in x and 1.5 px in y (parallax a plane model cannot follow).
        const int n = 30;
        const int reference = 15;
        const int w = 200;
        const int h = 100;
        var frames = new List<byte[]>();
        var holes = new List<byte[]>();
        var matrices = new List<double[]>();
        for (var f = 0; f < n; f++)
        {
            var rgb = new byte[w * h * 3];
            var mask = new byte[w * h];
            var shift = f - reference;
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var (r, g, b) = Tex(x + shift, y);
                    var i = ((y * w) + x) * 3;
                    rgb[i] = (byte)Math.Clamp((int)Math.Round(r), 0, 255);
                    rgb[i + 1] = (byte)Math.Clamp((int)Math.Round(g), 0, 255);
                    rgb[i + 2] = (byte)Math.Clamp((int)Math.Round(b), 0, 255);
                }
            }

            var cx = 20 + (5 * f);
            for (var y = 40; y < 60; y++)
            {
                for (var x = Math.Max(0, cx - 8); x < Math.Min(w, cx + 8); x++)
                {
                    mask[(y * w) + x] = 1;
                    rgb[(((y * w) + x) * 3)] = 230;
                }
            }

            frames.Add(rgb);
            holes.Add(MaskOps.Dilate(mask, w, h, 2));
            // reference -> frame: p = r - shift ... the picture content at reference x sits at x - shift in the frame; the model adds its own error for every frame but the reference.
            var err = f == reference ? 0 : 1;
            matrices.Add(new[] { 1.0, 0, -shift + (2.0 * err), 0, 1.0, -1.5 * err, 0, 0, 1 });
        }

        double Error(bool refine)
        {
            var plate = new CleanPlate(new MemoryFrameStore(w, h, frames), i => holes[i], new HomographyWarp(matrices), new PlateOptions { KeepDistance = 0, Samples = 30, RefineAlignment = refine }, null, null, null, null, reference);
            var region = plate.Fill(reference)!;
            double sum = 0;
            var count = 0;
            for (var y = 0; y < region.Height; y++)
            {
                for (var x = 0; x < region.Width; x++)
                {
                    var gx = region.X0 + x;
                    var gy = region.Y0 + y;
                    var i = (y * region.Width) + x;
                    if (holes[reference][(gy * w) + gx] == 0 || region.Status[i] != 1)
                    {
                        continue;
                    }

                    var (r, g, b) = Tex(gx, gy);
                    sum += (Math.Abs(region.Rgb[i * 3] - r) + Math.Abs(region.Rgb[(i * 3) + 1] - g) + Math.Abs(region.Rgb[(i * 3) + 2] - b)) / 3;
                    count++;
                }
            }

            return count < 50 ? 999 : sum / count;
        }

        var without = Error(false);
        var with = Error(true);
        Assert.True(with < 6, $"with tile alignment the error is {with:0.0}");
        Assert.True(with < without, $"without {without:0.0}, with {with:0.0}");
    }

    [Fact]
    public void Plate_caches_are_bounded_by_bytes_not_only_by_frames()
    {
        var options = new PlateOptions();
        var frame4k = 3840L * 2160 * 3;
        var frameHd = 1920L * 1080 * 3;
        var cached4k = CleanPlate.CacheLimit(options.Window, 128, options.CacheBudget, 0.6, frame4k);
        Assert.True(cached4k * frame4k <= options.CacheBudget * 0.6, "4K frames stay within their share of the budget");
        Assert.True(cached4k >= 4);
        Assert.Equal(128, CleanPlate.CacheLimit(options.Window, 128, options.CacheBudget, 0.6, frameHd));
        var masks4k = CleanPlate.CacheLimit(options.Window, 260, options.CacheBudget, 0.2, 3840L * 2160);
        Assert.True((cached4k * frame4k) + (2 * masks4k * 3840L * 2160) <= options.CacheBudget);
    }
}
