using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>Text Muninn writes by itself: the "place · date" caption at the start of every chapter and the end credits.</summary>
public static class AutoText
{
    public const string ChapterCaption = "chapter-caption";
    public const string Credits = "credits";

    /// <summary>Seconds after the chapter's first picture appears before its caption comes in.</summary>
    public const double CaptionDelay = 0.7;

    /// <summary>Most frequent town of the clips (ties go to the earliest); null without places.</summary>
    public static string? MajorityTown(IEnumerable<Clip> clips)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var clip in clips)
        {
            if (clip.Place is not { } place || string.IsNullOrWhiteSpace(place.Name))
            {
                continue;
            }

            if (!counts.ContainsKey(place.Name))
            {
                order.Add(place.Name);
            }

            counts[place.Name] = counts.GetValueOrDefault(place.Name) + 1;
        }

        return order.Count == 0 ? null : order.OrderByDescending(n => counts[n]).ThenBy(n => order.IndexOf(n)).First();
    }

    /// <summary>Caption of a chapter from its clips: the town and the date range of the real capture dates, joined with " · " (or a line break). Null when neither is known.</summary>
    public static string? CaptionText(IReadOnlyList<Clip> chapterClips, bool twoLines)
    {
        var place = MajorityTown(chapterClips);
        var days = chapterClips.Where(c => c.TakenAt.HasValue).Select(c => c.TakenAt!.Value.Date).ToList();
        var date = IntroText.Date(days);
        if (place is null && date is null)
        {
            return null;
        }

        if (place is null || date is null)
        {
            return place ?? date;
        }

        return twoLines ? place + "\n" + date : place + " · " + date;
    }

    /// <summary>The film with its automatic text brought up to date (chapter captions and credits). Items the user edited (<see cref="TextItem.Locked"/>) are kept.</summary>
    public static Film Refresh(Film film)
    {
        var kept = film.TextItems
            .Where(t => t.Auto is null
                || (t.Locked && ((t.Auto == ChapterCaption && film.AutoText.ChapterCaptions) || (t.Auto == Credits && film.AutoText.Credits.Enabled))))
            .ToList();
        var items = new List<TextItem>(kept);
        var used = items.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        TextItem? credits = null;
        if (film.AutoText.Credits.Enabled)
        {
            credits = kept.FirstOrDefault(t => t.Auto == Credits) ?? BuildCredits(film);
        }

        if (film.AutoText.ChapterCaptions)
        {
            // A caption never runs into the credits.
            var creditsStart = credits is null ? double.PositiveInfinity : Math.Max(0, TimelineResolver.TotalDuration(film) - credits.Duration + credits.Start);
            items.AddRange(BuildCaptions(film, kept, used, creditsStart));
        }

        if (credits is not null && !kept.Contains(credits))
        {
            items.Add(credits);
        }

        return film with { TextItems = items };
    }

    private static List<TextItem> BuildCaptions(Film film, List<TextItem> kept, HashSet<string> usedIds, double creditsStart)
    {
        var clips = film.Tracks.Visual;
        var result = new List<TextItem>();
        if (clips.Count == 0)
        {
            return result;
        }

        var templates = TextTemplates.Default;
        var template = templates.Find(film.AutoText.CaptionTemplate) ?? templates.Find("lower-third-classic");
        var twoLines = template is not null && template.Item.ContainsKey("secondary");
        var starts = TimelineResolver.ClipStarts(film);
        var chapters = film.Chapters.Count > 0 ? film.Chapters.OrderBy(c => c.Time).ToList() : new List<Chapter> { new(Loc.T("core.chapter.start"), 0) };
        var intro = film.Intro is { Active: true } i ? i : null;
        for (var c = 0; c < chapters.Count; c++)
        {
            var from = c == 0 ? double.NegativeInfinity : chapters[c].Time - 0.01;
            var to = c == chapters.Count - 1 ? double.PositiveInfinity : chapters[c + 1].Time - 0.01;
            var members = new List<Clip>();
            var chapterStart = double.NaN;
            for (var k = 0; k < clips.Count; k++)
            {
                if (starts[k] >= from && starts[k] < to && clips[k].Kind != ClipKind.Map)
                {
                    members.Add(clips[k]);
                    if (double.IsNaN(chapterStart))
                    {
                        chapterStart = starts[k];
                    }
                }
            }

            if (members.Count == 0)
            {
                continue;
            }

            var text = CaptionText(members, twoLines);
            if (text is null)
            {
                continue;
            }

            // The opening slide already says where and when: its own chapter does not repeat it.
            if (c == 0 && intro is not null && SameAsIntro(text, intro))
            {
                continue;
            }

            var first = members[0];
            if (kept.Any(t => t.Auto == ChapterCaption && t.ClipId == first.Id))
            {
                continue;
            }

            var end = c == chapters.Count - 1 ? TimelineResolver.TotalDuration(film) : chapters[c + 1].Time;
            var available = Math.Min(end - chapterStart - CaptionDelay - 0.6, creditsStart - 0.3 - chapterStart - CaptionDelay);
            var template4 = template?.Duration ?? 4.5;
            var duration = Math.Min(template4, available);
            if (duration < 1.5)
            {
                continue;
            }

            var id = UniqueId("cap", c + 1, usedIds);
            result.Add(templates.Create(template?.Id ?? "lower-third-classic", id, text, TextAnchor.Clip, first.Id, CaptionDelay, Director.Round(duration)) with { Auto = ChapterCaption });
        }

        return result;
    }

    private static bool SameAsIntro(string caption, Intro intro)
    {
        var flat = caption.Replace('\n', ' ').Replace(" · ", " ", StringComparison.Ordinal);
        var introText = string.Join(' ', new[] { intro.Place, intro.Date }.Where(p => !string.IsNullOrWhiteSpace(p)));
        return string.Equals(flat, introText, StringComparison.OrdinalIgnoreCase);
    }

    private static string UniqueId(string prefix, int n, HashSet<string> used)
    {
        var id = $"{prefix}{n}";
        while (!used.Add(id))
        {
            id += "x";
        }

        return id;
    }

    /// <summary>The credits block: closing word, the songs (from their tags) and the user's own lines.</summary>
    public static string CreditsText(Film film)
    {
        var settings = film.AutoText.Credits;
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.Closing))
        {
            lines.Add(settings.Closing.Trim());
        }

        if (settings.ShowMusic)
        {
            var songs = film.Tracks.Audio.Where(t => t.Kind == AudioTrackKind.Music).SelectMany(t => t.Songs)
                .GroupBy(s => s.File, StringComparer.Ordinal).Select(g => g.First())
                .Where(s => !string.IsNullOrWhiteSpace(s.Title)).ToList();
            if (songs.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add(Loc.T("core.credits.music"));
                lines.AddRange(songs.Select(s => string.IsNullOrWhiteSpace(s.Artist) ? s.Title! : $"{s.Title} · {s.Artist}"));
            }
        }

        // Music and sounds under a licence that asks for the author (CC BY) are always named, whatever the music switch says.
        var attributions = Muninn.Core.Pipeline.AudioFx.Credits(film);
        if (attributions.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add(Loc.T("core.credits.licensed"));
            lines.AddRange(attributions);
        }

        var custom = settings.Lines.Select(l => l.TrimEnd()).ToList();
        while (custom.Count > 0 && custom[^1].Length == 0)
        {
            custom.RemoveAt(custom.Count - 1);
        }

        if (custom.Count > 0)
        {
            lines.Add(string.Empty);
            lines.AddRange(custom);
        }

        return string.Join('\n', lines);
    }

    public static TextItem? BuildCredits(Film film)
    {
        var text = CreditsText(film);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var settings = film.AutoText.Credits;
        var templates = TextTemplates.Default;
        var template = templates.Find(settings.Template) ?? templates.Find("credits-end");
        var roll = template?.Item["animation"]?["in"]?.GetValue<string>() == "roll";
        var lineCount = text.Split('\n').Length;
        var wanted = settings.Duration > 0 ? settings.Duration : (roll ? Math.Max(8, 4 + (lineCount * 1.1)) : Math.Max(6, 3.5 + (lineCount * 0.5)));
        var total = TimelineResolver.TotalDuration(film);
        var duration = Math.Min(wanted, Math.Max(3, total * 0.5));
        return templates.Create(template?.Id ?? "credits-end", "credits", text, TextAnchor.End, null, 0, Director.Round(duration)) with { Auto = Credits };
    }

    /// <summary>Applies the automatic text of every film of the project.</summary>
    public static Project Refresh(Project project)
    {
        return project with { Films = project.Films.Select(Refresh).ToList() };
    }

    /// <summary>Next free id for a text item typed by hand.</summary>
    public static string NextTextId(IEnumerable<string> used)
    {
        var taken = used.ToHashSet(StringComparer.Ordinal);
        for (var n = 1; ; n++)
        {
            var id = $"t{n:D3}";
            if (!taken.Contains(id))
            {
                return id;
            }
        }
    }

    internal static string Culture(double v)
    {
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
