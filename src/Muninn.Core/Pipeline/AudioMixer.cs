using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

/// <summary>
/// Builds the film soundtrack with one ffmpeg run: music playlist (acrossfade), original clip sound (adelay),
/// voice clips, ducking (sidechaincompress), EBU R128 loudness normalisation and a final fade-out.
/// </summary>
public enum AudioMix
{
    /// <summary>Music, original sound and voice, with ducking.</summary>
    Full,

    /// <summary>Original sound of the clips and voice only (no music): the second audio track of a Blu-ray title.</summary>
    OriginalOnly,
}

/// <summary>What <c>loudnorm</c> measured in a first pass over the finished mix.</summary>
public sealed record LoudnessMeasurement(double InputI, double InputTp, double InputLra, double InputThresh, double TargetOffset);

/// <summary>
/// Loudness target of a mix (EBU R128 <c>loudnorm</c>). <see cref="Measured"/> turns the single dynamic pass into the accurate two-pass
/// (linear) normalisation used for the final files.
/// </summary>
public sealed record LoudnessSpec(double IntegratedLufs, double TruePeak = -1.5, double Lra = 11, LoudnessMeasurement? Measured = null)
{
    /// <summary>MP4 files for phones, PCs and the web: -16 LUFS (the usual level of streaming platforms and podcasts).</summary>
    public static LoudnessSpec File { get; } = new(-16);

    /// <summary>Online upload (YouTube): -14 LUFS, the level the platform plays at.</summary>
    public static LoudnessSpec Online { get; } = new(-14);

    /// <summary>Discs played on a TV or an AV receiver: -23 LUFS, EBU R128 / ATSC A/85 broadcast level, so the remote's volume stays where it is for TV.</summary>
    public static LoudnessSpec Disc { get; } = new(-23);

    internal string Filter()
    {
        var f = (double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var filter = $"loudnorm=I={f(IntegratedLufs)}:TP={f(TruePeak)}:LRA={f(Lra)}";
        if (Measured is { } m)
        {
            filter += $":measured_I={f(m.InputI)}:measured_TP={f(m.InputTp)}:measured_LRA={f(m.InputLra)}:measured_thresh={f(m.InputThresh)}:offset={f(m.TargetOffset)}:linear=true";
        }

        return filter;
    }
}

public static class AudioMixer
{
    public const double TargetLufs = -16;

