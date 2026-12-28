using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Audio;

public sealed record RecognizedWord(string Text, double Start, double End)
{
    /// <summary>ISO code of the language it was said in, when the recognizer tells it.</summary>
    public string? Language { get; init; }
}

/// <summary>Speech to words with times. The real one is whisper.cpp; tests use a fake.</summary>
public interface ISpeechRecognizer
{
    /// <param name="wav16k">Mono 16 kHz WAV.</param>
    /// <param name="language">ISO code (<c>es</c>) or <c>auto</c>.</param>
    /// <param name="model">Model name: <c>small</c>, <c>medium</c>, <c>base</c>.</param>
    Task<IReadOnlyList<RecognizedWord>> RecognizeAsync(string wav16k, string language, string model, CancellationToken cancellationToken);
}

/// <summary>whisper.cpp (MIT) on the CPU, or on the graphics card when it was built for it.</summary>
public sealed class WhisperCppRecognizer : ISpeechRecognizer
{
    private readonly string? _executable;
    private readonly (string Executable, IDictionary<string, string> Environment)? _gpu;

    public WhisperCppRecognizer()
        : this(AudioTools.WhisperExecutable(), AudioTools.WhisperGpu())
    {
    }

    public WhisperCppRecognizer(string? executable, (string Executable, IDictionary<string, string> Environment)? gpu = null)
    {
        _executable = executable;
        _gpu = gpu;
    }

    public async Task<IReadOnlyList<RecognizedWord>> RecognizeAsync(string wav16k, string language, string model, CancellationToken cancellationToken)
    {
        var modelPath = AudioTools.WhisperModel(model) ?? AudioTools.WhisperModel("small") ?? throw new InvalidOperationException("No Whisper model installed (see tools/setup-audio.sh).");
        if (_executable is null && _gpu is null)
        {
            throw new InvalidOperationException("whisper.cpp is not installed (see tools/setup-audio.sh).");
        }

        var outBase = Path.Combine(Path.GetDirectoryName(wav16k) ?? ".", Path.GetFileNameWithoutExtension(wav16k) + ".whisper");
        var args = new List<string>
        {
            "-m", modelPath, "-f", wav16k, "-l", language, "-ojf", "-of", outBase, "-ml", "1", "-sow", "-np", "-sns",
            "-t", Math.Clamp(Environment.ProcessorCount - 2, 2, 12).ToString(CultureInfo.InvariantCulture),
        };

        // The graphics card first (about ten times faster); when that build is missing, cannot start or fails, the CPU build does the same job.
        ProcessResult? result = null;
        var jsonPath = outBase + ".json";
        if (_gpu is { } gpu)
        {
            try
            {
                result = await ProcessRunner.RunAsync(gpu.Executable, args, environment: gpu.Environment, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                result = null;
            }

            if (result is not null && (result.ExitCode != 0 || !File.Exists(jsonPath)))
            {
                File.Delete(jsonPath);
                result = null;
            }
        }

        result ??= await ProcessRunner.RunAsync(_executable ?? throw new InvalidOperationException("The graphics card could not run whisper.cpp and the CPU build is not installed (see tools/setup-audio.sh)."), args, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(jsonPath))
        {
            throw new InvalidOperationException($"whisper.cpp failed with exit code {result.ExitCode}: {string.Join('\n', result.StdErr.Split('\n').TakeLast(5))}");
        }

        try
        {
            return WhisperJson.Parse(File.ReadAllText(jsonPath));
        }
        finally
        {
            File.Delete(jsonPath);
        }
    }
}

public static class WhisperJson
{
    /// <summary>Words of whisper.cpp's full JSON (one entry per word with <c>-ml 1</c>). Noise labels such as [Música] and the usual invented credits are dropped.</summary>
    public static List<RecognizedWord> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var words = new List<RecognizedWord>();
        if (!doc.RootElement.TryGetProperty("transcription", out var entries))
        {
            return words;
        }

