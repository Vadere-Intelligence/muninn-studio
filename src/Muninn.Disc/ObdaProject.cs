using System.Text.Json;
using System.Text.Json.Serialization;
using Muninn.Core.Localization;

namespace Muninn.Disc;

/// <summary>
/// The OpenBDAuth disc project ("bdauthmax-disc-graph", schema 2, OpenBDAuth 1.40.x). Only the fields we need are written;
/// OpenBDAuth fills in the defaults of every other field when it loads the file. Property names are snake_case as in its model (core/disc_model.py).
/// </summary>
public static class ObdaProject
{
    public const string SupportedVersion = "1.40.1";
    public const string Accent = "#FFC83D";

    /// <summary>Id of the "play all" title (bluray/openbdauth/play_all.py looks for it).</summary>
    public const string PlayAllId = "play_all";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public sealed record Track(string Id, string Path, string Lang);

    public sealed record Chapter(string Id, string Time, string? Name);

    public sealed record Film
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public bool IsMain { get; init; }

        /// <summary>The video stream; null only in the "play all" title, which plays the clips of the other films.</summary>
        public string? VideoBase { get; init; }
        public double Fps { get; init; }
        public List<Track> AudioTracks { get; init; } = new();
        public List<Chapter> Chapters { get; init; } = new();
    }

    public sealed record Background(string Image, double Duration, string? Video = null, string? Audio = null);

    public sealed record ButtonStyle(string Kind, string Shape, int Width, int Height, string ColorNormal, int OpacityNormal, string ColorSelected, int OpacitySelected, string ColorActivated, int OpacityActivated);

    public sealed record Button
    {
        public required string Id { get; init; }
        public required string Kind { get; init; }
        public string? Label { get; init; }
        public string? Target { get; init; }
        public string? FilmId { get; init; }
        public string? ContentRef { get; init; }
        public required int[] Position { get; init; }
        public required int[] Size { get; init; }
    }

    public sealed record Menu
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required Background Background { get; init; }
        public required List<Button> Buttons { get; init; }
        public string? DefaultButtonId { get; init; }
        public required ButtonStyle ButtonStyle { get; init; }
    }

    public sealed record Settings(string AppLang, string ProjectName, string OutputPath, string ExportFormat, string DiscTitle, bool DiscTitleMeta, string DiscSize);

    public sealed record Document
    {
        public string Format { get; init; } = "bdauthmax-disc-graph";
        public int Schema { get; init; } = 2;
        public string Version { get; init; } = SupportedVersion;
        public required List<Film> Films { get; init; }
        public required List<Menu> Menus { get; init; }
        public required string StartTarget { get; init; }
        public required Settings Settings { get; init; }
    }

    public static string Timecode(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}.{t.Milliseconds:D3}";
    }

    public static string SafeName(string text)
    {
        var cleaned = new string(text.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
        return cleaned.Length == 0 ? "MUNINN" : cleaned;
    }

    /// <summary>
    /// What "Reproducir todo" starts when there are several films: a title of its own, after those of the films, that plays all of them in the order
    /// of the disc and returns to the menu. It has no video: <c>bluray/openbdauth/play_all.py</c> writes its playlist over the clips of the films
    /// while OpenBDAuth exports the disc, so every film is stored once.
    /// </summary>
    public static string? PlayAllTarget(DiscSpec disc)
    {
        return disc.Films.Count < 2 ? null : PlayAllId;
    }

    public static Document Build(DiscSpec disc, MenuSet menus, string diskSize, string outputPath, string exportFormat)
    {
        var films = disc.Films.Select((f, n) => new Film
        {
            Id = f.Id,
            Name = f.Title,
            IsMain = n == 0,
            VideoBase = f.VideoStream,
            Fps = Math.Round(f.Format.FpsValue, 3),
            AudioTracks = f.Audio.Select(a => new Track(a.Id, a.Path, a.Language)).ToList(),
            Chapters = f.Chapters.Select((c, i) => new Chapter($"{f.Id}_c{i + 1}", Timecode(c.Time), c.Title)).ToList(),
        }).ToList();
        if (PlayAllTarget(disc) is { } playAll)
        {
            films.Add(new Film { Id = playAll, Name = Loc.T("disc.menu.playAll"), Fps = films[0].Fps });
        }

        var menuList = new List<Menu>();
        foreach (var page in menus.All())
        {
            var shape = page.Shape == MenuButtonShape.Line ? "line" : "triangle_right";
            var highlight = page.Theme?.Highlight ?? Accent;
            var style = new ButtonStyle("shape", shape, page.Shape == MenuButtonShape.Line ? 300 : 30, page.Shape == MenuButtonShape.Line ? 8 : 36, "#FFFFFF", 0, highlight, 100, "#FFFFFF", 100);
            menuList.Add(new Menu
            {
                Id = page.Id,
                Name = page.Name,
                Background = new Background(page.BackgroundPng ?? throw new InvalidOperationException($"Menu {page.Id} has no rendered background."), page.Motion?.Seconds ?? 20.0, page.Motion?.VideoStream, page.Motion?.AudioStream),
                Buttons = page.Buttons.Select(b => new Button
                {
                    Id = b.Id,
                    Kind = b.Role switch { MenuButtonRole.Chapter => "chapter", MenuButtonRole.Audio => "audio", _ => "nav" },
                    Label = b.Label,
                    Target = b.Role == MenuButtonRole.Navigate ? b.Target : null,
                    FilmId = b.FilmId,
                    ContentRef = b.ContentRef,
                    Position = new[] { b.Rect.X, b.Rect.Y },
                    Size = new[] { b.Rect.W, b.Rect.H },
                }).ToList(),
                DefaultButtonId = page.Buttons.FirstOrDefault()?.Id,
                ButtonStyle = style,
            });
        }

        return new Document
        {
            Films = films,
            Menus = menuList,
            StartTarget = MenuLayout.MainId,
            Settings = new Settings("en", SafeName(disc.Title), outputPath, exportFormat, disc.Title, true, diskSize),
        };
    }

    public static string Serialize(Document doc)
    {
        return JsonSerializer.Serialize(doc, Json) + "\n";
    }
}
