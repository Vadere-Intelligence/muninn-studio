using System.Globalization;
using Muninn.Core.Model;

namespace Muninn.Core.Audio;

/// <summary>
/// Subtitles painted on the picture by the text layer (the same renderer, fonts and safe area as titles and captions): every cue becomes a
/// <see cref="TextItem"/> that exists only for the plan, never in the project. Four looks: classic (outlined text), box (dark band),
/// karaoke (the word being said lights up) and cine (thin italic serif, wide spacing).
/// </summary>
public static class SubtitleLayer
{
    public static readonly string[] Presets = { "classic", "box", "karaoke", "cine" };

    public const string ItemPrefix = "sub-";

    /// <summary>The look to use: the chosen preset or, for older films, the one the box / highlight switches meant.</summary>
    public static string PresetOf(SubtitleStyle style)
    {
        if (style.Preset is { } chosen && Presets.Contains(chosen, StringComparer.Ordinal))
        {
            return chosen;
        }

        return style.Highlight ? "karaoke" : style.Background ? "box" : "classic";
    }

    /// <summary>Text items of the cues, ready to be put in the render plan (empty when the subtitles are off or not painted on the picture).</summary>
    public static List<TextItem> Items(SubtitleTrack? track, int width, int height)
    {
        var items = new List<TextItem>();
        if (track is not { Enabled: true, Burn: true })
        {
            return items;
        }

        var style = track.Style;
        var preset = PresetOf(style);
        var portrait = height > width;
        var size = Math.Clamp(style.Size, 2, 12) / 100 * (portrait ? 1.3 : 1);
        var top = string.Equals(style.Position, "top", StringComparison.OrdinalIgnoreCase);
        foreach (var cue in track.Cues.OrderBy(c => c.Start))
        {
            if (string.IsNullOrWhiteSpace(cue.Text) || cue.End <= cue.Start)
            {
                continue;
            }

            var id = ItemPrefix + (string.IsNullOrEmpty(cue.Id) ? items.Count.ToString(CultureInfo.InvariantCulture) : cue.Id);
            items.Add(ItemFor(cue, id, preset, size, top, portrait));
        }

        return items;
    }

    private static TextItem ItemFor(SubtitleCue cue, string id, string preset, double size, bool top, bool portrait)
    {
        var text = cue.Text.Trim();
        var item = new TextItem
        {
            Id = id,
            Text = text,
            Anchor = TextAnchor.Time,
            Start = cue.Start,
            Duration = cue.End - cue.Start,
            Size = size,
            Align = TextAlign.Center,
            X = 0.5,

            // The text layer keeps the block inside the safe area (in vertical, above the phone's own controls), so the edge is enough.
            Y = top ? 0.02 : 0.99,
            MaxWidth = portrait ? 0.96 : 0.82,
            LineHeight = 1.18,
            Animation = new TextAnimation { In = "fade", InSeconds = 0.1, Out = "fade", OutSeconds = 0.1 },
            Template = "subtitle-" + preset,
        };
        switch (preset)
        {
            case "box":
                return item with { Weight = 600, Shadow = 0, BoxColor = "#000000", BoxOpacity = 0.62, BoxPadding = 0.32, BoxRadius = 0.22 };
            case "cine":
                return item with
                {
                    Font = "Cormorant Garamond",
                    Weight = 600,
                    Italic = true,
                    Size = size * 1.12,
                    Tracking = 0.04,
                    Shadow = 0.8,
                    Animation = new TextAnimation { In = "fade", InSeconds = 0.35, Out = "fade", OutSeconds = 0.35 },
                };
            case "karaoke":
                return item with { Weight = 800, Outline = 0.07, OutlineColor = "#000000", Shadow = 0.5, Highlight = HighlightOf(cue, text), Animation = new TextAnimation { In = "none", InSeconds = 0, Out = "none", OutSeconds = 0 } };
            default:
                return item with { Weight = 700, Outline = 0.06, OutlineColor = "#000000", Shadow = 0.5 };
        }
    }

    /// <summary>
    /// Word times of a cue for the highlight. Only when the cue still has the words it was made with (a corrected text loses its times)
    /// and each word of the text matches one of them; otherwise null and the cue is drawn plain.
    /// </summary>
    public static TextHighlight? HighlightOf(SubtitleCue cue, string text)
    {
        var shown = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (cue.Words.Count == 0 || cue.Words.Count != shown.Length)
        {
            return null;
        }

        for (var i = 0; i < shown.Length; i++)
        {
            if (!string.Equals(shown[i], cue.Words[i].Text, StringComparison.Ordinal))
            {
                return null;
            }
        }

        // A word stays lit until the next one starts, so there is always one in colour while somebody speaks.
        var words = new List<TextWord>();
        for (var i = 0; i < cue.Words.Count; i++)
        {
            var start = cue.Words[i].Start - cue.Start;
            var end = i + 1 < cue.Words.Count ? cue.Words[i + 1].Start - cue.Start : cue.End - cue.Start;
            words.Add(new TextWord(Math.Round(Math.Max(0, start), 3), Math.Round(Math.Max(start + 0.05, end), 3)));
        }

        return new TextHighlight { Color = "#f4b24b", Words = words };
    }
}
