using Muninn.Analysis.Erase;
using Muninn.Analysis.Erase.Video;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class VideoEraseV2Tests
{
    private const int W = 160;
    private const int H = 96;

    private static byte[] Background()
    {
        var rgb = new byte[W * H * 3];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var i = ((y * W) + x) * 3;
                rgb[i] = (byte)(60 + (x * 120 / W));
                rgb[i + 1] = (byte)(80 + (y * 100 / H));
                rgb[i + 2] = (byte)(100 + (((x / 8) + (y / 8)) % 2 * 30));
            }
        }

        return rgb;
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
                if (mask is not null)
                {
                    mask[(y * W) + x] = 1;
                }
            }
        }
    }

    [Fact]
    public void Clean_plate_rebuilds_the_background_behind_a_moving_square()
    {
        var background = Background();
        var frames = new List<byte[]>();
        var masks = new List<byte[]>();
        for (var f = 0; f < 30; f++)
        {
            var frame = (byte[])background.Clone();
            var mask = new byte[W * H];
            Square(frame, mask, 20 + (f * 4), 48, 12, (250, 20, 20));
            frames.Add(frame);
            masks.Add(MaskOps.Dilate(mask, W, H, 2));
        }

        var plate = new CleanPlate(new MemoryFrameStore(W, H, frames), i => masks[i], new (double, double)[30]);
        var region = plate.Fill(15)!;
        var worst = 0;
        var inside = 0;
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < region.Width; x++)
            {
                var i = (y * region.Width) + x;
                var p = ((region.Y0 + y) * W) + region.X0 + x;
                if (masks[15][p] == 0)
                {
                    continue;
                }

                inside++;
                Assert.Equal(1, region.Status[i]);
                for (var c = 0; c < 3; c++)
                {
                    worst = Math.Max(worst, Math.Abs(region.Rgb[(i * 3) + c] - background[(p * 3) + c]));
                }
            }
        }

        Assert.True(inside > 400);
        Assert.InRange(worst, 0, 3);
    }

    [Fact]
    public void Clean_plate_ignores_somebody_passing_behind_for_a_frame_or_two_and_follows_a_panning_camera()
    {
        // A wide scene viewed through a window that pans two pixels per frame; a square sits still and is removed; a blue square passes over the hole once.
        var wide = new byte[(W + 100) * H * 3];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W + 100; x++)
            {
                var i = ((y * (W + 100)) + x) * 3;
                wide[i] = (byte)((x * 7) % 200);
                wide[i + 1] = (byte)((y * 5) % 200);
                wide[i + 2] = (byte)(((x * 3) + (y * 11)) % 200);
            }
        }

        var frames = new List<byte[]>();
        var masks = new List<byte[]>();
        var shift = new (double, double)[20];
        for (var f = 0; f < 20; f++)
        {
            var frame = new byte[W * H * 3];
            for (var y = 0; y < H; y++)
            {
                Buffer.BlockCopy(wide, ((y * (W + 100)) + (f * 2)) * 3, frame, y * W * 3, W * 3);
            }

            shift[f] = (-2.0 * f, 0);
            var mask = new byte[W * H];
            // The removed object moves across the picture; its place on screen changes each frame.
            Square(frame, mask, 30 + (f * 5), 50, 10, (255, 0, 0));
            if (f == 9)
            {
                Square(frame, null!, 80, 50, 8, (0, 0, 255));
            }

            frames.Add(frame);
            masks.Add(MaskOps.Dilate(mask, W, H, 2));
        }

        var plate = new CleanPlate(new MemoryFrameStore(W, H, frames), i => masks[i], shift);
        var region = plate.Fill(10)!;
        var wrong = 0;
        var count = 0;
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < region.Width; x++)
            {
                var p = ((region.Y0 + y) * W) + region.X0 + x;
                if (masks[10][p] == 0)
                {
                    continue;
                }

                count++;
                var i = (y * region.Width) + x;
                var truth = (((region.Y0 + y) * (W + 100)) + region.X0 + x + 20) * 3;
                if (region.Status[i] == 0 || Math.Abs(region.Rgb[i * 3] - wide[truth]) > 12 || Math.Abs(region.Rgb[(i * 3) + 2] - wide[truth + 2]) > 12)
                {
                    wrong++;
                }
            }
        }

        Assert.True(count > 300);
        Assert.True(wrong < count * 0.03, $"{wrong} of {count} pixels wrong");
    }

    [Fact]
    public void Pixels_no_frame_ever_shows_are_left_for_the_other_fill()
    {
        var frames = new List<byte[]>();
        var masks = new List<byte[]>();
        for (var f = 0; f < 6; f++)
        {
            var frame = Background();
            var mask = new byte[W * H];
            Square(frame, mask, 80, 48, 14, (250, 20, 20));
            frames.Add(frame);
            masks.Add(mask);
        }

        var region = new CleanPlate(new MemoryFrameStore(W, H, frames), i => masks[i], new (double, double)[6]).Fill(3)!;
        Assert.Contains((byte)0, region.Status);
        Assert.DoesNotContain((byte)1, region.Status);
        CleanPlate.Diffuse(region);
        var centre = (((48 - region.Y0) * region.Width) + (80 - region.X0)) * 3;
        Assert.InRange(region.Rgb[centre], 40, 200);
    }

    [Fact]
    public void Global_motion_finds_a_pan_and_ignores_a_static_camera()
    {
        var wide = new byte[(W + 60) * H];
        var rng = new Random(3);
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W + 60; x++)
            {
                // Smooth value noise (random 6 pixel cells, interpolated) plus a little grain: no repeating pattern to confuse the search.
                var gx = x / 6.0;
                var gy = y / 6.0;
                double Cell(int cx, int cy) => ((cx * 73856093) ^ (cy * 19349663)) % 200;
                var fx = gx - Math.Floor(gx);
                var fy = gy - Math.Floor(gy);
                var cx0 = (int)Math.Floor(gx);
                var cy0 = (int)Math.Floor(gy);
                var v = (Cell(cx0, cy0) * (1 - fx) * (1 - fy)) + (Cell(cx0 + 1, cy0) * fx * (1 - fy)) + (Cell(cx0, cy0 + 1) * (1 - fx) * fy) + (Cell(cx0 + 1, cy0 + 1) * fx * fy);
                wide[(y * (W + 60)) + x] = (byte)Math.Clamp(Math.Abs(v) + rng.Next(0, 8), 0, 255);
            }
        }

        var grey = new List<byte[]>();
        var none = new List<byte[]>();
        for (var f = 0; f < 10; f++)
        {
            var g = new byte[W * H];
            for (var y = 0; y < H; y++)
            {
                Buffer.BlockCopy(wide, (y * (W + 60)) + (f * 3), g, y * W, W);
            }

            grey.Add(g);
            none.Add(new byte[W * H]);
        }

        var shift = GlobalMotion.Estimate(grey, none, W, H);
        Assert.InRange(shift[9].X, -27.6, -26.4);
        Assert.InRange(Math.Abs(shift[9].Y), 0, 0.6);
        var still = GlobalMotion.Estimate(Enumerable.Repeat(grey[0], 10).ToList(), none, W, H);
        Assert.All(still, s => Assert.Equal((0.0, 0.0), s));
    }

    [Fact]
    public void Directional_growth_covers_the_trail_of_a_fast_mover_and_stays_tight_for_a_still_one()
    {
        var masks = new List<byte[]>();
        for (var f = 0; f < 7; f++)
        {
            var m = new byte[W * H];
            Square(new byte[W * H * 3], m, 30 + (f * 12), 48, 6, (0, 0, 0));
            masks.Add(m);
        }

        var plain = MaskOps.Dilate(masks[3], W, H, 4);
        var shaped = MaskShaper.Grown(masks, W, H, 4)[3];
        // Along the motion (x) it is well beyond the plain dilation and the neighbouring frames; across it (y) it is not.
        var (px0, px1) = Extent(plain, true);
        var (sx0, sx1) = Extent(shaped, true);
        var (py0, py1) = Extent(plain, false);
        var (sy0, sy1) = Extent(shaped, false);
        Assert.True(sx0 < px0 - 15 && sx1 > px1 + 15);
        Assert.True(sy0 >= py0 - 1 && sy1 <= py1 + 1);

        var still = Enumerable.Range(0, 5).Select(_ =>
        {
            var m = new byte[W * H];
            Square(new byte[W * H * 3], m, 80, 48, 6, (0, 0, 0));
            return m;
        }).ToList();
        var grown = MaskShaper.Grown(still, W, H, 4)[2];
        Assert.Equal(MaskOps.Count(MaskOps.Dilate(still[2], W, H, 4)), MaskOps.Count(grown));
    }

    private static (int Min, int Max) Extent(byte[] mask, bool horizontal)
    {
        var min = int.MaxValue;
        var max = int.MinValue;
        for (var i = 0; i < mask.Length; i++)
        {
            if (mask[i] == 0)
            {
                continue;
            }

            var v = horizontal ? i % W : i / W;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }

        return (min, max);
    }

    // ---- identity ----

    /// <summary>Two people (a red and a blue square) walk towards each other and cross. A tracker that hands the mask to the other one after the crossing is caught.</summary>
    private static (List<byte[]> Frames, List<byte[]> Red, List<byte[]> Blue) Crossing(int count)
    {
        var frames = new List<byte[]>();
        var red = new List<byte[]>();
        var blue = new List<byte[]>();
        for (var f = 0; f < count; f++)
        {
            var frame = Background();
            var r = new byte[W * H];
            var b = new byte[W * H];
            var t = f / (double)(count - 1);
            // Red goes left to right; blue goes right to left; blue is drawn last so it is in front where they overlap.
            Square(frame, r, (int)(30 + (100 * t)), 48, 10, (230, 30, 30));
            Square(frame, b, (int)(130 - (100 * t)), 52, 10, (30, 60, 220));
            for (var i = 0; i < r.Length; i++)
            {
                if (b[i] != 0)
                {
                    r[i] = 0;
                }
            }

            frames.Add(frame);
            red.Add(r);
            blue.Add(b);
        }

        return (frames, red, blue);
    }

    [Fact]
    public void The_identity_check_stops_when_the_cut_out_jumps_to_the_other_person_after_a_crossing()
    {
        var (frames, red, blue) = Crossing(40);
        // A tracker that follows red up to the crossing and then follows blue.
        var tracked = Enumerable.Range(0, 40).Select(f => f < 20 ? red[f] : blue[f]).ToList();

        var result = IdentityGuard.Check(i => frames[i], tracked, W, H, new[] { 0 });

        for (var f = 0; f < 20; f++)
        {
            Assert.Equal(MaskOps.Count(red[f]), MaskOps.Count(result.Masks[f]));
            Assert.False(result.Flagged[f]);
        }

        for (var f = 22; f < 40; f++)
        {
            Assert.Equal(0, MaskOps.Count(result.Masks[f]));
            Assert.True(result.Flagged[f]);
        }
    }

    [Fact]
    public void The_identity_check_keeps_a_tracker_that_stays_on_the_marked_person()
    {
        var (frames, red, _) = Crossing(40);
        var result = IdentityGuard.Check(i => frames[i], red, W, H, new[] { 0 });
        Assert.All(result.Flagged, f => Assert.False(f));
        for (var f = 0; f < 40; f++)
        {
            Assert.Equal(MaskOps.Count(red[f]), MaskOps.Count(result.Masks[f]));
        }
    }

    [Fact]
    public void A_marked_frame_after_the_crossing_takes_the_identity_back()
    {
        var (frames, red, blue) = Crossing(40);
        var tracked = Enumerable.Range(0, 40).Select(f => f < 20 ? red[f] : blue[f]).ToList();
        for (var f = 30; f < 40; f++)
        {
            tracked[f] = red[f];
        }

        var result = IdentityGuard.Check(i => frames[i], tracked, W, H, new[] { 0, 30 });
        Assert.False(result.Flagged[35]);
        Assert.Equal(MaskOps.Count(red[35]), MaskOps.Count(result.Masks[35]));
        Assert.True(result.Flagged[25]);
    }

    [Fact]
    public void The_mask_tracker_with_a_segmenter_that_stays_put_keeps_the_marked_square_through_a_crossing()
    {
        var (frames, red, blue) = Crossing(30);
        var dir = Path.Combine(AppContext.BaseDirectory, "idt-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var paths = new List<string>();
            for (var f = 0; f < frames.Count; f++)
            {
                var path = Path.Combine(dir, f.ToString("D5") + ".png");
                using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(W, H, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque));
                for (var y = 0; y < H; y++)
                {
                    for (var x = 0; x < W; x++)
                    {
                        var i = ((y * W) + x) * 3;
                        bitmap.SetPixel(x, y, new SkiaSharp.SKColor(frames[f][i], frames[f][i + 1], frames[f][i + 2]));
                    }
                }

                using var data = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(path, data.ToArray());
                paths.Add(path);
            }

            // A segmenter that answers with the nearest square to the click, like SAM does with a prompt.
            var index = 0;
            byte[] Nearest(string path, IReadOnlyList<Muninn.Core.Model.ErasePoint> points, Muninn.Core.Model.Rect? box)
            {
                var f = int.Parse(Path.GetFileNameWithoutExtension(path));
                index = f;
                var x = (int)(points[0].X * W);
                var y = (int)(points[0].Y * H);
                var r = red[f][(Math.Clamp(y, 0, H - 1) * W) + Math.Clamp(x, 0, W - 1)] != 0;
                var b = blue[f][(Math.Clamp(y, 0, H - 1) * W) + Math.Clamp(x, 0, W - 1)] != 0;
                return r ? red[f] : b ? blue[f] : (Math.Abs(x - RedX(red[f])) < Math.Abs(x - RedX(blue[f])) ? red[f] : blue[f]);
            }

            var tracked = MaskTracker.Track(paths, W, H, new[] { (0, red[0]) }, (p, pts, box) => (Nearest(p, pts, box), W, H));
            _ = index;
            var guarded = IdentityGuard.Check(i => frames[i], tracked, W, H, new[] { 0 });
            // Whatever the tracker did, no frame keeps a mask that sits on the blue square.
            for (var f = 0; f < frames.Count; f++)
            {
                var onBlue = 0;
                for (var p = 0; p < guarded.Masks[f].Length; p++)
                {
                    if (guarded.Masks[f][p] != 0 && blue[f][p] != 0)
                    {
                        onBlue++;
                    }
                }

                Assert.True(onBlue == 0, $"frame {f}: {onBlue} pixels of the mask are on the other person");
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static int RedX(byte[] mask)
    {
        var i = Array.FindIndex(mask, v => v != 0);
        return i < 0 ? 0 : i % W;
    }
}
