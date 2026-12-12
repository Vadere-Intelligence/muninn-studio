using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Places;
using Muninn.Core.Model;

namespace Muninn.Analysis.Integration;

/// <summary>
/// Fills the place (offline reverse geocoding of the photo's GPS) and the real capture time of clips that lack them: films made before the
/// project stored them, and photos added by hand. Everything is read from the files on this machine; nothing is sent anywhere.
/// </summary>
public sealed class PlaceEnricher
{
    private readonly ReverseGeocoder? _geocoder;
    // one enricher serves concurrent requests (text suggestions and automatic texts at once)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (ClipPlace? Place, DateTimeOffset? TakenAt)> _cache = new(StringComparer.Ordinal);

    public PlaceEnricher(ReverseGeocoder? geocoder)
    {
        _geocoder = geocoder;
    }

    public static PlaceEnricher CreateDefault()
    {
        return new PlaceEnricher(ReverseGeocoder.TryLoad());
    }

    /// <summary>True when some photo clip has neither a place nor a date stamp (so a pass over the files may find them).</summary>
    public static bool NeedsEnrichment(Project project)
    {
        return project.Films.SelectMany(f => f.Tracks.Visual).Any(c => c.Kind == ClipKind.Photo && c.Place is null && c.TakenAt is null);
    }

    public Project Enrich(Project project)
    {
        if (!NeedsEnrichment(project))
        {
            return project;
        }

        var films = project.Films.Select(f => f with
        {
            Tracks = f.Tracks with { Visual = f.Tracks.Visual.Select(Enrich).ToList() },
        }).ToList();
        return project with { Films = films };
    }

    private Clip Enrich(Clip clip)
    {
        if (clip.Kind != ClipKind.Photo || clip.Place is not null || clip.TakenAt is not null || !File.Exists(clip.Source))
        {
            return clip;
        }

        var key = clip.Source + "|" + File.GetLastWriteTimeUtc(clip.Source).Ticks;
        if (!_cache.TryGetValue(key, out var found))
        {
            var meta = MediaMetadata.ReadPhoto(clip.Source);
            ClipPlace? place = null;
            if (meta.Gps is { } gps && _geocoder?.Find(gps.Lat, gps.Lon) is { } near)
            {
                place = new ClipPlace(near.Name, near.Region, near.CountryCode, gps.Lat, gps.Lon);
            }

            found = (place, meta.TakenAtSource == TakenAtSources.Mtime ? null : meta.TakenAt);
            _cache[key] = found;
        }

        return clip with { Place = found.Place, TakenAt = found.TakenAt };
    }
}
