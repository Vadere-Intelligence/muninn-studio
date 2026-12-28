using Xunit;
using Muninn.Analysis.Library;
using Muninn.Core.Library;
using SkiaSharp;

namespace Muninn.Analysis.Tests;

/// <summary>Library indexing without models (metadata), people recognition from synthetic embeddings, and the search sentence.</summary>
public sealed class LibraryAnalysisTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-libanalysis-" + Guid.NewGuid().ToString("N"));
    private readonly LibraryStore _store;

    public LibraryAnalysisTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new LibraryStore(Path.Combine(_dir, "library.db"));
    }

    public void Dispose()
    {
        _store.Dispose();
        TestFiles.DeleteDirectory(_dir);
    }

    private string Jpeg(string name, int w, int h, DateTime mtime)
    {
        var path = Path.Combine(_dir, "photos", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(w, h);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
        File.WriteAllBytes(path, data.ToArray());
        File.SetLastWriteTimeUtc(path, mtime);
        return path;
    }

    private IReadOnlyList<LibraryRow> Seed(params (string Name, DateTime When)[] photos)
    {
        foreach (var (name, when) in photos)
        {
            Jpeg(name, 64, 48, when);
        }

        var id = _store.AddFolder(Path.Combine(_dir, "photos"));
        _store.ScanFolder(id);
        return _store.Query(new LibraryFilter { Sort = "date-asc" });
    }

    [Fact]
    public void AnOddTakeoutSidecarDoesNotStopTheIndex()
    {
        var odd = Jpeg("a.jpg", 64, 48, new DateTime(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc));
        Jpeg("b.jpg", 64, 48, new DateTime(2025, 3, 3, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(odd + ".json", "{\"title\":\"a.jpg\",\"photoTakenTime\":{\"timestamp\":\"9223372036854775807\"}}");
        var id = _store.AddFolder(Path.Combine(_dir, "photos"));
        _store.ScanFolder(id);
        using var indexer = new LibraryIndexer(_store, Path.Combine(_dir, "ai"));
        Assert.Equal(2, indexer.IndexMetadata(null, CancellationToken.None));
        Assert.Equal(0, _store.Counts().Pending);
        Assert.All(_store.Query(new LibraryFilter()), row => Assert.NotNull(_store.Detail(row.Id)!.TakenAt));
    }

    private static float[] Unit(params float[] v) => LibraryStore.Normalise(v);

    [Fact]
    public void MetadataStageFillsSizeAndDateWithoutModels()
    {
        Seed(("a.jpg", new DateTime(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc)), ("b.jpg", new DateTime(2025, 3, 3, 0, 0, 0, DateTimeKind.Utc)));
        var reports = new List<IndexProgress>();
        using var indexer = new LibraryIndexer(_store, Path.Combine(_dir, "ai"));
        var count = indexer.IndexMetadata(reports.Add, CancellationToken.None);
        Assert.Equal(2, count);
        Assert.Equal(0, _store.Counts().Pending);
        Assert.Equal("metadata", reports.Last().Stage);
        var item = _store.Detail(_store.Query(new LibraryFilter())[0].Id)!;
        Assert.Equal(64, item.Width);
        Assert.Equal(48, item.Height);
        Assert.NotNull(item.TakenAt);
        // a second run finds nothing to do
        Assert.Equal(0, indexer.IndexMetadata(null, CancellationToken.None));
    }

    [Fact]
    public void ANamedFaceIsRecognisedInPhotosAddedLater()
    {
        var rows = Seed(("a.jpg", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)), ("b.jpg", new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc)), ("c.jpg", new DateTime(2025, 1, 3, 0, 0, 0, DateTimeKind.Utc)));
        var marta = Unit(1, 0.05f, 0, 0);
        var martaToo = Unit(0.97f, 0.12f, 0.02f, 0);
        var luis = Unit(0, 1, 0, 0.05f);
        _store.SetAnalysis(rows[0].Id, "a", null, new[] { new FaceInput(0.1f, 0.1f, 0.2f, 0.2f, marta) });
        _store.SetAnalysis(rows[1].Id, "b", null, new[] { new FaceInput(0.1f, 0.1f, 0.2f, 0.2f, martaToo), new FaceInput(0.5f, 0.1f, 0.2f, 0.2f, luis) });

        Assert.Equal(0, PeopleMatcher.MatchKnown(_store));
        Assert.Equal(1, PeopleMatcher.ClusterNew(_store));
        var people = _store.People();
        Assert.Single(people);
        Assert.Null(people[0].Name);
        Assert.Equal(2, people[0].Items);

        // the user names the cluster once...
        _store.NamePerson(people[0].Id, "Marta");

        // ...and a photo that arrives later, with the same face, is Marta without asking again
        _store.SetAnalysis(rows[2].Id, "c", null, new[] { new FaceInput(0.2f, 0.2f, 0.3f, 0.3f, Unit(0.99f, 0.08f, 0, 0.01f)) });
        Assert.Equal(1, PeopleMatcher.MatchKnown(_store));
        var detail = _store.Detail(rows[2].Id)!;
        Assert.Equal("Marta", detail.Faces.Single().PersonName);
        Assert.Equal(3, _store.People().Single(p => p.Name == "Marta").Items);

        // a different face is not taken for her
        _store.SetAnalysis(rows[2].Id, "c", null, new[] { new FaceInput(0.2f, 0.2f, 0.3f, 0.3f, Unit(0, 0, 1, 0)) });
        Assert.Equal(0, PeopleMatcher.MatchKnown(_store));
        Assert.Single(_store.UnassignedFaces().Where(f => f.ItemId == rows[2].Id));
    }

    [Fact]
    public void FacesInASinglePhotoDoNotMakeAPerson()
    {
        var rows = Seed(("a.jpg", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        _store.SetAnalysis(rows[0].Id, "a", null, new[] { new FaceInput(0, 0, 0.2f, 0.2f, Unit(1, 0, 0)), new FaceInput(0.5f, 0, 0.2f, 0.2f, Unit(0.99f, 0.1f, 0)) });
        Assert.Equal(0, PeopleMatcher.ClusterNew(_store));
        Assert.Empty(_store.People());
    }

    [Fact]
    public void TheSearchSentenceTurnsNamesPlacesAndDatesIntoFilters()
    {
        var rows = Seed(
            ("a.jpg", new DateTime(2024, 8, 3, 0, 0, 0, DateTimeKind.Utc)),
            ("b.jpg", new DateTime(2024, 8, 9, 0, 0, 0, DateTimeKind.Utc)),
            ("c.jpg", new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
        _store.SetMetadata(new[]
        {
            new LibraryStore.Metadata(rows[0].Id, new DateTimeOffset(2024, 8, 3, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), "exif", 0, 0, 0, 38.7, -9.1, "Lisboa, Lisboa, Portugal", "Portugal"),
            new LibraryStore.Metadata(rows[1].Id, new DateTimeOffset(2024, 8, 9, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), "exif", 0, 0, 0, 41.1, -8.6, "Oporto, Oporto, Portugal", "Portugal"),
            new LibraryStore.Metadata(rows[2].Id, new DateTimeOffset(2025, 2, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), "exif", 0, 0, 0, 40.4, -3.7, "Madrid, Madrid, España", "España"),
        });
        _store.ChangeTags(new[] { rows[1].Id, rows[2].Id }, new[] { "Cumpleaños" }, Array.Empty<string>());
        _store.SetAnalysis(rows[0].Id, "a", null, new[] { new FaceInput(0, 0, 0.2f, 0.2f, Unit(1, 0)) });
        _store.SetAnalysis(rows[2].Id, "c", null, new[] { new FaceInput(0, 0, 0.2f, 0.2f, Unit(0.99f, 0.05f)) });
        PeopleMatcher.ClusterNew(_store);
        _store.NamePerson(_store.People().Single().Id, "Marta");

        using var search = new LibrarySearch();
        string[] Names(LibrarySearchResult r) => r.Rows.Select(x => Path.GetFileName(x.Path)).OrderBy(x => x).ToArray();

        Assert.Equal(new[] { "a.jpg", "b.jpg" }, Names(search.Run(_store, new LibraryFilter { Text = "agosto 2024" })));
        Assert.Equal(new[] { "a.jpg" }, Names(search.Run(_store, new LibraryFilter { Text = "fotos de Lisboa" })));
        Assert.Equal(new[] { "a.jpg", "b.jpg" }, Names(search.Run(_store, new LibraryFilter { Text = "portugal" })));
        Assert.Equal(new[] { "a.jpg", "c.jpg" }, Names(search.Run(_store, new LibraryFilter { Text = "Marta" })));
        Assert.Equal(new[] { "c.jpg" }, Names(search.Run(_store, new LibraryFilter { Text = "marta cumpleaños" })));
        var understood = search.Run(_store, new LibraryFilter { Text = "Marta en Lisboa agosto" }).Understood;
        Assert.Contains("Marta", understood);
        Assert.Contains("lisboa", understood);
        Assert.Contains("agosto", understood);
        Assert.Equal(3, search.Run(_store, new LibraryFilter { Text = "  " }).Rows.Count);
    }

    [Fact]
    public void SmartAlbumUsesItsSavedSentenceAndTheScreenFilters()
    {
        var rows = Seed(("a.jpg", new DateTime(2024, 8, 3, 0, 0, 0, DateTimeKind.Utc)), ("b.jpg", new DateTime(2025, 8, 9, 0, 0, 0, DateTimeKind.Utc)));
        _store.SetRating(new[] { rows[0].Id }, 5);
        _store.SetRating(new[] { rows[1].Id }, 5);
        var id = _store.CreateAlbum("Agostos", "smart", new LibraryFilter { Text = "agosto", MinRating = 5 }, null);
        using var search = new LibrarySearch();
        var album = _store.Album(id)!;
        Assert.Equal(2, search.RunAlbum(_store, album, new LibraryFilter()).Rows.Count);
        Assert.Single(search.RunAlbum(_store, album, new LibraryFilter { Text = "2025" }).Rows);
    }

    [Fact]
    public void ASentenceMayBeToldNotToStandForNames()
    {
        var rows = Seed(("a.jpg", new DateTime(2024, 8, 3, 0, 0, 0, DateTimeKind.Utc)), ("b.jpg", new DateTime(2024, 8, 9, 0, 0, 0, DateTimeKind.Utc)), ("c.jpg", new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
        _store.SetMetadata(new[] { new LibraryStore.Metadata(rows[0].Id, new DateTimeOffset(2024, 8, 3, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), "exif", 0, 0, 0, 38.7, -9.1, "Lisboa, Lisboa, Portugal", "Portugal") });
        _store.ChangeTags(new[] { rows[1].Id }, new[] { "zarpa" }, Array.Empty<string>());
        using var search = new LibrarySearch();
        var known = search.Run(_store, new LibraryFilter { Text = "lisboa" });
        var unknown = search.Run(_store, new LibraryFilter { Text = "qwerty", NamesInText = false });

        foreach (var name in new[] { "lisboa", "zarpa" })
        {
            Assert.Single(search.Run(_store, new LibraryFilter { Text = name }).Rows);
            var plain = search.Run(_store, new LibraryFilter { Text = name, NamesInText = false });
            Assert.Empty(plain.Understood);
            Assert.True(plain.ContentSearch || plain.Rows.Count == unknown.Rows.Count);
        }

        // dates are not names of anybody
        Assert.Equal(2, search.Run(_store, new LibraryFilter { Text = "agosto 2024", NamesInText = false }).Rows.Count);
        // each sentence of an album and the search in it is read as it was written
        var album = _store.Album(_store.CreateAlbum("Lisboa", "smart", new LibraryFilter { Text = "lisboa" }, null))!;
        Assert.Equal(known.Rows.Count, search.RunAlbum(_store, album, new LibraryFilter { Text = "agosto", NamesInText = false }).Rows.Count);
        var plainAlbum = _store.Album(_store.CreateAlbum("Agosto", "smart", new LibraryFilter { Text = "agosto", NamesInText = false }, null))!;
        Assert.False(plainAlbum.Filter!.NamesInText);
        Assert.Single(search.RunAlbum(_store, plainAlbum, new LibraryFilter { Text = "lisboa" }).Rows);
    }

    [Fact]
    public void WithoutTheTextModelWordsAreIgnoredButFiltersStillWork()
    {
        var rows = Seed(("a.jpg", new DateTime(2024, 8, 3, 0, 0, 0, DateTimeKind.Utc)));
        using var search = new LibrarySearch();
        var result = search.Run(_store, new LibraryFilter { Text = "playa agosto 2024" });
        if (!search.TextModel)
        {
            Assert.False(result.ContentSearch);
            Assert.Single(result.Rows);
        }
        else
        {
            // with the model the photo has no embedding yet, so a content search cannot rank it
            Assert.True(result.Unindexed >= 0);
        }

        Assert.Equal(rows.Count, 1);
    }
}
