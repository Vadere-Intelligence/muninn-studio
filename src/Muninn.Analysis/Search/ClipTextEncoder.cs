using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Search;

/// <summary>OpenAI CLIP byte-pair tokenizer (49,408 tokens, lower-cased, <c>&lt;/w&gt;</c> word ends), enough for short search phrases.</summary>
public sealed class ClipTokenizer
{
    public const int StartToken = 49406;
    public const int EndToken = 49407;
    public const int MaxLength = 77;

    private static readonly Regex Pattern = new(@"'s|'t|'re|'ve|'m|'ll|'d|[\p{L}]+|[\p{N}]|[^\s\p{L}\p{N}]+", RegexOptions.Compiled);

    private readonly Dictionary<string, int> _vocab;
    private readonly Dictionary<(string, string), int> _ranks;
    private readonly Dictionary<int, char> _byteToUnicode;
    private readonly Dictionary<string, string[]> _cache = new(StringComparer.Ordinal);

    public ClipTokenizer(string vocabPath, string mergesPath)
    {
        _vocab = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(vocabPath)) ?? throw new InvalidDataException("Empty CLIP vocabulary.");
        _ranks = new Dictionary<(string, string), int>();
        var rank = 0;
        foreach (var line in File.ReadLines(mergesPath).Skip(1))
        {
            var parts = line.Split(' ');
            if (parts.Length == 2)
            {
                _ranks[(parts[0], parts[1])] = rank++;
            }
        }

        _byteToUnicode = BytesToUnicode();
    }

    /// <summary>Token ids with the start and end markers, cut to the 77 the model accepts.</summary>
    public int[] Encode(string text)
    {
        var ids = new List<int> { StartToken };
        var clean = Regex.Replace(text.Trim(), @"\s+", " ").ToLowerInvariant();
        foreach (Match match in Pattern.Matches(clean))
        {
            var mapped = new string(Encoding.UTF8.GetBytes(match.Value).Select(b => _byteToUnicode[b]).ToArray());
            foreach (var piece in Bpe(mapped))
            {
                if (_vocab.TryGetValue(piece, out var id))
                {
                    ids.Add(id);
                }
            }
        }

        if (ids.Count > MaxLength - 1)
        {
            ids = ids.Take(MaxLength - 1).ToList();
        }

        ids.Add(EndToken);
        return ids.ToArray();
    }

    private string[] Bpe(string token)
    {
        if (_cache.TryGetValue(token, out var known))
        {
            return known;
        }

        var word = token.Select(c => c.ToString()).ToList();
        if (word.Count > 0)
        {
            word[^1] += "</w>";
        }

        while (word.Count > 1)
        {
            var best = int.MaxValue;
            var at = -1;
            for (var i = 0; i < word.Count - 1; i++)
            {
                if (_ranks.TryGetValue((word[i], word[i + 1]), out var r) && r < best)
                {
                    best = r;
                    at = i;
                }
            }

            if (at < 0)
            {
                break;
            }

            word[at] += word[at + 1];
            word.RemoveAt(at + 1);
        }

        var result = word.ToArray();
        _cache[token] = result;
        return result;
    }

    private static Dictionary<int, char> BytesToUnicode()
    {
        var printable = new List<int>();
        printable.AddRange(Enumerable.Range('!', '~' - '!' + 1));
        printable.AddRange(Enumerable.Range(0xA1, 0xAC - 0xA1 + 1));
        printable.AddRange(Enumerable.Range(0xAE, 0xFF - 0xAE + 1));
        var map = new Dictionary<int, char>();
        var extra = 0;
        for (var b = 0; b < 256; b++)
        {
            map[b] = printable.Contains(b) ? (char)b : (char)(256 + extra++);
        }

        return map;
    }
}

/// <summary>
/// CLIP ViT-L/14 text encoder (the same OpenAI weights as the image encoder that made the stored photo embeddings), so a sentence can be compared
/// with every photo of the library. Runs on the CPU: a query is a dozen tokens. Needs <c>clip_vit_l14_text.onnx</c>, <c>clip_vocab.json</c> and
/// <c>clip_merges.txt</c> in the models folder.
/// </summary>
public sealed class ClipTextEncoder : IDisposable
{
    private readonly InferenceSession _session;
    private readonly ClipTokenizer _tokenizer;
    private readonly string _inputName;
    private readonly string _outputName;
    private readonly object _gate = new();

    public ClipTextEncoder(OnnxRuntimeFactory factory)
    {
        _session = factory.Create(ModelLocator.Model("clip_vit_l14_text.onnx"), allowGpu: false, cpuThreads: 4);
        _tokenizer = new ClipTokenizer(ModelLocator.Model("clip_vocab.json"), ModelLocator.Model("clip_merges.txt"));
        _inputName = _session.InputMetadata.Keys.First(k => k.Contains("input_ids", StringComparison.Ordinal));
        _outputName = _session.OutputMetadata.Keys.FirstOrDefault(k => k.Contains("text_embeds", StringComparison.Ordinal)) ?? _session.OutputMetadata.Keys.First();
    }

    public static bool Available => ModelLocator.HasModel("clip_vit_l14_text.onnx") && ModelLocator.HasModel("clip_vocab.json") && ModelLocator.HasModel("clip_merges.txt");

    /// <summary>L2-normalised 768-d embedding of an English phrase.</summary>
    public float[] Encode(string english)
    {
        var ids = _tokenizer.Encode(english);
        var tensor = new DenseTensor<long>(ids.Select(i => (long)i).ToArray(), new[] { 1, ids.Length });
        lock (_gate)
        {
            var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor(_inputName, tensor) };
            if (_session.InputMetadata.ContainsKey("attention_mask"))
            {
                inputs.Add(NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Enumerable.Repeat(1L, ids.Length).ToArray(), new[] { 1, ids.Length })));
            }

            using var results = _session.Run(inputs, new[] { _outputName });
            var v = results.First().AsEnumerable<float>().ToArray();
            var norm = (float)Math.Sqrt(v.Sum(x => x * x));
            return norm > 0 ? v.Select(x => x / norm).ToArray() : v;
        }
    }

    public void Dispose()
    {
        _session.Dispose();
    }
}
