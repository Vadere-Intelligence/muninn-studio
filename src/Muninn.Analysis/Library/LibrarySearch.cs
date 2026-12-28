using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using Muninn.Analysis.Search;
using Muninn.Core.Library;

namespace Muninn.Analysis.Library;

/// <param name="ContentSearch">The words were matched against the picture contents with CLIP.</param>
/// <param name="TextModel">The CLIP text model is installed (when it is not, only dates, places, people and tags can be searched).</param>
/// <param name="Unindexed">Photos that match the filters but have no embedding yet (still being indexed).</param>
public sealed record LibrarySearchResult(IReadOnlyList<LibraryRow> Rows, string? English, bool ContentSearch, bool TextModel, int Unindexed, IReadOnlyList<string> Understood);

/// <summary>
/// The search box of the library. A sentence such as «Marta en la playa en agosto 2024» is taken apart: the names of people and tags the user
/// created, the places of the library and the dates become filters (SQL, exact); what is left («playa») goes to CLIP, which is compared with the
/// image embeddings stored in the library. The same text works inside a smart album.
/// </summary>
public sealed class LibrarySearch : IDisposable
{
    private readonly Lazy<ClipTextEncoder?> _encoder = new(() => ClipTextEncoder.Available ? new ClipTextEncoder(new OnnxRuntimeFactory(ComputeMode.Cpu)) : null);
    private readonly Lazy<TagClassifier?> _tags = new(() => ModelLocator.HasModel("clip_tags.json") ? new TagClassifier() : null);

    public bool TextModel => ClipTextEncoder.Available;

    public LibrarySearchResult Run(LibraryStore store, LibraryFilter filter, CancellationToken ct = default)
    {
        return Run(store, Understand(store, filter), ct);
    }

    /// <param name="Filter">What the sentence says of people, tags, places and dates, with what the filter already had.</param>
    /// <param name="Words">What is left of it.</param>
    private sealed record Sentence(LibraryFilter Filter, IReadOnlyList<string> Words, IReadOnlyList<string> Understood);

    private static Sentence Understand(LibraryStore store, LibraryFilter filter)
    {
        var text = filter.Text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return new Sentence(filter, Array.Empty<string>(), Array.Empty<string>());
        }

