using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Media;

/// <summary>What has to exist before a video clip can be normalised: whether the file is interlaced and the stabiliser's motion analysis.</summary>
/// <param name="Interlaced">The source is flagged interlaced and the clip asks for it to be cleaned.</param>
/// <param name="StabilizeFile">Motion analysis (vid.stab <c>.trf</c>) of the clip's part of the source, when it is stabilised.</param>
/// <param name="Erased">The copy of the source without the removed objects, when the clip has removals that were run.</param>
/// <param name="StageFile">Picture of the clip up to the scale step, already retimed by RIFE (see <see cref="MotionInterpolation"/>); the rest of the chain starts from it.</param>
/// <param name="EraseMissing">Preview only: the clip has removals switched on but no usable result, so the picture is marked instead of pretending the object is gone.</param>
/// <param name="StabilizeUnavailable">The clip asks to be stabilised but the ffmpeg in use has no vid.stab: the picture is used as filmed (and the export says so).</param>
/// <param name="SourceMatrix">The colour matrix of the file the picture is read from, as swscale names it (see <see cref="VideoFx.SourceMatrixAsync"/>); null when unknown.</param>
public sealed record VideoPrep(bool Interlaced, string? StabilizeFile, ErasedSource? Erased = null, string? StageFile = null, bool EraseMissing = false, string? SourceMatrix = null, bool StabilizeUnavailable = false)
{
    public static VideoPrep None { get; } = new(false, null);
}

/// <summary>
/// Everything about the hand edits of a video clip that is not drawing: the speed and duration maths, the ffmpeg filter graph, the audio chain and the
/// cached stabiliser analysis. The picture of an edited clip is made by <see cref="VideoNormalizer"/> and the preview with these filters, so the
/// editor plays exactly what the export renders.
/// </summary>
public static class VideoFx
{
    private const string StabilizeVersion = "vs1";
    private static readonly ConcurrentDictionary<string, bool> InterlacedCache = new(StringComparer.Ordinal);

    private static string F(double v)
    {
        return v.ToString("0.######", CultureInfo.InvariantCulture);
    }

    /// <summary>The edits of a clip, with the legacy flat fields of older project files read through (see <see cref="Clip.Speed"/>).</summary>
    public static VideoEdit EditOf(Clip clip)
    {
        var edit = clip.Video ?? new VideoEdit();
        if (clip.Speed is { } legacySpeed && Math.Abs(edit.Speed - 1) < 1e-9 && Math.Abs(legacySpeed - 1) > 1e-3 && legacySpeed > 0)
        {
            edit = edit with { Speed = Math.Clamp(legacySpeed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed) };
        }

        if (clip.Stabilize == true && edit.Stabilize == StabilizeLevel.Off)
        {
            edit = edit with { Stabilize = StabilizeLevel.Normal };
        }

        if (clip.Freeze == true && !edit.Freeze)
        {
            edit = edit with { Freeze = true };
        }

        return edit;
    }

    /// <summary>Moves the legacy flat fields into <see cref="Clip.Video"/> (so a project has one set of fields).</summary>
    public static Clip Migrated(Clip clip)
    {
        if (clip.Speed is null && clip.Stabilize is null && clip.Freeze is null)
        {
            return clip;
        }

        var edit = EditOf(clip);
        return clip with { Speed = null, Stabilize = null, Freeze = null, Video = edit.IsDefault ? null : edit };
    }

    public static bool IsFrozen(Clip clip)
    {
        return clip.Kind == ClipKind.Video && EditOf(clip).Freeze;
    }

    /// <summary>Seconds of source that go by per second of film: 0 when the picture is frozen.</summary>
    public static double SourceRate(Clip clip)
    {
        return IsFrozen(clip) ? 0 : SpeedOf(clip);
    }

    /// <summary>The speed of a scene: the constant one, or the mean of its ramp (what decides how much of the source it consumes).</summary>
    public static double SpeedOf(Clip clip)
    {
        var edit = EditOf(clip);
        return RampOf(edit) is { } ramp ? Math.Clamp(MeanSpeed(ramp), VideoEdit.MinSpeed, VideoEdit.MaxSpeed) : Math.Clamp(edit.Speed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed);
    }

