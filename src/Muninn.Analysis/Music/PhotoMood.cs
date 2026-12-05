using Muninn.Analysis.Search;

namespace Muninn.Analysis.Music;

/// <summary>One thing a photo can show, in English for CLIP, with the mood it suggests and a Spanish phrase for explanations («de playa»).</summary>
public sealed record MoodPrompt(string En, string PhraseEs, params (string Mood, double Weight)[] Moods);

/// <summary>What the analysis knows of one photo (or the sharpest frame of a video) that matters for the mood.</summary>
public sealed record PhotoSignal(float[] Embedding, DateTimeOffset? Taken = null, int Faces = 0);

/// <summary>The mood of a set of photos.</summary>
public sealed record MoodProfile(double[] Vector, double Energy, int? MedianYear, string? Phrase, int Photos)
{
    public static MoodProfile Neutral { get; } = new(Moods.Normalize(new double[Moods.Count]), 0.45, null, null, 0);
}

/// <summary>
/// Mood of photos from the CLIP embeddings the analysis already stores: a zero-shot softmax against curated prompts (each tied to a few moods),
/// plus small nudges from the capture dates (old photos lean nostalgic, December leans festive), faces (people lean joyful) and videos (a bit livelier).
/// </summary>
public sealed class PhotoMoodAnalyzer
{
    /// <summary>CLIP's own logit scale.</summary>
    private const double LogitScale = 100;

    public static readonly IReadOnlyList<MoodPrompt> DefaultPrompts = new[]
    {
        new MoodPrompt("a calm serene landscape at sunrise", "de paisajes tranquilos", ("calm", 0.8), ("epic", 0.2)),
        new MoodPrompt("a peaceful quiet lake with mist and mountains", "de naturaleza", ("calm", 0.7), ("epic", 0.3)),
        new MoodPrompt("a cosy quiet moment at home", "", ("calm", 0.6), ("nostalgic", 0.2), ("romantic", 0.2)),
        new MoodPrompt("a snowy winter landscape", "de nieve", ("calm", 0.55), ("nostalgic", 0.2), ("epic", 0.15), ("festive", 0.1)),
        new MoodPrompt("a beach with sea and sand on a sunny summer day", "de playa y verano", ("joyful", 0.55), ("calm", 0.35), ("playful", 0.1)),
        new MoodPrompt("happy people smiling and laughing together", "", ("joyful", 0.8), ("playful", 0.2)),
        new MoodPrompt("friends having fun on holiday", "", ("joyful", 0.7), ("playful", 0.15), ("epic", 0.15)),
        new MoodPrompt("a joyful family gathering around a table", "de familia", ("joyful", 0.5), ("nostalgic", 0.25), ("calm", 0.25)),
        new MoodPrompt("food on a table in a restaurant", "de comidas", ("joyful", 0.5), ("calm", 0.5)),
        new MoodPrompt("an old faded vintage photograph", "antiguas", ("nostalgic", 0.85), ("calm", 0.15)),
        new MoodPrompt("a black and white photo from the past", "antiguas", ("nostalgic", 0.85), ("calm", 0.15)),
        new MoodPrompt("an old family portrait from decades ago", "antiguas de familia", ("nostalgic", 0.8), ("romantic", 0.1), ("calm", 0.1)),
        new MoodPrompt("an epic mountain landscape with a dramatic sky", "de paisajes", ("epic", 0.8), ("calm", 0.2)),
        new MoodPrompt("an adventure trip hiking in the wilderness", "de aventura", ("epic", 0.7), ("joyful", 0.3)),
        new MoodPrompt("a road trip through scenic countryside", "de viaje", ("epic", 0.5), ("joyful", 0.3), ("calm", 0.2)),
        new MoodPrompt("a city street full of life while travelling", "de ciudad", ("joyful", 0.45), ("epic", 0.4), ("playful", 0.15)),
        new MoodPrompt("people doing sports with action", "de deporte", ("epic", 0.5), ("playful", 0.3), ("joyful", 0.2)),
        new MoodPrompt("a bride and groom at a wedding", "de boda", ("romantic", 0.8), ("joyful", 0.1), ("nostalgic", 0.1)),
        new MoodPrompt("a romantic couple at sunset", "de pareja", ("romantic", 0.75), ("calm", 0.25)),
        new MoodPrompt("a wedding ceremony with flowers", "de boda", ("romantic", 0.75), ("calm", 0.15), ("nostalgic", 0.1)),
        new MoodPrompt("children playing and laughing", "de niños", ("playful", 0.7), ("joyful", 0.3)),
        new MoodPrompt("a baby smiling", "de bebés", ("playful", 0.4), ("calm", 0.3), ("joyful", 0.3)),
        new MoodPrompt("kids at a playground", "de niños", ("playful", 0.75), ("joyful", 0.25)),
        new MoodPrompt("a pet dog playing", "de mascotas", ("playful", 0.7), ("joyful", 0.3)),
        new MoodPrompt("a birthday party with cake and balloons", "de cumpleaños", ("festive", 0.6), ("playful", 0.25), ("joyful", 0.15)),
        new MoodPrompt("a celebration with fireworks and friends", "de fiesta", ("festive", 0.75), ("joyful", 0.25)),
        new MoodPrompt("a christmas tree with lights and presents", "de Navidad", ("festive", 0.5), ("nostalgic", 0.25), ("calm", 0.25)),
        new MoodPrompt("a party at night with people dancing", "de fiesta", ("festive", 0.8), ("joyful", 0.2)),
    };

