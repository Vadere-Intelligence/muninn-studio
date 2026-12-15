using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;
using Muninn.Core.Looks;
using Muninn.Core.Media.Full;
using Muninn.Core.Model;

namespace Muninn.Analysis.Erase;

/// <summary>
/// Paints the removals and the healed spots on the photo at its own size from what was made on the reduced one, the picture the person saw and accepted. No model runs
/// again: the shapes and the colours of a fill are those of the reduced result enlarged, and the detail finer than it can hold is taken from real pixels of the photo:
/// <list type="bullet">
/// <item><b>Clone</b>: the pixels of the source place, as they are.</item>
/// <item><b>Heal</b>: the fine detail of the place the patch came from.</item>
/// <item><b>Removals</b> (and big heals, which the model fills): the fine detail of the place around the hole that looks most like each part of the fill
/// (<see cref="TextureTransfer"/>), fainter where nothing looks much like it.</item>
/// </list>
/// Outside the masks no pixel changes. Only the squares of the photo being worked on are in memory.
/// </summary>
public sealed class PhotoDetailer : IPhotoDetailer
{
    private const string Version = "pd2";

    /// <summary>Side of the grid the look-alike search runs at.</summary>
    private const int GridSide = 384;

    /// <summary>The share of the fine detail that a poor look-alike still gives: without any, the fill would be smooth next to the grain around it.</summary>
    private const float LeastTrust = 0.5f;

    public Task<IReadOnlyList<PhotoPatch>> PatchesAsync(PhotoDetailRequest request, CancellationToken ct)
    {
        var r = request;
        var key = FullKey($"{r.Path}|{new FileInfo(r.Path).Length}|{File.GetLastWriteTimeUtc(r.Path).Ticks}|{r.Plain.Width}|{ErasePolicy.Key(r.Removals)}|{RetouchPolicy.SpotKey(r.Spots)}|{Path.GetFileName(r.Erased.Path)}|{Path.GetFileName(r.Spotted.Path)}|{Version}");
        return PatchFolder.GetAsync(Path.Combine(r.CacheDir, "photos-patch", key), token => Make(r, token), ct);
    }