        var language = doc.RootElement.TryGetProperty("result", out var result) && result.TryGetProperty("language", out var said) ? said.GetString() : null;
        foreach (var entry in entries.EnumerateArray())
        {
            var text = entry.GetProperty("text").GetString() ?? string.Empty;
            var offsets = entry.GetProperty("offsets");
            var start = offsets.GetProperty("from").GetDouble() / 1000.0;
            var end = offsets.GetProperty("to").GetDouble() / 1000.0;
            var trimmed = text.Trim();
            if (trimmed.Length == 0 || IsNoise(trimmed))
            {
                continue;
            }

            // A lone punctuation mark belongs to the word before it.
            if (words.Count > 0 && trimmed.All(c => char.IsPunctuation(c) || char.IsSymbol(c)) && !text.StartsWith(' '))
            {
                var last = words[^1];
                words[^1] = last with { Text = last.Text + trimmed, End = Math.Max(last.End, end) };
                continue;
            }

            if (words.Count > 0 && !text.StartsWith(' ') && words[^1].End >= start - 0.001 && text.Length > 0 && char.IsLetter(text[0]) && !char.IsPunctuation(words[^1].Text[^1]))
            {
                // A piece of the previous word (whisper splits some words in tokens).
                var last = words[^1];
                words[^1] = last with { Text = last.Text + trimmed, End = Math.Max(last.End, end) };
                continue;
            }

            words.Add(new RecognizedWord(trimmed, start, Math.Max(end, start + 0.05)) { Language = language });
        }

        // Over noise or music Whisper likes to "hear" the credit of a subtitling community: a stretch that says only that is dropped.
        if (Hallucination.IsMatch(string.Join(' ', words.Select(w => w.Text))))
        {
            words.Clear();
        }

        return words;
    }

    private static readonly Regex Hallucination = new(@"^\W*(subt[ií]tulos?|traducci[oó]n)\s+(realizados?\s+)?por\s+(la\s+)?comunidad(\s+de)?(\s+amara(\.org)?)?\W*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static bool IsNoise(string text)
    {
        return Regex.IsMatch(text, @"^[\[\(\*♪].*[\]\)\*♪]$") || text.Contains("Amara.org", StringComparison.OrdinalIgnoreCase) || text.StartsWith("[_", StringComparison.Ordinal);
    }
}

public sealed record SubtitleOptions
{
    public int MaxChars { get; init; } = 74;
    public int LineChars { get; init; } = 38;
    public double MaxSeconds { get; init; } = 6.5;
    public double PauseSeconds { get; init; } = 0.75;
    public double MinSeconds { get; init; } = 0.9;
}

public static class SubtitleBuilder
{
    /// <summary>Groups words into readable subtitles (sentence ends, pauses and a length limit decide where one ends), each with its words.</summary>
    public static List<SubtitleCue> Build(IReadOnlyList<RecognizedWord> words, double offset = 0, SubtitleOptions? options = null)
    {
        options ??= new SubtitleOptions();
        var cues = new List<SubtitleCue>();
        var current = new List<RecognizedWord>();

        void Flush()
        {
            if (current.Count == 0)
            {
                return;
            }

            var text = Wrap(string.Join(' ', current.Select(w => w.Text)), options.LineChars);
            cues.Add(new SubtitleCue
            {
                Id = $"s{cues.Count + 1}",
                Start = Math.Round(current[0].Start + offset, 3),
                End = Math.Round(current[^1].End + offset, 3),
                Text = text,
                Words = current.Select(w => new SubtitleWord(w.Text, Math.Round(w.Start + offset, 3), Math.Round(w.End + offset, 3))).ToList(),
            });
            current = new List<RecognizedWord>();
        }

        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            if (current.Count > 0)
            {
                var length = string.Join(' ', current.Select(w => w.Text)).Length + 1 + word.Text.Length;
                var gap = word.Start - current[^1].End;
                var lastText = current[^1].Text;
                var sentenceEnd = lastText.EndsWith('.') || lastText.EndsWith('?') || lastText.EndsWith('!') || lastText.EndsWith('…');
                var soft = lastText.EndsWith(',') || lastText.EndsWith(';') || lastText.EndsWith(':');
                var span = word.End - current[0].Start;
                var size = length - word.Text.Length;
                if (gap > options.PauseSeconds || length > options.MaxChars || span > options.MaxSeconds || (sentenceEnd && size > 14) || (soft && size > options.LineChars))
                {
                    Flush();
                }
            }

            current.Add(word);
        }

