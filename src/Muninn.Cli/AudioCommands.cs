using System.CommandLine;
using System.Globalization;
using Muninn.Core.Audio;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Cli;

/// <summary>Sound and voice commands: <c>say</c>, <c>voiceover</c>, <c>subtitles</c> and <c>audio</c>.</summary>
public static class AudioCommands
{
    public static IEnumerable<Command> Build()
    {
        yield return BuildSay();
        yield return BuildVoiceover();
        yield return BuildSubtitles();
        yield return BuildAudio();
    }

    private static Command BuildSay()
    {
        var text = new Argument<string>("text") { Description = "What the voice says." };
        var output = new Option<string>("--out") { Description = "WAV file to write.", DefaultValueFactory = _ => "voz.wav" };
        var voice = new Option<string?>("--voice") { Description = "Voice id (davefx, sharvard-0, sharvard-1)." };
        var speed = new Option<double>("--speed") { Description = "1 = normal, 0.8 slower, 1.2 faster.", DefaultValueFactory = _ => 1.0 };
        var cmd = new Command("say", "Read a text aloud with the local voice (Piper) and write a WAV.");
        cmd.Arguments.Add(text);
        foreach (Option o in new Option[] { output, voice, speed })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var cache = Path.Combine(Path.GetTempPath(), "muninn-say");
            var service = new SpeechService(new PiperSynthesizer(), cache);
            var result = await service.SpeakAsync(parse.GetValue(text)!, parse.GetValue(voice), parse.GetValue(speed), ct).ConfigureAwait(false);
            var target = Path.GetFullPath(parse.GetValue(output)!);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(result.File, target, overwrite: true);
            Console.WriteLine($"{target} ({result.Duration.ToString("0.0", CultureInfo.InvariantCulture)} s, voice {result.Voice})");
            return 0;
        });
        return cmd;
    }

    private static Command BuildVoiceover()
    {
        var project = new Argument<string>("project") { Description = "Project JSON." };
        var text = new Option<string>("--text") { Description = "What the voice says.", Required = true };
        var at = new Option<double>("--at") { Description = "Second of the film where it starts.", DefaultValueFactory = _ => 0.0 };
        var voice = new Option<string?>("--voice") { Description = "Voice id." };
        var speed = new Option<double>("--speed") { DefaultValueFactory = _ => 1.0 };
        var effects = new Option<bool>("--clear-voice") { Description = "Apply the 'Voz clara' preset to the clip." };
        var output = new Option<string?>("--out") { Description = "Where to write the project (default: overwrite)." };
        var cmd = new Command("voiceover", "Add a spoken text (local voice) to the voice track of a project.");
        cmd.Arguments.Add(project);
        foreach (Option o in new Option[] { text, at, voice, speed, effects, output })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var path = parse.GetValue(project)!;
            var loaded = Project.Load(path);
            var cache = Path.Combine(Muninn.Core.Platforms.PlatformPaths.AppCache(), "tts");
            var service = new SpeechService(new PiperSynthesizer(), cache);
            var spoken = await service.SpeakAsync(parse.GetValue(text)!, parse.GetValue(voice), parse.GetValue(speed), ct).ConfigureAwait(false);
            var film = loaded.Films[0];
            var track = film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Voice) ?? new AudioTrack { Id = "voice", Kind = AudioTrackKind.Voice };
            var clip = new AudioClip
            {
                Id = $"v{track.Clips.Count + 1}",
                File = spoken.File,
                Start = parse.GetValue(at),
                Duration = spoken.Duration,
                FadeIn = 0.03,
                FadeOut = 0.12,
                Origin = AudioOrigin.Speech,
                Text = parse.GetValue(text),
                Voice = spoken.Voice,
                Enhance = parse.GetValue(effects) ? AudioFx.VoiceClear : null,
                Label = Muninn.Core.Localization.Loc.T("core.voiceover.label"),
            };
            var audio = film.Tracks.Audio.Where(t => t.Id != track.Id).Append(track with { Clips = track.Clips.Append(clip).ToList() }).ToList();
            var result = loaded with { Films = loaded.Films.Select((f, i) => i == 0 ? f with { Tracks = f.Tracks with { Audio = audio } } : f).ToList() };
            var target = parse.GetValue(output) ?? path;
            result.Save(target);
            Console.WriteLine($"{target}: added {spoken.Duration.ToString("0.0", CultureInfo.InvariantCulture)} s of voice at {clip.Start.ToString("0.0", CultureInfo.InvariantCulture)} s");
            return 0;
        });
        return cmd;
    }

    private static Command BuildSubtitles()
    {
        var project = new Argument<string>("project") { Description = "Project JSON." };
        var language = new Option<string>("--language") { Description = "Spoken language (es, en, auto...).", DefaultValueFactory = _ => "es" };
        var model = new Option<string>("--model") { Description = "Whisper model: base, small or medium (whichever is installed).", DefaultValueFactory = _ => "small" };
        var srt = new Option<string?>("--srt") { Description = "Write the subtitles to this SRT file." };
        var write = new Option<bool>("--write") { Description = "Store the subtitles in the project (so render adds them to the MP4)." };
        var burn = new Option<bool>("--burn") { Description = "With --write: paint them on the picture instead of a selectable track." };
        var highlight = new Option<bool>("--highlight") { Description = "With --write: light up the word being said." };
        var cmd = new Command("subtitles", "Transcribe the speech of the film (video sound and voice-over) into subtitles with Whisper, locally.");
        cmd.Arguments.Add(project);
        foreach (Option o in new Option[] { language, model, srt, write, burn, highlight })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var path = parse.GetValue(project)!;
            var loaded = Project.Load(path);
            var film = loaded.Films[0];
            var plan = PreviewBuilder.SourcePlan(film, loaded.Output);
            var work = Path.Combine(Path.GetTempPath(), "muninn-subtitles");
            var spoken = parse.GetValue(language)!;
            var heard = spoken == "auto" ? "und" : spoken;
            var cues = await SubtitleService.GenerateAsync(film, plan, new WhisperCppRecognizer(), work, spoken, parse.GetValue(model)!, ct, Console.Error.WriteLine, l => heard = spoken == "auto" ? l : spoken).ConfigureAwait(false);
            Console.WriteLine(cues.Count == 0 ? "No speech found." : SubtitleService.Plain(cues));
            if (parse.GetValue(srt) is { } srtPath)
            {
                File.WriteAllText(srtPath, SubtitleWriter.ToSrt(cues));
            }

            if (parse.GetValue(write))
            {
                var track = new SubtitleTrack { Language = heard, Burn = parse.GetValue(burn), Style = new SubtitleStyle { Highlight = parse.GetValue(highlight) }, Cues = cues };
                var result = loaded with { Films = loaded.Films.Select((f, i) => i == 0 ? f with { Subtitles = track } : f).ToList() };
                result.Save(path);
            }

            return 0;
        });
        return cmd;
    }

    private static Command BuildAudio()
    {
        var project = new Argument<string>("project") { Description = "Project JSON." };
        var output = new Option<string>("--out") { Description = "File to write: .wav, .mp3 or .flac.", DefaultValueFactory = _ => "out/audio.wav" };
        var loudness = new Option<string>("--loudness") { Description = "file (-16 LUFS), online (-14) or disc (-23).", DefaultValueFactory = _ => "file" };
        var cmd = new Command("audio", "Export only the soundtrack of a project (music, original sound, voice and effects) as WAV, MP3 or FLAC.");
        cmd.Arguments.Add(project);
        var cache = new Option<string>("--cache") { Description = "Cache folder (where the stems of «Separar sonido» live).", DefaultValueFactory = _ => "cache" };
        cmd.Options.Add(output);
        cmd.Options.Add(loudness);
        cmd.Options.Add(cache);
        cmd.SetAction(async (parse, ct) =>
        {
            Muninn.Core.Media.SoundStems.CacheRoot = Path.GetFullPath(parse.GetValue(cache)!);
            var loaded = Muninn.Core.Directing.Retimer.Settle(Project.Load(parse.GetValue(project)!));
            var film = loaded.Films[0];
            var target = Path.GetFullPath(parse.GetValue(output)!);
            var format = Path.GetExtension(target).TrimStart('.').ToLowerInvariant();
            var spec = parse.GetValue(loudness) switch
            {
                "online" => LoudnessSpec.Online,
                "disc" => LoudnessSpec.Disc,
                _ => LoudnessSpec.File,
            };
            var plan = PreviewBuilder.SourcePlan(film, loaded.Output);
            await AudioExport.ExportAsync(film, plan, target, format, spec, Path.Combine(Path.GetDirectoryName(target)!, "work-audio"), ct, Console.Error.WriteLine).ConfigureAwait(false);
            Console.WriteLine(target);
            return 0;
        });
        return cmd;
    }
}
