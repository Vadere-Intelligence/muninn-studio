using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Captioning;

/// <summary>
/// Florence-2 base (Microsoft, MIT) through ONNX Runtime: a short English description of a photo. Four graphs (vision encoder, token embeddings,
/// text encoder, decoder) and a byte-level BPE tokenizer. Decoding is greedy with a no-repeat-3-gram guard; the decoder runs without a key/value
/// cache because captions are about twenty tokens long and the decoder is small.
/// </summary>
public sealed class FlorenceCaptioner : IDisposable
{
    public const string Folder = "florence2";
    public const int ImageSize = 768;
    public const int MaxTokens = 40;

    /// <summary>The files that must exist, relative to the models directory.</summary>
    public static readonly string[] Files =
    {
        Folder + "/vision_encoder.onnx", Folder + "/embed_tokens.onnx", Folder + "/encoder_model.onnx", Folder + "/decoder_model.onnx",
        Folder + "/vocab.json", Folder + "/merges.txt",
    };

    private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
    private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };

    private InferenceSession _vision;
    private InferenceSession _embed;
    private InferenceSession _encoder;
    private InferenceSession _decoder;
    private readonly ByteLevelBpe _tokenizer;
    private bool _onCpu;
    private readonly object _gate = new();

    public FlorenceCaptioner(OnnxRuntimeFactory factory)
    {
        (_vision, _embed, _encoder, _decoder) = Open(factory);
        _onCpu = !factory.UsesGpu;
        _tokenizer = new ByteLevelBpe(ModelLocator.Model(Files[4]), ModelLocator.Model(Files[5]));
    }

    private static (InferenceSession Vision, InferenceSession Embed, InferenceSession Encoder, InferenceSession Decoder) Open(OnnxRuntimeFactory factory)
    {
        return (
            factory.Create(ModelLocator.Model(Files[0])),
            factory.Create(ModelLocator.Model(Files[1]), allowGpu: false, cpuThreads: 2),
            factory.Create(ModelLocator.Model(Files[2])),
            factory.Create(ModelLocator.Model(Files[3])));
    }

    public static bool Available => Files.All(ModelLocator.HasModel);

    /// <summary>Prompt of the Florence-2 task: a short caption, or a longer paragraph.</summary>
    public static string Prompt(bool detailed)
    {
        return detailed ? "Describe with a paragraph what is shown in the image." : "What does the image describe?";
    }

    /// <summary>English description of the photo, or an empty string when the model says nothing. When the graphics card cannot take it (out of memory because other programs use it) the model moves to the processor and tries again.</summary>
    public string Caption(RgbImage image, bool detailed = false)
    {
        lock (_gate)
        {
            try
            {
                return Describe(image, detailed);
            }
            catch (OnnxRuntimeException) when (!_onCpu)
            {
                _onCpu = true;
                Dispose();
                (_vision, _embed, _encoder, _decoder) = Open(new OnnxRuntimeFactory(ComputeMode.Cpu));
                return Describe(image, detailed);
            }
        }
    }

    private string Describe(RgbImage image, bool detailed)
    {
        return _tokenizer.Decode(Generate(image, Prompt(detailed), MaxTokens, noRepeat: true));
    }

    /// <summary>Prompt of the Florence-2 object detection task (<c>&lt;OD&gt;</c>).</summary>
    public const string DetectPrompt = "Locate the objects with category name in the image.";

    /// <summary>Longest answer of the detection task: about six tokens per object.</summary>
    public const int MaxDetectTokens = 400;

    /// <summary>
    /// The objects Florence-2 finds in the photo (its <c>&lt;OD&gt;</c> task): label and box in 0..1 of the photo. Slow on the processor (a few seconds);
    /// on an out-of-memory error on the graphics card the model moves to the processor like <see cref="Caption"/>.
    /// </summary>
    public IReadOnlyList<DetectedObject> Detect(RgbImage image)
    {
        lock (_gate)
        {
            try
            {
                return ParseDetections(Generate(image, DetectPrompt, MaxDetectTokens, noRepeat: false), _tokenizer.Decode);
            }
            catch (OnnxRuntimeException) when (!_onCpu)
            {
                _onCpu = true;
                Dispose();
                (_vision, _embed, _encoder, _decoder) = Open(new OnnxRuntimeFactory(ComputeMode.Cpu));
                return ParseDetections(Generate(image, DetectPrompt, MaxDetectTokens, noRepeat: false), _tokenizer.Decode);
            }
        }
    }

    /// <summary>Id of <c>&lt;loc_0&gt;</c>; the thousand location tokens follow it (added tokens of the Florence-2 tokenizer, not in vocab.json).</summary>
    public const int FirstLocation = 50269;

    public const int Locations = 1000;

    /// <summary>
    /// Reads the answer of the detection task: label text followed by four location tokens (x0, y0, x1, y1 in thousandths of the photo), again and
    /// again. Text tokens between boxes form the next label; a label followed by fewer than four locations is dropped.
    /// </summary>
    public static IReadOnlyList<DetectedObject> ParseDetections(IReadOnlyList<int> tokens, Func<IEnumerable<int>, string> decode)
    {
        var found = new List<DetectedObject>();
        var text = new List<int>();
        var locs = new List<int>();
        string label = string.Empty;
        foreach (var token in tokens)
        {
            if (token is >= FirstLocation and < FirstLocation + Locations)
            {
                if (locs.Count == 0)
                {
                    var words = decode(text).Trim();
                    label = words.Length > 0 ? words : label;
                    text.Clear();
                }

                locs.Add(token - FirstLocation);
                if (locs.Count == 4)
                {
                    static double At(int bin) => (bin + 0.5) / Locations;
                    var x0 = At(Math.Min(locs[0], locs[2]));
                    var y0 = At(Math.Min(locs[1], locs[3]));
                    var x1 = At(Math.Max(locs[0], locs[2]));
                    var y1 = At(Math.Max(locs[1], locs[3]));
                    if (label.Length > 0)
                    {
                        found.Add(new DetectedObject(label, x0, y0, x1 - x0, y1 - y0));
                    }

                    locs.Clear();
                }

                continue;
            }

            if (token is 0 or 1 or 2)
            {
                continue;
            }

            // text after an unfinished box: that box is lost, a new label starts
            locs.Clear();
            text.Add(token);
        }

        return found;
    }

    /// <summary>Greedy decoding of <paramref name="prompt"/> about <paramref name="image"/>: the tokens of the answer (without the start markers).</summary>
    private List<int> Generate(RgbImage image, string prompt, int maxTokens, bool noRepeat)
    {
        var pixels = Preprocess(image);
        using var run = new RunOptions();
        float[] features;
        int featureTokens;
        using (var input = OrtValue.CreateTensorValueFromMemory(pixels, new long[] { 1, 3, ImageSize, ImageSize }))
        using (var outputs = _vision.Run(run, new[] { "pixel_values" }, new[] { input }, new[] { "image_features" }))
        {
            features = outputs[0].GetTensorDataAsSpan<float>().ToArray();
            featureTokens = features.Length / 768;
        }

        var promptIds = _tokenizer.Encode(prompt);
        var promptEmbeds = Embed(promptIds, run);
        var encoderInput = new float[features.Length + promptEmbeds.Length];
        features.CopyTo(encoderInput, 0);
        promptEmbeds.CopyTo(encoderInput, features.Length);
        var encoderLength = featureTokens + promptIds.Length;
        var mask = Enumerable.Repeat(1L, encoderLength).ToArray();

        float[] hidden;
        using (var embeds = OrtValue.CreateTensorValueFromMemory(encoderInput, new long[] { 1, encoderLength, 768 }))
        using (var maskValue = OrtValue.CreateTensorValueFromMemory(mask, new long[] { 1, encoderLength }))
        using (var outputs = _encoder.Run(run, new[] { "attention_mask", "inputs_embeds" }, new[] { maskValue, embeds }, new[] { "last_hidden_state" }))
        {
            hidden = outputs[0].GetTensorDataAsSpan<float>().ToArray();
        }

        // Decoder starts with </s> then the forced <s>, like the reference implementation.
        var tokens = new List<int> { 2, 0 };
        for (var step = 0; step < maxTokens; step++)
        {
            var embedded = Embed(tokens.ToArray(), run);
            int next;
            using (var hiddenValue = OrtValue.CreateTensorValueFromMemory(hidden, new long[] { 1, encoderLength, 768 }))
            using (var maskValue = OrtValue.CreateTensorValueFromMemory(mask, new long[] { 1, encoderLength }))
            using (var embedValue = OrtValue.CreateTensorValueFromMemory(embedded, new long[] { 1, tokens.Count, 768 }))
            using (var outputs = _decoder.Run(
                run,
                new[] { "encoder_attention_mask", "encoder_hidden_states", "inputs_embeds" },
                new[] { maskValue, hiddenValue, embedValue },
                new[] { "logits" }))
            {
                var logits = outputs[0].GetTensorDataAsSpan<float>();
                var vocab = logits.Length / tokens.Count;
                next = Pick(logits.Slice((tokens.Count - 1) * vocab, vocab), tokens, noRepeat);
            }

            if (next == 2)
            {
                break;
            }

            tokens.Add(next);
        }

        return tokens.Skip(2).ToList();
    }

    /// <summary>Greedy pick that never closes a 3-gram already written.</summary>
    private static int Pick(ReadOnlySpan<float> logits, List<int> tokens, bool noRepeat)
    {
        var banned = new HashSet<int>();
        if (noRepeat && tokens.Count >= 3)
        {
            var a = tokens[^2];
            var b = tokens[^1];
            for (var i = 0; i + 2 < tokens.Count; i++)
            {
                if (tokens[i] == a && tokens[i + 1] == b)
                {
                    banned.Add(tokens[i + 2]);
                }
            }
        }

        var best = -1;
        var bestScore = float.NegativeInfinity;
        for (var i = 0; i < logits.Length; i++)
        {
            // Never <pad> or <s> mid-sentence.
            if (i is 0 or 1 || banned.Contains(i))
            {
                continue;
            }

            if (logits[i] > bestScore)
            {
                bestScore = logits[i];
                best = i;
            }
        }

        return best;
    }

    private float[] Embed(int[] ids, RunOptions run)
    {
        var data = ids.Select(i => (long)i).ToArray();
        using var input = OrtValue.CreateTensorValueFromMemory(data, new long[] { 1, ids.Length });
        using var outputs = _embed.Run(run, new[] { "input_ids" }, new[] { input }, new[] { "inputs_embeds" });
        return outputs[0].GetTensorDataAsSpan<float>().ToArray();
    }

    /// <summary>The photo squashed to 768x768 (no crop, as the processor does) and normalised with the ImageNet statistics.</summary>
    internal static float[] Preprocess(RgbImage image)
    {
        var resized = image.Width == ImageSize && image.Height == ImageSize ? image : image.Resize(ImageSize, ImageSize);
        var plane = ImageSize * ImageSize;
        var dest = new float[3 * plane];
        for (var p = 0; p < plane; p++)
        {
            for (var c = 0; c < 3; c++)
            {
                dest[(c * plane) + p] = ((resized.Data[(p * 3) + c] / 255f) - Mean[c]) / Std[c];
            }
        }

        return dest;
    }

    public void Dispose()
    {
        _vision.Dispose();
        _embed.Dispose();
        _encoder.Dispose();
        _decoder.Dispose();
    }
}

