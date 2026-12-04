using System.Net;
using System.Text;
using Muninn.Analysis.Captioning;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Places;
using Muninn.Core.Directing;
using Muninn.Core.Directing.Suggest;
using SkiaSharp;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>
/// Not a check: with MUNINN_REVIEW_OUT set it writes an HTML contact sheet (thumbnail, description, tags, suggestions) of the real photos so a
/// person can read the suggestions critically. Without the variable or the models it does nothing.
/// </summary>
public class AiTitlesReviewSheet
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Fact]
    [Trait("Requires", "Models")]
    public void WriteContactSheet()
    {
        var output = Environment.GetEnvironmentVariable("MUNINN_REVIEW_OUT");
        if (string.IsNullOrEmpty(output) || !FlorenceCaptioner.Available)
        {
            return;
        }

        Directory.CreateDirectory(output);
        var cacheDir = Path.Combine(output, ".cache");
        Directory.CreateDirectory(cacheDir);
        var geocoder = ReverseGeocoder.TryLoad();
        var sets = new List<(string Name, List<string> Files)>
        {
            ("photostory-media/photos", Directory.GetFiles(Path.Combine(Home, "projects", "photostory-media", "photos")).Where(ImageLoader.IsPhoto).Where(f => !f.EndsWith(".heic")).Order().ToList()),
            ("e2e trip", Directory.GetFiles(Path.Combine(Home, "projects", "photostory", "out", "e2e", "_media", "trip"), "*.jpg").Order().ToList()),
        };
        var html = new StringBuilder("<!doctype html><meta charset=utf-8><title>Sugerencias de títulos</title><style>body{font:14px system-ui;margin:24px;background:#151515;color:#eee}.film{margin:0 0 28px;padding:14px;background:#222;border-radius:8px}.film h2{margin:0 0 6px}.opt{display:inline-block;margin:4px 8px 4px 0;padding:4px 10px;background:#3a2a30;border-radius:14px;color:#ffd0da}.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(250px,1fr));gap:12px}.card{background:#222;border-radius:8px;padding:8px}.card img{width:100%;height:160px;object-fit:cover;border-radius:6px}.cap{color:#9aa;font-size:12px}small{color:#789}</style>");
        foreach (var (name, files) in sets)
        {
            var looks = PhotoDescriber.Describe(files, cacheDir, captions: true);
            var photos = new List<SuggestPhoto>();
            var cards = new StringBuilder();
            foreach (var file in files)
            {
                var meta = MediaMetadata.ReadPhoto(file);
                PlaceInfo? place = null;
                if (meta.Gps is { } gps && geocoder?.Find(gps.Lat, gps.Lon) is { } near)
                {
                    place = new PlaceInfo(near.Name, near.Region is null ? null : PlaceFormat.Region(near.Region), near.CountryCode);
                }

                var look = looks.GetValueOrDefault(file);
                var taken = meta.TakenAtSource == TakenAtSources.Mtime ? null : meta.TakenAt;
                var photo = new SuggestPhoto(file, look?.Caption, look?.Tags ?? Array.Empty<string>(), taken, place, meta.Gps?.Lat, meta.Gps?.Lon, look?.Faces ?? 0);
                photos.Add(photo);
                var options = TextSuggester.Photo(photo, 0, 3);
                cards.Append($"<div class=card><img src=\"{Thumb(file)}\"><div class=cap>{WebUtility.HtmlEncode(Path.GetFileName(file))}<br>{WebUtility.HtmlEncode(look?.Caption ?? "")}<br><small>{WebUtility.HtmlEncode(string.Join(", ", look?.Tags ?? Array.Empty<string>()))} · caras {look?.Faces} · {WebUtility.HtmlEncode(place?.Name ?? "sin lugar")} · {taken:yyyy-MM-dd HH:mm}</small></div>");
                foreach (var o in options)
                {
                    cards.Append($"<span class=opt>{WebUtility.HtmlEncode(o.Text)}</span>");
                }

                cards.Append("</div>");
            }

            html.Append($"<h1>{WebUtility.HtmlEncode(name)} ({files.Count} fotos)</h1><div class=film><h2>Título de la película</h2>");
            for (var seed = 0; seed < 3; seed++)
            {
                html.Append($"<div>seed {seed}: ");
                foreach (var o in TextSuggester.Film(photos, seed, 3))
                {
                    html.Append($"<span class=opt>{WebUtility.HtmlEncode(o.Text)}</span>");
                }

                html.Append("</div>");
            }

            // chapters: groups by calendar day, else sequential blocks of 6
            var byDay = photos.Where(p => p.TakenAt.HasValue).GroupBy(p => p.TakenAt!.Value.Date).OrderBy(g => g.Key).Select(g => (IReadOnlyList<SuggestPhoto>)g.ToList()).ToList();
            var groups = byDay.Count >= 2 ? byDay : photos.Chunk(6).Select(c => (IReadOnlyList<SuggestPhoto>)c.ToList()).ToList();
            var chapters = TextSuggester.Chapters(groups, 0, 3);
            html.Append("<h2>Capítulos</h2>");
            for (var i = 0; i < groups.Count; i++)
            {
                html.Append($"<div>capítulo {i + 1} ({groups[i].Count} fotos): ");
                foreach (var o in chapters[i])
                {
                    html.Append($"<span class=opt>{WebUtility.HtmlEncode(o.Text)}</span>");
                }

                html.Append("</div>");
            }

            html.Append("</div><h2>Pies de foto</h2><div class=grid>").Append(cards).Append("</div>");
        }

        // Realistic scenarios: the real descriptions and tags of the photos, with a made-up place and dates.
        var all = sets[0].Files;
        var pool = PhotoDescriber.Describe(all, cacheDir, captions: true);
        List<SuggestPhoto> Scenario(Func<PhotoLook, bool> pick, string town, string region, string country, double lat, double lon, DateTime start, int days, int perDay)
        {
            var chosen = all.Where(f => pool.TryGetValue(f, out var l) && pick(l)).Take(days * perDay).ToList();
            return chosen.Select((f, i) => new SuggestPhoto(f, pool[f].Caption, pool[f].Tags, new DateTimeOffset(start.AddDays(i / perDay).AddHours(10 + (i % perDay) * 2), TimeSpan.Zero), new PlaceInfo(town, region, country), lat, lon, pool[f].Faces)).ToList();
        }

        bool Says(PhotoLook l, params string[] words) => l.Caption is { } c && words.Any(w => c.Contains(w, StringComparison.OrdinalIgnoreCase));
        var scenarios = new (string Name, List<SuggestPhoto> Photos)[]
        {
            ("Playa en agosto, Gijón", Scenario(l => Says(l, "beach", "ocean", "water", "cliff", "sunset"), "Gijón", "Asturias", "ES", 43.53, -5.66, new DateTime(2019, 8, 10), 5, 2)),
            ("Nieve en febrero, Sierra Nevada", Scenario(l => Says(l, "snow"), "Sierra Nevada", "Andalucía", "ES", 37.09, -3.39, new DateTime(2020, 2, 8), 2, 2)),
            ("Navidad en Oviedo (comida, niños, grupo)", Scenario(l => Says(l, "table", "food", "cake", "children", "people"), "Oviedo", "Asturias", "ES", 43.36, -5.85, new DateTime(2019, 12, 24), 3, 3)),
            ("Fin de semana en Madrid", Scenario(l => Says(l, "street", "building", "city", "fountain"), "Madrid", "Community of Madrid", "ES", 40.42, -3.70, new DateTime(2021, 5, 15), 2, 4)),
            ("Excursión al monte, un día", Scenario(l => Says(l, "forest", "woods", "mountain", "field", "road"), "Cangas de Onís", "Principality of Asturias", "ES", 43.35, -5.13, new DateTime(2022, 10, 16), 1, 6)),
            ("Semana Santa en Sevilla", Scenario(l => Says(l, "people", "street", "building", "crowd"), "Sevilla", "Andalusia", "ES", 37.39, -5.99, new DateTime(2023, 4, 4), 4, 2)),
        };
        html.Append("<h1>Escenarios con lugar y fechas inventados</h1>");
        foreach (var (name, photos) in scenarios)
        {
            if (photos.Count == 0)
            {
                continue;
            }

            html.Append($"<div class=film><h2>{WebUtility.HtmlEncode(name)} ({photos.Count} fotos)</h2>");
            for (var seed = 0; seed < 3; seed++)
            {
                html.Append($"<div>seed {seed}: ");
                foreach (var o in TextSuggester.Film(photos, seed, 3))
                {
                    html.Append($"<span class=opt>{WebUtility.HtmlEncode(o.Text)}</span>");
                }

                html.Append("</div>");
            }

            var byDay = photos.GroupBy(p => p.TakenAt!.Value.Date).OrderBy(g => g.Key).Select(g => (IReadOnlyList<SuggestPhoto>)g.ToList()).ToList();
            var chapters = TextSuggester.Chapters(byDay, 0, 3);
            for (var i = 0; i < byDay.Count; i++)
            {
                html.Append($"<div>capítulo {i + 1} ({byDay[i].Count} fotos): ");
                foreach (var o in chapters[i])
                {
                    html.Append($"<span class=opt>{WebUtility.HtmlEncode(o.Text)}</span>");
                }

                html.Append("</div>");
            }

            html.Append("<div>fotos: ");
            foreach (var photo in photos.Take(6))
            {
                html.Append($"<img src=\"{Thumb(photo.Id)}\" style=\"height:60px;vertical-align:middle\"> ");
                foreach (var o in TextSuggester.Photo(photo, 0, 2))
                {
                    html.Append($"<span class=opt>{WebUtility.HtmlEncode(o.Text)}</span>");
                }
            }

            html.Append("</div></div>");
        }

        File.WriteAllText(Path.Combine(output, "index.html"), html.ToString());
    }

    private static string Thumb(string file)
    {
        var image = ImageLoader.Load(file, 320);
        var pixels = new byte[image.Width * image.Height * 4];
        for (var i = 0; i < image.Width * image.Height; i++)
        {
            pixels[i * 4] = image.Data[i * 3];
            pixels[(i * 4) + 1] = image.Data[(i * 3) + 1];
            pixels[(i * 4) + 2] = image.Data[(i * 3) + 2];
            pixels[(i * 4) + 3] = 255;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Jpeg, 70);
        return "data:image/jpeg;base64," + Convert.ToBase64String(data.ToArray());
    }
}
