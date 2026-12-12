using Muninn.Core.Directing;
using Muninn.Core.Faces;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Core.Photobook;

/// <summary>What the analysis knows about a picture of the film and the print needs (the server fills it from the analysis cache, the subject mask and the still of a video).</summary>
public sealed record PhotoFacts
{
    /// <summary>Aesthetic score (LAION, 3..8 typical).</summary>
    public double? Aesthetic { get; init; }

    /// <summary>0..1 normalised sharpness.</summary>
    public double? Sharpness { get; init; }

    public bool Favourite { get; init; }
    public List<BoxN> Faces { get; init; } = new();
    public BoxN? Focus { get; init; }
    public BoxN? Subject { get; init; }

    /// <summary>A video: the picture chosen to stand for it (a file) and its size.</summary>
    public string? StillPath { get; init; }

    /// <summary>A video: the second of the source file the still was taken at (where the faces it hides are), when known.</summary>
    public double? StillAt { get; init; }

    public int Width { get; init; }
    public int Height { get; init; }
}

/// <summary>Reads a film into the <see cref="BookInput"/> of the layout: the clips in order, grouped in the film's chapters, with their captions, places and dates.</summary>
public static class BookInputBuilder
{
    /// <summary>The clips that can be printed: photos, and videos with a still. Maps and collages are drawn by the renderer and have no picture.</summary>
    public static IEnumerable<Clip> Printable(Film film)
    {
        return film.Tracks.Visual.Where(c => c.Kind is ClipKind.Photo or ClipKind.Video).SelectMany(c => c.Pair is not null && c.Kind == ClipKind.Photo ? new[] { c, PairLayout.CompanionAsClip(c) } : new[] { c });
    }

    /// <summary>
    /// The key of a clip in the facts the server hands over: the file for a photo, the clip for a video (two pieces of one video have two different stills).
    /// </summary>
    public static string FactsKey(Clip clip)
    {
        return clip.Kind == ClipKind.Video ? "clip:" + clip.Id : clip.Source;
    }

    public static double ImportanceOf(PhotoFacts? facts)
    {
        if (facts is null)
        {
            return 0.5;
        }

        var score = facts.Aesthetic is { } a && a > 0 ? Math.Clamp((a - 3.5) / 3.5, 0, 1) : 0.5;
        var sharp = facts.Sharpness ?? 0.5;
        var value = (0.62 * score) + (0.22 * sharp) + (facts.Faces.Count > 0 ? 0.08 : 0) + (facts.Favourite ? 0.18 : 0);
        return Math.Clamp(value, 0, 1);
    }

    /// <summary>
    /// The faces the scene hides, where they are on its printed picture. A video whose still has no known moment hides the faces of the whole
    /// stretch the film shows, so a face that the film hides is never printed (a little too much blur is better than a face).
    /// </summary>
    internal static BookFaceHide? HideOf(Clip clip, double? sourceSeconds)
    {
        if (clip.FaceBlur is not { Enabled: true } spec)
        {
            return null;
        }

        IEnumerable<(double X, double Y, double Rx, double Ry)> masks;
        if (sourceSeconds is { } at)
        {
            masks = FaceMaskBaker.StillMasks(clip, at);
        }
        else
        {
            var span = Math.Max(0.5, clip.Duration);
            masks = Enumerable.Range(0, 9).SelectMany(i => FaceMaskBaker.StillMasks(clip, VideoFx.SourceTimeAt(clip, span * i / 8.0)));
        }

        var list = masks.Select(m => new BookFaceMask(Math.Round(m.X, 4), Math.Round(m.Y, 4), Math.Round(m.Rx, 4), Math.Round(m.Ry, 4))).Distinct().ToList();
        return list.Count == 0 ? null : new BookFaceHide { Style = spec.Style, Strength = spec.Strength, Masks = list };
    }