        var understood = new List<string>();
        var folded = " " + string.Join(' ', TextFold.Fold(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) + " ";

        // the names the user gave (people, tags) are exact filters
        var people = new List<long>(filter.People);
        foreach (var person in (filter.NamesInText ? store.People() : Array.Empty<LibraryPerson>()).Where(p => p.Name is not null).OrderByDescending(p => p.Name!.Length))
        {
            var needle = " " + TextFold.Fold(person.Name) + " ";
            if (folded.Contains(needle, StringComparison.Ordinal))
            {
                people.Add(person.Id);
                understood.Add(person.Name!);
                folded = folded.Replace(needle, " ", StringComparison.Ordinal);
            }
        }

        var tags = new List<string>(filter.Tags);
        foreach (var tag in (filter.NamesInText ? store.TagCounts() : Array.Empty<LibraryCount>()).OrderByDescending(t => t.Name.Length))
        {
            var needle = " " + TextFold.Fold(tag.Name) + " ";
            if (folded.Contains(needle, StringComparison.Ordinal))
            {
                tags.Add(tag.Name);
                understood.Add("#" + tag.Name);
                folded = folded.Replace(needle, " ", StringComparison.Ordinal);
            }
        }

        var knownPlaces = (filter.NamesInText ? store.PlaceCounts(500) : Array.Empty<LibraryCount>()).SelectMany(p => p.Name.Split(',', '·', '/')).Select(p => p.Trim()).Where(p => p.Length > 0);
        var parsed = SpanishQuery.Parse(folded.Trim(), knownPlaces);
        understood.AddRange(parsed.Years.Select(y => y.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        understood.AddRange(parsed.Days.Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (parsed.Months.Count is > 0 and <= 3)
        {
            understood.AddRange(parsed.Months.Select(SpanishQuery.MonthName));
        }

        understood.AddRange(parsed.Places);

        var effective = filter with
        {
            Text = null,
            People = people.Distinct().ToList(),
            Tags = tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Years = filter.Years.Concat(parsed.Years).Distinct().ToList(),
            Months = filter.Months.Concat(parsed.Months).Distinct().ToList(),
            Days = filter.Days.Concat(parsed.Days).Distinct().ToList(),
            Place = filter.Place ?? parsed.Places.FirstOrDefault(),
        };
        return new Sentence(effective, parsed.Words, understood);
    }

    private LibrarySearchResult Run(LibraryStore store, Sentence sentence, CancellationToken ct)
    {
        var (filter, words, understood) = sentence;
        var rows = Resolve(store, filter);

        var english = SpanishQuery.ToEnglish(words);
        if (english is null)
        {
            return new LibrarySearchResult(rows, null, false, TextModel, 0, understood);
        }

        float[]? vector = TagEmbedding(words);
        if (vector is null && _encoder.Value is { } encoder)
        {
            vector = encoder.Encode(english);
        }

        if (vector is null)
        {
            // no text model: the words cannot be understood, the filters still apply
            return new LibrarySearchResult(rows, english, false, false, 0, understood);
        }

        var embeddings = store.Embeddings(rows.Select(r => r.Id));
        var scored = new List<LibraryRow>();
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (embeddings.TryGetValue(row.Id, out var e) && e.Length == vector.Length)
            {
                scored.Add(row with { Score = Math.Round(PeopleMatcher.Dot(e, vector), 4) });
            }
        }

        scored = scored.OrderByDescending(r => r.Score).ToList();
        if (scored.Count > 0)
        {
            var floor = Math.Max(MediaSearch.MinScore, scored[0].Score!.Value - MediaSearch.Band);
            scored = scored.Where(r => r.Score >= floor).ToList();
        }

        return new LibrarySearchResult(scored, english, true, true, rows.Count(r => r.Kind == "photo" && !embeddings.ContainsKey(r.Id)), understood);
    }

    /// <summary>The rows of a filter, going through a smart album when the filter points at one.</summary>
    private IReadOnlyList<LibraryRow> Resolve(LibraryStore store, LibraryFilter filter)
    {
        return store.Query(filter);
    }

    /// <summary>Rows of a smart album (its saved filter, with the free text) or of a manual one.</summary>
    public LibrarySearchResult RunAlbum(LibraryStore store, LibraryAlbum album, LibraryFilter extra, CancellationToken ct = default)
    {
        if (album.Kind == "smart" && album.Filter is { } saved)
        {
            // the saved filter and the filters of the screen both apply, and so do the words the two sentences leave
            var (own, more) = (Understand(store, saved), Understand(store, extra));
            var merged = own.Filter with
            {
                Years = own.Filter.Years.Concat(more.Filter.Years).Distinct().ToList(),
                Months = own.Filter.Months.Concat(more.Filter.Months).Distinct().ToList(),
                Days = own.Filter.Days.Concat(more.Filter.Days).Distinct().ToList(),
                People = own.Filter.People.Concat(more.Filter.People).Distinct().ToList(),
                Tags = own.Filter.Tags.Concat(more.Filter.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Place = extra.Place ?? own.Filter.Place ?? more.Filter.Place,
                From = extra.From ?? saved.From,
                To = extra.To ?? saved.To,
                MinRating = Math.Max(saved.MinRating, extra.MinRating),
                Kind = extra.Kind ?? saved.Kind,
                Sort = extra.Sort,
                AlbumId = null,
            };
            return Run(store, new Sentence(merged, own.Words.Concat(more.Words).ToList(), own.Understood.Concat(more.Understood).ToList()), ct);
        }

        return Run(store, extra with { AlbumId = album.Id }, ct);
    }

    private float[]? TagEmbedding(IReadOnlyList<string> words)
    {
        if (words.Count != 1 || _tags.Value is not { } tags)
        {
            return null;
        }

        var word = words[0];
        return tags.Tags.FirstOrDefault(t => !t.Exclude && SpanishQuery.Normalize(t.Es) == word)?.Embedding;
    }

    public void Dispose()
    {
        if (_encoder.IsValueCreated)
        {
            _encoder.Value?.Dispose();
        }
    }
}
