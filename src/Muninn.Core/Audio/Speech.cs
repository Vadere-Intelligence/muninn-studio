using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Core.Processing;

namespace Muninn.Core.Audio;

/// <summary>A voice that can read a text aloud (what the app offers in its list).</summary>
/// <param name="Id">Stable id kept in the project (<c>davefx</c>, <c>sharvard-1</c>).</param>
/// <param name="Model">Piper model file name without folder.</param>
/// <param name="Speaker">Speaker number of a multi-speaker model.</param>
/// <param name="License">Licence of the voice data (shown in the credits when it asks for attribution).</param>
public sealed record VoiceInfo(string Id, string Name, string Gender, string Model, int? Speaker, string License, string? Credit);

public sealed record SpeechResult(string File, double Duration, string Voice);

/// <summary>Turns text into a WAV file. The real one is Piper; tests use a fake.</summary>
public interface ISpeechSynthesizer
{
    IReadOnlyList<VoiceInfo> Voices();

    /// <param name="speed">1 = normal; 0.8 slower, 1.2 faster.</param>
    Task SynthesizeAsync(string text, VoiceInfo voice, double speed, string outputWav, CancellationToken cancellationToken);
}

/// <summary>The local Piper text-to-speech (MIT) with Spanish (Spain) voices.</summary>
public sealed class PiperSynthesizer : ISpeechSynthesizer
{
    /// <summary>Catalogue of the voices Muninn knows. A voice shows up only when its model file is installed.</summary>
    public static readonly VoiceInfo[] Catalogue =
    {
        new("davefx", "Mateo", "hombre", "es_ES-davefx-medium.onnx", null, "CC0", null),
        new("sharvard-0", "Daniel", "hombre", "es_ES-sharvard-medium.onnx", 0, "CC BY 3.0", "Voz «Sharvard» (Universidad de Edimburgo), licencia CC BY 3.0"),
        new("sharvard-1", "Lucía", "mujer", "es_ES-sharvard-medium.onnx", 1, "CC BY 3.0", "Voz «Sharvard» (Universidad de Edimburgo), licencia CC BY 3.0"),
    };

    private readonly string? _executable;
    private readonly string _modelsDirectory;

    public PiperSynthesizer()
        : this(AudioTools.PiperExecutable(), AudioTools.PiperDirectory())
    {
    }

    public PiperSynthesizer(string? executable, string modelsDirectory)
    {
        _executable = executable;
        _modelsDirectory = modelsDirectory;
    }

    public bool Available => _executable is not null && Voices().Count > 0;

    public IReadOnlyList<VoiceInfo> Voices()
    {
        return _executable is null ? Array.Empty<VoiceInfo>() : Catalogue.Where(v => File.Exists(Path.Combine(_modelsDirectory, v.Model))).ToList();
    }

    public async Task SynthesizeAsync(string text, VoiceInfo voice, double speed, string outputWav, CancellationToken cancellationToken)
    {
        if (_executable is null)
        {
            throw new InvalidOperationException("Piper is not installed (see tools/setup-audio.sh).");
        }

        var args = new List<string>
        {
            "--model", Path.Combine(_modelsDirectory, voice.Model),
            "--length_scale", (1.0 / Math.Clamp(speed, 0.5, 2.0)).ToString("0.###", CultureInfo.InvariantCulture),
            "--sentence_silence", "0.35",
            "--output_file", outputWav,
        };
        if (voice.Speaker is { } speaker)
        {
            args.AddRange(new[] { "--speaker", speaker.ToString(CultureInfo.InvariantCulture) });
        }

        // The text goes in on stdin, one line per sentence break: Piper reads a line at a time.
        var result = await ProcessRunner.RunAsync(_executable, args, cancellationToken: cancellationToken, standardInput: SpeechText.ForPiper(text)).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(outputWav))
        {
            throw new InvalidOperationException($"Piper failed with exit code {result.ExitCode}: {string.Join('\n', result.StdErr.Split('\n').TakeLast(5))}");
        }
    }
}

public static class SpeechText
{
    /// <summary>Text for Piper: whitespace collapsed, one paragraph per line.</summary>
    public static string ForPiper(string text)
    {
        var lines = text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n')
            .Select(l => string.Join(' ', l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(l => l.Length > 0);
        return string.Join('\n', lines) + "\n";
    }
}

/// <summary>Makes narration from text, with a cache so the same text with the same voice is spoken once.</summary>
public sealed class SpeechService
{
    private readonly ISpeechSynthesizer _synthesizer;
    private readonly string _cacheDir;
    private readonly Func<string, CancellationToken, Task<double>> _duration;

    public SpeechService(ISpeechSynthesizer synthesizer, string cacheDir, Func<string, CancellationToken, Task<double>>? duration = null)
    {
        _synthesizer = synthesizer;
        _cacheDir = cacheDir;
        _duration = duration ?? WavDuration;
    }

    public IReadOnlyList<VoiceInfo> Voices => _synthesizer.Voices();

    public static string CacheKey(string text, string voiceId, double speed)
    {
        var raw = $"{voiceId}|{speed.ToString("0.###", CultureInfo.InvariantCulture)}|{SpeechText.ForPiper(text)}";
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant()[..20];
    }

    public async Task<SpeechResult> SpeakAsync(string text, string? voiceId, double speed, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Write something to say.", nameof(text));
        }

        var voices = _synthesizer.Voices();
        var voice = voices.FirstOrDefault(v => v.Id == voiceId) ?? voices.FirstOrDefault() ?? throw new InvalidOperationException("No voice installed (see tools/setup-audio.sh).");
        Directory.CreateDirectory(_cacheDir);
        var path = Path.Combine(_cacheDir, $"{CacheKey(text, voice.Id, speed)}.wav");
        if (!File.Exists(path))
        {
            var partial = path + ".part.wav";
            try
            {
                await _synthesizer.SynthesizeAsync(text, voice, speed, partial, cancellationToken).ConfigureAwait(false);
                File.Move(partial, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(partial))
                {
                    File.Delete(partial);
                }
            }
        }

        return new SpeechResult(path, Math.Round(await _duration(path, cancellationToken).ConfigureAwait(false), 3), voice.Id);
    }

    private static async Task<double> WavDuration(string path, CancellationToken ct)
    {
        var result = await ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-show_entries", "format=duration", "-of", "json", path }, cancellationToken: ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(result.StdOut);
        return double.Parse(doc.RootElement.GetProperty("format").GetProperty("duration").GetString() ?? "0", CultureInfo.InvariantCulture);
    }
}
