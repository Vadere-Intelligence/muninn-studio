using System.Collections.Concurrent;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Places;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Search;

/// <param name="Place">Free text with the place names of the photo (town, region, country), if known.</param>
public sealed record SearchCandidate(string Source, string? ClipId, bool Excluded, DateTimeOffset? TakenAt, string? Place);

public sealed record SearchHit(string Source, string? ClipId, bool Excluded, double Score, DateTimeOffset? TakenAt, string? Place, int[] People);

public sealed record SearchPerson(int Number, int Photos, string Sample);

public sealed record SearchResult(IReadOnlyList<SearchHit> Hits, IReadOnlyList<SearchPerson> People, string? English, bool ContentSearch, bool TextModel, IReadOnlyList<string> Filters);

/// <summary>
/// Search of photos by what they show (CLIP: the text of the query against the stored image embeddings, no photo is opened), by date, by place
/// and by person (face clusters of the photos searched). Everything works offline from the analysis cache that the montage already made.
/// </summary>
public sealed class MediaSearch : IDisposable
{
    /// <summary>A hit needs at least this cosine (CLIP ViT-L/14 with the "a photo of" prompt puts matching photos around 0.19 to 0.30 and unrelated ones below 0.18).</summary>
    public const double MinScore = 0.185;

    /// <summary>...and must be within this distance of the best hit, so the list stays short when one photo is a clear winner.</summary>
    public const double Band = 0.075;

    private static readonly ConcurrentDictionary<string, string> Hashes = new(StringComparer.Ordinal);

    private readonly AnalysisCache _cache;
    private readonly Lazy<ClipTextEncoder?> _encoder;
    private readonly Lazy<TagClassifier?> _tags;
    private readonly Lazy<ReverseGeocoder?> _geocoder = new(() => ReverseGeocoder.TryLoad());

    public MediaSearch(string aiCache)
    {
        _cache = new AnalysisCache(aiCache);
        _encoder = new Lazy<ClipTextEncoder?>(() => ClipTextEncoder.Available ? new ClipTextEncoder(new OnnxRuntimeFactory(ComputeMode.Cpu)) : null);
        _tags = new Lazy<TagClassifier?>(() => ModelLocator.HasModel("clip_tags.json") ? new TagClassifier() : null);
    }