    /// <summary>Pieces the ramp is cut into for ffmpeg: each runs at the mean of the curve over it (a smooth curve to the eye, one setpts expression for the filter).</summary>
    public const int RampSteps = 12;

    /// <summary>Longest ramp the model accepts (the app offers four keys).</summary>
    public const int MaxRampKeys = 8;

    /// <summary>The ramp of an edit, cleaned: at least two keys, times in 0..1 and increasing, the first at 0 and the last at 1, speeds between the limits. Null when there is no usable ramp (or the picture is frozen).</summary>
    public static IReadOnlyList<SpeedKey>? RampOf(VideoEdit edit)
    {
        if (edit.Freeze || edit.Ramp is not { Count: >= 2 } raw)
        {
            return null;
        }

        var keys = new List<SpeedKey>();
        foreach (var k in raw.Take(MaxRampKeys).Select(k => new SpeedKey(Math.Clamp(k.At, 0, 1), Math.Clamp(k.Speed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed))).OrderBy(k => k.At))
        {
            if (keys.Count > 0 && k.At - keys[^1].At < 1e-3)
            {
                keys[^1] = k with { At = keys[^1].At };
                continue;
            }

            keys.Add(k);
        }

        if (keys.Count < 2)
        {
            return null;
        }

        keys[0] = keys[0] with { At = 0 };
        keys[^1] = keys[^1] with { At = 1 };
        return keys;
    }

    /// <summary>Speed of a ramp at <paramref name="u"/> (0..1 along the scene), linear between keys.</summary>
    public static double RampSpeedAt(IReadOnlyList<SpeedKey> keys, double u)
    {
        u = Math.Clamp(u, 0, 1);
        for (var i = 1; i < keys.Count; i++)
        {
            if (u <= keys[i].At)
            {
                var span = keys[i].At - keys[i - 1].At;
                var k = span <= 1e-9 ? 1 : (u - keys[i - 1].At) / span;
                return keys[i - 1].Speed + ((keys[i].Speed - keys[i - 1].Speed) * k);
            }
        }

        return keys[^1].Speed;
    }

    /// <summary>The area under the speed curve from the start to <paramref name="u"/>: the fraction of the scene's duration, in source seconds per timeline second, that the picture has advanced by then.</summary>
    public static double RampIntegral(IReadOnlyList<SpeedKey> keys, double u)
    {
        u = Math.Clamp(u, 0, 1);
        double area = 0;
        for (var i = 1; i < keys.Count && keys[i - 1].At < u; i++)
        {
            var end = Math.Min(u, keys[i].At);
            area += (keys[i - 1].Speed + RampSpeedAt(keys, end)) / 2 * (end - keys[i - 1].At);
        }

        return area;
    }

    public static double MeanSpeed(IReadOnlyList<SpeedKey> keys)
    {
        return RampIntegral(keys, 1);
    }

    /// <summary>The <c>setpts</c> expression that moves every source frame to the moment it has on the timeline (the inverse of the ramp: a frame at source second <c>T</c> shows at <c>tau(T)</c>). Piecewise linear, <see cref="RampSteps"/> pieces.</summary>
    public static string RampSetpts(IReadOnlyList<SpeedKey> keys, double duration)
    {
        var step = duration / RampSteps;
        var speeds = new double[RampSteps];
        var starts = new double[RampSteps + 1];
        for (var i = 0; i < RampSteps; i++)
        {
            double u0 = (double)i / RampSteps;
            double u1 = (double)(i + 1) / RampSteps;
            speeds[i] = Math.Max(1e-3, (RampIntegral(keys, u1) - RampIntegral(keys, u0)) / (u1 - u0));
            starts[i + 1] = starts[i] + (step * speeds[i]);
        }

        const string T = "((PTS-STARTPTS)*TB)";
        var expr = $"{F(step * (RampSteps - 1))}+({T}-{F(starts[RampSteps - 1])})/{F(speeds[RampSteps - 1])}";
        for (var i = RampSteps - 2; i >= 0; i--)
        {
            expr = $"if(lt({T},{F(starts[i + 1])}),{F(step * i)}+({T}-{F(starts[i])})/{F(speeds[i])},{expr})";
        }

        return $"setpts='({expr})/TB'";
    }

