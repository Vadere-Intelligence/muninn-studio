using System.Globalization;
using Muninn.Core.Media;
using Muninn.Core.Processing;

namespace Muninn.Disc;

/// <summary>
/// A moving menu background for OpenBDAuth: a short seamless loop (H.264 elementary stream, Blu-ray compliant) with the menu texts baked in,
/// and optionally the chosen song as an AC-3 loop of the same length. OpenBDAuth plays both on a loop behind the button graphics.
/// The loop comes from a stretch of the film, from a video the user picked, or from a slow zoom of a photo.
/// </summary>
public static class MenuMotionBuilder
{
    /// <summary>Length of the cross-fade that hides the join of a clip loop, in seconds.</summary>
    public const double FadeSeconds = 1.5;

    private static string Num(double value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>Whole frames in the loop for a frame rate, so the loop is exact.</summary>
    public static int LoopFrames(double seconds, double fps)
    {
        return Math.Max(1, (int)Math.Round(seconds * fps));
    }

    /// <summary>
    /// ffmpeg filter graph of the loop. Input 0 is the source (a film stretch, a clip or an image) and input 1 the transparent menu overlay.
    /// A clip is cross-faded with its own continuation so that the last frame flows into the first; a photo is moved with a periodic zoom, which loops by itself.
    /// </summary>
    public static string FilterGraph(MotionSource kind, BdVideoFormat format, int frames, double fps, double? rawStart = null)
    {
        var fr = format.FrameRate;
        var seconds = frames / fps;
        var cover = $"scale=1920:1080:force_original_aspect_ratio=increase:flags=lanczos,crop=1920:1080,setsar=1";
        if (kind == MotionSource.Photo)
        {
            // Zoom 1.04..1.14 and a small drift on a sine of one period per loop: the first and last frames are the same picture.
            return
                $"[0:v]scale=2880:1620:force_original_aspect_ratio=increase:flags=lanczos,crop=2880:1620,setsar=1," +
                $"zoompan=z='1.09+0.05*sin(2*PI*on/{frames})':x='iw/2-iw/zoom/2+70*sin(2*PI*on/{frames})':y='ih/2-ih/zoom/2+30*cos(2*PI*on/{frames})':d={frames}:s=1920x1080:fps={fr},gblur=sigma=3,format=yuva420p[bg];" +
                "[bg][1:v]overlay=0:0:shortest=1,format=yuv420p[out]";
        }

        var fade = Num(FadeSeconds);
        return
            $"[0:v]{(rawStart is { } rs ? $"trim=start={Num(rs)}:duration={Num(seconds + FadeSeconds + 0.5)},setpts=PTS-STARTPTS," : string.Empty)}fps={fr},{cover},gblur=sigma=4,format=yuva420p,split[a][b];" +
            $"[a]trim=0:{Num(seconds)},setpts=PTS-STARTPTS[main];" +
            $"[b]trim={Num(seconds)}:{Num(seconds + FadeSeconds)},setpts=PTS-STARTPTS,fade=t=out:st=0:d={fade}:alpha=1[tail];" +
            "[main][tail]overlay=0:0:format=auto[loop];" +
            "[loop][1:v]overlay=0:0:shortest=1,format=yuv420p[out]";
    }

    public enum MotionSource
    {
        /// <summary>A stretch of video, cross-faded into a loop.</summary>
        Clip,

        /// <summary>One photo with a periodic slow zoom.</summary>
        Photo,
    }

    /// <summary>ffmpeg arguments of the loop encode (same x264 settings as the films: <c>bluray-compat</c>, closed GOP).</summary>
    public static List<string> VideoArgs(MotionSource kind, string source, bool rawH264, double startSeconds, string overlayPng, string output, BdVideoFormat format, int frames)
    {
        var fps = format.FpsValue;
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y" };
        if (kind == MotionSource.Photo)
        {
            args.AddRange(new[] { "-loop", "1", "-framerate", format.FrameRate, "-i", source });
        }
        else
        {
            if (rawH264)
            {
                args.AddRange(new[] { "-f", "h264", "-r", format.FrameRate });
            }

            // The clip is read in a loop so a source shorter than the loop plus its cross-fade still fills it.
            // (a raw elementary stream cannot be looped by the demuxer; the caller then makes sure the film is long enough).
            if (!rawH264)
            {
                args.AddRange(new[] { "-stream_loop", "-1" });
            }

            if (rawH264)
            {
                // Seeking inside a raw elementary stream is not reliable: the filter graph trims instead.
                args.AddRange(new[] { "-i", source });
            }
            else
            {
                args.AddRange(new[] { "-ss", Num(startSeconds), "-t", Num((frames / fps) + FadeSeconds + 0.5), "-i", source });
            }
        }

        args.AddRange(new[] { "-loop", "1", "-framerate", format.FrameRate, "-i", overlayPng });
        args.AddRange(new[]
        {
            "-filter_complex", FilterGraph(kind, format, frames, fps, rawH264 && kind == MotionSource.Clip ? startSeconds : null), "-map", "[out]", "-an", "-frames:v", frames.ToString(CultureInfo.InvariantCulture),
            "-c:v", "libx264", "-preset", "medium", "-profile:v", "high", "-level:v", "4.1", "-b:v", "9M",
            "-x264-params", BluRayEncoding.X264Params(format), "-f", "h264", output,
        });
        return args;
    }

    /// <summary>ffmpeg arguments of the music loop: the end of the stretch fades out over its start, so the song goes round without a gap.</summary>
    public static List<string> AudioArgs(string song, double startSeconds, double seconds, string output)
    {
        var fade = Num(FadeSeconds);
        var filter =
            "[0:a]aresample=48000,aformat=channel_layouts=stereo,asplit[a][b];" +
            $"[a]atrim=0:{Num(seconds)},asetpts=PTS-STARTPTS,afade=t=in:st=0:d={fade}[m];" +
            $"[b]atrim={Num(seconds)}:{Num(seconds + FadeSeconds)},asetpts=PTS-STARTPTS,afade=t=out:st=0:d={fade}[t];" +
            "[m][t]amix=inputs=2:duration=longest:normalize=0,loudnorm=I=-20:TP=-2:LRA=11,alimiter=limit=0.89[out]";
        return new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y", "-ss", Num(startSeconds), "-t", Num(seconds + FadeSeconds + 0.5), "-i", song,
            "-filter_complex", filter, "-map", "[out]", "-t", Num(seconds), "-c:a", "ac3", "-b:a", "192k", "-ar", "48000", "-ac", "2", "-f", "ac3", output,
        };
    }