    /// <param name="places">Without it, no answer depends on where the photos were taken.</param>
    public SearchResult Search(IReadOnlyList<SearchCandidate> items, string query, CancellationToken ct = default, string? usualCountry = null, bool places = true)
    {
        var loaded = items.Select(i =>
        {
            ct.ThrowIfCancellationRequested();
            var raw = Load(i.Source);
            if (!places)
            {
                return (Item: i with { Place = null }, Raw: raw);
            }

            // photos that are not in the film have no place yet: take it from their GPS
            if (string.IsNullOrWhiteSpace(i.Place) && raw?.Gps is { } gps && _geocoder.Value?.Find(gps.Lat, gps.Lon) is { } near)
            {
                i = i with { Place = Muninn.Core.Directing.PlaceFormat.Display(near.Name, near.Region, near.CountryCode, usualCountry) };
            }

            return (Item: i, Raw: raw);
        }).ToList();
        var parsed = SpanishQuery.Parse(query, loaded.Select(l => l.Item.Place).Where(p => !string.IsNullOrWhiteSpace(p)).SelectMany(p => p!.Split('·', ',', '/', '(', ')')).Select(p => p.Trim()));

        var people = ClusterPeople(loaded.Where(l => l.Raw is not null).Select(l => (l.Item.Source, l.Raw!)).ToList());
        var peopleOf = people.Faces;

        var english = SpanishQuery.ToEnglish(parsed.Words);
        float[]? text = null;
        var textModel = _encoder.Value is not null;
        if (english is not null)
        {
            text = TagEmbedding(parsed.Words) ?? _encoder.Value?.Encode(english);
        }

        var filters = new List<string>();
        if (parsed.Years.Count > 0)
        {
            filters.AddRange(parsed.Years.Select(y => y.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        filters.AddRange(parsed.Days.Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        filters.AddRange(parsed.Months.Count is > 0 and < 12 && parsed.Months.Count <= 3 ? parsed.Months.Select(SpanishQuery.MonthName) : Array.Empty<string>());
        filters.AddRange(parsed.Places);
        filters.AddRange(parsed.People.Select(p => $"persona {p}"));

        var hits = new List<SearchHit>();
        foreach (var (item, raw) in loaded)
        {
            var taken = item.TakenAt ?? raw?.TakenAt;
            if (parsed.Years.Count > 0 && (taken is null || !parsed.Years.Contains(taken.Value.Year)))
            {
                continue;
            }

            if (parsed.Months.Count > 0 && (taken is null || !parsed.Months.Contains(taken.Value.Month)))
            {
                continue;
            }

            if (parsed.Days.Count > 0 && (taken is null || !parsed.Days.Contains(taken.Value.Day)))
            {
                continue;
            }

            if (parsed.Places.Count > 0)
            {
                var place = SpanishQuery.Normalize(item.Place ?? string.Empty);
                if (!parsed.Places.All(p => place.Contains(p, StringComparison.Ordinal)))
                {
                    continue;
                }
            }

            peopleOf.TryGetValue(item.Source, out var inPhoto);
            inPhoto ??= Array.Empty<int>();
            if (parsed.People.Count > 0 && !parsed.People.All(p => inPhoto.Contains(p)))
            {
                continue;
            }

            double score = 0;
            if (text is not null)
            {
                if (raw is null || raw.Embedding.Length != text.Length)
                {
                    continue;
                }

                for (var k = 0; k < text.Length; k++)
                {
                    score += raw.Embedding[k] * text[k];
                }
            }

            hits.Add(new SearchHit(item.Source, item.ClipId, item.Excluded, Math.Round(score, 4), taken, item.Place, inPhoto));
        }

        if (text is not null)
        {
            hits = hits.OrderByDescending(h => h.Score).ToList();
            if (hits.Count > 0)
            {
                var floor = Math.Max(MinScore, hits[0].Score - Band);
                hits = hits.Where(h => h.Score >= floor).ToList();
            }
        }
        else
        {
            hits = hits.OrderBy(h => h.TakenAt ?? DateTimeOffset.MaxValue).ThenBy(h => h.Source, StringComparer.Ordinal).ToList();
        }

        return new SearchResult(hits, people.People, english, text is not null, textModel, filters);
    }

    /// <summary>The photos whose content is not known yet: added by hand, where only their framing was worked out.</summary>
    public IReadOnlyList<string> WithoutContent(IReadOnlyList<string> sources, CancellationToken ct = default)
    {
        return sources.Where(s =>
        {
            ct.ThrowIfCancellationRequested();
            return File.Exists(s) && Load(s) is not { Embedding.Length: > 0 };
        }).ToList();
    }

    /// <summary>People of a list of photos, for the "Personas" chips: "Persona 1" is the face that appears in most photos.</summary>
    public IReadOnlyList<SearchPerson> People(IReadOnlyList<string> sources)
    {
        return ClusterPeople(sources.Select(s => (Source: s, Raw: Load(s))).Where(x => x.Raw is not null).Select(x => (x.Source, x.Raw!)).ToList()).People;
    }

    public void Dispose()
    {
        if (_encoder.IsValueCreated)
        {
            _encoder.Value?.Dispose();
        }
    }

    /// <summary>A single-word query that is one of the zero-shot labels ("playa", "atardecer") uses the label's prompt-averaged embedding, which is steadier than a bare word.</summary>
    private float[]? TagEmbedding(IReadOnlyList<string> words)
    {
        if (words.Count != 1 || _tags.Value is not { } tags)
        {
            return null;
        }

        var word = words[0];
        return tags.Tags.FirstOrDefault(t => !t.Exclude && SpanishQuery.Normalize(t.Es) == word)?.Embedding;
    }

    private PhotoRaw? Load(string source)
    {
        try
        {
            var info = new FileInfo(source);
            if (!info.Exists)
            {
                return null;
            }

            var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            var hash = Hashes.GetOrAdd(key, _ => AnalysisCache.HashFile(source));
            return _cache.TryGetFraming(hash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (Dictionary<string, int[]> Faces, IReadOnlyList<SearchPerson> People) ClusterPeople(IReadOnlyList<(string Source, PhotoRaw Raw)> photos)
    {
        var refs = new List<(string Source, float[] Embedding)>();
        foreach (var (source, raw) in photos)
        {
            foreach (var f in raw.Faces)
            {
                if (f.Score >= 0.88f && !f.CutOff && f.W * raw.Width >= 40 && f.Embedding.Length > 0)
                {
                    refs.Add((source, f.Embedding));
                }
            }
        }

        var byPhoto = new Dictionary<string, int[]>(StringComparer.Ordinal);
        if (refs.Count < 2)
        {
            return (byPhoto, Array.Empty<SearchPerson>());
        }

        var labels = FaceClustering.Cluster(refs.Select(r => r.Embedding).ToList());
        // a person is a face that shows in at least two photos
        var photosPerCluster = labels.Zip(refs, (label, r) => (label, r.Source)).GroupBy(x => x.label).ToDictionary(g => g.Key, g => g.Select(x => x.Source).Distinct(StringComparer.Ordinal).ToList());
        var kept = photosPerCluster.Where(kv => kv.Value.Count >= 2).OrderByDescending(kv => kv.Value.Count).Select((kv, i) => (Cluster: kv.Key, Number: i + 1, Photos: kv.Value)).ToList();
        var numberOf = kept.ToDictionary(k => k.Cluster, k => k.Number);
        foreach (var group in labels.Zip(refs, (label, r) => (label, r.Source)).Where(x => numberOf.ContainsKey(x.label)).GroupBy(x => x.Source, StringComparer.Ordinal))
        {
            byPhoto[group.Key] = group.Select(x => numberOf[x.label]).Distinct().OrderBy(n => n).ToArray();
        }

        return (byPhoto, kept.Select(k => new SearchPerson(k.Number, k.Photos.Count, k.Photos[0])).ToList());
    }
}