        Flush();

        // Short ones stay a little longer (up to the next one's start) so they can be read.
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            var limit = i + 1 < cues.Count ? cues[i + 1].Start - 0.04 : cue.End + 2;
            var wanted = Math.Max(cue.End, cue.Start + options.MinSeconds);
            cues[i] = cue with { End = Math.Round(Math.Max(cue.End, Math.Min(wanted, limit)), 3) };
        }

        return cues;
    }

    /// <summary>Breaks a line near the middle when it is longer than <paramref name="lineChars"/> (two lines at most).</summary>
    public static string Wrap(string text, int lineChars)
    {
        if (text.Length <= lineChars || text.Contains('\n', StringComparison.Ordinal))
        {
            return text;
        }

        var middle = text.Length / 2;
        var best = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ' && (best < 0 || Math.Abs(i - middle) < Math.Abs(best - middle)))
            {
                best = i;
            }
        }

        return best < 0 ? text : text[..best] + "\n" + text[(best + 1)..];
    }
}

public static class SubtitleWriter
{
    private static string Time(double seconds, char separator)
    {
        var ms = (long)Math.Round(Math.Max(0, seconds) * 1000);
        return string.Create(CultureInfo.InvariantCulture, $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}{separator}{ms % 1000:000}");
    }

    public static string ToSrt(IEnumerable<SubtitleCue> cues)
    {
        var sb = new StringBuilder();
        var n = 1;
        foreach (var cue in cues.OrderBy(c => c.Start))
        {
            sb.Append(n++).Append('\n').Append(Time(cue.Start, ',')).Append(" --> ").Append(Time(cue.End, ',')).Append('\n').Append(cue.Text.Trim()).Append("\n\n");
        }

        return sb.ToString();
    }

    public static string ToVtt(IEnumerable<SubtitleCue> cues)
    {
        var sb = new StringBuilder("WEBVTT\n\n");
        foreach (var cue in cues.OrderBy(c => c.Start))
        {
            sb.Append(Time(cue.Start, '.')).Append(" --> ").Append(Time(cue.End, '.')).Append('\n').Append(cue.Text.Trim()).Append("\n\n");
        }

        return sb.ToString();
    }

    private static string AssTime(double seconds)
    {
        var cs = (long)Math.Round(Math.Max(0, seconds) * 100);
        return string.Create(CultureInfo.InvariantCulture, $"{cs / 360000}:{cs / 6000 % 60:00}:{cs / 100 % 60:00}.{cs % 100:00}");
    }

    private static string AssEscape(string text)
    {
        return text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("{", "(", StringComparison.Ordinal).Replace("}", ")", StringComparison.Ordinal).Replace("\n", "\\N", StringComparison.Ordinal);
    }

