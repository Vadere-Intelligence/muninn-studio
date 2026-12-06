using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Covers;
using Muninn.Core.Model;
using SkiaSharp;

namespace Muninn.Server.Tests;

/// <summary><c>covers.*</c> through the JSON-RPC dispatcher.</summary>
[Collection("Language")]
public sealed class CoversMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-covers-methods-" + Guid.NewGuid().ToString("N"));

    public CoversMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache")).Register(_rpc);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<JsonObject> Call(string method, JsonNode? p = null)
    {
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString());
        lock (_lines)
        {
            return JsonNode.Parse(_lines.Last(l => l.Contains("\"id\"", StringComparison.Ordinal)))!.AsObject();
        }
    }

    private static JsonNode Ok(JsonObject reply)
    {
        Assert.Null(reply["error"]);
        return reply["result"]!;
    }

    private static JsonNode Node<T>(T value) => JsonNode.Parse(JsonSerializer.Serialize(value, RpcJson.Options))!;

    private string Photo(string name, int seed)
    {
        var path = Path.Combine(_dir, "photos", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(2400, 1600);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(2400, 1600), new[] { new SKColor((byte)(40 + (seed * 30)), 90, 140), new SKColor(230, (byte)(120 + (seed * 15)), 80) }, SKShaderTileMode.Clamp) };
            canvas.DrawRect(0, 0, 2400, 1600, paint);
            using var dot = new SKPaint { Color = SKColors.White.WithAlpha(180), IsAntialias = true };
            for (var i = 0; i < 9; i++)
            {
                canvas.DrawCircle(((i * 311) + (seed * 97)) % 2400, ((i * 197) + (seed * 53)) % 1600, 90 + (i * 12), dot);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private Project Film(int photos)
    {
        var clips = Enumerable.Range(0, photos).Select(i => new Clip
        {
            Id = "c" + i,
            Kind = ClipKind.Photo,
            Source = Photo($"p{i}.jpg", i),
            Duration = 4,
            SourceWidth = 2400,
            SourceHeight = 1600,
            TakenAt = new DateTimeOffset(2026, 10, 12 + (i % 3), 10, 0, 0, TimeSpan.Zero),
            Place = new ClipPlace(i % 2 == 0 ? "Gijón" : "Oviedo", "Asturias", "ES", i % 2 == 0 ? 43.54 : 43.36, i % 2 == 0 ? -5.66 : -5.84),
        }).ToList();
        return new Project { Name = "Otoño", Films = new List<Film> { new() { Id = "f", Name = "Otoño en Asturias", Tracks = new FilmTracks { Visual = clips }, Chapters = new List<Chapter> { new("Gijón", 0), new("Oviedo", 12) } } } };
    }

    [Fact]
    public async Task FormatsListsEverySizeStyleAndFont()
    {
        var r = Ok(await Call("covers.formats", new JsonObject { ["bluraySpineMm"] = 13 }));
        var formats = r["formats"]!.AsArray();
        Assert.Equal(7, formats.Count);
        var bd = formats.First(f => f!["id"]!.GetValue<string>() == "bluray-case")!;
        Assert.Equal(129 + 129 + 13, bd["trimW"]!.GetValue<double>(), 6);
        Assert.Equal(3, bd["bleed"]!.GetValue<double>());
        Assert.Equal(3, bd["panels"]!.AsArray().Count);
        Assert.Equal(6, r["styles"]!.AsArray().Count);
        Assert.True(r["fonts"]!.AsArray().Count >= 6);
        Assert.Equal(2_000_000, r["maxThumbnailBytes"]!.GetValue<long>());
    }

    [Fact]
    public async Task ProposeGivesFiveOrSixDesignsFromTheFilmsOwnPictures()
    {
        var project = Film(7);
        var r = Ok(await Call("covers.propose", new JsonObject { ["project"] = Node(project) }));
        var proposals = r["proposals"]!.AsArray();
        Assert.InRange(proposals.Count, 5, 6);
        Assert.Equal(proposals.Count, proposals.Select(p => p!["design"]!["style"]!.GetValue<string>()).Distinct().Count());
        Assert.Equal("Otoño en Asturias", r["basics"]!["title"]!.GetValue<string>());
        Assert.Contains("Gijón", r["basics"]!["subtitle"]!.GetValue<string>());
        Assert.Equal(7, r["candidates"]!.AsArray().Count);
        var sources = project.Films[0].Tracks.Visual.Select(c => c.Source).ToHashSet();
        Assert.All(proposals, p => Assert.Contains(p!["design"]!["hero"]!["path"]!.GetValue<string>(), sources));
        Assert.Equal(2, r["basics"]!["chapters"]!.AsArray().Count);
    }

    [Fact]
    public async Task ProposeWithNothingToUseSaysSo()
    {
        var reply = await Call("covers.propose", new JsonObject { ["project"] = Node(new Project { Name = "x", Films = new List<Film> { new() { Id = "f", Name = "x" } } }) });
        Assert.NotNull(reply["error"]);
        Assert.False(string.IsNullOrWhiteSpace(reply["error"]!["message"]!.GetValue<string>()));
    }

    [Fact]
    public async Task PreviewDrawsAFormatAndSurvivesARepeat()
    {
        var design = await FirstDesign();
        var r = Ok(await Call("covers.preview", new JsonObject { ["design"] = Node(design), ["format"] = "dvd-case", ["maxSide"] = 600 }));
        var png = r["png"]!.GetValue<string>();
        Assert.True(File.Exists(png));
        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal(600, bitmap.Width);
        Assert.Equal(273, r["width"]!.GetValue<double>(), 6);
        var again = Ok(await Call("covers.preview", new JsonObject { ["design"] = Node(design), ["format"] = "dvd-case", ["maxSide"] = 600 }));
        Assert.Equal(png, again["png"]!.GetValue<string>());
    }

    [Fact]
    public async Task PreviewRefusesWhatItDoesNotKnow()
    {
        var design = await FirstDesign();
        var reply = await Call("covers.preview", new JsonObject { ["design"] = Node(design), ["format"] = "bogus" });
        Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
        var noHero = await Call("covers.preview", new JsonObject { ["design"] = Node(design with { Hero = null }), ["format"] = "dvd-case" });
        Assert.NotNull(noHero["error"]);
        // an export to a relative folder (it would land in the engine's working folder) or with an unknown style is refused, as the preview does
        var relative = await Call("covers.export", new JsonObject { ["design"] = Node(design), ["outDir"] = "covers-out", ["formats"] = new JsonArray("dvd-case") });
        Assert.Equal(-32602, relative["error"]!["code"]!.GetValue<int>());
        var style = await Call("covers.export", new JsonObject { ["design"] = Node(design with { Style = "bogus" }), ["outDir"] = Path.Combine(Path.GetTempPath(), "never-written"), ["formats"] = new JsonArray("dvd-case") });
        Assert.Equal(-32602, style["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ExportWritesPdfPngAndTheThumbnail()
    {
        var design = await FirstDesign();
        var outDir = Path.Combine(_dir, "out");
        var r = Ok(await Call("covers.export", new JsonObject
        {
            ["design"] = Node(design),
            ["outDir"] = outDir,
            ["formats"] = new JsonArray("bluray-case", "cd-front", "disc-label", "youtube"),
            ["marks"] = true,
        }));
        var files = r["files"]!.AsArray().Select(f => f!["path"]!.GetValue<string>()).ToList();
        Assert.Equal(7, files.Count);
        Assert.All(files, f => Assert.True(File.Exists(f), f));
        Assert.Contains(files, f => f.EndsWith("-bluray-case.pdf", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("-youtube.jpg", StringComparison.Ordinal));
        Assert.True(new FileInfo(files.First(f => f.EndsWith(".jpg", StringComparison.Ordinal))).Length < 2_000_000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(files.First(f => f.EndsWith(".pdf", StringComparison.Ordinal))), 0, 4));

        var onlyPdf = Ok(await Call("covers.export", new JsonObject { ["design"] = Node(design), ["outDir"] = outDir, ["formats"] = new JsonArray("dvd-case"), ["png"] = false, ["name"] = "Mi peli" }));
        Assert.Single(onlyPdf["files"]!.AsArray());
        Assert.EndsWith("Mi peli-dvd-case.pdf", onlyPdf["files"]![0]!["path"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndLoadKeepTheDesignAndGiveItsIdentity()
    {
        var design = await FirstDesign();
        var path = Path.Combine(_dir, "Film.cover.json");
        var saved = Ok(await Call("covers.save", new JsonObject { ["design"] = Node(design), ["path"] = path }));
        Assert.Equal(design.Title, saved["identity"]!["title"]!.GetValue<string>());
        var loaded = Ok(await Call("covers.load", new JsonObject { ["path"] = path }));
        Assert.Equal(design.Style, loaded["design"]!["style"]!.GetValue<string>());
        Assert.Equal(design.Hero!.Path, loaded["design"]!["hero"]!["path"]!.GetValue<string>());
        Assert.Null(Ok(await Call("covers.load", new JsonObject { ["path"] = Path.Combine(_dir, "nothing.json") }))["design"]);
    }

    [Fact]
    public async Task LoadReportsMissingPicturesAndDropsTheOnesThatAreNotTheHero()
    {
        var design = await FirstDesign();
        Assert.NotEmpty(design.Images);
        var gone = Path.Combine(_dir, "photos", "gone.jpg");
        var edited = design with { Images = design.Images.Append(design.Images[0] with { Path = gone }).ToList() };
        var path = Path.Combine(_dir, "Missing.cover.json");
        Ok(await Call("covers.save", new JsonObject { ["design"] = Node(edited), ["path"] = path }));
        var r = Ok(await Call("covers.load", new JsonObject { ["path"] = path }));
        Assert.False(r["heroMissing"]!.GetValue<bool>());
        Assert.Equal(gone, r["missing"]![0]!.GetValue<string>());
        Assert.Equal(design.Images.Count, r["design"]!["images"]!.AsArray().Count);

        var noHero = edited with { Hero = edited.Hero! with { Path = gone } };
        Ok(await Call("covers.save", new JsonObject { ["design"] = Node(noHero), ["path"] = path }));
        var again = Ok(await Call("covers.load", new JsonObject { ["path"] = path }));
        Assert.True(again["heroMissing"]!.GetValue<bool>());
        Assert.Contains(gone, again["missing"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public async Task LoadDrawsAVideoStillAgainWhenItsCacheFileIsGone()
    {
        var video = Path.Combine(_dir, "clip.mp4");
        var info = new System.Diagnostics.ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=320x180:rate=10:duration=3", "-pix_fmt", "yuv420p", "-c:v", "libx264", video })
        {
            info.ArgumentList.Add(a);
        }

        using (var proc = System.Diagnostics.Process.Start(info)!)
        {
            proc.StandardError.ReadToEnd();
            proc.WaitForExit();
        }

        var design = await FirstDesign();
        var still = Path.Combine(_dir, "cache", "covers", "frames", "lost-best.jpg");
        var hero = design.Hero! with { Path = still, VideoAt = 1.5, VideoSource = video };
        var path = Path.Combine(_dir, "Video.cover.json");
        Ok(await Call("covers.save", new JsonObject { ["design"] = Node(design with { Hero = hero }), ["path"] = path }));
        Assert.False(File.Exists(still));
        var r = Ok(await Call("covers.load", new JsonObject { ["path"] = path }));
        Assert.False(r["heroMissing"]!.GetValue<bool>());
        Assert.Empty(r["missing"]!.AsArray());
        Assert.True(File.Exists(still));
        Assert.Equal(video, r["design"]!["hero"]!["videoSource"]!.GetValue<string>());
    }

    [Fact]
    public async Task LoadNeverWritesAStillOutsideTheFramesCache()
    {
        var video = Path.Combine(_dir, "clip-out.mp4");
        var info = new System.Diagnostics.ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=320x180:rate=10:duration=3", "-pix_fmt", "yuv420p", "-c:v", "libx264", video })
        {
            info.ArgumentList.Add(a);
        }

        using (var proc = System.Diagnostics.Process.Start(info)!)
        {
            proc.StandardError.ReadToEnd();
            proc.WaitForExit();
        }

        var design = await FirstDesign();
        var frames = Path.Combine(_dir, "cache", "covers", "frames");
        var outside = Path.Combine(_dir, "planted", "deep", "still.jpg");
        var climbing = frames + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + "climbed" + Path.DirectorySeparatorChar + "still.jpg";
        var lookalike = frames + "-evil" + Path.DirectorySeparatorChar + "still.jpg";
        foreach (var target in new[] { outside, climbing, lookalike })
        {
            var hero = design.Hero! with { Path = target, VideoAt = 1.5, VideoSource = video };
            var path = Path.Combine(_dir, "Planted.cover.json");
            Ok(await Call("covers.save", new JsonObject { ["design"] = Node(design with { Hero = hero }), ["path"] = path }));
            var r = Ok(await Call("covers.load", new JsonObject { ["path"] = path }));
            Assert.True(r["heroMissing"]!.GetValue<bool>(), target);
            Assert.False(File.Exists(target), target);
            Assert.False(Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(target))), target);
        }
    }

    [Fact]
    public void OnlyPathsInsideTheFolderCountAsInside()
    {
        var frames = Path.Combine(_dir, "cache", "covers", "frames");
        Assert.True(AppMethods.IsInsideFolder(Path.Combine(frames, "a.jpg"), frames));
        Assert.True(AppMethods.IsInsideFolder(Path.Combine(frames, "sub", "a.jpg"), frames + Path.DirectorySeparatorChar));
        Assert.False(AppMethods.IsInsideFolder(frames, frames));
        Assert.False(AppMethods.IsInsideFolder(Path.Combine(frames, "..", "a.jpg"), frames));
        Assert.False(AppMethods.IsInsideFolder(frames + "2" + Path.DirectorySeparatorChar + "a.jpg", frames));
        Assert.False(AppMethods.IsInsideFolder("", frames));
        Assert.False(AppMethods.IsInsideFolder(null, frames));
        if (OperatingSystem.IsWindows())
        {
            Assert.True(AppMethods.IsInsideFolder(Path.Combine(frames, "a.jpg").ToUpperInvariant().Replace('\\', '/'), frames));
        }
    }

    [Fact]
    public async Task ExportCanAskBeforeOverwriting()
    {
        var design = await FirstDesign();
        var outDir = Path.Combine(_dir, "out2");
        var args = () => new JsonObject { ["design"] = Node(design), ["outDir"] = outDir, ["formats"] = new JsonArray("dvd-case"), ["png"] = false, ["overwrite"] = false };
        var first = Ok(await Call("covers.export", args()));
        Assert.Single(first["files"]!.AsArray());
        var second = Ok(await Call("covers.export", args()));
        Assert.Empty(second["files"]!.AsArray());
        Assert.Single(second["existing"]!.AsArray());
    }

    [Fact]
    public async Task PalettesComeFromAPicture()
    {
        var path = Photo("pal.jpg", 3);
        var r = Ok(await Call("covers.palettes", new JsonObject { ["path"] = path }));
        Assert.Equal(5, r["palettes"]!.AsArray().Count);
    }

    private async Task<CoverDesign> FirstDesign()
    {
        var r = Ok(await Call("covers.propose", new JsonObject { ["project"] = Node(Film(6)) }));
        return r["proposals"]![0]!["design"].Deserialize<CoverDesign>(RpcJson.Options)!;
    }
}
