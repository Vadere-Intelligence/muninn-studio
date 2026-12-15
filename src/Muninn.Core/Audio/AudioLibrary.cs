using System.Globalization;
using System.Text;
using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Core.Audio;

/// <summary>One sound or song of the optional library (<c>&lt;tools&gt;/library</c>, made by <c>tools/setup-audio-library.sh</c>).</summary>
public sealed record LibraryItem
{
    public required string Id { get; init; }

    /// <summary><c>music</c>, <c>effect</c> or <c>ambience</c>.</summary>
    public required string Kind { get; init; }
    public string Title { get; init; } = "";
    public string TitleEs { get; init; } = "";
    public string Category { get; init; } = "";
    public string CategoryEs { get; init; } = "";
    public List<string> Tags { get; init; } = new();
    public required string File { get; init; }
    public double Duration { get; init; }
    public string License { get; init; } = "";
    public string Author { get; init; } = "";
    public string Source { get; init; } = "";

    /// <summary>Attribution line to print in the credits; empty for CC0 and public domain.</summary>
    public string Credit { get; init; } = "";
}

public sealed record LibraryManifest
{
    public int Version { get; init; } = 1;
    public List<LibraryItem> Items { get; init; } = new();
}

public sealed class AudioLibrary
{
    private readonly string _directory;

    public AudioLibrary(string? directory = null)
    {
        _directory = directory ?? AudioTools.LibraryDirectory();
    }

    public string Folder => _directory;

    public bool Installed => File.Exists(Path.Combine(_directory, "manifest.json"));

    /// <summary>The manifests already read, by path, size and date: each key typed in the search asks for the list, and reading it checks every file.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Stamp, IReadOnlyList<LibraryItem> Items)> Loaded = new(StringComparer.Ordinal);

    public IReadOnlyList<LibraryItem> Items()
    {
        var path = Path.GetFullPath(Path.Combine(_directory, "manifest.json"));
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return Array.Empty<LibraryItem>();
        }

        var stamp = $"{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (Loaded.TryGetValue(path, out var known) && known.Stamp == stamp)
        {
            return known.Items;
        }

        var manifest = ProjectJson.Deserialize<LibraryManifest>(File.ReadAllText(path));
        var items = manifest.Items.Where(i => File.Exists(FilePath(i))).ToList();
        // a library with files still missing (it is being put in place) is looked at again
        if (items.Count == manifest.Items.Count)
        {
            Loaded[path] = (stamp, items);
        }

        return items;
    }

    public string FilePath(LibraryItem item)
    {
        var full = Path.GetFullPath(Path.Combine(_directory, item.File));
        // A manifest cannot point outside the library folder.
        return full.StartsWith(Path.GetFullPath(_directory) + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : string.Empty;
    }

    public LibraryItem? Find(string id)
    {
        return Items().FirstOrDefault(i => i.Id == id);
    }

    /// <summary>Items that match the words of <paramref name="query"/> (title, tags, category, in Spanish or English; accents and case ignored), best first.</summary>
    public IReadOnlyList<LibraryItem> Search(string? query, string? kind = null, string? category = null)
    {
        var items = Items().Where(i => kind is null || kind == "any" || i.Kind == kind || (kind == "sound" && i.Kind != "music")).ToList();
        if (!string.IsNullOrWhiteSpace(category))
        {
            items = items.Where(i => i.Category == category).ToList();
        }

        var words = Fold(query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return items.OrderBy(i => i.TitleEs, StringComparer.OrdinalIgnoreCase).ToList();
        }

        return items
            .Select(i => (Item: i, Score: Score(i, words)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.TitleEs, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Item)
            .ToList();
    }

    private static int Score(LibraryItem item, string[] words)
    {
        var title = Fold(item.TitleEs + " " + item.Title);
        var tags = Fold(string.Join(' ', item.Tags));
        var other = Fold(item.CategoryEs + " " + item.Category + " " + item.Author);
        var score = 0;
        foreach (var w in words)
        {
            var s = (title.Contains(w, StringComparison.Ordinal) ? 6 : 0) + (tags.Contains(w, StringComparison.Ordinal) ? 4 : 0) + (other.Contains(w, StringComparison.Ordinal) ? 2 : 0);
            if (s == 0)
            {
                return 0;
            }

            score += s;
        }

        return score;
    }

    /// <summary>Lower case without accents.</summary>
    public static string Fold(string text)
    {
        // The server runs with invariant globalization, where Normalize leaves "canción" as it is: TextFold folds the common accents itself.
        var d = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return Muninn.Core.Library.TextFold.Fold(sb.ToString());
    }

    /// <summary>
    /// The name of a library item as the person reads it: a song keeps its own title (a name, never translated); an effect or an ambience is a
    /// description, in Spanish for a Spanish interface and in English otherwise (<paramref name="language"/>, default the language in use).
    /// The same rule as the app's sounds tab.
    /// </summary>
    public static string TitleOf(LibraryItem item, string? language = null)
    {
        var spanish = Loc.Normalize(language ?? Loc.Current) == Loc.Spanish;
        if (item.Kind != "music" && spanish && !string.IsNullOrWhiteSpace(item.TitleEs))
        {
            return item.TitleEs;
        }

        return string.IsNullOrWhiteSpace(item.Title) ? item.TitleEs : item.Title;
    }

    /// <summary>The clip a library effect becomes on a track.</summary>
    public static AudioClip ToClip(LibraryItem item, string filePath, double start, string id, string? language = null)
    {
        return new AudioClip
        {
            Id = id,
            File = filePath,
            Start = Math.Round(start, 3),
            Duration = Math.Round(item.Duration, 3),
            Label = TitleOf(item, language),
            Origin = AudioOrigin.Library,
            LibraryId = item.Id,
            Credit = string.IsNullOrWhiteSpace(item.Credit) ? null : item.Credit,
            FadeIn = 0.01,
            FadeOut = item.Kind == "ambience" ? Math.Min(1.5, item.Duration / 3) : 0.02,
        };
    }

    public static Song ToSong(LibraryItem item, string filePath)
    {
        return new Song
        {
            File = filePath,
            Duration = Math.Round(item.Duration, 3),
            Title = TitleOf(item),
            Artist = item.Author,
            LibraryId = item.Id,
            Credit = string.IsNullOrWhiteSpace(item.Credit) ? null : item.Credit,
        };
    }
}