/// <summary>An object found by <see cref="FlorenceCaptioner.Detect"/>: its label and its box in 0..1 of the photo.</summary>
public sealed record DetectedObject(string Label, double X, double Y, double W, double H);

/// <summary>GPT-2 style byte-level BPE (the BART tokenizer of Florence-2).</summary>
internal sealed class ByteLevelBpe
{
    private static readonly Regex Pattern = new(@"'s|'t|'re|'ve|'m|'ll|'d| ?\p{L}+| ?\p{N}+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+", RegexOptions.Compiled);

    private readonly Dictionary<string, int> _vocab;
    private readonly Dictionary<int, string> _inverse;
    private readonly Dictionary<(string, string), int> _ranks = new();
    private readonly Dictionary<int, char> _byteToChar = new();
    private readonly Dictionary<char, int> _charToByte = new();
    private readonly Dictionary<string, string[]> _cache = new(StringComparer.Ordinal);

    public ByteLevelBpe(string vocabPath, string mergesPath)
    {
        _vocab = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(vocabPath)) ?? throw new InvalidDataException("Empty vocabulary.");
        _inverse = _vocab.ToDictionary(kv => kv.Value, kv => kv.Key);
        var rank = 0;
        foreach (var line in File.ReadLines(mergesPath).Skip(1))
        {
            var parts = line.Split(' ');
            if (parts.Length == 2)
            {
                _ranks[(parts[0], parts[1])] = rank++;
            }
        }

