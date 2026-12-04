using Muninn.Analysis.Captioning;
using Muninn.Core.Directing;
using Muninn.Core.Directing.Suggest;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Server;

/// <param name="Kind"><c>film</c> (opening-slide titles), <c>chapter</c> (one list per chapter, or one list for <c>ClipIds</c>) or <c>photo</c> (a caption list per clip id).</param>
/// <param name="ClipIds">Clips to consider. Film: default all of them. Chapter: default every chapter of the film. Photo: required.</param>
/// <param name="Seed">0 gives the best-ranked options; 1, 2, 3... give other ones ("Otra sugerencia").</param>
/// <param name="Exclude">Texts already shown, never offered again.</param>
/// <param name="Captions">Use the photo-description model when it is installed (it needs a few seconds the first time; results are cached by photo).</param>
public sealed record SuggestParams(Project Project, string Kind, List<string>? ClipIds = null, int Seed = 0, int Count = 3, List<string>? Exclude = null, bool Captions = true);

/// <summary>Titles and captions suggested from the photos (place, dates, tags, what the photo shows), all on this machine.</summary>
public sealed partial class AppMethods
{
    /// <summary>Most photos described for a film title or a chapter: the rest add nothing the sample does not already say.</summary>
    private const int SuggestSample = 24;

    private void RegisterSuggest(RpcDispatcher rpc)
    {
        rpc.Register("text.suggest", TextSuggest);
    }

    /// <summary>
    /// <c>text.suggest</c>: <c>{ kind, options }</c> for a film, <c>{ chapters: [{ index, time, clipIds, options }] }</c> for chapters (or <c>options</c> for one set of clips),
    /// <c>{ photos: [{ clipId, options }] }</c> for photos. Each option is <c>{ text, template }</c>. Nothing is applied: the client shows the options.
    /// <c>described</c> tells whether the photo-description model was used, <c>modelMissing</c> whether it is not installed.
    /// </summary>
    private async Task<object?> TextSuggest(RpcContext ctx)
    {
        var p = ctx.Get<SuggestParams>();
        var kind = p.Kind.ToLowerInvariant();
        if (kind is not ("film" or "chapter" or "photo"))
        {
            throw new RpcException(-32602, "kind must be film, chapter or photo.");
        }

        var project = await Task.Run(() => _places.Enrich(p.Project), ctx.Cancellation).ConfigureAwait(false);
        var film = FirstFilm(project);
        var clips = film.Tracks.Visual.Where(c => c.Kind is ClipKind.Photo or ClipKind.Video).ToList();
        var count = Math.Clamp(p.Count, 1, 8);
        var exclude = p.Exclude ?? new List<string>();
        var modelMissing = p.Captions && !FlorenceCaptioner.Available;

        var wanted = kind switch
        {
            "photo" => clips.Where(c => p.ClipIds?.Contains(c.Id) == true).ToList(),
            _ => p.ClipIds is { Count: > 0 } ids ? clips.Where(c => ids.Contains(c.Id)).ToList() : clips,
        };
        if (kind == "photo" && wanted.Count == 0)
        {
            throw new RpcException(-32602, "photo needs clipIds of photos or videos of the film.");
        }

        List<(string Chapter, int Index, double Time, List<Clip> Members)> groups = new();
        if (kind == "chapter" && p.ClipIds is not { Count: > 0 })
        {
            groups = ChapterGroups(film, clips);
        }

        var toDescribe = kind switch
        {
            "photo" => wanted,
            "chapter" when groups.Count > 0 => groups.SelectMany(g => Sample(g.Members)).ToList(),
            _ => Sample(wanted),
        };
        var looks = await Task.Run(
            () => PhotoDescriber.Describe(toDescribe.Where(c => c.Kind == ClipKind.Photo && File.Exists(c.Source)).Select(c => c.Source).Distinct(StringComparer.Ordinal).ToList(), _aiCache, p.Captions, null, ctx.Cancellation),
            ctx.Cancellation).ConfigureAwait(false);
        var described = looks.Values.Any(l => l.Caption is not null);

        SuggestPhoto Convert(Clip c)
        {
            var look = looks.GetValueOrDefault(c.Source);
            var place = c.Place is { } cp && !string.IsNullOrWhiteSpace(cp.Name) ? new PlaceInfo(cp.Name, cp.Region is null ? null : PlaceFormat.Region(cp.Region), cp.Country) : null;
            return new SuggestPhoto(c.Id, look?.Caption, look?.Tags ?? Array.Empty<string>(), c.TakenAt, place, c.Place?.Lat, c.Place?.Lon, look?.Faces ?? 0);
        }

        static object Options(IReadOnlyList<TextSuggestion> options)
        {
            return options.Select(o => new { text = o.Text, template = o.Template }).ToList();
        }

        switch (kind)
        {
            case "film":
            {
                var options = TextSuggester.Film(wanted.Select(Convert).ToList(), p.Seed, count, exclude);
                return new { kind, options = Options(options), described, modelMissing };
            }

            case "photo":
            {
                var photos = wanted.Select(c => new { clipId = c.Id, options = Options(TextSuggester.Photo(Convert(c), p.Seed, count, exclude)) }).ToList();
                return new { kind, photos, described, modelMissing };
            }

            default:
            {
                if (groups.Count == 0)
                {
                    return new { kind, options = Options(TextSuggester.Chapter(wanted.Select(Convert).ToList(), p.Seed, count, exclude)), described, modelMissing };
                }

                var lists = TextSuggester.Chapters(groups.Select(g => (IReadOnlyList<SuggestPhoto>)g.Members.Select(Convert).ToList()).ToList(), p.Seed, count, exclude);
                var chapters = groups.Select((g, i) => new { index = g.Index, time = g.Time, title = g.Chapter, clipIds = g.Members.Select(m => m.Id).ToList(), options = Options(lists[i]) }).ToList();
                return new { kind, chapters, described, modelMissing };
            }
        }
    }

