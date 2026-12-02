namespace Muninn.Core.Directing;

/// <summary>
/// Finds the odd ones out of a trip: a few photos from a very different time (an old scan, a camera with the wrong clock, a picture received long ago)
/// must not decide the title of the film ("De Maracaibo a Barcelona · 2011–2026"), its year range or the route of the map.
/// </summary>
public static class TripOutliers
{
    /// <summary>Photos this close to the median date (days) form the core of the film.</summary>
    public const double CoreDays = 180;

    /// <summary>The core must hold at least this share of the dated photos for the others to count as outliers.</summary>
    public const double CoreShare = 0.9;

    /// <summary>Fewest dated photos for which outliers are looked for (with fewer there is nothing to call odd).</summary>
    public const int MinDated = 5;

    /// <summary>An outlier of time only counts as one for the places when it is also this far (km) from the core of the trip.</summary>
    public const double FarKm = 150;

    /// <summary>
    /// For every item, true when its date is far from the dates of at least 90 % of the dated items (median date, 180 days around it).
    /// A film that really spans years has no core and so no outliers. Items without a date are never outliers.
    /// </summary>
    public static bool[] ByDate(IReadOnlyList<DateTimeOffset?> times)
    {
        var result = new bool[times.Count];
        var dated = times.Where(t => t.HasValue).Select(t => t!.Value.UtcDateTime).OrderBy(t => t).ToList();
        if (dated.Count < MinDated)
        {
            return result;
        }

        var median = dated[dated.Count / 2];
        var inCore = dated.Count(t => Math.Abs((t - median).TotalDays) <= CoreDays);
        if (inCore < dated.Count * CoreShare || inCore == dated.Count)
        {
            return result;
        }

        for (var i = 0; i < times.Count; i++)
        {
            result[i] = times[i] is { } t && Math.Abs((t.UtcDateTime - median).TotalDays) > CoreDays;
        }

        return result;
    }

    /// <summary>
    /// For every item, true when it is a date outlier (see <see cref="ByDate"/>) that is also far in space from the core of the trip (the position
    /// of the rest: more than 150 km from every photo of the core). Only these are left out of the title place and the route; a photo from another year taken in the same area is a normal stop.
    /// </summary>
    public static bool[] ByDateAndPlace(IReadOnlyList<(DateTimeOffset? Time, double? Lat, double? Lon)> items)
    {
        // Dates are judged among the photos that have a position: undated or unlocated pictures must not hide an old one that is far away.
        var late = ByDate(items.Select(i => i.Lat.HasValue && i.Lon.HasValue ? i.Time : null).ToList());
        var result = new bool[items.Count];
        if (!late.Any(l => l))
        {
            return result;
        }

        var core = Enumerable.Range(0, items.Count).Where(i => !late[i] && items[i].Lat.HasValue && items[i].Lon.HasValue).ToList();
        if (core.Count == 0)
        {
            return result;
        }

        for (var i = 0; i < items.Count; i++)
        {
            if (!late[i] || !items[i].Lat.HasValue || !items[i].Lon.HasValue)
            {
                continue;
            }

            var nearest = core.Min(k => MapPlanner.DistanceKm(items[k].Lat!.Value, items[k].Lon!.Value, items[i].Lat!.Value, items[i].Lon!.Value));
            result[i] = nearest > FarKm;
        }

        return result;
    }
}