    private static string F(double v)
    {
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>Tracks that are heard: not muted and, when any track is marked solo, only the solo ones.</summary>
    public static IEnumerable<AudioTrack> Audible(Film film)
    {
        var anySolo = film.Tracks.Audio.Any(t => t.Solo && !t.Muted);
        return film.Tracks.Audio.Where(t => !t.Muted && (!anySolo || t.Solo));
    }

    /// <summary>True when the film has sound other than music (a video clip with audio that is not muted, or voice clips).</summary>
    public static bool HasOriginalSound(Film film)
    {
        var audible = Audible(film).ToList();
        return (audible.Any(t => t.Kind == AudioTrackKind.Original) && (film.Tracks.Visual.Any(c => (c.Kind == ClipKind.Video && c.HasAudio && c.Volume > 0 && Media.VideoFx.AudioFilter(c) is not null) || (c.Motion is { Sound: true, HasAudio: true } && MotionScenes.IsActive(film, c))) || film.Overlays.Any(o => IsAudibleOverlay(o, "original"))))
            || (audible.Any(t => t.Kind == AudioTrackKind.Effects) && film.Overlays.Any(o => IsAudibleOverlay(o, "effects")))
            || audible.Any(t => t.Kind == AudioTrackKind.Voice && t.Clips.Count > 0);
    }

    /// <summary>A video laid on the film whose own sound is heard (it has sound, is not muted and goes to the given track).</summary>
    public static bool IsAudibleOverlay(OverlayItem item, string track)
    {
        return item.Kind == OverlayKind.Video && item.HasAudio && item.Volume > 0 && string.Equals(item.AudioTrack, track, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(item.Source);
    }

    /// <summary><c>atempo</c> steps for a speed (one step only covers 0.5 to 2), empty for normal speed.</summary>
    public static string Tempo(double speed)
    {
        if (Math.Abs(speed - 1) < 0.001 || speed <= 0)
        {
            return string.Empty;
        }

        var steps = new List<string>();
        var rest = Math.Clamp(speed, 0.25, 4);
        while (rest < 0.5)
        {
            steps.Add("atempo=0.5");
            rest /= 0.5;
        }

        while (rest > 2)
        {
            steps.Add("atempo=2");
            rest /= 2;
        }

        steps.Add($"atempo={F(rest)}");
        return string.Join(',', steps);
    }

    /// <summary>Adds the own sound of the videos laid on the film: each one plays from its in point for as long as it is on screen.</summary>
    private static void AddOverlaySound(Film film, RenderPlan plan, string track, Func<string, int> addInput, List<string> filters, List<string> labels, string normalise, string? clean, double trackVolume)
    {
        var fps = plan.Fps.Value;
        foreach (var planned in plan.Overlays)
        {
            var item = planned.Item;
            if (!IsAudibleOverlay(item, track))
            {
                continue;
            }

            var input = addInput(item.Source);
            var duration = planned.Frames / fps;
            var delay = (int)Math.Round(planned.StartFrame / fps * 1000);
            var label = $"ov{track[0]}{labels.Count}";
            var fade = Math.Min(Math.Max(item.Animation.InSeconds, 0.05), duration / 4);
            var fadeOut = Math.Min(Math.Max(item.Animation.OutSeconds, 0.05), duration / 4);
            filters.Add(
                $"[{input}:a]atrim=start={F(item.In)}:duration={F(duration)},asetpts=PTS-STARTPTS,{normalise},{Chain(clean, $"volume={F(item.Volume * trackVolume)}")}," +
                $"afade=t=in:d={F(fade)},afade=t=out:st={F(Math.Max(0, duration - fadeOut))}:d={F(fadeOut)},adelay={delay}|{delay}[{label}]");
            labels.Add(label);
        }
    }

    /// <summary>
    /// The stems of a scene at the levels of its «Separar sonido» settings, cut to what the scene plays and summed into one stream (returns its label). A stem at 0 is not read at all;
    /// when all are 0 the voices stem is read at 0, so the scene is silent but keeps its length.
    /// </summary>
    private static string AddStems(List<string> filters, Media.SoundStemSet stems, SoundSeparation separation, double offset, double seconds, Func<string, int> addInput, string name)
    {
        var parts = new List<(string File, double Gain, string Kind)> { (stems.Voices, separation.Voices, "v"), (stems.Music, separation.Music, "m"), (stems.Noise, separation.Noise, "n") }
            .Where(p => p.Gain > 0.0005)
            .ToList();
        if (parts.Count == 0)
        {
            parts.Add((stems.Voices, 0, "v"));
        }

        var labels = new List<string>();
        foreach (var (file, gain, kind) in parts)
        {
            var input = addInput(file);
            var label = parts.Count == 1 ? name : $"{name}{kind}";
            filters.Add($"[{input}:a]atrim=start={F(Math.Max(0, offset))}:duration={F(seconds)},asetpts=PTS-STARTPTS,volume={F(gain)}[{label}]");
            labels.Add(label);
        }

        if (labels.Count == 1)
        {
            return labels[0];
        }

        filters.Add($"{string.Concat(labels.Select(l => $"[{l}]"))}amix=inputs={labels.Count}:normalize=0:duration=longest[{name}]");
        return name;
    }

    private static string Chain(params string?[] parts)
    {
        return string.Join(',', parts.Where(p => !string.IsNullOrEmpty(p)));
    }

    /// <param name="loudness">Target of the final <c>loudnorm</c> (default: -16 LUFS, one dynamic pass, as used by the preview).</param>
    /// <param name="measureOnly">Builds the first pass of the two-pass normalisation: measures the mix and writes nothing (read the JSON from stderr).</param>
    public static List<string> BuildArgs(Film film, RenderPlan plan, string outputPath, AudioMix kind = AudioMix.Full, LoudnessSpec? loudness = null, bool measureOnly = false)
    {
        loudness ??= new LoudnessSpec(TargetLufs);

        // a motion photo whose clip keeps its sound is a video scene as long as the clip, for everything below
        (film, plan) = MotionScenes.ForAudio(film, plan);
        var fps = plan.Fps.Value;
        var total = plan.TotalFrames / fps;
        var inputs = new List<string>();
        var filters = new List<string>();
        int AddInput(string path)
        {
            inputs.Add(path);
            return inputs.Count - 1;
        }

        const string Normalise = "aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo";
        var audible = Audible(film).ToList();

        // ---- music ----
        var underVideo = kind == AudioMix.Full ? MusicUnderVideo.Filter(film, plan) : null;
        var musicLabels = new List<string>();
        var trackNumber = 0;
        foreach (var track in audible.Where(t => kind == AudioMix.Full && t.Kind == AudioTrackKind.Music && t.Songs.Count > 0))
        {
            var segment = new List<string>();
            for (var j = 0; j < track.Songs.Count; j++)
            {
                var label = $"m{trackNumber}s{j}";
                AddSong(filters, track.Songs[j], label, AddInput, Normalise);
                segment.Add(label);
            }

            var current = segment[0];
            for (var j = 1; j < segment.Count; j++)
            {
                var next = $"m{trackNumber}x{j}";
                if (track.Crossfade > 0.01)
                {
                    filters.Add($"[{current}][{segment[j]}]acrossfade=d={F(track.Crossfade)}:c1=tri:c2=tri[{next}]");
                }
                else
                {
                    filters.Add($"[{current}][{segment[j]}]concat=n=2:v=0:a=1[{next}]");
                }

                current = next;
            }

            var musicLabel = $"music{trackNumber}";
            filters.Add($"[{current}]{Chain($"volume={F(track.Volume)}", AudioFx.Envelope(track.Envelope), underVideo, AudioFx.Clean(track.Denoise, track.Enhance, track.Eq))}[{musicLabel}]");
            musicLabels.Add(musicLabel);
            trackNumber++;
        }

        var music = MixLabels(filters, musicLabels, "musicmix");

        // ---- original sound of the video clips (and of the videos laid on top) ----
        string? original = null;
        var originalTrack = audible.FirstOrDefault(t => t.Kind == AudioTrackKind.Original);
        if (originalTrack is not null)
        {
            var labels = new List<string>();
            var clips = film.Tracks.Visual.Zip(plan.Clips.Where(c => c.Intro is null))
                .Where(p => p.First.Kind == ClipKind.Video && p.First.HasAudio && p.First.Volume > 0 && Media.VideoFx.AudioFilter(p.First) is not null)
                .ToList();
            var clean = AudioFx.Clean(originalTrack.Denoise, originalTrack.Enhance, originalTrack.Eq);
            foreach (var (clip, planned) in clips)
            {
                var duration = planned.Frames / fps;
                var delay = (int)Math.Round(planned.StartFrame / fps * 1000);
                var volume = clip.Volume * originalTrack.Volume;
                var label = $"o{labels.Count}";
                var fade = Math.Min(0.2, duration / 4);
                var speed = Media.VideoFx.SpeedOf(clip);
                var tempo = Media.VideoFx.AudioFilter(clip);

                // «Separar sonido»: the stems of the scene mixed at their levels stand in for its sound; a scene at 100 / 100 / 100, or one whose stems are not there yet, reads the file as before.
                var stems = Media.SoundStems.CacheRoot is { } stemRoot ? Media.SoundStems.Find(clip, stemRoot) : null;
                string head;
                if (stems is not null && clip.Separation is { } separation)
                {
                    head = $"[{AddStems(filters, stems, separation, clip.In - stems.Start, duration * speed, AddInput, $"sep{labels.Count}")}]";
                }
                else
                {
                    head = $"[{AddInput(clip.Source)}:a]atrim=start={F(clip.In)}:duration={F(duration * speed)},asetpts=PTS-STARTPTS,";
                }

                filters.Add(
                    $"{head}{(string.IsNullOrEmpty(tempo) ? string.Empty : tempo + ",")}{Normalise},{Chain(clean, $"volume={F(volume)}")}," +
                    $"afade=t=in:d={F(fade)},afade=t=out:st={F(duration - fade)}:d={F(fade)},adelay={delay}|{delay}[{label}]");
                labels.Add(label);
            }

            AddOverlaySound(film, plan, "original", AddInput, filters, labels, Normalise, clean, originalTrack.Volume);
            original = MixLabels(filters, labels, "original");
            if (original is not null && AudioFx.Envelope(originalTrack.Envelope) is { } originalEnvelope)
            {
                filters.Add($"[{original}]{originalEnvelope}[originalenv]");
                original = "originalenv";
            }
        }

        // ---- voice and effects: clips placed on the timeline ----
        var voice = ClipTracks(filters, audible, AudioTrackKind.Voice, "voice", AddInput, Normalise);
        var effects = kind == AudioMix.Full ? ClipTracks(filters, audible, AudioTrackKind.Effects, "fx", AddInput, Normalise) : null;
        var effectsTrack = audible.FirstOrDefault(t => t.Kind == AudioTrackKind.Effects);
        if (kind == AudioMix.Full && effectsTrack is not null)
        {
            var overlayLabels = new List<string>();
            AddOverlaySound(film, plan, "effects", AddInput, filters, overlayLabels, Normalise, AudioFx.Clean(effectsTrack.Denoise, effectsTrack.Enhance), effectsTrack.Volume);
            if (overlayLabels.Count > 0)
            {
                if (effects is not null)
                {
                    overlayLabels.Insert(0, effects);
                }

                effects = MixLabels(filters, overlayLabels, "fxall");
            }
        }


        // ---- ducking and final mix ----
        var others = new List<(string Label, bool Key)>();
        if (original is not null)
        {
            others.Add((original, film.Ducking.Original));
        }

        if (voice is not null)
        {
            others.Add((voice, film.Ducking.Voice));
        }

        if (effects is not null)
        {
            others.Add((effects, film.Ducking.Effects));
        }

        string? mix;
        if (music is not null && others.Count > 0)
        {
            var mixInputs = new List<string>();
            var keys = new List<string>();
            foreach (var (label, isKey) in others)
            {
                if (film.Ducking.Enabled && isKey)
                {
                    filters.Add($"[{label}]asplit=2[{label}key][{label}mix]");
                    keys.Add($"{label}key");
                    mixInputs.Add($"{label}mix");
                }
                else
                {
                    mixInputs.Add(label);
                }
            }

            var musicOut = music;
            if (keys.Count > 0)
            {
                var d = film.Ducking;
                var key = keys[0];
                if (keys.Count > 1)
                {
                    filters.Add($"{string.Concat(keys.Select(k => $"[{k}]"))}amix=inputs={keys.Count}:normalize=0:duration=longest[duckkey]");
                    key = "duckkey";
                }

                // The side chain ends with its shortest input: pad the key to the film's length so the music is not cut where the voice stops.
                filters.Add($"[{key}]apad=whole_dur={F(total)}[duckpad]");
                filters.Add($"[{music}][duckpad]sidechaincompress=threshold={F(d.Threshold)}:ratio={F(d.Ratio)}:attack={F(d.AttackMs)}:release={F(d.ReleaseMs)}:makeup=1[ducked]");
                musicOut = "ducked";
            }

            var all = new[] { musicOut }.Concat(mixInputs).ToList();
            filters.Add($"{string.Concat(all.Select(l => $"[{l}]"))}amix=inputs={all.Count}:normalize=0:duration=longest[mix]");
            mix = "mix";
        }
        else if (music is null && others.Count > 1)
        {
            mix = MixLabels(filters, others.Select(o => o.Label).ToList(), "bus");
        }
        else
        {
            mix = music ?? others.FirstOrDefault().Label;
        }

        var fadeOut = Math.Clamp(Math.Max(film.FadeOut, 3.0), 0.5, Math.Max(0.5, total / 4));
        var master = $"atrim=end={F(total)},{loudness.Filter()},aresample=48000,afade=t=out:st={F(total - fadeOut)}:d={F(fadeOut)}:curve=qsin,apad=whole_dur={F(total)},atrim=end={F(total)}";
        if (measureOnly)
        {
            filters.Add($"[{mix ?? throw new InvalidOperationException("The film has no sound to measure.")}]atrim=end={F(total)},{loudness.Filter()}:print_format=json[out]");
        }
        else if (mix is null)
        {
            filters.Add($"anullsrc=r=48000:cl=stereo,atrim=end={F(total)}[out]");
        }
        else
        {
            filters.Add($"[{mix}]{master}[out]");
        }

        var args = new List<string> { "-v", "error", "-y" };
        foreach (var input in inputs)
        {
            args.Add("-i");
            args.Add(input);
        }

        if (measureOnly)
        {
            args[1] = "info";
            args.AddRange(new[] { "-hide_banner", "-nostats", "-filter_complex", string.Join(";", filters), "-map", "[out]", "-f", "null", "-" });
            return args;
        }

        args.AddRange(new[] { "-filter_complex", string.Join(";", filters), "-map", "[out]", "-c:a", "pcm_s16le", "-ar", "48000", "-ac", "2", outputPath });
        return args;
    }

    private static void AddSong(List<string> filters, Song song, string label, Func<string, int> addInput, string normalise)
    {
        var shaping = Chain(song.Volume is > 0.999 and < 1.001 ? null : $"volume={F(song.Volume)}", AudioFx.Envelope(song.Envelope), string.Join(',', AudioFx.Fades(song.FadeIn, song.FadeOut, song.Duration)));
        if (song.Loop is { } loop && loop.End > loop.Start + 0.25 && loop.End > song.In + 0.25 && song.Duration > loop.End - song.In + 0.01)
        {
            // Play from the start point to the end of the loop, then repeat the loop section until the song's length is filled.
            var start = Math.Max(song.In, loop.Start);
            var head = loop.End - song.In;
            var body = loop.End - start;
            var repeats = (int)Math.Ceiling((song.Duration - head) / body);
            var parts = new List<string>();
            var firstInput = addInput(song.File);
            filters.Add($"[{firstInput}:a]atrim=start={F(song.In)}:end={F(loop.End)},asetpts=PTS-STARTPTS,{normalise},afade=t=out:st={F(Math.Max(0, head - 0.03))}:d=0.03[{label}h]");
            parts.Add($"{label}h");
            for (var k = 0; k < repeats; k++)
            {
                var input = addInput(song.File);
                filters.Add($"[{input}:a]atrim=start={F(start)}:end={F(loop.End)},asetpts=PTS-STARTPTS,{normalise},afade=t=in:d=0.03,afade=t=out:st={F(Math.Max(0, body - 0.03))}:d=0.03[{label}l{k}]");
                parts.Add($"{label}l{k}");
            }

            filters.Add($"{string.Concat(parts.Select(l => $"[{l}]"))}concat=n={parts.Count}:v=0:a=1,{Chain($"atrim=end={F(song.Duration)}", "asetpts=PTS-STARTPTS", shaping)}[{label}]");
            return;
        }

        var inputIndex = addInput(song.File);
        filters.Add($"[{inputIndex}:a]atrim=start={F(song.In)}:duration={F(song.Duration)},asetpts=PTS-STARTPTS,{Chain(normalise, shaping)}[{label}]");
    }

    /// <summary>The clips of all audible tracks of a kind, placed on the timeline and mixed into one stream (null when there are none).</summary>
    private static string? ClipTracks(List<string> filters, List<AudioTrack> audible, AudioTrackKind kind, string name, Func<string, int> addInput, string normalise)
    {
        var trackLabels = new List<string>();
        var number = 0;
        foreach (var track in audible.Where(t => t.Kind == kind && t.Clips.Count > 0))
        {
            var labels = new List<string>();
            foreach (var clip in track.Clips)
            {
                var input = addInput(clip.File);
                var delay = (int)Math.Round(Math.Max(0, clip.Start) * 1000);
                var label = $"{name}{number}c{labels.Count}";
                var trim = clip.Duration > 0.01 || clip.In > 0.001
                    ? $"atrim=start={F(clip.In)}{(clip.Duration > 0.01 ? $":duration={F(clip.Duration)}" : string.Empty)},asetpts=PTS-STARTPTS"
                    : "asetpts=PTS-STARTPTS";
                var fades = string.Join(',', AudioFx.Fades(clip.FadeIn, clip.FadeOut, clip.Duration));
                filters.Add(
                    $"[{input}:a]{Chain(trim, normalise, AudioFx.Clean(clip.Denoise || track.Denoise, clip.Enhance ?? track.Enhance, clip.Eq ?? track.Eq), $"volume={F(clip.Volume * track.Volume)}", AudioFx.Envelope(clip.Envelope), fades, $"adelay={delay}|{delay}")}[{label}]");
                labels.Add(label);
            }

            var mixed = MixLabels(filters, labels, $"{name}{number}");
            if (mixed is not null && AudioFx.Envelope(track.Envelope) is { } envelope)
            {
                filters.Add($"[{mixed}]{envelope}[{name}{number}env]");
                mixed = $"{name}{number}env";
            }

            if (mixed is not null)
            {
                trackLabels.Add(mixed);
            }

            number++;
        }

        return MixLabels(filters, trackLabels, name);
    }

    private static string? MixLabels(List<string> filters, List<string> labels, string name)
    {
        if (labels.Count == 0)
        {
            return null;
        }

        if (labels.Count == 1)
        {
            return labels[0];
        }

        filters.Add($"{string.Concat(labels.Select(l => $"[{l}]"))}amix=inputs={labels.Count}:normalize=0:duration=longest[{name}]");
        return name;
    }

    public static async Task MixAsync(Film film, RenderPlan plan, string outputPath, CancellationToken cancellationToken = default, AudioMix kind = AudioMix.Full, LoudnessSpec? loudness = null)
    {
        var args = BuildArgs(film, plan, outputPath, kind, loudness);
        await ProcessRunner.RunCheckedAsync("ffmpeg", args, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Final mix with two-pass EBU R128: the first pass measures the finished mix, the second applies the gain with the measured values
    /// (<c>linear=true</c>), which lands on the target without the pumping of the single dynamic pass. Falls back to one pass when the
    /// film is silent or the measurement cannot be read.
    /// </summary>
    public static async Task MixTwoPassAsync(Film film, RenderPlan plan, string outputPath, LoudnessSpec target, CancellationToken cancellationToken = default, AudioMix kind = AudioMix.Full, Action<string>? log = null)
    {
        LoudnessMeasurement? measured = null;
        try
        {
            var pass = await ProcessRunner.RunCheckedAsync("ffmpeg", BuildArgs(film, plan, "-", kind, target, measureOnly: true), cancellationToken: cancellationToken).ConfigureAwait(false);
            measured = ParseMeasurement(pass.StdErr);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("no sound", StringComparison.Ordinal))
        {
            // nothing to measure: the plain mix is a silent track
        }

        if (measured is null)
        {
            log?.Invoke("loudness: no measurement, using one pass");
            await MixAsync(film, plan, outputPath, cancellationToken, kind, target).ConfigureAwait(false);
            return;
        }

        log?.Invoke($"loudness: measured {measured.InputI:F1} LUFS (true peak {measured.InputTp:F1} dBTP), target {target.IntegratedLufs:F0} LUFS");
        await MixAsync(film, plan, outputPath, cancellationToken, kind, target with { Measured = measured }).ConfigureAwait(false);
    }

    /// <summary>Reads the JSON block that <c>loudnorm print_format=json</c> writes to stderr. Null when it is missing or the audio is silent (-inf).</summary>
    public static LoudnessMeasurement? ParseMeasurement(string stderr)
    {
        var end = stderr.LastIndexOf('}');
        var start = end < 0 ? -1 : stderr.LastIndexOf('{', end);
        if (start < 0)
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(stderr[start..(end + 1)]);
            double Read(string name)
            {
                var text = doc.RootElement.GetProperty(name).GetString() ?? throw new FormatException(name);
                var value = double.Parse(text, CultureInfo.InvariantCulture);
                return double.IsFinite(value) ? value : throw new FormatException(name);
            }

            return new LoudnessMeasurement(Read("input_i"), Read("input_tp"), Read("input_lra"), Read("input_thresh"), Read("target_offset"));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }
}