    /// <summary>True when the clip does anything other than play the source as filmed.</summary>
    public static bool IsEdited(Clip clip)
    {
        return clip.Kind == ClipKind.Video && !EditOf(clip).IsDefault;
    }

    /// <summary>Largest side of the asset of a scene that the renderer crops itself (smart reframe).</summary>
    public const int MaxUncroppedSide = 4096;

    /// <summary>Size of the asset of a scene whose crop follows the subject: the whole picture, big enough to fill the frame (cover) when cropped, even numbers.</summary>
    public static (int Width, int Height) UncroppedSize(Clip clip, OutputSettings output)
    {
        var (dw, dh) = DisplaySize(clip);
        var scale = Math.Max((double)output.Width / Math.Max(1, dw), (double)output.Height / Math.Max(1, dh));
        var w = dw * scale;
        var h = dh * scale;
        var cap = Math.Max(w, h) > MaxUncroppedSide ? MaxUncroppedSide / Math.Max(w, h) : 1.0;
        return (Math.Max(2, (int)Math.Round(w * cap / 2) * 2), Math.Max(2, (int)Math.Round(h * cap / 2) * 2));
    }

    /// <summary>Size of the picture after the clip's own rotation (a quarter turn swaps width and height).</summary>
    public static (int Width, int Height) DisplaySize(Clip clip)
    {
        var turned = EditOf(clip).Rotate is 90 or 270;
        return turned ? (clip.SourceHeight, clip.SourceWidth) : (clip.SourceWidth, clip.SourceHeight);
    }

    /// <summary>Second of the source file that is on screen <paramref name="offset"/> seconds after the scene begins (the picture of a scene starts at the scene's start, transitions included).</summary>
    public static double SourceTimeAt(Clip clip, double offset)
    {
        var local = Math.Clamp(offset, 0, clip.Duration);
        var edit = EditOf(clip);
        if (edit.Freeze)
        {
            return clip.In;
        }

        if (RampOf(edit) is { } ramp)
        {
            var u = edit.Reverse ? 1 - (local / Math.Max(1e-6, clip.Duration)) : local / Math.Max(1e-6, clip.Duration);
            return clip.In + (clip.Duration * RampIntegral(ramp, u));
        }

        return edit.Reverse ? clip.In + ((clip.Duration - local) * SpeedOf(clip)) : clip.In + (local * SpeedOf(clip));
    }

