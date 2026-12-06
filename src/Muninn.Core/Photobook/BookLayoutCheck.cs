using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>
/// A layout handed back by the app (<c>photobook.preview</c>, <c>photobook.export</c>, also read from a saved project) is checked before it is drawn: a zero
/// width, a colour that is not one, a booklet that cannot be folded or a track point with one number would otherwise fail deep inside the renderer as an
/// internal error. The answer is a short English reason, or null when the layout can be drawn.
/// </summary>
public static class BookLayoutCheck
{
    public static string? Problem(BookLayout? layout)
    {
        if (layout is null)
        {
            return "No layout.";
        }

        if (!Size(layout.WidthMm, 10, 2000) || !Size(layout.HeightMm, 10, 2000))
        {
            return "The page size is out of range.";
        }

        if (!double.IsFinite(layout.BleedMm) || layout.BleedMm is < 0 or > 20)
        {
            return "The bleed is out of range.";
        }

        if (layout.Pages.Count == 0)
        {
            return "The book has no pages.";
        }

        if (layout.Imposed && layout.Family == BookFamily.Booklet && layout.Pages.Count % 4 != 0)
        {
            return "A folded booklet needs a multiple of four pages.";
        }

        if (layout.Track is { } track && track.Any(p => p is null || p.Length < 2 || !double.IsFinite(p[0]) || !double.IsFinite(p[1])))
        {
            return "A point of the route is not a latitude and a longitude.";
        }

        foreach (var page in layout.Pages)
        {
            if (page is null)
            {
                return "A page is empty.";
            }

            foreach (var slot in page.Slots)
            {
                if (slot is null || !Box(slot.X, slot.Y, slot.W, slot.H) || slot.Crop is null || !Box(slot.Crop.X, slot.Crop.Y, slot.Crop.W, slot.Crop.H) || slot.Crop.W <= 0 || slot.Crop.H <= 0)
                {
                    return $"A picture box on page {page.Index + 1} is out of range.";
                }
            }

            foreach (var text in page.Texts)
            {
                if (text is null || !Box(text.X, text.Y, text.W, text.H) || !Size(text.SizePt, 0.5, 500) || !double.IsFinite(text.LineHeight) || !double.IsFinite(text.Tracking) || !SKColor.TryParse(text.Color, out _))
                {
                    return $"A text on page {page.Index + 1} is out of range.";
                }
            }

            if (page.Map is { } map && (!Box(map.X, map.Y, map.W, map.H) || map.W <= 0 || map.H <= 0
                || (map.Track is { } t && t.Any(p => p is null || p.Length < 2 || !double.IsFinite(p[0]) || !double.IsFinite(p[1])))
                || map.Stops.Any(s => s is null || !double.IsFinite(s.Lat) || !double.IsFinite(s.Lon))))
            {
                return $"The map on page {page.Index + 1} is out of range.";
            }
        }

        foreach (var photo in layout.Photos.Values)
        {
            if (photo is null || photo.Width <= 0 || photo.Height <= 0)
            {
                return "A picture has no size.";
            }
        }

        return null;
    }

    private static bool Size(double value, double min, double max)
    {
        return double.IsFinite(value) && value >= min && value <= max;
    }

    private static bool Box(double x, double y, double w, double h)
    {
        return double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(w) && double.IsFinite(h) && w >= 0 && h >= 0 && Math.Abs(x) < 10_000 && Math.Abs(y) < 10_000 && w < 10_000 && h < 10_000;
    }
}