    /// <summary>An ASS file for burning in (libass). With <see cref="SubtitleStyle.Highlight"/> the word being said lights up (karaoke fill).</summary>
    public static string ToAss(IEnumerable<SubtitleCue> cues, SubtitleStyle style, int width, int height)
    {
        var size = Math.Round(height * Math.Clamp(style.Size, 2, 14) / 100.0);
        var margin = Math.Round(height * 0.06);
        var alignment = string.Equals(style.Position, "top", StringComparison.OrdinalIgnoreCase) ? 8 : 2;
        var border = style.Background ? 3 : 1;
        var outline = style.Background ? Math.Round(size * 0.22) : Math.Max(2, Math.Round(size * 0.07));
        // Colours are &HAABBGGRR: warm amber for the lit word, white for the rest, a soft dark band behind.
        var primary = style.Highlight ? "&H004BB2F4" : "&H00FFFFFF";
        var secondary = "&H00FFFFFF";
        var back = style.Background ? "&H80101010" : "&H00000000";
        var sb = new StringBuilder();
        sb.Append("[Script Info]\nScriptType: v4.00+\nWrapStyle: 0\nScaledBorderAndShadow: yes\n");
        sb.Append(CultureInfo.InvariantCulture, $"PlayResX: {width}\nPlayResY: {height}\n\n");
        sb.Append("[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        sb.Append(CultureInfo.InvariantCulture, $"Style: Sub,Noto Sans,{size},{primary},{secondary},{(style.Background ? back : "&H00101010")},{back},-1,0,0,0,100,100,0,0,{border},{outline},0,{alignment},{Math.Round(width * 0.06)},{Math.Round(width * 0.06)},{margin},1\n\n");
        sb.Append("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");
        foreach (var cue in cues.OrderBy(c => c.Start))
        {
            string text;
            if (style.Highlight && cue.Words.Count > 0)
            {
                var t = new StringBuilder();
                var cursor = cue.Start;
                foreach (var word in cue.Words)
                {
                    var lead = Math.Max(0, word.Start - cursor);
                    var length = Math.Max(0.05, word.End - Math.Max(word.Start, cursor));
                    if (lead > 0.01)
                    {
                        t.Append(CultureInfo.InvariantCulture, $"{{\\k{Math.Round(lead * 100)}}}");
                    }

                    t.Append(CultureInfo.InvariantCulture, $"{{\\kf{Math.Round(length * 100)}}}{AssEscape(word.Text)} ");
                    cursor = Math.Max(cursor, word.End);
                }

                // Words keep the line breaks of the cue text.
                text = t.ToString().TrimEnd();
                if (cue.Text.Contains('\n', StringComparison.Ordinal))
                {
                    text = BreakAt(text, cue.Text);
                }
            }
            else
            {
                text = AssEscape(cue.Text.Trim());
            }

            sb.Append(CultureInfo.InvariantCulture, $"Dialogue: 0,{AssTime(cue.Start)},{AssTime(cue.End)},Sub,,0,0,0,,{text}\n");
        }

        return sb.ToString();
    }

    /// <summary>Puts the cue's line break into the karaoke text, after the word that ends the first line.</summary>
    private static string BreakAt(string karaoke, string plain)
    {
        var firstLineWords = plain.Split('\n')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var parts = Regex.Split(karaoke, @"(?<=[^\s}]) (?=\{\\k)");
        if (parts.Length <= firstLineWords)
        {
            return karaoke;
        }

        return string.Join(' ', parts.Take(firstLineWords)) + "\\N" + string.Join(' ', parts.Skip(firstLineWords));
    }
}

public static class SpeechRegions
{
    private static readonly Regex Start = new(@"silence_start:\s*(-?[\d.]+)", RegexOptions.Compiled);
    private static readonly Regex End = new(@"silence_end:\s*(-?[\d.]+)", RegexOptions.Compiled);

