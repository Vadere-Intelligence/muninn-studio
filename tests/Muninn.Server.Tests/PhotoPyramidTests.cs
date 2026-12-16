using System.Text.Json.Nodes;
using Muninn.Core.Looks;
using Muninn.Core.Media.Full;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Server;
using SkiaSharp;

namespace Muninn.Server.Tests;

/// <summary>The photo of the big editor by tiles (<c>photo.tiles</c>): every pixel in its place, whatever way round the file is, and the smaller levels.</summary>
public sealed class PhotoPyramidTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-tiles-" + Guid.NewGuid().ToString("N"));

    public PhotoPyramidTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    /// <summary>The colour of an upright pixel: blocks of 16 so a JPEG keeps them, each one different from its neighbours.</summary>
    private static SKColor At(int x, int y)
    {
        return new SKColor((byte)(x / 16 * 37 % 256), (byte)(y / 16 * 53 % 256), (byte)(((x / 16) + (y / 16)) * 29 % 256));
    }

    /// <summary>A photo of <paramref name="w"/> x <paramref name="h"/> as the person sees it, saved turned as <paramref name="orientation"/> says.</summary>
    private string Photo(int w, int h, int orientation, string name, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        var turn = PhotoPyramid.Turn((SKEncodedOrigin)orientation, w, h);
        var swaps = orientation >= 5;
        using var bitmap = new SKBitmap(new SKImageInfo(swaps ? h : w, swaps ? w : h, SKColorType.Rgba8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb()));
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                bitmap.SetPixel(turn.X0 + (x * turn.XdX) + (y * turn.YdX), turn.Y0 + (x * turn.XdY) + (y * turn.YdY), At(x, y));
            }
        }

        using var map = bitmap.PeekPixels();
        using var data = format == SKEncodedImageFormat.Jpeg ? map.Encode(new SKJpegEncoderOptions(98, SKJpegEncoderDownsample.Downsample444, SKJpegEncoderAlphaOption.Ignore)) : map.Encode(format, 100);
        var bytes = data!.ToArray();
        if (orientation != 1)
        {
            byte[] exif = [0xff, 0xe1, 0, 34, .. "Exif\0\0"u8, 0x4d, 0x4d, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];
            bytes = [.. bytes[..2], .. exif, .. bytes[2..]];
        }

        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static List<(int Col, int Row)> All(int w, int h)
    {
        return Enumerable.Range(0, (h + PhotoPyramid.Tile - 1) / PhotoPyramid.Tile).SelectMany(r => Enumerable.Range(0, (w + PhotoPyramid.Tile - 1) / PhotoPyramid.Tile).Select(c => (c, r))).ToList();
    }

    private static void AssertNear(SKColor wanted, SKColor got, string where)
    {
        Assert.True(Math.Abs(wanted.Red - got.Red) + Math.Abs(wanted.Green - got.Green) + Math.Abs(wanted.Blue - got.Blue) < 24, $"{where}: {wanted} and it is {got}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task Every_pixel_is_in_its_place_whatever_way_round_the_file_is(int orientation)
    {
        const int W = 1300;
        const int H = 800;
        var source = Photo(W, H, orientation, $"o{orientation}.jpg");
        var pyramid = new PhotoPyramid(Path.Combine(_dir, "cache"));
        var tiles = All(W, H);
        var (info, files) = await pyramid.TilesAsync(source, 0, tiles, CancellationToken.None);
        Assert.Equal((W, H, 1), (info.Width, info.Height, info.Levels));
        for (var i = 0; i < tiles.Count; i++)
        {
            using var tile = SKBitmap.Decode(files[i]);
            var (left, top) = (tiles[i].Col * PhotoPyramid.Tile, tiles[i].Row * PhotoPyramid.Tile);
            Assert.Equal((Math.Min(PhotoPyramid.Tile, W - left), Math.Min(PhotoPyramid.Tile, H - top)), (tile.Width, tile.Height));
            for (var y = 8; y < tile.Height; y += 48)
            {
                for (var x = 8; x < tile.Width; x += 48)
                {
                    // the middle of the block: its edges are softened by the JPEG
                    var (px, py) = (((left + x) / 16 * 16) + 7, ((top + y) / 16 * 16) + 7);
                    if (px - left < tile.Width && py - top < tile.Height && px >= left && py >= top)
                    {
                        AssertNear(At(px, py), tile.GetPixel(px - left, py - top), $"orientation {orientation}, pixel {px},{py}");
                    }
                }
            }
        }
    }

    [Fact]
    public async Task The_smaller_levels_are_the_same_photo_halved_also_with_odd_sizes()
    {
        const int W = 5001;
        const int H = 1203;
        var source = Photo(W, H, 6, "wide.jpg");
        var pyramid = new PhotoPyramid(Path.Combine(_dir, "cache"));
        var info = await pyramid.InfoAsync(source, CancellationToken.None);
        Assert.Equal(new PhotoPyramidInfo(W, H, PhotoPyramid.Tile, 2), info);
        var (w, h) = PhotoPyramid.LevelSize(W, H, 1);
        Assert.Equal((2501, 602), (w, h));
        var tiles = All(w, h);
        var (_, files) = await pyramid.TilesAsync(source, 1, tiles, CancellationToken.None);
        for (var i = 0; i < tiles.Count; i++)
        {
            using var tile = SKBitmap.Decode(files[i]);
            for (var y = 3; y < tile.Height; y += 24)
            {
                for (var x = 3; x < tile.Width; x += 24)
                {
                    var (px, py) = (((tiles[i].Col * PhotoPyramid.Tile) + x) / 8 * 8, ((tiles[i].Row * PhotoPyramid.Tile) + y) / 8 * 8);
                    var (tx, ty) = (px + 3 - (tiles[i].Col * PhotoPyramid.Tile), py + 3 - (tiles[i].Row * PhotoPyramid.Tile));
                    if (tx < tile.Width && ty < tile.Height && tx >= 0 && ty >= 0)
                    {
                        AssertNear(At((px + 3) * 2, (py + 3) * 2), tile.GetPixel(tx, ty), $"level 1, pixel {px},{py}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Halving_takes_the_mean_of_four_pixels_and_repeats_the_last_of_an_odd_side()
    {
        uint[] src = [0xff000000, 0xff000004, 0xff0000ff, 0xff000008, 0xff00000c, 0xff0000ff, 0xff640000, 0xff640000, 0xff0a0000];
        var dst = new uint[4];
        PhotoPyramid.Halve(src, 3, 3, dst, 2);
        Assert.Equal([0xff000006, 0xff0000ff, 0xff640000, 0xff0a0000], dst);
    }

    [Fact]
    public async Task A_second_visit_reads_the_tiles_from_the_cache_and_the_janitor_knows_them()
    {
        var source = Photo(700, 600, 1, "a.png", SKEncodedImageFormat.Png);
        var cache = Path.Combine(_dir, "cache");
        var (_, files) = await new PhotoPyramid(cache).TilesAsync(source, 0, All(700, 600), CancellationToken.None);
        var folder = Path.GetDirectoryName(files[0])!;
        for (var i = 0; i < 100 && !File.Exists(Path.Combine(folder, "done")); i++)
        {
            await Task.Delay(50);
        }

        var made = files.Select(File.GetLastWriteTimeUtc).ToList();
        var (_, again) = await new PhotoPyramid(cache).TilesAsync(source, 0, All(700, 600), CancellationToken.None);
        Assert.Equal(files, again);
        Assert.Equal(made, again.Select(File.GetLastWriteTimeUtc));
        Assert.Contains(PhotoPyramid.Folder, CacheJanitor.DerivedFolders);

        // the photo changed: other tiles
        File.Copy(Photo(700, 600, 1, "b.png", SKEncodedImageFormat.Png), source, true);
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(1));
        var (_, changed) = await new PhotoPyramid(cache).TilesAsync(source, 0, All(700, 600), CancellationToken.None);
        Assert.NotEqual(files[0], changed[0]);
    }

    [Fact]
    public async Task Whoever_stops_waiting_is_let_go_at_once_and_the_rest_still_get_their_tiles()
    {
        var source = Photo(3000, 2600, 1, "big.jpg");
        var pyramid = new PhotoPyramid(Path.Combine(_dir, "cache"));
        using var cts = new CancellationTokenSource();
        var first = pyramid.TilesAsync(source, 0, [(5, 5)], cts.Token);
        var second = pyramid.TilesAsync(source, 0, [(0, 0), (5, 5)], CancellationToken.None);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await first);
        Assert.All((await second).Files, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task An_edited_photo_is_made_only_where_it_is_asked_for_and_its_parts_meet()
    {
        const int W = 5001;
        const int H = 1203;
        var asked = new List<PixelRect>();
        // the photo with its changes: any part, at any size, from the colours of its pixels
        Task<FullRegion> Read(Rect region, int width, int height, CancellationToken ct)
        {
            var area = FullPhoto.AreaOf(region, W, H);
            (width, height) = (Math.Min(width, area.W), Math.Min(height, area.H));
            lock (asked)
            {
                asked.Add(area);
            }

            var rgba = new byte[width * height * 4];
            for (var i = 0; i < width * height; i++)
            {
                var c = At(area.X + (int)((i % width + 0.5) * area.W / width), area.Y + (int)((i / width + 0.5) * area.H / height));
                (rgba[i * 4], rgba[(i * 4) + 1], rgba[(i * 4) + 2], rgba[(i * 4) + 3]) = (c.Red, c.Green, c.Blue, 255);
            }

            return Task.FromResult(new FullRegion(new PhotoPixels(width, height, rgba), area, W, H));
        }

        var pyramid = new PhotoPyramid(Path.Combine(_dir, "cache"));
        for (var level = 0; level < 2; level++)
        {
            var (w, h) = PhotoPyramid.LevelSize(W, H, level);
            var all = All(w, h);
            var (info, _) = await pyramid.EditedAsync("k", Read, level, all.Take(2).ToList(), CancellationToken.None);
            Assert.Equal(new PhotoPyramidInfo(W, H, PhotoPyramid.Tile, 2), info);
            var (_, files) = await pyramid.EditedAsync("k", Read, level, all, CancellationToken.None);
            for (var i = 0; i < all.Count; i++)
            {
                using var tile = SKBitmap.Decode(files[i]);
                var (left, top) = (all[i].Col * PhotoPyramid.Tile, all[i].Row * PhotoPyramid.Tile);
                Assert.Equal((Math.Min(PhotoPyramid.Tile, w - left), Math.Min(PhotoPyramid.Tile, h - top)), (tile.Width, tile.Height));
                var b = 16 >> level;
                for (var y = b / 2; y < tile.Height; y += b * 3)
                {
                    for (var x = b / 2; x < tile.Width; x += b * 3)
                    {
                        AssertNear(At((left + x) << level, (top + y) << level), tile.GetPixel(x, y), $"level {level}, {left + x},{top + y}");
                    }
                }
            }
        }

        // what is there is not made again
        var before = asked.Count;
        await pyramid.EditedAsync("k", Read, 0, All(W, H), CancellationToken.None);
        Assert.Equal(before, asked.Count);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => pyramid.EditedAsync("k", Read, 2, [(0, 0)], CancellationToken.None));
    }

    [Fact]
    public async Task A_photo_nobody_waits_for_gives_way_to_one_with_changes()
    {
        // many strips: it goes on being cut long after its first tile
        var source = Photo(1500, 9000, 1, "long.jpg");
        var pyramid = new PhotoPyramid(Path.Combine(_dir, "cache"));
        var (_, files) = await pyramid.TilesAsync(source, 0, [(0, 0)], CancellationToken.None);
        var done = Path.Combine(Path.GetDirectoryName(files[0])!, "done");
        var finishedFirst = false;
        Task<FullRegion> Read(Rect region, int width, int height, CancellationToken ct)
        {
            finishedFirst |= File.Exists(done);
            var area = FullPhoto.AreaOf(region, 600, 500);
            (width, height) = (Math.Min(width, area.W), Math.Min(height, area.H));
            return Task.FromResult(new FullRegion(new PhotoPixels(width, height, new byte[width * height * 4]), area, 600, 500));
        }

        await pyramid.EditedAsync("k", Read, 0, [(0, 0)], CancellationToken.None);
        Assert.False(finishedFirst, "the photo with changes waited for the whole of the other one");

        // it was left halfway: whoever comes back to it still gets every tile
        var all = All(1500, 9000);
        Assert.All((await pyramid.TilesAsync(source, 0, all, CancellationToken.None)).Files, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task The_rpc_gives_the_size_alone_or_the_files_and_refuses_what_is_not_there()
    {
        var source = Photo(900, 700, 1, "rpc.jpg");
        var replies = new List<string>();
        var rpc = new RpcDispatcher(line =>
        {
            lock (replies)
            {
                replies.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache")).Register(rpc);
        async Task<JsonNode> Call(JsonObject p)
        {
            lock (replies)
            {
                replies.Clear();
            }

            await rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "photo.tiles", ["params"] = p }.ToJsonString());
            for (var i = 0; i < 400; i++)
            {
                lock (replies)
                {
                    if (replies.Select(r => JsonNode.Parse(r)!).FirstOrDefault(r => r["id"] is not null) is { } reply)
                    {
                        return reply;
                    }
                }

                await Task.Delay(25);
            }

            throw new TimeoutException();
        }

        var info = (await Call(new JsonObject { ["path"] = source }))["result"]!;
        Assert.Equal((900, 700, 512, 1), ((int)info["width"]!, (int)info["height"]!, (int)info["tile"]!, (int)info["levels"]!));
        var files = (await Call(new JsonObject { ["path"] = source, ["tiles"] = new JsonArray(new JsonArray(1, 0), new JsonArray(1, 1)) }))["result"]!["files"]!.AsArray();
        Assert.Equal(2, files.Count);
        Assert.NotNull((await Call(new JsonObject { ["path"] = source, ["tiles"] = new JsonArray(new JsonArray(2, 0)) }))["error"]);
        Assert.NotNull((await Call(new JsonObject { ["path"] = Path.Combine(_dir, "nope.jpg") }))["error"]);
    }
}
