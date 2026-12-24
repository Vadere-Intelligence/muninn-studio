using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Timeline;

/// <summary>
/// The chapters a film really has: the ones of the montage (<see cref="Film.Chapters"/>, one per song, day or place) and the ones put by hand inside its videos
/// (<see cref="Clip.ChapterMarks"/>). The second ones are worked out from the timeline every time, never stored in film seconds, so they stay on their picture
/// whatever is done to the scenes or the music. The app has the same rule in <c>app/src/lib/chapters.ts</c>.
/// </summary>
public static class FilmChapters
{
    /// <summary>Two chapters closer than this are one: a mark takes the place of a chapter of the montage, and the first of two marks stays.</summary>
    public const double MinGap = 1.0;

    public static List<Chapter> Of(Film film)
    {
        var result = film.Chapters.OrderBy(c => c.Time).ToList();
        var marks = Marks(film);
        if (marks.Count == 0)
        {
            return result;
        }

        double? last = null;
        foreach (var mark in marks)
        {
            if (last is { } before && mark.Time - before < MinGap)
            {
                continue;
            }

            last = mark.Time;

            // The film always has a chapter at 0: a mark next to it gives it its name and does not move it.
            if (mark.Time < MinGap)
            {
                result.RemoveAll(c => c.Time < MinGap);
                result.Add(mark with { Time = 0 });
                continue;
            }

            result.RemoveAll(c => !c.FromMark && c.Time > 0.001 && Math.Abs(c.Time - mark.Time) < MinGap);
            result.Add(mark);
        }

        if (!result.Any(c => c.Time <= 0.001))
        {
            result.Add(new Chapter(Loc.T("core.chapter.start"), 0));
        }

        return result.OrderBy(c => c.Time).ToList();
    }

    private static List<Chapter> Marks(Film film)
    {
        var marks = new List<Chapter>();
        if (!film.Tracks.Visual.Any(c => c.ChapterMarks is { Count: > 0 }))
        {
            return marks;
        }

        var starts = TimelineResolver.ClipStarts(film);
        for (var i = 0; i < starts.Length; i++)
        {
            var clip = film.Tracks.Visual[i];
            if (clip.Kind != ClipKind.Video || clip.ChapterMarks is null)
            {
                continue;
            }

            foreach (var mark in clip.ChapterMarks)
            {
                if (VideoFx.OffsetOf(clip, mark.Time) is { } offset)
                {
                    marks.Add(new Chapter(mark.Title, Math.Round(starts[i] + offset, 3)) { FromMark = true });
                }
            }
        }

        return marks.OrderBy(m => m.Time).ToList();
    }
}
