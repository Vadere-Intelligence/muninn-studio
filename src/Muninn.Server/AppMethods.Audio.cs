using Muninn.Core.Localization;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Muninn.Core.Audio;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;

namespace Muninn.Server;

public sealed record AudioFilesParams(List<string> Files);

public sealed record RecordingParams(string Path, bool Denoise = false);

public sealed record SpeakParams(string Text, string? Voice = null, double Speed = 1.0);

public sealed record SubtitleGenerateParams(Project Project, string Language = "es", string Model = "small");

public sealed record SubtitleSaveParams(List<SubtitleCue> Cues, string Path, string Format = "srt");

public sealed record LibraryListParams(string? Query = null, string? Kind = null, string? Category = null);

public sealed record LibraryItemParams(string Id);

public sealed record AudioExportParams(Project Project, string Out, string Format = "wav", string Loudness = "file");

/// <summary>Sound and voice methods (lot 4): recording, text to speech, automatic subtitles, the sound library and audio-only export.</summary>
public sealed partial class AppMethods
{
    private SpeechService? _speech;
    private ISpeechRecognizer? _recognizer;

    /// <summary>Replaceable by tests.</summary>
    public void UseAudioServices(SpeechService speech, ISpeechRecognizer recognizer)
    {
        _speech = speech;
        _recognizer = recognizer;
    }

    private SpeechService Speech => _speech ??= new SpeechService(new PiperSynthesizer(), Path.Combine(_cacheDir, "tts"));

    private ISpeechRecognizer Recognizer => _recognizer ??= new WhisperCppRecognizer();

    private void RegisterAudio(RpcDispatcher rpc)
    {
        rpc.Register("audio.tools", _ => Task.FromResult<object?>(AudioToolsStatus()));
        rpc.Register("audio.import", AudioImport);
        rpc.Register("audio.fromRecording", AudioFromRecording);
        rpc.Register("audio.export", AudioExportStart);
        rpc.Register("audio.credits", AudioCredits);
        rpc.Register("tts.voices", _ => Task.FromResult<object?>(new { voices = Speech.Voices }));
        rpc.Register("tts.speak", Speak);
        rpc.Register("subtitles.generate", SubtitlesGenerate);
        rpc.Register("subtitles.save", SubtitlesSave);
        rpc.Register("library.list", LibraryList);
        rpc.Register("library.preview", LibraryPreview);
        rpc.Register("library.use", LibraryUse);
    }

    private object AudioToolsStatus()
    {
        var library = new AudioLibrary();
        return new
        {
            speech = new { available = Speech.Voices.Count > 0, voices = Speech.Voices },
            subtitles = new { available = (AudioTools.WhisperExecutable() is not null || AudioTools.WhisperGpu() is not null) && AudioTools.WhisperModels().Count > 0, models = AudioTools.WhisperModels(), gpu = AudioTools.WhisperGpu() is not null },
            denoise = new { neural = AudioFx.RnnoiseModel() is not null },
            presets = AudioFx.Presets.Select(p => new { id = p.Id, label = p.Label, eq = AudioFx.EqPreset(p.Id) }),
            library = new { installed = library.Installed, count = library.Items().Count, folder = library.Folder },
            formats = AudioExport.Formats,
        };
    }

    /// <summary>Audio files the user brought: title and length of each.</summary>
    private async Task<object?> AudioImport(RpcContext ctx)
    {
        var p = ctx.Get<AudioFilesParams>();
        var items = new List<object>();
        foreach (var file in p.Files)
        {
            RequireFile(file);
            var tags = await MediaProbe.ProbeAudioTagsAsync(file, ctx.Cancellation).ConfigureAwait(false);
            items.Add(new { file, title = tags.Title ?? CleanTitle(file), duration = Math.Round(tags.Duration, 3) });
        }

        return new { items };
    }