    private static string FullKey(string text) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];

    private static PhotoTiles Make(PhotoDetailRequest r, CancellationToken ct)
    {
        var photo = new PhotoTiles(r.Width, r.Height);
        // What is done to the reduced photo, as pieces that are painted one after the other.
        var pieces = new List<Piece>();
        var plain = ImageLoader.Load(r.Plain.Path, 16384);
        var (w, h) = (plain.Width, plain.Height);
        var erased = r.Erased == r.Plain ? plain : ImageLoader.Load(r.Erased.Path, 16384);
        if (r.Removals.Count > 0 && r.Erased != r.Plain)
        {
            var grow = r.Removals.Average(o => LamaEraser.GrowFor(o, MaskOps.Decode(o.Mask, o.MaskWidth, o.MaskHeight))) * Math.Max(w, h) / 1024.0;
            pieces.AddRange(Holes(plain.Data, erased.Data, LamaEraser.BuildMask(r.Removals, w, h), w, h, Math.Max(2, grow * 0.75), 1, ct));
        }

        if (r.Spots.Count > 0 && r.Spotted != r.Erased)
        {
            // the same strokes over the same picture come out the same: this time they say where each one took its texture from
            var final = ImageLoader.Load(r.Spotted.Path, 16384);
            SpotEngine.Trace(erased, final, r.Spots, PhotoRetouchers.Default?.SpotFlavour.Length > 0, piece =>
            {
                if (piece.Filled)
                {
                    var box = piece.Box;
                    var before = piece.Before;
                    pieces.AddRange(Holes(before, piece.After, Place(piece.Hole, box, w, h), w, h, piece.Feather, piece.Opacity, ct));
                }
                else
                {
                    pieces.Add(new Piece(piece.Box, Margin(piece.Alpha, piece.Box), Crop(piece.Before, w, h, piece.Box, 0), Crop(piece.After, w, h, piece.Box, 0))
                    {
                        Shift = piece.Shift,
                        IsClone = piece.IsClone,
                        Source = piece.Shift is { } s ? Crop(piece.Before, w, h, Moved(piece.Box, s), 2) : null,
                    });
                }
            }, ct);
        }

        var kx = (double)r.Width / w;
        var ky = (double)r.Height / h;
        foreach (var piece in pieces)
        {
            piece.Need(photo, kx, ky);
        }

        photo.Load(r.Path, null, ct);
        for (var i = 0; i < pieces.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            pieces[i].Paint(photo, kx, ky, ct);
            r.Progress?.Invoke((i + 1.0) / pieces.Count);
        }

        return photo;
    }

    private static float[] Margin(float[] alpha, PixelRect box)
    {
        var wide = new float[(box.W + 2) * (box.H + 2)];
        for (var y = 0; y < box.H; y++)
        {
            Array.Copy(alpha, y * box.W, wide, ((y + 1) * (box.W + 2)) + 1, box.W);
        }

        return wide;
    }

    private static PixelRect Moved(PixelRect box, (double Dx, double Dy) s) => box with { X = box.X + (int)Math.Floor(s.Dx), Y = box.Y + (int)Math.Floor(s.Dy) };

    private static byte[] Place(byte[] hole, PixelRect box, int w, int h)
    {
        var mask = new byte[w * h];
        for (var y = 0; y < box.H; y++)
        {
            Buffer.BlockCopy(hole, y * box.W, mask, ((box.Y + y) * w) + box.X, box.W);
        }

        return mask;
    }

    /// <summary>A part of a reduced picture with a margin, its edge repeated where it runs out of the picture.</summary>
    private static Part Crop(byte[] rgb, int w, int h, PixelRect box, int margin)
    {
        var area = new PixelRect(box.X - margin - 1, box.Y - margin - 1, box.W + (2 * margin) + 2, box.H + (2 * margin) + 2);
        var data = new byte[area.W * area.H * 3];
        for (var y = 0; y < area.H; y++)
        {
            var sy = Math.Clamp(area.Y + y, 0, h - 1);
            for (var x = 0; x < area.W; x++)
            {
                var s = ((sy * w) + Math.Clamp(area.X + x, 0, w - 1)) * 3;
                var d = ((y * area.W) + x) * 3;
                data[d] = rgb[s];
                data[d + 1] = rgb[s + 1];
                data[d + 2] = rgb[s + 2];
            }
        }

        return new Part(area, data);
    }

    /// <summary>A part of a reduced picture that can be read between its pixels.</summary>
    private sealed record Part(PixelRect Area, byte[] Rgb)
    {
        public void Read(double x, double y, Span<float> into)
        {
            var fx = (float)Math.Clamp(x - Area.X, 0, Area.W - 1);
            var fy = (float)Math.Clamp(y - Area.Y, 0, Area.H - 1);
            var x0 = (int)fx;
            var y0 = (int)fy;
            var x1 = Math.Min(x0 + 1, Area.W - 1);
            var y1 = Math.Min(y0 + 1, Area.H - 1);
            var wx = fx - x0;
            var wy = fy - y0;
            for (var c = 0; c < 3; c++)
            {
                var top = (Rgb[(((y0 * Area.W) + x0) * 3) + c] * (1 - wx)) + (Rgb[(((y0 * Area.W) + x1) * 3) + c] * wx);
                var bottom = (Rgb[(((y1 * Area.W) + x0) * 3) + c] * (1 - wx)) + (Rgb[(((y1 * Area.W) + x1) * 3) + c] * wx);
                into[c] = (top * (1 - wy)) + (bottom * wy);
            }
        }
    }

    /// <summary>Where the fine detail of a filled hole comes from, cell by cell of a grid over the window the search looked at.</summary>
    /// <param name="Reduced">The window of the picture before the fill, to know what is fine detail at the source.</param>
    private sealed record Texture(CropWindow Window, int Grid, int[] Field, float[] Trust, Part Reduced, byte[] Mask);

    /// <summary>One thing done to the reduced photo: where, how strong at each pixel (with one more pixel on every side), and the picture before and after.</summary>
    private sealed record Piece(PixelRect Box, float[] Alpha, Part Before, Part After)
    {
        public (double Dx, double Dy)? Shift { get; init; }

        public bool IsClone { get; init; }

        public Part? Source { get; init; }

        public Texture? Texture { get; init; }

        private PixelRect Full(PhotoTiles photo, double kx, double ky)
        {
            var x = (int)Math.Floor((Box.X - 1) * kx);
            var y = (int)Math.Floor((Box.Y - 1) * ky);
            return new PixelRect(x, y, (int)Math.Ceiling((Box.Right + 1) * kx) - x, (int)Math.Ceiling((Box.Bottom + 1) * ky) - y).Intersect(new PixelRect(0, 0, photo.Width, photo.Height));
        }

        public void Need(PhotoTiles photo, double kx, double ky)
        {
            var full = Full(photo, kx, ky);
            photo.Need(full);
            if (Shift is { } s)
            {
                photo.Need(new PixelRect(full.X + (int)Math.Round(s.Dx * kx), full.Y + (int)Math.Round(s.Dy * ky), full.W, full.H));
            }

            if (Texture is not { } t)
            {
                return;
            }

            var cell = (double)t.Window.Side / t.Grid;
            foreach (var source in t.Field.Where(f => f >= 0).Distinct())
            {
                var x = t.Window.X + ((source % t.Grid) * cell);
                var y = t.Window.Y + ((source / t.Grid) * cell);
                photo.Need(new PixelRect((int)((x - 1) * kx), (int)((y - 1) * ky), (int)Math.Ceiling((cell + 2) * kx), (int)Math.Ceiling((cell + 2) * ky)));
            }
        }

        private float AlphaAt(double x, double y)
        {
            var fx = x - Box.X + 1;
            var fy = y - Box.Y + 1;
            var x0 = (int)Math.Floor(fx);
            var y0 = (int)Math.Floor(fy);
            float At(int i, int j) => i < 0 || j < 0 || i >= Box.W + 2 || j >= Box.H + 2 ? 0f : Alpha[(j * (Box.W + 2)) + i];
            var wx = (float)(fx - x0);
            var wy = (float)(fy - y0);
            return (((At(x0, y0) * (1 - wx)) + (At(x0 + 1, y0) * wx)) * (1 - wy)) + (((At(x0, y0 + 1) * (1 - wx)) + (At(x0 + 1, y0 + 1) * wx)) * wy);
        }

        public void Paint(PhotoTiles photo, double kx, double ky, CancellationToken ct)
        {
            var full = Full(photo, kx, ky);
            var gains = Texture is { } texture ? Gains(photo, texture, kx, ky) : [];
            var pixels = new uint[full.W * full.H];
            var changed = new bool[pixels.Length];
            Parallel.For(0, full.H, new ParallelOptions { MaxDegreeOfParallelism = PhotoStream.Threads, CancellationToken = ct }, row =>
            {
                Span<float> before = stackalloc float[3];
                Span<float> after = stackalloc float[3];
                Span<float> source = stackalloc float[3];
                Span<float> fine = stackalloc float[3];
                var y = full.Y + row;
                var gy = ((y + 0.5) / ky) - 0.5;
                if (gy < Box.Y - 0.5 || gy >= Box.Bottom - 0.5)
                {
                    return;
                }

                for (var column = 0; column < full.W; column++)
                {
                    var x = full.X + column;
                    var gx = ((x + 0.5) / kx) - 0.5;
                    // each pixel belongs to one piece: two that share a hole meet without painting twice
                    var alpha = gx < Box.X - 0.5 || gx >= Box.Right - 0.5 ? 0 : AlphaAt(gx, gy);
                    if (alpha <= 0 || photo.Get(x, y) is not { } own)
                    {
                        continue;
                    }

                    if (IsClone && Shift is { } c)
                    {
                        if (photo.Get(x + (int)Math.Round(c.Dx * kx), y + (int)Math.Round(c.Dy * ky)) is { } copied)
                        {
                            pixels[(row * full.W) + column] = Pack(own, copied, alpha);
                            changed[(row * full.W) + column] = true;
                            continue;
                        }
                    }

                    Before.Read(gx, gy, before);
                    After.Read(gx, gy, after);
                    fine.Clear();
                    if (Shift is { } s && Source is not null)
                    {
                        var (dx, dy) = ((int)Math.Round(s.Dx * kx), (int)Math.Round(s.Dy * ky));
                        if (photo.Get(x + dx, y + dy) is { } there)
                        {
                            Source.Read(gx + (dx / kx), gy + (dy / ky), source);
                            Fine(there, source, 1, fine);
                        }
                    }
                    else if (Texture is { } t)
                    {
                        FromAround(photo, t, gains, x, y, gx, gy, kx, ky, source, fine);
                    }

                    var result = 0xFF000000u;
                    for (var i = 0; i < 3; i++)
                    {
                        var mine = ((own >> (8 * i)) & 255) - before[i];
                        result |= (uint)Math.Clamp(after[i] + ((1 - alpha) * mine) + (alpha * fine[i]) + 0.5f, 0f, 255f) << (8 * i);
                    }

                    pixels[(row * full.W) + column] = result;
                    changed[(row * full.W) + column] = true;
                }
            });
            photo.Put(full, pixels, changed);
        }

        /// <summary>
        /// The reduced photo cannot tell a smooth place from one with a pattern finer than its pixels, so a stamp of the pattern could land in the middle of a plain fill. The places
        /// whose fine detail is far above what most of the hole gets are turned down to it (a hole in the middle of the pattern gets it whole: it is then what most of it gets).
        /// </summary>
        private static Dictionary<int, float> Gains(PhotoTiles photo, Texture t, double kx, double ky)
        {
            var cell = (double)t.Window.Side / t.Grid;
            var strength = new Dictionary<int, float>();
            Span<float> reduced = stackalloc float[3];
            foreach (var source in t.Field.Where(f => f >= 0).Distinct())
            {
                double sum = 0;
                var n = 0;
                for (var j = 0; j < 4; j++)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        var gx = t.Window.X + (((source % t.Grid) + ((i + 0.5) / 4)) * cell) - 0.5;
                        var gy = t.Window.Y + (((source / t.Grid) + ((j + 0.5) / 4)) * cell) - 0.5;
                        if (photo.Get((int)((gx + 0.5) * kx), (int)((gy + 0.5) * ky)) is { } pixel)
                        {
                            t.Reduced.Read(gx, gy, reduced);
                            sum += Math.Abs(((pixel >> 8) & 255) - reduced[1]);
                            n++;
                        }
                    }
                }

                strength[source] = n == 0 ? 0 : (float)(sum / n);
            }

            if (strength.Count == 0)
            {
                return [];
            }

            var used = t.Field.Where(f => f >= 0).Select(f => strength[f]).Order().ToArray();
            var limit = (2.2f * used[(int)(used.Length * 0.75)]) + 2;
            return strength.ToDictionary(e => e.Key, e => e.Value > limit ? limit / e.Value : 1);
        }

        private static void FromAround(PhotoTiles photo, Texture t, Dictionary<int, float> gains, int x, int y, double gx, double gy, double kx, double ky, Span<float> source, Span<float> fine)
        {
            var cell = (double)t.Window.Side / t.Grid;
            var cx = Math.Clamp((int)((gx + 0.5 - t.Window.X) / cell), 0, t.Grid - 1);
            var cy = Math.Clamp((int)((gy + 0.5 - t.Window.Y) / cell), 0, t.Grid - 1);
            var i = (cy * t.Grid) + cx;
            if (t.Field[i] >= 0)
            {
                var dx = (int)Math.Round(((t.Field[i] % t.Grid) - cx) * cell * kx);
                var dy = (int)Math.Round(((t.Field[i] / t.Grid) - cy) * cell * ky);
                var sx = gx + (dx / kx);
                var sy = gy + (dy / ky);
                var mx = (int)Math.Round(sx) - t.Window.X;
                var my = (int)Math.Round(sy) - t.Window.Y;
                if (mx >= 0 && my >= 0 && mx < t.Window.Side && my < t.Window.Side && t.Mask[(my * t.Window.Side) + mx] == 0 && photo.Get(x + dx, y + dy) is { } there)
                {
                    t.Reduced.Read(sx, sy, source);
                    Fine(there, source, Math.Max(LeastTrust, t.Trust[i]) * gains.GetValueOrDefault(t.Field[i], 1), fine);
                }
            }
        }

        private static void Fine(uint pixel, ReadOnlySpan<float> reduced, float amount, Span<float> fine)
        {
            for (var c = 0; c < 3; c++)
            {
                fine[c] = amount * (((pixel >> (8 * c)) & 255) - reduced[c]);
            }
        }

        private static uint Pack(uint a, uint b, float alpha)
        {
            var result = 0xFF000000u;
            for (var c = 0; c < 3; c++)
            {
                var va = (a >> (8 * c)) & 255;
                result |= (uint)Math.Clamp(va + (alpha * ((float)((b >> (8 * c)) & 255) - va)) + 0.5f, 0f, 255f) << (8 * c);
            }

            return result;
        }
    }

    /// <summary>The filled holes of a mask, each with the window its fine detail is looked for in. Long ones are cut as <see cref="EraseEngine"/> cuts them.</summary>
    private static IEnumerable<Piece> Holes(byte[] before, byte[] after, byte[] mask, int w, int h, double feather, double opacity, CancellationToken ct)
    {
        var settings = new EraseSettings();
        foreach (var hole in MaskOps.Components(mask, w, h, Math.Max(4, (int)(w * (long)h / 200000))))
        {
            if (MaskOps.Bounds(hole, w, h) is not { } bounds)
            {
                continue;
            }

            foreach (var part in EraseEngine.Pieces(bounds, settings, w, h).SelectMany(p => EraseEngine.Tiles(p, w, h)))
            {
                ct.ThrowIfCancellationRequested();
                var box = new PixelRect(part.X0, part.Y0, part.X1 - part.X0 + 1, part.Y1 - part.Y0 + 1);
                // the feather is measured to the edge of the whole hole, never to the cut between two pieces
                var reach = (int)Math.Ceiling(feather) + 2;
                var around = box.Grow(reach, w, h);
                var alphaAround = MaskOps.FeatherAlpha(Cut(hole, w, around), around.W, around.H, feather);
                var alpha = new float[(box.W + 2) * (box.H + 2)];
                for (var y = -1; y <= box.H; y++)
                {
                    for (var x = -1; x <= box.W; x++)
                    {
                        var ax = box.X - around.X + x;
                        var ay = box.Y - around.Y + y;
                        alpha[((y + 1) * (box.W + 2)) + x + 1] = ax < 0 || ay < 0 || ax >= around.W || ay >= around.H ? 0 : alphaAround[(ay * around.W) + ax] * (float)opacity;
                    }
                }

                yield return new Piece(box, alpha, Crop(before, w, h, box, 0), Crop(after, w, h, box, 0))
                {
                    Texture = Look(before, after, mask, w, h, CropWindow.Around(part.X0, part.Y0, part.X1, part.Y1, w, h, 2, 160), ct),
                };
            }
        }
    }

    private static byte[] Cut(byte[] mask, int w, PixelRect box)
    {
        var cut = new byte[box.W * box.H];
        for (var y = 0; y < box.H; y++)
        {
            Buffer.BlockCopy(mask, ((box.Y + y) * w) + box.X, cut, y * box.W, box.W);
        }

        return cut;
    }

    private static Texture Look(byte[] before, byte[] after, byte[] mask, int w, int h, CropWindow window, CancellationToken ct)
    {
        var side = window.Side;
        var box = new PixelRect(window.X, window.Y, side, side);
        var hole = Cut(mask, w, box);
        var original = new float[side * side * 3];
        var fill = new float[original.Length];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side * 3; x++)
            {
                var s = (((window.Y + y) * w) + window.X) * 3;
                original[(y * side * 3) + x] = before[s + x];
                fill[(y * side * 3) + x] = after[s + x];
            }
        }

        var grid = Math.Min(GridSide, side);
        var (field, trust) = TextureTransfer.Sources(original, fill, hole, side, grid, (window.X * 31) + window.Y + 5, ct);
        return new Texture(window, grid, field, trust, Crop(before, w, h, box, 2), hole);
    }
}
