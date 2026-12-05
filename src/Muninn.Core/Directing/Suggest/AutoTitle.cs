using Muninn.Core.Model;

namespace Muninn.Core.Directing.Suggest;

/// <summary>The name a film gets by itself when its author has not chosen one: the best title the suggester finds from the places and dates of its clips.</summary>
public static class AutoTitle
{
    /// <summary>"Verano en Asturias · 2019", "Fin de semana en Madrid"... or null when the clips carry neither place nor date.</summary>
    public static string? ForFilm(Film film)
    {
        var photos = film.Tracks.Visual
            .Where(c => c.Kind is ClipKind.Photo or ClipKind.Video && (c.Place is not null || c.TakenAt.HasValue))
            .Select(c => new SuggestPhoto(
                c.Id,
                null,
                Array.Empty<string>(),
                c.TakenAt,
                c.Place is { } p && !string.IsNullOrWhiteSpace(p.Name) ? new PlaceInfo(p.Name, p.Region is null ? null : PlaceFormat.Region(p.Region), p.Country) : null,
                c.Place?.Lat,
                c.Place?.Lon,
                0))
            .ToList();
        return photos.Count == 0 ? null : TextSuggester.Film(photos, 0, 1).FirstOrDefault()?.Text;
    }
}
