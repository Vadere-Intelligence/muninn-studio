using System.Reflection;
using System.Text.Json;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>A bundled sticker: id (also its file name in renderer/stickers), Spanish name and group.</summary>
public sealed record StickerInfo(string Id, string Name, string Group);

/// <summary>One spot of a collage template, as fractions of the frame (see renderer/src/collage-templates.json).</summary>
public sealed record CollageSlot(double X, double Y, double W, double H, double? Rot = null, bool? Polaroid = null, double[]? Cut = null);

public sealed record CollageTemplate(string Id, string Name, string Group, int Count, bool? Polaroid, List<CollageSlot> Landscape, List<CollageSlot> Portrait);

/// <summary>Catalogues of stickers and collage templates, and the overlays and collages the app creates from them.</summary>
public static class OverlayFactory
{
    private static readonly Lazy<IReadOnlyList<StickerInfo>> LazyStickers = new(LoadStickers);
    private static readonly Lazy<IReadOnlyList<CollageTemplate>> LazyTemplates = new(LoadTemplates);

    public static IReadOnlyList<StickerInfo> Stickers => LazyStickers.Value;

    public static IReadOnlyList<CollageTemplate> CollageTemplates => LazyTemplates.Value;

    private sealed record RawSticker(string Id, string Name, string Group);

    private sealed record RawStickers(List<RawSticker> Stickers);

    private sealed record RawTemplates(List<CollageTemplate> Templates);

    private static Stream Resource(string name)
    {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException(name + " resource is missing.");
    }

    private static IReadOnlyList<StickerInfo> LoadStickers()
    {
        using var stream = Resource("stickers.json");
        var raw = JsonSerializer.Deserialize<RawStickers>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidDataException("Bad stickers.json");
        return raw.Stickers.Select(s => new StickerInfo(s.Id, s.Name, s.Group)).ToList();
    }

    private static IReadOnlyList<CollageTemplate> LoadTemplates()
    {
        using var stream = Resource("collage-templates.json");
        var raw = JsonSerializer.Deserialize<RawTemplates>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidDataException("Bad collage-templates.json");
        return raw.Templates;
    }

    public static CollageTemplate? FindTemplate(string id)
    {
        return CollageTemplates.FirstOrDefault(t => t.Id == id);
    }

    /// <summary>Next free overlay id (<c>o001</c> style).</summary>
    public static string NextOverlayId(IEnumerable<string> used)
    {
        var taken = used.ToHashSet(StringComparer.Ordinal);
        for (var n = 1; ; n++)
        {
            var id = $"o{n:D3}";
            if (!taken.Contains(id))
            {
                return id;
            }
        }
    }

    /// <summary>Particle styles the renderer knows (renderer/src/particles.ts).</summary>
    public static readonly IReadOnlyList<string> ParticleStyles = new[] { "snow", "rain", "confetti", "sparks", "bubbles", "petals", "dust", "hearts" };

    /// <summary>Source of a blur overlay: <c>blur:soft</c> (a smooth blur) or <c>blur:mosaic</c> (big square pixels).</summary>
    public static string BlurSource(string? style)
    {
        return string.Equals(style, "mosaic", StringComparison.OrdinalIgnoreCase) ? "blur:mosaic" : "blur:soft";
    }

