using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using SkiaSharp;

namespace Muninn.Server.Tests;

/// <summary><c>photobook.*</c> through the JSON-RPC dispatcher: plan, edit, preview and export of a book made from a project of synthetic photos.</summary>
[Collection("Language")]
public sealed class PhotobookMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-photobook-methods-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldLang = Muninn.Core.Localization.Loc.Current;

    public PhotobookMethodsTests()
    {
        Muninn.Core.Localization.Loc.Current = Muninn.Core.Localization.Loc.Spanish;
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache"), Path.Combine(_dir, "data", "library.db")).Register(_rpc);
    }

    public void Dispose()
    {
        Muninn.Core.Localization.Loc.Current = _oldLang;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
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
            return JsonNode.Parse(_lines.Last(l => l.Contains("\"id\"", StringComparison.Ordinal) && !l.Contains("\"method\"", StringComparison.Ordinal)))!.AsObject();
        }
    }

    private static JsonNode Ok(JsonObject reply)
    {
        Assert.Null(reply["error"]);
        return reply["result"]!;
    }

    private Project MakeProject(int photos)
    {
        var folder = Path.Combine(_dir, "photos");
        Directory.CreateDirectory(folder);
        var clips = new List<Clip>();
        for (var i = 0; i < photos; i++)
        {
            var portrait = i % 3 == 1;
            var w = portrait ? 300 : 450;
            var h = portrait ? 450 : 300;
            var file = Path.Combine(folder, $"p{i:D2}.jpg");
            using (var surface = SKSurface.Create(new SKImageInfo(w, h)))
            {
                surface.Canvas.Clear(SKColor.FromHsv(i * 29 % 360, 55, 80));
                using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
                surface.Canvas.DrawCircle(w * 0.3f, h * 0.4f, h * 0.15f, paint);
                using var image = surface.Snapshot();
                File.WriteAllBytes(file, image.Encode(SKEncodedImageFormat.Jpeg, 85).ToArray());
            }

            clips.Add(new Clip
            {
                Id = $"c{i:D3}",
                Kind = ClipKind.Photo,
                Source = file,
                SourceWidth = w * 8,
                SourceHeight = h * 8,
                Duration = 4,
                TakenAt = new DateTimeOffset(2025, 8, 12 + (i / 6), 10 + (i % 6), 0, 0, TimeSpan.Zero),
                Place = new ClipPlace(i < photos / 2 ? "Gijón" : "Oviedo", "Asturias", "ES", i < photos / 2 ? 43.53 : 43.36, i < photos / 2 ? -5.66 : -5.84),
            });
        }

        return new Project
        {
            Name = "Asturias",
            Films = new List<Film> { new() { Id = "f1", Name = "Asturias", Tracks = new FilmTracks { Visual = clips }, Chapters = new List<Chapter> { new("Playa", 0), new("Ciudad", clips.Count * 2.0) } } },
        };
    }

    private JsonNode ProjectJson(Project p)
    {
        return JsonNode.Parse(Muninn.Core.Model.ProjectJson.Serialize(p))!;
    }

    private static JsonNode Opts(string format = "a4-landscape", int min = 8, int max = 24, double density = 0.5, bool imposed = false)
    {
        return new JsonObject { ["format"] = format, ["minPages"] = min, ["maxPages"] = max, ["density"] = density, ["imposed"] = imposed };
    }

    [Fact]
    public async Task TheFormatsAreListedWithTheirSizesAndNames()
    {
        var result = Ok(await Call("photobook.formats", new JsonObject()));
        var formats = result["formats"]!.AsArray();
        Assert.Equal(7, formats.Count);
        var a4 = formats.Single(f => f!["id"]!.GetValue<string>() == "a4-landscape")!;
        Assert.Equal(297, a4["widthMm"]!.GetValue<double>());
        Assert.Equal("photobook", a4["family"]!.GetValue<string>());
        Assert.Equal("A4 apaisado", a4["name"]!.GetValue<string>());
        Assert.Equal("booklet", formats.Single(f => f!["id"]!.GetValue<string>() == "booklet-cd")!["family"]!.GetValue<string>());
    }

    [Fact]
    public async Task PlanMakesAnEvenBookAndEditsKeepItValid()
    {
        var project = MakeProject(14);
        var plan = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(project), ["options"] = Opts(max: 20) }));
        var layout = plan["layout"]!;
        var pages = layout["pages"]!.AsArray();
        Assert.Equal(0, pages.Count % 2);
        Assert.Equal("cover", pages[0]!["kind"]!.GetValue<string>());
        Assert.Equal("back", pages[^1]!["kind"]!.GetValue<string>());
        Assert.Equal(pages.Count, plan["spreads"]!.AsArray().Sum(s => s!.AsArray().Count));
        Assert.Equal(0, plan["skipped"]!.GetValue<int>());

        // another template on the first page that has a choice
        var page = pages.First(p => p!["alternatives"]!.AsArray().Count > 1)!;
        var index = page["index"]!.GetValue<int>();
        var edited = Ok(await Call("photobook.edit", new JsonObject { ["layout"] = layout.DeepClone(), ["op"] = new JsonObject { ["kind"] = "template", ["page"] = index } }));
        Assert.NotEqual(page["templateId"]!.GetValue<string>(), edited["layout"]!["pages"]![index - 1]!["templateId"]!.GetValue<string>());

        // remove a photo
        var photoId = pages.SelectMany(p => p!["slots"]!.AsArray()).First(s => true)!["photoId"]!.GetValue<string>();
        var removed = Ok(await Call("photobook.edit", new JsonObject { ["layout"] = edited["layout"]!.DeepClone(), ["op"] = new JsonObject { ["kind"] = "remove", ["photoId"] = photoId } }));
        var removedPages = removed["layout"]!["pages"]!.AsArray();
        Assert.Equal(0, removedPages.Count % 2);
        Assert.DoesNotContain(removedPages.SelectMany(p => p!["slots"]!.AsArray()), s => s!["photoId"]!.GetValue<string>() == photoId);

        // an unknown edit is a parameter error
        var bad = await Call("photobook.edit", new JsonObject { ["layout"] = layout.DeepClone(), ["op"] = new JsonObject { ["kind"] = "explode" } });
        Assert.Equal(-32602, bad["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task APreviewIsAPngAndIsCached()
    {
        var plan = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(MakeProject(10)), ["options"] = Opts() }));
        var layout = plan["layout"]!;
        var first = Ok(await Call("photobook.preview", new JsonObject { ["layout"] = layout.DeepClone(), ["pages"] = new JsonArray(2, 3), ["width"] = 600 }));
        var path = first["path"]!.GetValue<string>();
        Assert.True(File.Exists(path));
        using (var bitmap = SKBitmap.Decode(path))
        {
            Assert.InRange(bitmap.Width, 599, 601);
            Assert.True(bitmap.Width > bitmap.Height);
        }

        var stamp = File.GetLastWriteTimeUtc(path);
        var second = Ok(await Call("photobook.preview", new JsonObject { ["layout"] = layout.DeepClone(), ["pages"] = new JsonArray(2, 3), ["width"] = 600 }));
        Assert.Equal(path, second["path"]!.GetValue<string>());
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        var wrong = await Call("photobook.preview", new JsonObject { ["layout"] = layout.DeepClone(), ["pages"] = new JsonArray(99), ["width"] = 600 });
        Assert.Equal(-32602, wrong["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ExportWritesAPdfWithOnePagePerBookPageAndTellsTheProgress()
    {
        var plan = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(MakeProject(10)), ["options"] = Opts() }));
        var layout = plan["layout"]!;
        var count = layout["pages"]!.AsArray().Count;
        var file = Path.Combine(_dir, "out", "libro.pdf");
        var result = Ok(await Call("photobook.export", new JsonObject { ["layout"] = layout.DeepClone(), ["out"] = file }));
        Assert.Equal(count, result["pages"]!.GetValue<int>());
        Assert.True(File.Exists(file));
        Assert.False(File.Exists(file + ".part"));
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file));
        Assert.StartsWith("%PDF-", text);
        Assert.Equal(count, System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page[^s]").Count);
        Assert.Equal(new FileInfo(file).Length, result["bytes"]!.GetValue<long>());
        string[] progress;
        lock (_lines)
        {
            progress = _lines.Where(l => l.Contains("\"progress\"", StringComparison.Ordinal) && l.Contains("photobook", StringComparison.Ordinal)).ToArray();
        }

        Assert.NotEmpty(progress);
        var notPdf = await Call("photobook.export", new JsonObject { ["layout"] = layout.DeepClone(), ["out"] = Path.Combine(_dir, "libro.txt") });
        Assert.Equal(-32602, notPdf["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ALayoutThatCannotBeDrawnIsABadRequest()
    {
        var plan = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(MakeProject(10)), ["options"] = Opts() }));
        var layout = plan["layout"]!;

        async Task Refused(string method, JsonNode bad, string? outFile = null)
        {
            var p = new JsonObject { ["layout"] = bad };
            if (method == "photobook.preview")
            {
                p["pages"] = new JsonArray(1);
                p["width"] = 400;
            }
            else
            {
                p["out"] = outFile ?? Path.Combine(_dir, "bad.pdf");
            }

            var reply = await Call(method, p);
            Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
        }

        var zero = layout.DeepClone();
        zero["widthMm"] = 0;
        await Refused("photobook.preview", zero);
        var colour = layout.DeepClone();
        var page = colour["pages"]!.AsArray().First(pg => pg!["texts"]!.AsArray().Count > 0)!;
        page["texts"]![0]!["color"] = "not a colour";
        await Refused("photobook.export", colour);
        var folded = layout.DeepClone();
        folded["family"] = "booklet";
        folded["imposed"] = true;
        folded["pages"]!.AsArray().RemoveAt(folded["pages"]!.AsArray().Count - 1);
        if (folded["pages"]!.AsArray().Count % 4 == 0)
        {
            folded["pages"]!.AsArray().RemoveAt(0);
        }

        await Refused("photobook.export", folded);
        var track = layout.DeepClone();
        track["track"] = new JsonArray(new JsonArray(43.5));
        await Refused("photobook.preview", track);
        // a relative file name would land in the engine's working folder
        await Refused("photobook.export", layout.DeepClone(), "libro.pdf");
    }

    [Fact]
    public async Task ABookletComesOutAsImposedSheetsWhenAsked()
    {
        var plan = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(MakeProject(8)), ["options"] = Opts("booklet-cd", 8, 8, 0.5, true) }));
        var layout = plan["layout"]!;
        Assert.Equal(8, layout["pages"]!.AsArray().Count);
        Assert.True(layout["imposed"]!.GetValue<bool>());
        var file = Path.Combine(_dir, "libreto.pdf");
        var result = Ok(await Call("photobook.export", new JsonObject { ["layout"] = layout.DeepClone(), ["out"] = file }));
        Assert.Equal(4, result["pages"]!.GetValue<int>());
    }

    [Fact]
    public async Task PlanRefusesAnUnknownFormatAndAFilmWithNothingToPrint()
    {
        var unknown = await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(MakeProject(4)), ["options"] = Opts("a0") });
        Assert.Equal(-32602, unknown["error"]!["code"]!.GetValue<int>());
        var empty = new Project { Name = "Vacío", Films = new List<Film> { new() { Id = "f1", Name = "Vacío" } } };
        var none = await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(empty), ["options"] = Opts() });
        Assert.Equal(-32000, none["error"]!["code"]!.GetValue<int>());
        Assert.Contains("imprimir", none["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PhotosThatAreGoneFromTheDiskAreLeftOutAndCounted()
    {
        var project = MakeProject(8);
        File.Delete(project.Films[0].Tracks.Visual[3].Source);
        var plan = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(project), ["options"] = Opts() }));
        Assert.True(plan["skipped"]!.GetValue<int>() >= 1);
        var ids = plan["layout"]!["pages"]!.AsArray().SelectMany(p => p!["slots"]!.AsArray()).Select(s => s!["photoId"]!.GetValue<string>()).ToList();
        Assert.DoesNotContain("c003", ids);
    }

    [Fact]
    public async Task PlanTakesTheSavedCoverDesignAndIgnoresABrokenFile()
    {
        var project = MakeProject(8);
        var hero = project.Films[0].Tracks.Visual[0].Source;
        var design = new Muninn.Core.Covers.CoverDesign
        {
            Font = "playfair",
            Title = "Otoño en Asturias",
            Subtitle = "Asturias",
            Hero = new Muninn.Core.Covers.CoverImage { Path = hero, Width = 450, Height = 300 },
            Palette = new Muninn.Core.Covers.CoverPalette { Bg = "#102030" },
        };
        var coverPath = Path.Combine(_dir, "Asturias.cover.json");
        File.WriteAllText(coverPath, Muninn.Core.Model.ProjectJson.Serialize(design));
        var options = (JsonObject)Opts("booklet-cd", 8, 8, 0.5, false);
        options["coverPath"] = coverPath;
        var projectPath = Path.Combine(_dir, "Asturias.muninn.json");
        var plan = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(project), ["options"] = options.DeepClone(), ["projectPath"] = projectPath }));
        var layout = plan["layout"]!;
        Assert.Equal("Otoño en Asturias", layout["title"]!.GetValue<string>());
        Assert.Equal("playfair", layout["theme"]!["titleFont"]!.GetValue<string>());
        Assert.Equal("#102030", layout["theme"]!["bg"]!.GetValue<string>());
        Assert.Equal("cover-hero", layout["pages"]![0]!["slots"]![0]!["photoId"]!.GetValue<string>());
        // the layout the app sends back still draws with the cover's look
        var preview = Ok(await Call("photobook.preview", new JsonObject { ["layout"] = layout.DeepClone(), ["pages"] = new JsonArray(1), ["width"] = 300 }));
        Assert.True(File.Exists(preview["path"]!.GetValue<string>()));

        // without the project file, or with the design anywhere but beside it, the design is not read
        var noProject = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(project), ["options"] = options.DeepClone() }));
        Assert.Null(noProject["layout"]!["theme"]);
        var elsewhere = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(project), ["options"] = options.DeepClone(), ["projectPath"] = Path.Combine(_dir, "other", "Asturias.muninn.json") }));
        Assert.Null(elsewhere["layout"]!["theme"]);

        File.WriteAllText(coverPath, "not json at all");
        var again = Ok(await Call("photobook.plan", new JsonObject { ["project"] = ProjectJson(project), ["options"] = options, ["projectPath"] = projectPath }));
        Assert.Null(again["layout"]!["theme"]);
        Assert.NotEqual("Otoño en Asturias", again["layout"]!["title"]!.GetValue<string>());
    }

    [Fact]
    public void OnlyACoverDesignBesideTheProjectIsAccepted()
    {
        var project = Path.Combine(_dir, "Trip.muninn.json");
        var beside = Path.Combine(_dir, "Trip.cover.json");
        File.WriteAllText(beside, "{\"style\":\"poster\"}");
        Assert.Equal(Path.GetFullPath(beside), AppMethods.CoverBesideProject(beside, project));
        Assert.Null(AppMethods.CoverBesideProject(beside, null));
        Assert.Null(AppMethods.CoverBesideProject(null, project));

        // another folder, a climb out of the folder, another name, a file that is not there
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        var below = Path.Combine(_dir, "sub", "Trip.cover.json");
        File.WriteAllText(below, "{\"style\":\"poster\"}");
        Assert.Null(AppMethods.CoverBesideProject(below, project));
        Assert.Null(AppMethods.CoverBesideProject(Path.Combine(_dir, "sub", "..", "..", "Trip.cover.json"), project));
        var other = Path.Combine(_dir, "notes.json");
        File.WriteAllText(other, "{\"style\":\"poster\"}");
        Assert.Null(AppMethods.CoverBesideProject(other, project));
        Assert.Null(AppMethods.CoverBesideProject(Path.Combine(_dir, ".cover.json"), project));
        Assert.Null(AppMethods.CoverBesideProject(Path.Combine(_dir, "Gone.cover.json"), project));

        // a file over the size limit is not read at all
        var huge = Path.Combine(_dir, "Huge.cover.json");
        using (var stream = File.Create(huge))
        {
            stream.SetLength(Muninn.Core.Photobook.BookCover.MaxBytes + 1);
        }

        Assert.Null(AppMethods.CoverBesideProject(huge, project));
    }
}