    private string RecordingsDirectory()
    {
        var dir = Path.Combine(_cacheDir, "voice");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Turns what the microphone recorded (WebM/Opus from the browser) into a clean 48 kHz mono WAV in the voice folder.</summary>
    private async Task<object?> AudioFromRecording(RpcContext ctx)
    {
        var p = ctx.Get<RecordingParams>();
        RequireFile(p.Path);
        var full = Path.GetFullPath(p.Path);
        if (!full.StartsWith(Path.GetFullPath(_cacheDir) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new RpcException(-32602, "The recording has to be in the app folder.");
        }

        var output = Path.Combine(RecordingsDirectory(), $"voz-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}.wav");
        // A gentle high-pass removes the rumble of a hand-held microphone; the rest of the cleaning is left to the user's choice (denoise / presets).
        var filter = "highpass=f=70" + (p.Denoise ? "," + AudioFx.Denoise() : string.Empty);
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", full, "-vn", "-af", filter, "-ar", "48000", "-ac", "1", "-c:a", "pcm_s16le", output }, cancellationToken: ctx.Cancellation).ConfigureAwait(false);
        var duration = await MediaProbe.ProbeAudioDurationAsync(output, ctx.Cancellation).ConfigureAwait(false);
        File.Delete(full);
        return new { file = output, duration = Math.Round(duration, 3) };
    }

    private async Task<object?> Speak(RpcContext ctx)
    {
        var p = ctx.Get<SpeakParams>();
        if (string.IsNullOrWhiteSpace(p.Text))
        {
            throw RpcException.Say(-32602, "server.audio.writeText");
        }

        if (p.Text.Length > 20000)
        {
            throw RpcException.Say(-32602, "server.audio.textTooLong");
        }

        if (Speech.Voices.Count == 0)
        {
            throw RpcException.Say(-32000, "server.audio.noVoice");
        }

        var result = await Speech.SpeakAsync(p.Text, p.Voice, p.Speed, ctx.Cancellation).ConfigureAwait(false);
        var voice = Speech.Voices.First(v => v.Id == result.Voice);
        return new { file = result.File, duration = result.Duration, voice = result.Voice, credit = voice.Credit };
    }

    private async Task<object?> SubtitlesGenerate(RpcContext ctx)
    {
        var p = ctx.Get<SubtitleGenerateParams>();
        var film = FirstFilm(p.Project);
        if ((AudioTools.WhisperExecutable() is null && AudioTools.WhisperGpu() is null) || AudioTools.WhisperModels().Count == 0)
        {
            throw RpcException.Say(-32000, "server.audio.noWhisper");
        }

        var plan = PreviewBuilder.SourcePlan(film, p.Project.Output);
        ctx.Notify("progress", new { requestId = ctx.Id, task = "subtitles", stage = "listening", done = 0, total = 1 });
        var cues = await SubtitleService.GenerateAsync(film, plan, Recognizer, Path.Combine(_cacheDir, "subtitles"), p.Language, p.Model, ctx.Cancellation, line => ctx.Notify("log", new { requestId = ctx.Id, line })).ConfigureAwait(false);
        ctx.Notify("progress", new { requestId = ctx.Id, task = "subtitles", stage = "done", done = 1, total = 1 });
        return new { cues };
    }

    private static Task<object?> SubtitlesSave(RpcContext ctx)
    {
        var p = ctx.Get<SubtitleSaveParams>();
        var text = p.Format.ToLowerInvariant() switch
        {
            "srt" => SubtitleWriter.ToSrt(p.Cues),
            "vtt" => SubtitleWriter.ToVtt(p.Cues),
            _ => throw new RpcException(-32602, $"Unknown subtitle format '{p.Format}': use srt or vtt."),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p.Path)) ?? ".");
        File.WriteAllText(p.Path, text, new UTF8Encoding(false));
        return Task.FromResult<object?>(new { path = p.Path });
    }