    /// <summary>
    /// One blur overlay per face track of a video scene: each sits on its face (the track is baked into a path by the resolver), starts a moment before
    /// the face shows and ends a moment after the last sighting. The size is the face's, with a margin, as a fraction of the frame.
    /// </summary>
    public static List<OverlayItem> FaceBlurs(Clip clip, IReadOnlyList<Tracking.FaceTrack> tracks, string? style, double strength, OutputSettings output, IEnumerable<string> usedIds)
    {
        var used = usedIds.ToList();
        var speed = Muninn.Core.Media.VideoFx.IsFrozen(clip) ? 1 : Muninn.Core.Media.VideoFx.SpeedOf(clip);
        var sx = (double)output.Width / Math.Max(1, clip.SourceWidth);
        var sy = (double)output.Height / Math.Max(1, clip.SourceHeight);
        var fit = clip.Fit == FitMode.Cover ? Math.Max(sx, sy) : Math.Min(sx, sy);
        var items = new List<OverlayItem>();
        foreach (var track in tracks)
        {
            var id = NextOverlayId(used);
            used.Add(id);
            var boxWidth = track.W * 1.5 * clip.SourceWidth * fit;
            var boxHeight = track.H * 1.45 * clip.SourceHeight * fit;
            var start = Math.Max(0, (track.First / speed) - 0.15);
            var end = Math.Min(clip.Duration, (track.Last / speed) + 0.25);
            var created = Create(id, OverlayKind.Blur, BlurSource(style), 0, 0, "blur", output) with
            {
                Anchor = TextAnchor.Clip,
                ClipId = clip.Id,
                Start = Math.Round(start, 2),
                Duration = Math.Max(0.5, Math.Round(end - start, 2)),
                Width = Math.Round(Math.Clamp(boxWidth / output.Width, 0.02, 1), 4),
                Aspect = Math.Round(Math.Max(0.2, boxWidth / Math.Max(1, boxHeight)), 3),
                Strength = Math.Clamp(strength, 0.1, 1),
                Track = new TrackSpec
                {
                    ClipId = clip.Id,
                    SourceIn = clip.In,
                    Keyframes = track.Keyframes(),
                    BoxW = Math.Round(track.W, 4),
                    BoxH = Math.Round(track.H, 4),
                    Smoothing = 0.25,
                },
            };
            items.Add(created);
        }

        return items;
    }

    /// <summary>
    /// An overlay with the defaults of its role: <c>pip</c> (a picture in a corner with rounded corners, a white border and a shadow), <c>photo</c>
    /// (a photo laid on the scene, slightly turned), <c>logo</c> (small, in the top right corner) or <c>sticker</c>.
    /// </summary>
    public static OverlayItem Create(string id, OverlayKind kind, string source, int width, int height, string? role, OutputSettings output, double? sourceSeconds = null, bool hdr = false, bool hasAudio = false)
    {
        var portrait = output.Height > output.Width;
        var aspect = width > 0 && height > 0 ? (double)width / height : 1.0;
        role ??= kind == OverlayKind.Particles ? "particles" : kind == OverlayKind.Blur ? "blur" : kind == OverlayKind.Sticker ? "sticker" : kind == OverlayKind.Video ? "pip" : "photo";
        var item = new OverlayItem
        {
            Id = id,
            Kind = kind,
            Source = source,
            SourceWidth = width,
            SourceHeight = height,
            Hdr = hdr,
            HasAudio = kind == OverlayKind.Video && hasAudio,
            Role = role,
            Aspect = 0,
            Duration = kind == OverlayKind.Video && sourceSeconds is > 0 ? Math.Round(Math.Min(sourceSeconds.Value, 8), 1) : 4,
        };
        switch (role)
        {
            case "logo":
                return item with
                {
                    Width = portrait ? 0.2 : 0.11,
                    X = portrait ? 0.86 : 0.9,
                    Y = portrait ? 0.12 : 0.11,
                    Opacity = 0.85,
                    Fit = "contain",
                    Duration = 6,
                    Animation = new OverlayAnimation { In = "fade", InSeconds = 0.6, Out = "fade", OutSeconds = 0.6 },
                };
            case "blur":
                return item with
                {
                    Width = portrait ? 0.3 : 0.16,
                    Aspect = 1,
                    X = 0.5,
                    Y = portrait ? 0.4 : 0.42,
                    Fit = "contain",
                    Mask = new OverlayMask { Shape = "circle", Feather = 0.25 },
                    Animation = new OverlayAnimation { In = "none", InSeconds = 0, Out = "none", OutSeconds = 0 },
                };
            case "particles":
                return item with
                {
                    Width = 1,
                    X = 0.5,
                    Y = 0.5,
                    Aspect = 0,
                    Duration = 8,
                    Fit = "cover",
                    Particles = new ParticleSpec { Style = source.StartsWith("particles:", StringComparison.Ordinal) ? source["particles:".Length..] : "snow", Seed = 1 + id.Sum(c => c) % 251 },
                    Animation = new OverlayAnimation { In = "fade", InSeconds = 1, Out = "fade", OutSeconds = 1 },
                };
            case "sticker":
                return item with
                {
                    Width = portrait ? 0.4 : 0.2,
                    X = portrait ? 0.7 : 0.74,
                    Y = portrait ? 0.3 : 0.3,
                    Fit = "contain",
                    Rotation = -8,
                    Animation = new OverlayAnimation { In = "pop", InSeconds = 0.5, Out = "fade", OutSeconds = 0.3, Emphasis = "float" },
                };
            case "pip":
                return item with
                {
                    Width = portrait ? 0.46 : 0.3,
                    Aspect = kind == OverlayKind.Video && aspect > 0 ? aspect : 0,
                    X = portrait ? 0.7 : 0.8,
                    Y = portrait ? 0.62 : 0.72,
                    Radius = 0.08,
                    Border = 0.005,
                    Shadow = 0.6,
                    Animation = new OverlayAnimation { In = "pop", InSeconds = 0.5, Out = "fade", OutSeconds = 0.4 },
                };
            default:
                return item with
                {
                    Width = portrait ? 0.6 : 0.38,
                    X = portrait ? 0.5 : 0.7,
                    Y = portrait ? 0.62 : 0.5,
                    Rotation = -3,
                    Radius = 0.015,
                    Border = 0.008,
                    Shadow = 0.7,
                    Animation = new OverlayAnimation { In = "slide-right", InSeconds = 0.6, Out = "fade", OutSeconds = 0.4 },
                };
        }
    }