    /// <summary>
    /// Seconds after the scene begins when second <paramref name="sourceTime"/> of the file is on screen (the inverse of <see cref="SourceTimeAt"/>). Null when
    /// the scene does not show that moment, or shows a frozen picture.
    /// </summary>
    public static double? OffsetOf(Clip clip, double sourceTime)
    {
        const double Slack = 0.001;
        var edit = EditOf(clip);
        if (edit.Freeze || clip.Duration <= 0)
        {
            return null;
        }

        double offset;
        if (RampOf(edit) is { } ramp)
        {
            var area = (sourceTime - clip.In) / clip.Duration;
            var whole = RampIntegral(ramp, 1);
            if (area < -Slack || area > whole + Slack)
            {
                return null;
            }

            double low = 0;
            double high = 1;
            for (var i = 0; i < 40; i++)
            {
                var middle = (low + high) / 2;
                if (RampIntegral(ramp, middle) < area)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            offset = high * clip.Duration;
        }
        else
        {
            offset = (sourceTime - clip.In) / SpeedOf(clip);
        }

        offset = edit.Reverse ? clip.Duration - offset : offset;
        return offset < -Slack || offset > clip.Duration + Slack ? null : Math.Clamp(offset, 0, clip.Duration);
    }

    /// <summary>Seconds of the source a clip uses when it shows <paramref name="visibleSeconds"/> on the timeline.</summary>
    public static double SourceSeconds(Clip clip, double visibleSeconds)
    {
        return visibleSeconds * SpeedOf(clip);
    }

    /// <summary>Timeline seconds a part of the source of <paramref name="sourceSeconds"/> takes at the given speed.</summary>
    public static double VisibleSeconds(double sourceSeconds, double speed)
    {
        return sourceSeconds / Math.Clamp(speed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed);
    }

    /// <summary>Longest visible length a clip can have before it runs out of source (after its in point, at <paramref name="speed"/>).</summary>
    public static double MaxVisibleSeconds(double sourceDuration, double inPoint, double speed)
    {
        return VisibleSeconds(Math.Max(0, sourceDuration - inPoint), speed);
    }

    /// <summary>New visible length when the speed changes: the same part of the source stays on screen (so 4 s at 1x become 8 s at 0.5x), limited by what the source has.</summary>
    public static double VisibleAfterSpeedChange(double visible, double oldSpeed, double newSpeed, double sourceDuration, double inPoint)
    {
        var wanted = visible * Math.Clamp(oldSpeed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed) / Math.Clamp(newSpeed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed);
        return Math.Max(0.5, sourceDuration > 0 ? Math.Min(wanted, MaxVisibleSeconds(sourceDuration, inPoint, newSpeed)) : wanted);
    }

    /// <summary>Seconds of source the picture of a clip needs for <paramref name="frames"/> output frames. Forward clips read a little extra (the filters look ahead); reversed ones read exactly their window.</summary>
    public static double WindowSeconds(Clip clip, int frames, Fps fps)
    {
        if (EditOf(clip).Freeze)
        {
            return 1.0;
        }

        var exact = frames / fps.Value * SpeedOf(clip);
        return EditOf(clip).Reverse ? exact : exact + 1.0;
    }

    /// <summary>Audio filters of this clip's original sound: reverse and tempo (<see cref="Pipeline.AudioMixer.Tempo"/> chains <c>atempo</c> steps). Empty = unchanged; <c>null</c> = the sound is dropped (frozen picture, or faster than 4x).</summary>
    public static string? AudioFilter(Clip clip)
    {
        var edit = EditOf(clip);
        var speed = SpeedOf(clip);
        if (edit.Freeze || speed > 4 || RampOf(edit) is not null)
        {
            return null;
        }

        var parts = new List<string>();
        if (edit.Reverse)
        {
            parts.Add("areverse");
        }

        if (Pipeline.AudioMixer.Tempo(speed) is { Length: > 0 } tempo)
        {
            parts.Add(tempo);
        }

        return string.Join(',', parts);
    }

    /// <summary>The picture filters that come before the stabiliser: HDR to SDR and deinterlacing. The analysis and the transform both start with them, so their frames agree.</summary>
    public static List<string> PrefixFilters(Clip clip, bool interlaced)
    {
        var filters = new List<string>();
        if (clip.Hdr)
        {
            filters.Add("zscale=t=linear:npl=100");
            filters.Add("format=gbrpf32le");
            filters.Add("zscale=p=bt709");
            filters.Add("tonemap=tonemap=hable:desat=0");
            filters.Add("zscale=t=bt709:m=bt709:r=tv");
        }

        if (interlaced && EditOf(clip).Deinterlace)
        {
            filters.Add("yadif=mode=0:deint=interlaced");
        }

        return filters;
    }

    /// <summary>The <c>hqdn3d</c> picture-noise filter of a level; null for off.</summary>
    public static string? DenoiseFilter(DenoiseLevel level)
    {
        return level switch
        {
            DenoiseLevel.Light => "hqdn3d=2:1.5:3:2.5",
            DenoiseLevel.Strong => "hqdn3d=5:4:8:6",
            _ => null,
        };
    }

    public static int SmoothingFrames(StabilizeLevel level)
    {
        return level switch
        {
            StabilizeLevel.Soft => 8,
            StabilizeLevel.Strong => 30,
            _ => 15,
        };
    }

    /// <summary>
    /// A file path as an ffmpeg filter option value, safe on every OS. ffmpeg parses it twice: the filter's option parser (where <c>\ ' :</c> are
    /// special) and then the filtergraph parser (where <c>\ ' [ ] , ;</c> are), so it is escaped for the first and the result again for the second.
    /// Backslashes become forward slashes on Windows, which ffmpeg accepts. Works with <c>C:\Users\O'Brien</c> and with <c>:</c> on Linux and macOS.
    /// </summary>
    public static string EscapeFilterPath(string path)
    {
        var p = OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;
        return EscapeLevel(EscapeLevel(p, "\\':"), "\\'[],;");
    }

    private static string EscapeLevel(string text, string special)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (special.Contains(c))
            {
                sb.Append('\\');
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>The whole ffmpeg <c>-vf</c> chain of an edited video clip (HDR to SDR, stabilise, clean up, turn, change speed, constant frame rate, scale, pad).</summary>
    public static string BuildFilter(Clip clip, OutputSettings output, VideoPrep? prep = null, bool stageOnly = false)
    {
        var chain = BuildChain(clip, output, prep, stageOnly);
        return prep is { EraseMissing: true } && !stageOnly ? chain + "," + EraseMissingMarker : chain;
    }

    /// <summary>A red frame around a preview of a clip whose removal result is missing: the object is still there, and the picture says so.</summary>
    public const string EraseMissingMarker = "drawbox=x=0:y=0:w=iw:h=ih:color=0xE5484D@0.9:t=10";

    private static string BuildChain(Clip clip, OutputSettings output, VideoPrep? prep, bool stageOnly)
    {
        prep ??= VideoPrep.None;
        var edit = EditOf(clip);
        if (prep.StageFile is not null && !stageOnly)
        {
            // The stage file already holds the retimed, scaled picture: only the tail of the chain is left.
            var tail = new List<string>();
            if (edit.Reverse && !edit.Freeze)
            {
                tail.Add("reverse");
            }

            tail.AddRange(new[] { "setsar=1", "format=yuv420p", "tpad=stop=-1:stop_mode=clone" });
            return string.Join(',', tail);
        }

        var filters = PrefixFilters(clip, prep.Interlaced);
        if (edit.Stabilize != StabilizeLevel.Off && !edit.Freeze && prep.StabilizeFile is { } trf)
        {
            filters.Add("format=yuv420p");
            filters.Add($"vidstabtransform=input={EscapeFilterPath(trf)}:smoothing={SmoothingFrames(edit.Stabilize)}:optzoom=1:zoom=0:interpol=bicubic");
            filters.Add("unsharp=5:5:0.6:3:3:0.3");
        }

        if (DenoiseFilter(edit.Denoise) is { } denoise)
        {
            filters.Add(denoise);
        }

        switch (((edit.Rotate % 360) + 360) % 360)
        {
            case 90:
                filters.Add("transpose=1");
                break;
            case 180:
                filters.Add("hflip");
                filters.Add("vflip");
                break;
            case 270:
                filters.Add("transpose=2");
                break;
        }

        if (edit.FlipHorizontal)
        {
            filters.Add("hflip");
        }

        if (edit.FlipVertical)
        {
            filters.Add("vflip");
        }

        var speed = edit.Freeze ? 1 : SpeedOf(clip);
        var rate = $"{output.Fps.Num}/{output.Fps.Den}";
        var color = ColorOptions(clip, prep);
        void Scale()
        {
            if (Faces.FaceMaskBaker.UncroppedAsset(clip))
            {
                var (uw, uh) = UncroppedSize(clip, output);
                filters.Add($"scale={uw}:{uh}:{color}:flags=lanczos");
            }
            else if (clip.Fit == FitMode.Cover)
            {
                filters.Add($"scale={output.Width}:{output.Height}:force_original_aspect_ratio=increase:{color}:flags=lanczos");
                filters.Add($"crop={output.Width}:{output.Height}");
            }
            else
            {
                filters.Add($"scale={output.Width}:{output.Height}:force_original_aspect_ratio=decrease:force_divisible_by=2:{color}:flags=lanczos");
            }
        }

        string Interpolate()
        {
            // Preview sizes use the lighter motion search (about 2.5 times faster), the export the full one.
            var flow = output.Width <= 1280 ? "mi_mode=mci:mc_mode=obmc:me_mode=bilat:me=epzs:vsbmc=0" : "mi_mode=mci:mc_mode=aobmc:me_mode=bidir:vsbmc=1";
            // Rife / Auto reach this point only when the stage file could not be made: blend instead.
            return edit.SlowQuality == SlowMotionQuality.Flow ? $"minterpolate=fps={rate}:{flow}" : $"minterpolate=fps={rate}:mi_mode=blend";
        }

        var ramp = RampOf(edit);
        if (edit.Freeze)
        {
            // One frame, then the last frame is held by tpad below.
            filters.Add("trim=end_frame=1");
            filters.Add("setpts=PTS-STARTPTS");
            filters.Add($"fps={rate}");
            Scale();
        }
        else if (ramp is not null)
        {
            // Speed ramp: every source frame moves to the moment the curve gives it; where the video slows down the frames in between are made.
            if (ramp.Min(k => k.Speed) < 0.95)
            {
                Scale();
                if (stageOnly)
                {
                    return string.Join(',', filters);
                }

                filters.Add(RampSetpts(ramp, clip.Duration));
                filters.Add(Interpolate());
            }
            else
            {
                filters.Add(RampSetpts(ramp, clip.Duration));
                filters.Add($"fps={rate}");
                Scale();
            }
        }
        else if (speed < 0.95)
        {
            // Slow motion: scale first (cheaper), stretch time, then make the frames in between.
            Scale();
            if (stageOnly)
            {
                return string.Join(',', filters);
            }

            filters.Add($"setpts=PTS/{F(speed)}");
            filters.Add(Interpolate());
        }
        else if (speed > 1.05)
        {
            // Fast motion: drop frames first, so only the ones that stay are scaled.
            filters.Add($"setpts=PTS/{F(speed)}");
            filters.Add($"fps={rate}");
            Scale();
        }
        else
        {
            if (stageOnly)
            {
                Scale();
                return string.Join(',', filters);
            }

            filters.Add($"fps={rate}");
            Scale();
        }

        if (edit.Reverse && !edit.Freeze)
        {
            filters.Add("reverse");
        }

        filters.Add("setsar=1");
        filters.Add("format=yuv420p");
        filters.Add("tpad=stop=-1:stop_mode=clone");
        return string.Join(',', filters);
    }

    /// <summary>ffmpeg input options for the part of the source a clip uses (plus how long to read when the clip is edited).</summary>
    public static List<string> InputArgs(Clip clip, int frames, Fps fps, VideoPrep? prep = null)
    {
        if (prep?.StageFile is { } stage)
        {
            // The stage file is already cut to the clip's window.
            return new List<string> { "-i", stage };
        }

        var erased = prep?.Erased;
        var args = new List<string> { "-ss", (erased is null ? clip.In : erased.Offset).ToString("F3", CultureInfo.InvariantCulture) };
        if (IsEdited(clip))
        {
            args.Add("-t");
            args.Add(WindowSeconds(clip, frames, fps).ToString("F3", CultureInfo.InvariantCulture));
        }

        args.Add("-i");
        args.Add(erased?.File ?? clip.Source);
        return args;
    }

    /// <summary>
    /// The colour options of the scale step that turns the picture into the BT.709 the film is made of. The input matrix is given explicitly:
    /// swscale reads an untagged stream as BT.601 whatever its size, while players (and the cameras that wrote it) treat untagged HD as BT.709.
    /// An HDR clip is already BT.709 after its tone mapping.
    /// </summary>
    public static string ColorOptions(Clip clip, VideoPrep? prep)
    {
        var input = clip.Hdr ? "bt709" : prep?.SourceMatrix;
        return input is null ? "out_color_matrix=bt709:out_range=tv" : $"in_color_matrix={input}:out_color_matrix=bt709:out_range=tv";
    }

    /// <summary>
    /// The swscale name of a stream's colour matrix from ffprobe's <c>color_space</c>; an untagged stream is BT.709 when it is HD
    /// (wider than 1279 or taller than 576 pixels) and BT.601 below, the rule players use.
    /// </summary>
    public static string MatrixFor(string? colorSpace, int width, int height)
    {
        return colorSpace?.Trim().ToLowerInvariant() switch
        {
            "bt709" => "bt709",
            "smpte170m" or "bt470bg" => "bt601",
            "bt2020nc" or "bt2020c" => "bt2020",
            "fcc" => "fcc",
            "smpte240m" => "smpte240m",
            _ => width >= 1280 || height > 576 ? "bt709" : "bt601",
        };
    }

    private static readonly ConcurrentDictionary<string, string?> MatrixCache = new(StringComparer.Ordinal);

    /// <summary>The colour matrix of the first video stream of a file (see <see cref="MatrixFor"/>), null when ffprobe cannot read it. Cached per file.</summary>
    public static async Task<string?> SourceMatrixAsync(string source, CancellationToken ct)
    {
        var info = new FileInfo(source);
        if (!info.Exists)
        {
            return null;
        }

        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (MatrixCache.TryGetValue(key, out var known))
        {
            return known;
        }

        var result = await ProcessRunner.RunAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height,color_space", "-of", "default=nw=1", source }, cancellationToken: ct).ConfigureAwait(false);
        string? matrix = null;
        if (result.ExitCode == 0)
        {
            int width = 0;
            int height = 0;
            string? space = null;
            foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = line.IndexOf('=');
                if (eq < 0)
                {
                    continue;
                }

                var (name, value) = (line[..eq], line[(eq + 1)..]);
                if (name == "width")
                {
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out width);
                }
                else if (name == "height")
                {
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
                }
                else if (name == "color_space")
                {
                    space = value;
                }
            }

            matrix = width > 0 && height > 0 ? MatrixFor(space, width, height) : null;
        }

        MatrixCache[key] = matrix;
        return matrix;
    }