        var keep = Enumerable.Range('!', '~' - '!' + 1).Concat(Enumerable.Range(0xA1, 0xAC - 0xA1 + 1)).Concat(Enumerable.Range(0xAE, 0xFF - 0xAE + 1)).ToList();
        var extra = 0;
        for (var b = 0; b < 256; b++)
        {
            var ch = keep.Contains(b) ? (char)b : (char)(256 + extra++);
            _byteToChar[b] = ch;
            _charToByte[ch] = b;
        }
    }

    /// <summary>Ids with the start and end markers.</summary>
    public int[] Encode(string text)
    {
        var ids = new List<int> { 0 };
        foreach (Match match in Pattern.Matches(text))
        {
            var mapped = new string(Encoding.UTF8.GetBytes(match.Value).Select(b => _byteToChar[b]).ToArray());
            foreach (var piece in Bpe(mapped))
            {
                if (_vocab.TryGetValue(piece, out var id))
                {
                    ids.Add(id);
                }
            }
        }

        ids.Add(2);
        return ids.ToArray();
    }

    public string Decode(IEnumerable<int> ids)
    {
        var sb = new StringBuilder();
        foreach (var id in ids)
        {
            if (id <= 3 || !_inverse.TryGetValue(id, out var piece))
            {
                continue;
            }

            sb.Append(piece);
        }

        var bytes = sb.ToString().Where(_charToByte.ContainsKey).Select(c => (byte)_charToByte[c]).ToArray();
        return Encoding.UTF8.GetString(bytes).Trim();
    }

    private string[] Bpe(string token)
    {
        if (_cache.TryGetValue(token, out var known))
        {
            return known;
        }

        var word = token.Select(c => c.ToString()).ToList();
        while (word.Count > 1)
        {
            var bestRank = int.MaxValue;
            var bestAt = -1;
            for (var i = 0; i < word.Count - 1; i++)
            {
                if (_ranks.TryGetValue((word[i], word[i + 1]), out var r) && r < bestRank)
                {
                    bestRank = r;
                    bestAt = i;
                }
            }

            if (bestAt < 0)
            {
                break;
            }

            word[bestAt] += word[bestAt + 1];
            word.RemoveAt(bestAt + 1);
        }

        var result = word.ToArray();
        _cache[token] = result;
        return result;
    }
}