    /// <summary>
    /// Replaces the given photo scenes with one collage scene (at the place of the first). The scene lasts as long as the longest of them and
    /// keeps the transition of the last one; the texts and layers of those scenes move to it. Returns the project unchanged when the template does not exist or the scenes are not photos.
    /// </summary>
    public static Project MakeCollage(Project project, IReadOnlyList<string> clipIds, string templateId, string collageId)
    {
        var template = FindTemplate(templateId) ?? throw new ArgumentException($"Unknown collage template '{templateId}'.");
        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.");
        var clips = film.Tracks.Visual.ToList();
        var chosen = clipIds.Select(id => clips.FindIndex(c => c.Id == id)).Where(i => i >= 0).Distinct().OrderBy(i => i).Select(i => clips[i]).Where(c => c.Kind == ClipKind.Photo).ToList();
        if (chosen.Count == 0)
        {
            throw new ArgumentException("Pick at least one photo scene.");
        }

        // Not enough picked: take the photo scenes that follow, then the ones before.
        var pool = chosen.ToList();
        for (var i = clips.IndexOf(chosen[^1]) + 1; i < clips.Count && pool.Count < template.Count; i++)
        {
            if (clips[i].Kind == ClipKind.Photo && !pool.Contains(clips[i]))
            {
                pool.Add(clips[i]);
            }
        }

        for (var i = clips.IndexOf(chosen[0]) - 1; i >= 0 && pool.Count < template.Count; i--)
        {
            if (clips[i].Kind == ClipKind.Photo && !pool.Contains(clips[i]))
            {
                pool.Add(clips[i]);
            }
        }

        var photos = pool.Take(template.Count).OrderBy(c => clips.IndexOf(c)).ToList();
        var cells = Enumerable.Range(0, template.Count)
            .Select(i => photos[i % photos.Count])
            .Select(c => new CollageCell { Source = c.Source, SourceWidth = c.SourceWidth, SourceHeight = c.SourceHeight })
            .ToList();
        var first = clips.IndexOf(photos[0]);
        var last = clips.IndexOf(photos[^1]);
        var duration = Math.Max(5.0, photos.Max(c => c.Duration));
        var collage = new Clip
        {
            Id = collageId,
            Kind = ClipKind.Collage,
            Source = string.Empty,
            Duration = duration,
            Fit = FitMode.Cover,
            DurationLocked = true,
            Transition = clips[last].Transition,
            Collage = new CollageSpec { Template = template.Id, Cells = cells },
            Place = photos[0].Place,
            TakenAt = photos[0].TakenAt,
            Why = new List<string> { "collage" },
        };
        var ids = photos.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var result = new List<Clip>();
        for (var i = 0; i < clips.Count; i++)
        {
            if (i == first)
            {
                result.Add(collage);
            }

            if (!ids.Contains(clips[i].Id))
            {
                result.Add(clips[i]);
            }
        }

        // what hung on those photos (texts, stickers, pictures on top) hangs on the collage, at the same moment as far as it lasts
        var starts = TimelineResolver.ClipStarts(film);
        film = ProjectEditor.Reanchor(film, photos.ToDictionary(c => c.Id, c => (collageId, starts[clips.IndexOf(c)] - starts[first]), StringComparer.Ordinal), duration);
        var edited = film with { Tracks = film.Tracks with { Visual = result } };
        return project with { Films = project.Films.Select((f, i) => i == 0 ? edited : f).ToList() };
    }
}
