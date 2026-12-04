using System.Globalization;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Grouping;

namespace Muninn.Analysis.Pipeline;

/// <summary>Turns raw measurements into quality scores, "best of group" choices and include/exclude decisions with reasons.</summary>
public static class Selection
{
    public const double BlurryBelow = 0.30;
    public const double BadExposureBelow = 0.20;
    public const double ExcludeTagScore = 0.45;

    /// <summary>Added to the group score of a photo starred in Google Photos.</summary>
    public const double FavouriteBonus = 0.20;

    /// <summary>Added to the group score of the «-editado»/«-edited» copy Google Photos made, so it is the one shown and the original is the hidden duplicate.</summary>
    public const double EditedCopyBonus = 0.12;

    public static double Composite(double sharpness, double aesthetic, double exposure, double noise)
    {
        var aesNorm = Math.Clamp((aesthetic - 3.5) / 3.5, 0, 1);
        return Math.Round(0.30 * sharpness + 0.35 * aesNorm + 0.20 * exposure + 0.15 * (1 - noise), 4);
    }

    /// <summary>Score used to choose the best photo in a duplicate group: quality plus people-aware adjustments.</summary>
    public static double GroupScore(PhotoEntry p)
    {
        var s = p.Quality;
        // Among otherwise equal copies prefer the one with more pixels (original over a chat-app resize).
        s += 0.03 * Math.Min(1.0, p.Width * (double)p.Height / 12_000_000.0);
        // a starred photo of Google Photos beats its look-alikes, and the edited copy Google made beats the original it came from
        if (p.Favourite)
        {
            s += FavouriteBonus;
        }

        if (Muninn.Core.Library.GoogleTakeout.IsEditedName(p.Path))
        {
            s += EditedCopyBonus;
        }

        if (p.Faces.Count > 0)
        {
            var closed = p.Faces.Count(f => f.EyesClosed);
            var cut = p.Faces.Count(f => f.CutOff);
            s += 0.10 * Math.Min(p.Faces.Count, 4) / 4.0;
            s -= 0.30 * closed / p.Faces.Count;
            s -= 0.15 * cut / p.Faces.Count;
        }

        return s;
    }

    public static string Describe(PhotoEntry best, IReadOnlyList<PhotoEntry> others)
    {
        var parts = new List<string>
        {
            $"Chosen {System.IO.Path.GetFileName(best.Path)} (quality {best.Quality.ToString("0.00", CultureInfo.InvariantCulture)})",
        };
        var reasons = new List<string>();
        var sharpestOther = others.Max(o => o.Sharpness);
        if (best.Sharpness - sharpestOther > 0.05)
        {
            reasons.Add($"sharper ({best.Sharpness.ToString("0.00", CultureInfo.InvariantCulture)} vs {sharpestOther.ToString("0.00", CultureInfo.InvariantCulture)})");
        }

        var bestAes = others.Max(o => o.Aesthetic);
        if (best.Aesthetic - bestAes > 0.15)
        {
            reasons.Add($"higher aesthetic ({best.Aesthetic.ToString("0.0", CultureInfo.InvariantCulture)} vs {bestAes.ToString("0.0", CultureInfo.InvariantCulture)})");
        }

        var othersClosed = others.Count(o => o.Faces.Any(f => f.EyesClosed));
        if (othersClosed > 0 && !best.Faces.Any(f => f.EyesClosed))
        {
            reasons.Add($"eyes open ({othersClosed} alternatives have closed eyes)");
        }

        var othersCut = others.Count(o => o.Faces.Any(f => f.CutOff));
        if (othersCut > 0 && !best.Faces.Any(f => f.CutOff))
        {
            reasons.Add($"no face cut off ({othersCut} alternatives do)");
        }

        if (best.Exposure.Score - others.Max(o => o.Exposure.Score) > 0.1)
        {
            reasons.Add("better exposure");
        }

        var bestPixels = (long)best.Width * best.Height;
        var otherPixels = others.Max(o => (long)o.Width * o.Height);
        if (bestPixels > otherPixels * 1.3)
        {
            reasons.Add($"higher resolution ({best.Width}x{best.Height})");
        }

        if (others.Min(o => o.Noise) - best.Noise > 0.05)
        {
            reasons.Add("less noise");
        }

        if (reasons.Count == 0)
        {
            reasons.Add($"marginally best overall (quality {best.Quality.ToString("0.00", CultureInfo.InvariantCulture)} vs {others.Max(o => o.Quality).ToString("0.00", CultureInfo.InvariantCulture)})");
        }

        return parts[0] + ": " + string.Join(", ", reasons) + $". {others.Count} alternative(s) rejected.";
    }

    /// <summary>Apply individual and group-level include decisions. Mutates the entries.</summary>
    public static void Decide(IReadOnlyList<PhotoEntry> photos, IReadOnlyList<GroupDto> groups)
    {
        var byId = photos.ToDictionary(p => p.Id);
        foreach (var p in photos)
        {
            p.Include = true;
            if (p.Damaged)
            {
                // the missing part reads as grey or blank: say what is wrong instead of "blurry" or "too dark"
                p.Include = false;
                p.Reasons.Add("excluded: damaged (incomplete image data)");
                continue;
            }

            var excludeTag = p.Tags.FirstOrDefault(t => IsExcludeTag(t.Label) && t.Score >= ExcludeTagScore);
            if (excludeTag != null)
            {
                p.Include = false;
                p.Reasons.Add($"excluded: looks like {excludeTag.Label} ({excludeTag.Score.ToString("0.00", CultureInfo.InvariantCulture)})");
            }

            if (p.Sharpness < BlurryBelow)
            {
                p.Include = false;
                p.Reasons.Add($"excluded: blurry (sharpness {p.Sharpness.ToString("0.00", CultureInfo.InvariantCulture)})");
            }

            if (p.Exposure.Score < BadExposureBelow)
            {
                p.Include = false;
                var why = p.Exposure.MeanLuma < 90 ? "too dark" : p.Exposure.ClippedBright > 0.1 ? "blown highlights" : "poor exposure";
                p.Reasons.Add($"excluded: {why} (exposure {p.Exposure.Score.ToString("0.00", CultureInfo.InvariantCulture)})");
            }
        }

        foreach (var g in groups)
        {
            var best = byId[g.BestId];
            foreach (var id in g.MediaIds.Where(i => i != g.BestId))
            {
                var p = byId[id];
                p.Include = false;
                p.IsBestInGroup = false;
                p.Reasons.Add($"excluded: {g.Kind} of {System.IO.Path.GetFileName(best.Path)} ({g.Id}), lower score");
            }

            // If even the best one is individually unusable, the whole group is dropped but we say so.
            if (!best.Include)
            {
                best.Reasons.Add("best of its group but individually below thresholds");
            }
            else
            {
                best.Reasons.Add($"best of {g.MediaIds.Count} similar photos ({g.Id})");
            }
        }

        foreach (var p in photos.Where(p => p.Include && p.Faces.Count > 0 && p.Faces.All(f => f.EyesClosed)))
        {
            p.Reasons.Add("warning: all detected faces have closed eyes (kept: no better alternative)");
        }

        foreach (var p in photos.Where(p => p.Include && p.Faces.Any(f => f.CutOff)))
        {
            p.Reasons.Add("warning: a face is cut off by the frame edge (Ken Burns avoids it)");
        }
    }

    public static bool IsExcludeTag(string label) => label is "screenshot" or "document" or "meme" or "blank";
}
