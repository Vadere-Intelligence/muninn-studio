using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp;

/// <summary>
/// What the agent has written in a film, by where it wrote it. With the names of places off, a text that has one is kept from the agent, and so is a picture that
/// shows it. What the agent wrote itself is told the same whether it has one or not: otherwise it would only have to write a guess and look, to know which places
/// the film has.
/// </summary>
public sealed class TypedTexts
{
    public static readonly TypedTexts None = new(new Dictionary<string, List<string>>());

    internal TypedTexts(Dictionary<string, List<string>>? texts)
    {
        Texts = texts ?? new Dictionary<string, List<string>>();
    }

    /// <summary>By place (<see cref="In"/>). The older ones are there for what is undone and done again. The rules of the app get it as it is (<c>teller</c>).</summary>
    internal Dictionary<string, List<string>> Texts { get; }

    public bool Has(string where, string? text)
    {
        return text is not null && Texts.TryGetValue(where, out var texts) && texts.Contains(text.Trim());
    }

    /// <summary>Whether the opening card has a title the agent wrote: its own, or the name of the section, which it shows without one.</summary>
    public bool HasOpening(Film film)
    {
        return string.IsNullOrWhiteSpace(film.Intro?.Place) ? Has($"{film.Id}/name", film.Name) : Has($"{film.Id}/intro", film.Intro.Place);
    }

    /// <summary>After an edit: with the texts that are new and that the action was given.</summary>
    /// <param name="was">The film before, or null for one that has just been made.</param>
    internal TypedTexts After(Project? was, Project now, IReadOnlySet<string> given)
    {
        if (given.Count == 0)
        {
            return this;
        }

        var before = was is null ? new Dictionary<string, string>() : In(was);
        var texts = Texts.ToDictionary(t => t.Key, t => t.Value);
        foreach (var (where, text) in In(now).Where(t => before.GetValueOrDefault(t.Key) != t.Value && given.Contains(Plain(t.Value)) && !Has(t.Key, t.Value)))
        {
            texts[where] = texts.GetValueOrDefault(where, new List<string>()).Append(text).ToList();
        }

        return new TypedTexts(texts);
    }

    /// <summary>The texts of some arguments, as <see cref="After"/> looks for them.</summary>
    internal static IReadOnlySet<string> Given(object args)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        void Look(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    o.Select(p => p.Value).ToList().ForEach(Look);
                    break;
                case JsonArray a:
                    a.ToList().ForEach(Look);
                    break;
                case JsonValue v when v.TryGetValue<string>(out var text) && Plain(text) is { Length: > 0 } plain:
                    found.Add(plain);
                    break;
                default:
                    break;
            }
        }

        Look(JsonSerializer.SerializeToNode(args, args.GetType(), AgentJson.Options));
        return found;
    }

    /// <summary>The texts of a film an action can write, by a name that lasts as long as they do.</summary>
    private static Dictionary<string, string> In(Project project)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string where, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                texts[where] = text.Trim();
            }
        }

        Add("title", project.Name);
        foreach (var film in project.Films)
        {
            Add($"{film.Id}/name", film.Name);
            Add($"{film.Id}/intro", film.Intro?.Place);
            Add($"{film.Id}/closing", film.AutoText.Credits.Closing);
            foreach (var (line, i) in film.AutoText.Credits.Lines.Select((l, i) => (l, i)))
            {
                Add($"{film.Id}/credit/{i}", line);
            }

            film.TextItems.ForEach(t => Add($"{film.Id}/text/{t.Id}", t.Text));
            foreach (var clip in film.Tracks.Audio.SelectMany(t => t.Clips))
            {
                Add($"{film.Id}/label/{clip.Id}", clip.Label);
                Add($"{film.Id}/says/{clip.Id}", clip.Text);
            }

            film.Subtitles?.Cues.ForEach(c => Add($"{film.Id}/cue/{c.Id}", c.Text));
        }

        return texts;
    }

    /// <summary>A text is written in lines, and what was given may not be.</summary>
    private static string Plain(string text)
    {
        return string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
    }
}
