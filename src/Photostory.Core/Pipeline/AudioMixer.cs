using System.Globalization;
using Photostory.Core.Model;
using Photostory.Core.Processing;
using Photostory.Core.Timeline;

namespace Photostory.Core.Pipeline;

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

public static class AudioMixer
{
    public const double TargetLufs = -16;

    private static string F(double v)
    {
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>True when the film has sound other than music (a video clip with audio that is not muted, or voice clips).</summary>
    public static bool HasOriginalSound(Film film)
    {
        return film.Tracks.Visual.Any(c => c.Kind == ClipKind.Video && c.HasAudio && c.Volume > 0)
            || film.Tracks.Audio.Any(t => t.Kind == AudioTrackKind.Voice && t.Clips.Count > 0);
    }

    public static List<string> BuildArgs(Film film, RenderPlan plan, string outputPath, AudioMix kind = AudioMix.Full)
    {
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

        // ---- music ----
        var musicLabels = new List<string>();
        var trackNumber = 0;
        foreach (var track in film.Tracks.Audio.Where(t => kind == AudioMix.Full && t.Kind == AudioTrackKind.Music && t.Songs.Count > 0))
        {
            var segment = new List<string>();
            for (var j = 0; j < track.Songs.Count; j++)
            {
                var song = track.Songs[j];
                var input = AddInput(song.File);
                filters.Add($"[{input}:a]atrim=start={F(song.In)}:duration={F(song.Duration)},asetpts=PTS-STARTPTS,{Normalise}[m{trackNumber}s{j}]");
                segment.Add($"m{trackNumber}s{j}");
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

            var label = $"music{trackNumber}";
            filters.Add($"[{current}]volume={F(track.Volume)}[{label}]");
            musicLabels.Add(label);
            trackNumber++;
        }

        string? music = null;
        if (musicLabels.Count == 1)
        {
            music = musicLabels[0];
        }
        else if (musicLabels.Count > 1)
        {
            filters.Add($"{string.Concat(musicLabels.Select(l => $"[{l}]"))}amix=inputs={musicLabels.Count}:normalize=0:duration=longest[musicmix]");
            music = "musicmix";
        }

        // ---- original sound of the video clips ----
        string? original = null;
        var originalTrack = film.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Original);
        if (originalTrack is not null)
        {
            var labels = new List<string>();
            var clips = film.Tracks.Visual.Zip(plan.Clips.Where(c => c.Intro is null)).Where(p => p.First.Kind == ClipKind.Video && p.First.HasAudio && p.First.Volume > 0).ToList();
            foreach (var (clip, planned) in clips)
            {
                var input = AddInput(clip.Source);
                var duration = planned.Frames / fps;
                var delay = (int)Math.Round(planned.StartFrame / fps * 1000);
                var volume = clip.Volume * originalTrack.Volume;
                var label = $"o{labels.Count}";
                var fade = Math.Min(0.2, duration / 4);
                filters.Add(
                    $"[{input}:a]atrim=start={F(clip.In)}:duration={F(duration)},asetpts=PTS-STARTPTS,{Normalise},volume={F(volume)}," +
                    $"afade=t=in:d={F(fade)},afade=t=out:st={F(duration - fade)}:d={F(fade)},adelay={delay}|{delay}[{label}]");
                labels.Add(label);
            }

            original = MixLabels(filters, labels, "original");
        }

        // ---- voice ----
        string? voice = null;
        var voiceLabels = new List<string>();
        foreach (var vt in film.Tracks.Audio.Where(t => t.Kind == AudioTrackKind.Voice))
        {
            foreach (var vc in vt.Clips)
            {
                var input = AddInput(vc.File);
                var delay = (int)Math.Round(vc.Start * 1000);
                var label = $"v{voiceLabels.Count}";
                filters.Add($"[{input}:a]asetpts=PTS-STARTPTS,{Normalise},volume={F(vc.Volume * vt.Volume)},adelay={delay}|{delay}[{label}]");
                voiceLabels.Add(label);
            }
        }

        voice = MixLabels(filters, voiceLabels, "voice");

        string? bus = null;
        if (original is not null && voice is not null)
        {
            filters.Add($"[{original}][{voice}]amix=inputs=2:normalize=0:duration=longest[bus]");
            bus = "bus";
        }
        else
        {
            bus = original ?? voice;
        }

        // ---- ducking and final mix ----
        string? mix;
        if (music is not null && bus is not null)
        {
            if (film.Ducking.Enabled)
            {
                var d = film.Ducking;
                filters.Add($"[{bus}]asplit=2[buskey][busmix]");
                filters.Add(
                    $"[{music}][buskey]sidechaincompress=threshold={F(d.Threshold)}:ratio={F(d.Ratio)}:attack={F(d.AttackMs)}:release={F(d.ReleaseMs)}:makeup=1[ducked]");
                filters.Add("[ducked][busmix]amix=inputs=2:normalize=0:duration=longest[mix]");
            }
            else
            {
                filters.Add($"[{music}][{bus}]amix=inputs=2:normalize=0:duration=longest[mix]");
            }

            mix = "mix";
        }
        else
        {
            mix = music ?? bus;
        }

        var fadeOut = Math.Clamp(Math.Max(film.FadeOut, 3.0), 0.5, Math.Max(0.5, total / 4));
        var master = $"loudnorm=I={F(TargetLufs)}:TP=-1.5:LRA=11,aresample=48000,afade=t=out:st={F(total - fadeOut)}:d={F(fadeOut)}:curve=qsin,apad=whole_dur={F(total)},atrim=end={F(total)}";
        if (mix is null)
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

        args.AddRange(new[] { "-filter_complex", string.Join(";", filters), "-map", "[out]", "-c:a", "pcm_s16le", "-ar", "48000", "-ac", "2", outputPath });
        return args;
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

    public static async Task MixAsync(Film film, RenderPlan plan, string outputPath, CancellationToken cancellationToken = default, AudioMix kind = AudioMix.Full)
    {
        var args = BuildArgs(film, plan, outputPath, kind);
        await ProcessRunner.RunCheckedAsync("ffmpeg", args, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