    /// <summary>The clips of each chapter of the film, in film order (a film without chapters is one group).</summary>
    private static List<(string Chapter, int Index, double Time, List<Clip> Members)> ChapterGroups(Film film, List<Clip> clips)
    {
        var starts = TimelineResolver.ClipStarts(film);
        var startOf = film.Tracks.Visual.Select((c, i) => (c.Id, Start: starts[i])).ToDictionary(x => x.Id, x => x.Start, StringComparer.Ordinal);
        var chapters = film.Chapters.Count > 0 ? film.Chapters.OrderBy(c => c.Time).ToList() : new List<Chapter> { new("Inicio", 0) };
        var result = new List<(string, int, double, List<Clip>)>();
        for (var c = 0; c < chapters.Count; c++)
        {
            var from = c == 0 ? double.NegativeInfinity : chapters[c].Time - 0.01;
            var to = c == chapters.Count - 1 ? double.PositiveInfinity : chapters[c + 1].Time - 0.01;
            var members = clips.Where(k => startOf.TryGetValue(k.Id, out var s) && s >= from && s < to).ToList();
            if (members.Count > 0)
            {
                result.Add((chapters[c].Title, c, chapters[c].Time, members));
            }
        }

        return result;
    }

    /// <summary>An even sample of the clips (all of them when there are few).</summary>
    private static List<Clip> Sample(List<Clip> clips)
    {
        if (clips.Count <= SuggestSample)
        {
            return clips;
        }

        return Enumerable.Range(0, SuggestSample).Select(i => clips[(int)((long)i * clips.Count / SuggestSample)]).ToList();
    }

    internal static IEnumerable<CheckItem> OptionalSuggestChecks()
    {
        var ok = FlorenceCaptioner.Available;
        yield return new CheckItem("captions", "Sugerir títulos a partir de lo que se ve (Florence-2)", false, ok, ok ? "Listo" : "Sin él los títulos se apoyan solo en el lugar, la fecha y las etiquetas.", ok ? null : "Opcional. Ejecuta tools/export-models/setup_models.sh florence (unos 1,1 GB).");
    }
}
