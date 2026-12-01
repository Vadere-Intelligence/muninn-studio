using System.Text.Json;
using Photostory.Analysis.Contract;
using Photostory.Analysis.Runtime;

namespace Photostory.Analysis.Pipeline;

public sealed record TagDefinition(string Id, string Es, string En, bool Exclude, float[] Embedding);

/// <summary>Zero-shot tagging: cosine of a CLIP image embedding against precomputed label text embeddings (clip_tags.json).</summary>
public sealed class TagClassifier
{
    public TagClassifier(string? path = null)
    {
        var json = JsonDocument.Parse(File.ReadAllText(path ?? ModelLocator.Model("clip_tags.json")));
        LogitScale = json.RootElement.GetProperty("logitScale").GetSingle();
        Tags = json.RootElement.GetProperty("tags").EnumerateArray().Select(t => new TagDefinition(
            t.GetProperty("id").GetString()!,
            t.GetProperty("es").GetString()!,
            t.GetProperty("en").GetString()!,
            t.TryGetProperty("exclude", out var ex) && ex.GetBoolean(),
            t.GetProperty("embedding").EnumerateArray().Select(v => v.GetSingle()).ToArray())).ToArray();
    }

    public float LogitScale { get; }

    public IReadOnlyList<TagDefinition> Tags { get; }

    /// <summary>Softmax probabilities over all labels; returns the top <paramref name="top"/> above <paramref name="minScore"/>.</summary>
    public List<TagScore> Classify(float[] embedding, int top = 5, double minScore = 0.05)
    {
        var logits = new double[Tags.Count];
        for (var i = 0; i < Tags.Count; i++)
        {
            double d = 0;
            for (var k = 0; k < embedding.Length; k++)
            {
                d += embedding[k] * Tags[i].Embedding[k];
            }

            logits[i] = LogitScale * d;
        }

        var max = logits.Max();
        var exp = logits.Select(l => Math.Exp(l - max)).ToArray();
        var sum = exp.Sum();
        return Tags.Select((t, i) => new TagScore { Label = t.Id, LabelEs = t.Es, Score = Math.Round(exp[i] / sum, 3) })
            .Where(t => t.Score >= minScore)
            .OrderByDescending(t => t.Score)
            .Take(top)
            .ToList();
    }
}
