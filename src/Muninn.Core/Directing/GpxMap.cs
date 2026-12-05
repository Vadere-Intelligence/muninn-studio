using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>Puts a GPX track into a film: the maps follow it, photos without GPS are placed on it by capture time, and clips can show a corner inset with their position.</summary>
public static class GpxMap
{
    /// <summary>What loading a track did.</summary>
    public sealed record Result(Project Project, int Points, double Km, bool HasTimes, int Placed, int Timed);

    /// <summary>
    /// Stores the simplified track in the film's map settings (so every map follows it), places the clips that have a capture time but no GPS on
    /// the track and refreshes the automatic map. <paramref name="nameOf"/> gives the town of a position (offline geocoding); without it the place is called "En ruta".
    /// </summary>
    public static Result Apply(Project project, GpxTrack track, Func<double, double, ClipPlace?>? nameOf = null, TimeZoneInfo? zone = null)
    {
        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.");
        var simplified = Gpx.SimplifyTo(track.Points);
        // GPX times are UTC and clip times are wall clock: compare on the same clock
        var full = Gpx.OnCaptureClock(track.Points, zone);
        var placed = 0;
        var timed = 0;
        var clips = film.Tracks.Visual.Select(clip =>
        {
            if (clip.Kind == ClipKind.Map)
            {
                return clip;
            }

            if (clip.TakenAt is { } taken && Gpx.PositionAt(full, taken) is { } at)
            {
                timed++;
                if (clip.Place is { Lat: not null, Lon: not null })
                {
                    return clip;
                }

                placed++;
                var place = nameOf?.Invoke(at.Lat, at.Lon) ?? new ClipPlace(Loc.T("core.map.onTheRoad"), null, null);
                return clip with { Place = place with { Lat = Math.Round(at.Lat, 5), Lon = Math.Round(at.Lon, 5) } };
            }

            return clip;
        }).ToList();

        var map = film.Map with { Track = Gpx.ToPairs(simplified), Mode = film.Map.Mode == "off" ? "auto" : film.Map.Mode };
        var next = project with { Films = project.Films.Select((f, i) => i == 0 ? f with { Tracks = f.Tracks with { Visual = clips }, Map = map } : f).ToList() };
        // User maps that already exist follow the track too (an automatic one gets it from the refresh).
        next = next with
        {
            Films = next.Films.Select((f, i) => i == 0
                ? f with { Tracks = f.Tracks with { Visual = f.Tracks.Visual.Select(c => c.Kind == ClipKind.Map && c.Map is { Auto: false } ? c with { Map = c.Map with { Track = map.Track } } : c).ToList() } }
                : f).ToList(),
        };
        return new Result(MapPlanner.Refresh(next), simplified.Count, Math.Round(track.LengthKm, 1), track.HasTimes, placed, timed);
    }

    /// <summary>Removes the track and the insets that depended on it.</summary>
    public static Project Clear(Project project)
    {
        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.");
        var clips = film.Tracks.Visual.Select(c => c with
        {
            MiniMap = null,
            Map = c.Kind == ClipKind.Map && c.Map is not null ? c.Map with { Track = null } : c.Map,
        }).ToList();
        var next = film with { Tracks = film.Tracks with { Visual = clips }, Map = film.Map with { Track = null } };
        return MapPlanner.Refresh(project with { Films = project.Films.Select((f, i) => i == 0 ? next : f).ToList() });
    }

    /// <summary>Switches the corner inset on or off for the given clips (all photos and videos when <paramref name="clipIds"/> is null).</summary>
    public static Project SetMiniMap(Project project, IReadOnlyCollection<string>? clipIds, string? corner)
    {
        var film = project.Films.FirstOrDefault() ?? throw new ArgumentException("The project has no film.");
        var spec = corner is null ? null : new MiniMapSpec { Corner = MiniMapCorners.All.Contains(corner) ? corner : MiniMapCorners.BottomRight };
        var clips = film.Tracks.Visual.Select(c => c.Kind != ClipKind.Map && (clipIds is null || clipIds.Contains(c.Id)) ? c with { MiniMap = spec } : c).ToList();
        return project with { Films = project.Films.Select((f, i) => i == 0 ? f with { Tracks = f.Tracks with { Visual = clips } } : f).ToList() };
    }
}