    /// <summary>Stretches with sound, from the log of ffmpeg's <c>silencedetect</c>: close ones are joined and every stretch gets a little room at both ends.</summary>
    public static List<(double Start, double End)> FromSilenceLog(string log, double total, double pad = 0.3, double mergeGap = 1.2, double minLength = 0.35)
    {
        var silences = new List<(double Start, double End)>();
        double? open = null;
        foreach (var line in log.Split('\n'))
        {
            if (Start.Match(line) is { Success: true } s)
            {
                open = Math.Max(0, double.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            else if (End.Match(line) is { Success: true } e)
            {
                silences.Add((open ?? 0, double.Parse(e.Groups[1].Value, CultureInfo.InvariantCulture)));
                open = null;
            }
        }

        if (open is { } tail)
        {
            silences.Add((tail, total));
        }

        var speech = new List<(double Start, double End)>();
        var cursor = 0.0;
        foreach (var (start, end) in silences.OrderBy(x => x.Start))
        {
            if (start > cursor + 0.001)
            {
                speech.Add((cursor, start));
            }

            cursor = Math.Max(cursor, end);
        }

        if (cursor < total - 0.001)
        {
            speech.Add((cursor, total));
        }

        var merged = new List<(double Start, double End)>();
        foreach (var region in speech)
        {
            if (merged.Count > 0 && region.Start - merged[^1].End < mergeGap)
            {
                merged[^1] = (merged[^1].Start, region.End);
            }
            else
            {
                merged.Add(region);
            }
        }

        return merged
            .Where(r => r.End - r.Start >= minLength)
            .Select(r => (Math.Max(0, r.Start - pad), Math.Min(total, r.End + pad)))
            .ToList();
    }
}

/// <summary>Automatic subtitles of a film: mixes its speech (video sound and voice-over), listens to it and builds the cues.</summary>
public static class SubtitleService
{
    public static async Task<List<SubtitleCue>> GenerateAsync(Film film, RenderPlan plan, ISpeechRecognizer recognizer, string workDir, string language, string model, CancellationToken cancellationToken, Action<string>? log = null, Action<string>? heardIn = null)
    {
        Directory.CreateDirectory(workDir);
        var id = Guid.NewGuid().ToString("N")[..10];
        var mixed = Path.Combine(workDir, $"speech-{id}.wav");
        var small = Path.Combine(workDir, $"speech-{id}-16k.wav");
        try
        {
            if (!AudioMixer.HasOriginalSound(film))
            {
                return new List<SubtitleCue>();
            }

            log?.Invoke("mixing the speech of the film");
            await AudioMixer.MixAsync(film, plan, mixed, cancellationToken, AudioMix.OriginalOnly).ConfigureAwait(false);
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", mixed, "-af", "highpass=f=80,loudnorm=I=-18:TP=-2:LRA=11", "-ar", "16000", "-ac", "1", small }, cancellationToken: cancellationToken).ConfigureAwait(false);
            // Whisper anchors the first word after a long silence at the start of the file, so the speech is cut into its own stretches and
            // each one is listened to alone (this also keeps it from inventing text over music and noise).
            var silence = await ProcessRunner.RunAsync("ffmpeg", new[] { "-hide_banner", "-nostats", "-i", small, "-af", "silencedetect=noise=-40dB:d=0.7", "-f", "null", "-" }, cancellationToken: cancellationToken).ConfigureAwait(false);
            var regions = SpeechRegions.FromSilenceLog(silence.StdErr, plan.Duration);
            log?.Invoke($"listening to {regions.Count} stretches of speech");
            var words = new List<RecognizedWord>();
            foreach (var (start, end) in regions)
            {
                var piece = Path.Combine(workDir, $"speech-{id}-{start:0.00}.wav");
                try
                {
                    await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-ss", start.ToString("0.###", CultureInfo.InvariantCulture), "-t", (end - start).ToString("0.###", CultureInfo.InvariantCulture), "-i", small, "-ar", "16000", "-ac", "1", piece }, cancellationToken: cancellationToken).ConfigureAwait(false);
                    var heard = await recognizer.RecognizeAsync(piece, language, model, cancellationToken).ConfigureAwait(false);
                    words.AddRange(heard.Select(w => w with { Start = w.Start + start, End = w.End + start }));
                }
                finally
                {
                    if (File.Exists(piece))
                    {
                        File.Delete(piece);
                    }
                }
            }

            // each stretch is listened to alone, and a short one may be taken for another language: the one of most words is that of the film
            if (words.Where(w => w.Language is not null).GroupBy(w => w.Language!).MaxBy(g => g.Count()) is { } most)
            {
                heardIn?.Invoke(most.Key);
            }

            return SubtitleBuilder.Build(words);
        }
        finally
        {
            foreach (var file in new[] { mixed, small })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    /// <summary>Plain-text lines of what was said, for a quick read (and for tests of the app's list).</summary>
    public static string Plain(IEnumerable<SubtitleCue> cues)
    {
        return string.Join('\n', cues.OrderBy(c => c.Start).Select(c => c.Text.Replace('\n', ' ')));
    }
}