    private readonly IReadOnlyList<MoodPrompt> _prompts;
    private readonly float[][] _embeddings;
    private readonly double[][] _weights;

    public PhotoMoodAnalyzer(IReadOnlyList<MoodPrompt> prompts, float[][] promptEmbeddings)
    {
        if (prompts.Count != promptEmbeddings.Length)
        {
            throw new ArgumentException("One embedding per prompt is needed.");
        }

        _prompts = prompts;
        _embeddings = promptEmbeddings;
        _weights = prompts.Select(p =>
        {
            var w = new double[Moods.Count];
            foreach (var (mood, weight) in p.Moods)
            {
                w[Moods.Index(mood)] += weight;
            }

            return Moods.Normalize(w);
        }).ToArray();
    }

    /// <summary>The analyser with the default prompts encoded by CLIP's text model.</summary>
    public static PhotoMoodAnalyzer Create(ClipTextEncoder encoder)
    {
        return new PhotoMoodAnalyzer(DefaultPrompts, DefaultPrompts.Select(p => encoder.Encode("a photo of " + p.En)).ToArray());
    }

    public MoodProfile Analyze(IReadOnlyList<PhotoSignal> photos, double videoFraction = 0, DateTimeOffset? now = null)
    {
        var usable = photos.Where(p => p.Embedding.Length == _embeddings[0].Length).ToList();
        if (usable.Count == 0)
        {
            return MoodProfile.Neutral;
        }

        var promptMass = new double[_prompts.Count];
        foreach (var photo in usable)
        {
            var logits = new double[_prompts.Count];
            for (var i = 0; i < logits.Length; i++)
            {
                double d = 0;
                for (var k = 0; k < photo.Embedding.Length; k++)
                {
                    d += photo.Embedding[k] * _embeddings[i][k];
                }

                logits[i] = LogitScale * d;
            }

            var max = logits.Max();
            var exp = logits.Select(l => Math.Exp(l - max)).ToArray();
            var sum = exp.Sum();
            for (var i = 0; i < logits.Length; i++)
            {
                promptMass[i] += exp[i] / sum / usable.Count;
            }
        }

        var vector = new double[Moods.Count];
        for (var i = 0; i < promptMass.Length; i++)
        {
            for (var m = 0; m < Moods.Count; m++)
            {
                vector[m] += promptMass[i] * _weights[i][m];
            }
        }

        // The phrase that describes the photos best: prompts that share a phrase add up («de boda» has two).
        var phrases = Enumerable.Range(0, _prompts.Count).Where(i => _prompts[i].PhraseEs.Length > 0).GroupBy(i => _prompts[i].PhraseEs).Select(g => (Phrase: g.Key, Mass: g.Sum(i => promptMass[i]))).OrderByDescending(x => x.Mass).First();

        var dated = usable.Where(p => p.Taken is not null).Select(p => p.Taken!.Value).ToList();
        int? medianYear = null;
        if (dated.Count > 0)
        {
            medianYear = dated.OrderBy(d => d.Year).ElementAt(dated.Count / 2).Year;
            var age = (now ?? DateTimeOffset.Now).Year - medianYear.Value;
            if (age >= 12)
            {
                vector[Moods.Index("nostalgic")] += Math.Min(0.35, 0.15 + (age - 12) * 0.01);
            }

            var december = dated.Count(d => (d.Month == 12 && d.Day >= 15) || (d.Month == 1 && d.Day <= 6)) / (double)dated.Count;
            if (december > 0.4)
            {
                vector[Moods.Index("festive")] += 0.15 * december;
            }
        }

        var faces = usable.Average(p => Math.Min(p.Faces, 4)) / 4.0;
        vector[Moods.Index("joyful")] += 0.1 * faces;

        var normalized = Moods.Normalize(vector);
        var energy = Moods.Clamp01(Moods.EnergyOf(normalized) + 0.08 * Moods.Clamp01(videoFraction));
        return new MoodProfile(normalized, energy, medianYear, phrases.Mass >= 0.15 ? phrases.Phrase : null, usable.Count);
    }
}