    /// <summary>Builds the loop (and the music) of a menu page. The overlay is the page painted without its photo backdrop.</summary>
    public static async Task<MenuMotion> BuildAsync(
        MenuPageDef page,
        string overlayPng,
        DiscFilm firstFilm,
        MenuCustomization custom,
        string cacheDir,
        string workDir,
        Action<string> log,
        CancellationToken ct)
    {
        Directory.CreateDirectory(workDir);
        var format = firstFilm.Format;
        var fps = format.FpsValue;
        var frames = LoopFrames(custom.Loop, fps);
        var seconds = frames / fps;
        var video = Path.Combine(workDir, page.Id + "_loop.264");

        MotionSource kind;
        string source;
        var raw = false;
        double start;
        if (!string.IsNullOrEmpty(custom.BackgroundClip) && File.Exists(custom.BackgroundClip))
        {
            kind = MotionSource.Clip;
            source = custom.BackgroundClip;
            start = Math.Max(0, custom.ClipStart ?? 0);
        }
        else if (!string.IsNullOrEmpty(custom.BackgroundImage) && File.Exists(custom.BackgroundImage))
        {
            kind = MotionSource.Photo;
            source = await Thumbnails.GetAsync(custom.BackgroundImage, 2880, cacheDir, 0, ct).ConfigureAwait(false);
            start = 0;
        }
        else if (firstFilm.Duration >= seconds + FadeSeconds + 2)
        {
            kind = MotionSource.Clip;
            source = firstFilm.VideoStream;
            raw = true;
            var room = Math.Max(0, firstFilm.Duration - seconds - FadeSeconds - 1);
            start = Math.Clamp(custom.ClipStart ?? (firstFilm.Duration / 3), 0, room);
        }
        else
        {
            // A film too short for a loop of its own moves its still instead.
            kind = MotionSource.Photo;
            source = firstFilm.BackgroundFrame;
            start = 0;
        }

        log($"[menus] moving background: {kind} loop of {seconds:F1} s ({frames} frames)");
        await ProcessRunner.RunCheckedAsync("ffmpeg", VideoArgs(kind, source, raw, start, overlayPng, video, format, frames), cancellationToken: ct).ConfigureAwait(false);

        string? audio = null;
        if (!string.IsNullOrEmpty(custom.MusicFile) && File.Exists(custom.MusicFile))
        {
            var total = await MediaProbe.ProbeAudioDurationAsync(custom.MusicFile, ct).ConfigureAwait(false);
            var room = Math.Max(0, total - seconds - FadeSeconds - 0.5);
            var from = Math.Clamp(custom.MusicStart ?? Math.Min(20, room), 0, room);
            audio = Path.Combine(workDir, page.Id + "_loop.ac3");
            log($"[menus] menu music: {Path.GetFileName(custom.MusicFile)} from {from:F0} s");
            await ProcessRunner.RunCheckedAsync("ffmpeg", AudioArgs(custom.MusicFile, from, seconds, audio), cancellationToken: ct).ConfigureAwait(false);
        }

        return new MenuMotion(video, audio, seconds);
    }
}