    private static Task<object?> LibraryList(RpcContext ctx)
    {
        var p = ctx.Params.ValueKind == JsonValueKind.Object ? ctx.Get<LibraryListParams>() : new LibraryListParams();
        var library = new AudioLibrary();
        var all = library.Items();
        var kind = string.IsNullOrWhiteSpace(p.Kind) ? null : p.Kind;
        var items = library.Search(p.Query, kind, p.Category);
        var categories = all
            .Where(i => kind is null || kind == "any" || i.Kind == kind || (kind == "sound" && i.Kind != "music"))
            .GroupBy(i => i.Category)
            .Select(g => new { id = g.Key, labelEs = g.First().CategoryEs, count = g.Count() })
            .OrderBy(c => c.labelEs, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Task.FromResult<object?>(new { installed = library.Installed, total = all.Count, items, categories });
    }

    /// <summary>A copy of a library file in the app's cache, where the interface can play it.</summary>
    private Task<object?> LibraryPreview(RpcContext ctx)
    {
        var p = ctx.Get<LibraryItemParams>();
        var library = new AudioLibrary();
        var item = library.Find(p.Id) ?? throw new RpcException(-32602, "That sound is not in the library.");
        var dir = Path.Combine(_cacheDir, "library-preview");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, item.Id + Path.GetExtension(item.File));
        if (!File.Exists(path))
        {
            WriteCacheFile(path, partial => Muninn.Core.Processing.CacheFile.CopyIn(library.FilePath(item), partial));
        }
        else
        {
            Muninn.Core.Processing.CacheFile.Touch(path);
        }

        return Task.FromResult<object?>(new { path, duration = item.Duration });
    }

    /// <summary>What to put in the project for a library item (the clip or the song, with its credit).</summary>
    private static Task<object?> LibraryUse(RpcContext ctx)
    {
        var p = ctx.Get<LibraryItemParams>();
        var library = new AudioLibrary();
        var item = library.Find(p.Id) ?? throw new RpcException(-32602, "That sound is not in the library.");
        var file = library.FilePath(item);
        return Task.FromResult<object?>(new { item, file, song = item.Kind == "music" ? AudioLibrary.ToSong(item, file) : null, clip = item.Kind != "music" ? AudioLibrary.ToClip(item, file, 0, string.Empty) : null });
    }

    private static Task<object?> AudioCredits(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        return Task.FromResult<object?>(new { lines = AudioFx.Credits(FirstFilm(p.Project)) });
    }

    private async Task<object?> AudioExportStart(RpcContext ctx)
    {
        var p = ctx.Get<AudioExportParams>();
        p = p with { Project = await PutRight(p.Project, ctx.Cancellation).ConfigureAwait(false) };
        var film = FirstFilm(p.Project);
        var target = p.Loudness.ToLowerInvariant() switch
        {
            "file" => LoudnessSpec.File,
            "online" => LoudnessSpec.Online,
            "disc" => LoudnessSpec.Disc,
            _ => throw new RpcException(-32602, $"Unknown loudness '{p.Loudness}': use file, online or disc."),
        };
        try
        {
            _ = AudioExport.Extension(p.Format);
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        var plan = PreviewBuilder.SourcePlan(film, p.Project.Output);
        ctx.Notify("progress", new { requestId = ctx.Id, task = "audio", stage = "mixing", done = 0, total = 1 });
        var started = DateTime.UtcNow;
        await AudioExport.ExportAsync(film, plan, p.Out, p.Format, target, Path.Combine(_cacheDir, "audio-export"), ctx.Cancellation, line => ctx.Notify("log", new { requestId = ctx.Id, line })).ConfigureAwait(false);
        ctx.Notify("progress", new { requestId = ctx.Id, task = "audio", stage = "done", done = 1, total = 1 });
        return new { path = p.Out, seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1), bytes = new FileInfo(p.Out).Length };
    }

    /// <summary>Exposes the status text for the first-run screen: optional audio parts.</summary>
    internal static IEnumerable<CheckItem> OptionalAudioChecks()
    {
        var voices = new PiperSynthesizer().Voices();
        yield return new CheckItem("piper", Loc.T("check.piper.label"), false, voices.Count > 0, voices.Count > 0 ? string.Join(", ", voices.Select(v => v.Name)) : Loc.T("check.library.none"), voices.Count > 0 ? null : Loc.T("check.piper.hint"));
        var whisper = AudioTools.WhisperExecutable() is not null && AudioTools.WhisperModels().Count > 0;
        yield return new CheckItem("whisper", Loc.T("check.whisper.label"), false, whisper, whisper ? string.Join(", ", AudioTools.WhisperModels()) : Loc.T("check.notInstalledShort"), whisper ? null : Loc.T("check.piper.hint"));
        var library = new AudioLibrary();
        yield return new CheckItem("audio-library", Loc.T("check.library.label"), false, library.Installed, library.Installed ? Loc.T("check.library.items", ("count", library.Items().Count)) : Loc.T("check.library.none"), library.Installed ? null : Loc.T("check.library.hint"));
    }
}