    public static BookInput Build(Project project, Film film, IReadOnlyDictionary<string, PhotoFacts> facts)
    {
        var clips = film.Tracks.Visual;
        var starts = TimelineResolver.ClipStarts(film);
        var photos = new Dictionary<string, BookPhoto>(StringComparer.Ordinal);
        var order = new List<(Clip Clip, double Start)>();
        // The second photo of a diptych is a photo of the book like any other (it comes right after the first, at the same time).
        var scenes = new List<(Clip Clip, double Start)>();
        for (var i = 0; i < clips.Count; i++)
        {
            scenes.Add((clips[i], starts[i]));
            if (clips[i].Kind == ClipKind.Photo && clips[i].Pair is not null)
            {
                scenes.Add((PairLayout.CompanionAsClip(clips[i]), starts[i]));
            }
        }

        foreach (var (clip, start) in scenes)
        {
            if (clip.Kind is not (ClipKind.Photo or ClipKind.Video))
            {
                continue;
            }

            facts.TryGetValue(FactsKey(clip), out var f);
            var video = clip.Kind == ClipKind.Video;
            var path = video ? f?.StillPath : clip.Source;
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            var width = video ? (f?.Width ?? 0) : (clip.SourceWidth > 0 ? clip.SourceWidth : (f?.Width ?? 0));
            var height = video ? (f?.Height ?? 0) : (clip.SourceHeight > 0 ? clip.SourceHeight : (f?.Height ?? 0));
            if (width <= 0 || height <= 0)
            {
                continue;
            }

            var caption = film.TextItems
                .Where(t => t.Anchor == TextAnchor.Clip && t.ClipId == clip.Id && string.IsNullOrEmpty(t.Auto) && !string.IsNullOrWhiteSpace(t.Text))
                .Select(t => string.Join(' ', t.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
                .FirstOrDefault();
            photos[clip.Id] = new BookPhoto
            {
                Id = clip.Id,
                Path = path,
                Width = width,
                Height = height,
                Importance = ImportanceOf(f),
                Faces = f?.Faces.ToList() ?? new List<BoxN>(),
                Focus = f?.Focus,
                Subject = f?.Subject,
                TakenAt = clip.TakenAt,
                Place = clip.Place?.Name,
                Lat = clip.Place?.Lat,
                Lon = clip.Place?.Lon,
                Caption = caption,
                IsVideo = video,
                Look = BookLook.From(film.Look, clip.Look),
                Hide = HideOf(clip, video ? f?.StillAt : 0),
            };
            order.Add((clip, start));
        }

        var chapters = new List<BookChapter>();
        var marks = film.Chapters.OrderBy(c => c.Time).ToList();
        if (marks.Count == 0)
        {
            chapters.Add(new BookChapter { Title = string.Empty, PhotoIds = order.Select(o => o.Clip.Id).ToList() });
        }
        else
        {
            for (var k = 0; k < marks.Count; k++)
            {
                var from = k == 0 ? double.NegativeInfinity : marks[k].Time - 0.05;
                var to = k + 1 < marks.Count ? marks[k + 1].Time - 0.05 : double.PositiveInfinity;
                var inside = order.Where(o => o.Start >= from && o.Start < to).ToList();
                if (inside.Count == 0)
                {
                    continue;
                }

                // The director names a chapter «Comida · 12/08/2026 · León»: the theme is the title, the place and the dates go under it.
                var title = marks[k].Title;
                var cut = title.IndexOf(" · ", StringComparison.Ordinal);
                if (cut > 0)
                {
                    title = title[..cut].Trim();
                }

                var caption = AutoText.CaptionText(inside.Select(o => o.Clip).ToList(), false);
                chapters.Add(new BookChapter { Title = title, Subtitle = caption, PhotoIds = inside.Select(o => o.Clip.Id).ToList() });
            }
        }

        var songs = film.Tracks.Audio.Where(t => t.Kind == AudioTrackKind.Music).SelectMany(t => t.Songs)
            .GroupBy(s => s.File, StringComparer.Ordinal).Select(g => g.First())
            .Where(s => !string.IsNullOrWhiteSpace(s.Title))
            .Select(s => string.IsNullOrWhiteSpace(s.Artist) ? s.Title! : $"{s.Title} · {s.Artist}")
            .ToList();
        var titleText = !string.IsNullOrWhiteSpace(film.Intro?.Place) ? film.Intro!.Place! : (!string.IsNullOrWhiteSpace(project.Name) && project.Name != "Untitled" ? project.Name : film.Name);
        return new BookInput
        {
            Title = titleText ?? string.Empty,
            Subtitle = string.IsNullOrWhiteSpace(film.Intro?.Date) ? null : film.Intro!.Date,
            Chapters = chapters,
            Photos = photos,
            Stops = StopsOf(film, photos),
            Track = TrackOf(film),
            Music = songs,
            MusicCredits = AudioFx.Credits(film),
            CreditLines = film.AutoText.Credits.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList(),
            Language = Loc.Current,
        };
    }

    /// <summary>The places of the trip, in the order they were visited: the stops of the film's map when it has one, else the towns of the photos (at most ten).</summary>
    public static List<BookStop> StopsOf(Film film, IReadOnlyDictionary<string, BookPhoto> photos)
    {
        var mapClip = film.Tracks.Visual.FirstOrDefault(c => c.Kind == ClipKind.Map && c.Map is { Stops.Count: >= 2 });
        List<BookStop> stops;
        if (mapClip?.Map is { } map)
        {
            stops = map.Stops.Select(s => new BookStop(s.Label, s.Lat, s.Lon)).ToList();
        }
        else
        {
            var groups = new List<(string Name, double Lat, double Lon, int Count)>();
            foreach (var clip in film.Tracks.Visual)
            {
                if (clip.Place is not { Lat: { } lat, Lon: { } lon } place || string.IsNullOrWhiteSpace(place.Name) || !photos.ContainsKey(clip.Id))
                {
                    continue;
                }

                var at = groups.FindIndex(g => g.Name == place.Name);
                if (at < 0)
                {
                    groups.Add((place.Name, lat, lon, 1));
                }
                else
                {
                    groups[at] = groups[at] with { Count = groups[at].Count + 1 };
                }
            }

            if (groups.Count > 10)
            {
                var keep = groups.OrderByDescending(g => g.Count).Take(10).Select(g => g.Name).ToHashSet(StringComparer.Ordinal);
                groups = groups.Where(g => keep.Contains(g.Name)).ToList();
            }

            stops = groups.Select(g => new BookStop(g.Name, g.Lat, g.Lon)).ToList();
        }

        // a map of places that are all within a few kilometres is no map
        if (stops.Count < 2 || MaxDistanceKm(stops) < 3)
        {
            return new List<BookStop>();
        }

        return stops;
    }

    private static List<double[]>? TrackOf(Film film)
    {
        // a point with fewer than two numbers (a hand-edited project) is left out
        var track = film.Map.Track?.Where(p => p is { Length: >= 2 }).ToList();
        if (track is null || track.Count < 2)
        {
            return null;
        }

        var step = Math.Max(1, track.Count / 600);
        var list = new List<double[]>();
        for (var i = 0; i < track.Count; i += step)
        {
            list.Add(new[] { track[i][0], track[i][1] });
        }

        list.Add(new[] { track[^1][0], track[^1][1] });
        return list;
    }

    private static double MaxDistanceKm(IReadOnlyList<BookStop> stops)
    {
        var max = 0.0;
        for (var i = 0; i < stops.Count; i++)
        {
            for (var j = i + 1; j < stops.Count; j++)
            {
                var dLat = (stops[i].Lat - stops[j].Lat) * 111.0;
                var dLon = (stops[i].Lon - stops[j].Lon) * 111.0 * Math.Cos((stops[i].Lat + stops[j].Lat) / 2 * Math.PI / 180);
                max = Math.Max(max, Math.Sqrt((dLat * dLat) + (dLon * dLon)));
            }
        }

        return max;
    }
}