    /// <summary>The clips of a list that ask to be stabilised, which the ffmpeg in use cannot do (empty when it can).</summary>
    public static List<Clip> UnstabilisedClips(IEnumerable<Clip> clips)
    {
        if (FfmpegCapabilities.CanStabilize)
        {
            return new List<Clip>();
        }

        return clips.Where(c => c.Kind == ClipKind.Video && EditOf(c) is { Stabilize: not StabilizeLevel.Off, Freeze: false }).ToList();
    }

    /// <summary>True when ffprobe says the first video stream is interlaced (top or bottom field first). Cached per file.</summary>
    public static async Task<bool> IsInterlacedAsync(string source, CancellationToken ct)
    {
        var info = new FileInfo(source);
        var key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (InterlacedCache.TryGetValue(key, out var known))
        {
            return known;
        }

        var result = await ProcessRunner.RunAsync("ffprobe", new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=field_order", "-of", "csv=p=0", source }, cancellationToken: ct).ConfigureAwait(false);
        var order = result.StdOut.Trim();
        var interlaced = result.ExitCode == 0 && order is "tt" or "bb" or "tb" or "bt";
        InterlacedCache[key] = interlaced;
        return interlaced;
    }

    /// <summary>Seconds of the source the stabiliser analyses for a clip: its current need plus a margin, rounded up to 5 s so small trims reuse the analysis.</summary>
    public static double AnalysisSeconds(Clip clip)
    {
        var need = (clip.Duration * SpeedOf(clip)) + 2.5;
        return Math.Ceiling(need / 5) * 5;
    }

    /// <summary>Cache path of the stabiliser analysis of a clip (depends on the file, where the clip starts, the length analysed and the filters before it; not on the strength).</summary>
    public static string StabilizeFilePath(Clip clip, bool interlaced, string cacheDir)
    {
        var info = new FileInfo(clip.Source);
        var text = $"{StabilizeVersion}|{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{clip.In.ToString("F3", CultureInfo.InvariantCulture)}|{F(AnalysisSeconds(clip))}|{string.Join(',', PrefixFilters(clip, interlaced))}";
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
        return Path.Combine(cacheDir, "stabilize", key + ".trf");
    }

    /// <summary>Makes what the clip needs before its picture is built: interlace check and, for a stabilised clip, the (cached) motion analysis.</summary>
    /// <param name="markMissingErase">Preview: a missing or out-of-date removal result is marked on the picture. Export (the default): it stops with <see cref="VideoEraseResultException"/>, never exports the object the user removed.</param>
    public static async Task<VideoPrep> PrepareAsync(Clip clip, string cacheDir, CancellationToken ct, bool markMissingErase = false)
    {
        if (clip.Kind != ClipKind.Video)
        {
            return VideoPrep.None;
        }

        var edit = EditOf(clip);

        // Interlaced footage (old camcorders, TV recordings) is cleaned on its own, whether or not the clip has other edits.
        var interlaced = edit.Deinterlace && await IsInterlacedAsync(clip.Source, ct).ConfigureAwait(false);
        string? trf = null;
        var stabilizeUnavailable = false;
        if (edit.Stabilize != StabilizeLevel.Off && !edit.Freeze && !FfmpegCapabilities.CanStabilize)
        {
            // An ffmpeg build without libvidstab (the macOS one): known once, not found out again by a failing pass on every preview and export.
            stabilizeUnavailable = true;
        }
        else if (edit.Stabilize != StabilizeLevel.Off && !edit.Freeze)
        {
            trf = StabilizeFilePath(clip, interlaced, cacheDir);
            if (!File.Exists(trf))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(trf)!);
                // Unique per writer: two clips of the same source (a duplicated scene) prepared at once must not share a temporary file (BE-03).
                var partial = CacheFile.TempPath(trf);
                try
                {
                    var chain = PrefixFilters(clip, interlaced);
                    chain.Add("format=yuv420p");
                    chain.Add($"vidstabdetect=shakiness=6:accuracy=12:result={EscapeFilterPath(partial)}");
                    await ProcessRunner.RunCheckedAsync(
                        "ffmpeg",
                        new[]
                        {
                            "-v", "error", "-y", "-ss", clip.In.ToString("F3", CultureInfo.InvariantCulture), "-t", F(AnalysisSeconds(clip)), "-i", clip.Source,
                            "-an", "-sn", "-vf", string.Join(',', chain), "-f", "null", "-",
                        },
                        cancellationToken: ct).ConfigureAwait(false);
                    CacheFile.Commit(partial, trf);
                }
                catch (ToolFailedException ex) when (ex.Message.Contains("Filter not found", StringComparison.OrdinalIgnoreCase))
                {
                    // The listing said vid.stab is there but the run says otherwise: remember it, export without stabilisation and say so.
                    FfmpegCapabilities.MarkMissing("vidstabdetect");
                    trf = null;
                    stabilizeUnavailable = true;
                }
                finally
                {
                    if (File.Exists(partial))
                    {
                        File.Delete(partial);
                    }
                }
            }
        }

        var (erased, eraseState) = VideoEraseResult.Resolve(clip, cacheDir);
        var eraseLost = eraseState is VideoEraseState.Missing or VideoEraseState.OutOfDate;
        if (eraseLost && !markMissingErase)
        {
            var name = Path.GetFileName(clip.Source);
            throw new VideoEraseResultException(Loc.T(eraseState == VideoEraseState.Missing ? "core.videoErase.missing" : "core.videoErase.outOfDate", ("file", name)), eraseState);
        }

        var matrix = await SourceMatrixAsync(erased?.File ?? clip.Source, ct).ConfigureAwait(false);
        return new VideoPrep(interlaced, trf, erased, EraseMissing: eraseLost, SourceMatrix: matrix, StabilizeUnavailable: stabilizeUnavailable);
    }
}
