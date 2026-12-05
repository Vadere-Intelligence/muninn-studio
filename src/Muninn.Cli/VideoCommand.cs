using System.CommandLine;
using System.Globalization;
using Muninn.Analysis.Video;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Cli;

/// <summary>
/// <c>muninn video</c>: the video clip tools without a project (speed, reverse, stabilise, turn, clean up), <c>muninn shake</c> (how shaky is it?)
/// and <c>muninn still</c> (one frame as a photo). Same code the editor and the export use.
/// </summary>
public static class VideoCommand
{
    public static IEnumerable<Command> Build()
    {
        yield return BuildVideo();
        yield return BuildShake();
        yield return BuildStill();
    }

    private static Command BuildVideo()
    {
        var input = new Argument<string>("input") { Description = "Video file." };
        var output = new Option<string>("--out") { Description = "Output MP4 (picture only).", DefaultValueFactory = _ => "out/video.mp4" };
        var start = new Option<double>("--start") { Description = "Where in the source the clip starts, in seconds.", DefaultValueFactory = _ => 0 };
        var seconds = new Option<double>("--seconds") { Description = "Length of the result in seconds (at the chosen speed).", DefaultValueFactory = _ => 5 };
        var speed = new Option<double>("--speed") { Description = "0.25 .. 16 (0.5 = slow motion, 4 = fast).", DefaultValueFactory = _ => 1 };
        var ramp = new Option<string?>("--ramp") { Description = "Speed ramp as at:speed pairs, e.g. 0:1,0.4:0.3,0.6:0.3,1:1 (replaces --speed; --seconds is the length on screen)." };
        var reverse = new Option<bool>("--reverse") { Description = "Play backwards." };
        var stabilize = new Option<string>("--stabilize") { Description = "off | soft | normal | strong.", DefaultValueFactory = _ => "off" };
        var rotate = new Option<int>("--rotate") { Description = "0 | 90 | 180 | 270 degrees clockwise.", DefaultValueFactory = _ => 0 };
        var flip = new Option<string>("--flip") { Description = "none | h | v | hv.", DefaultValueFactory = _ => "none" };
        var denoise = new Option<string>("--denoise") { Description = "off | light | strong.", DefaultValueFactory = _ => "off" };
        var slow = new Option<string>("--slow-quality") { Description = "auto (default: rife below 0.75x when the model is there) | blend (quick) | flow (smooth, slow) | rife (AI, needs the model).", DefaultValueFactory = _ => "auto" };
        var smooth = new Option<bool>("--smooth-fps") { Description = "Make the missing frames with RIFE when the source has fewer frames per second than --fps (24/30 into 60)." };
        var resolution = new Option<string>("--resolution") { Description = "720p | 1080p | WxH.", DefaultValueFactory = _ => "720p" };
        var fps = new Option<string>("--fps") { Description = "Frame rate.", DefaultValueFactory = _ => "25" };
        var cache = new Option<string>("--cache") { Description = "Cache folder (stabiliser analysis, normalised pictures).", DefaultValueFactory = _ => "cache" };

        var cmd = new Command("video", "Apply the video tools (speed, reverse, stabilise, turn, denoise) to a clip and write the picture to an MP4.");
        cmd.Arguments.Add(input);
        foreach (Option o in new Option[] { output, start, seconds, speed, ramp, reverse, stabilize, rotate, flip, denoise, slow, smooth, resolution, fps, cache })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var file = Path.GetFullPath(parse.GetValue(input)!);
            var probed = await MediaProbe.ProbeAsync(file, parse.GetValue(cache)!, ct).ConfigureAwait(false);
            var flipText = parse.GetValue(flip)!;
            var edit = new VideoEdit
            {
                Speed = Math.Clamp(parse.GetValue(speed), VideoEdit.MinSpeed, VideoEdit.MaxSpeed),
                Ramp = parse.GetValue(ramp) is { Length: > 0 } rampText
                    ? rampText.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split(':')).Select(a => new SpeedKey(double.Parse(a[0], CultureInfo.InvariantCulture), double.Parse(a[1], CultureInfo.InvariantCulture))).ToList()
                    : null,
                Reverse = parse.GetValue(reverse),
                Stabilize = Enum.Parse<StabilizeLevel>(parse.GetValue(stabilize)!, true),
                Rotate = parse.GetValue(rotate),
                FlipHorizontal = flipText.Contains('h'),
                FlipVertical = flipText.Contains('v'),
                Denoise = Enum.Parse<DenoiseLevel>(parse.GetValue(denoise)!, true),
                SlowQuality = Enum.Parse<SlowMotionQuality>(parse.GetValue(slow)!, true),
            };
            var clip = new Clip
            {
                Id = "c001",
                Kind = ClipKind.Video,
                Source = file,
                SourceWidth = probed.Width,
                SourceHeight = probed.Height,
                In = parse.GetValue(start),
                Duration = parse.GetValue(seconds),
                Fit = FitMode.ContainBlur,
                Hdr = probed.Hdr,
                Video = edit.IsDefault ? null : edit,
            };
            var settings = new OutputSettings { Fps = Fps.Parse(parse.GetValue(fps)!), SmoothFrames = parse.GetValue(smooth) }.WithResolution(parse.GetValue(resolution)!);
            var frames = (int)Math.Round(clip.Duration * settings.Fps.Value);
            var asset = await VideoNormalizer.NormalizeAsync(clip, settings, frames, parse.GetValue(cache)!, ct).ConfigureAwait(false);
            var target = Path.GetFullPath(parse.GetValue(output)!);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(asset.Path, target, overwrite: true);
            Console.WriteLine($"{target}  {asset.Width}x{asset.Height}, {frames} frames");
            return 0;
        });
        return cmd;
    }

    private static Command BuildShake()
    {
        var input = new Argument<string>("input") { Description = "Video file." };
        var start = new Option<double>("--start") { DefaultValueFactory = _ => 0 };
        var seconds = new Option<double>("--seconds") { Description = "How much to measure (0 = all).", DefaultValueFactory = _ => 12 };
        var cmd = new Command("shake", "How shaky is a video: 0 (steady) to 1 (very shaky). Stabilising is suggested from 0.45.");
        cmd.Arguments.Add(input);
        cmd.Options.Add(start);
        cmd.Options.Add(seconds);
        cmd.SetAction(parse =>
        {
            var score = ShakeMeter.Measure(Path.GetFullPath(parse.GetValue(input)!), parse.GetValue(start), parse.GetValue(seconds));
            Console.WriteLine($"{score.ToString("0.000", CultureInfo.InvariantCulture)}  {(score >= ShakeMeter.SuggestFrom ? "shaky: stabilising would help" : "steady enough")}");
        });
        return cmd;
    }

    private static Command BuildStill()
    {
        var input = new Argument<string>("input") { Description = "Video file." };
        var at = new Option<double>("--at") { Description = "Second of the video.", DefaultValueFactory = _ => 0 };
        var output = new Option<string>("--out") { Description = "Photo to write (.jpg or .png).", DefaultValueFactory = _ => "out/still.jpg" };
        var cmd = new Command("still", "Save one frame of a video as a photo.");
        cmd.Arguments.Add(input);
        cmd.Options.Add(at);
        cmd.Options.Add(output);
        cmd.SetAction(async (parse, ct) =>
        {
            var file = Path.GetFullPath(parse.GetValue(input)!);
            var probed = await MediaProbe.ProbeAsync(file, "cache", ct).ConfigureAwait(false);
            var clip = new Clip { Id = "c001", Kind = ClipKind.Video, Source = file, SourceWidth = probed.Width, SourceHeight = probed.Height, Duration = 1, Hdr = probed.Hdr };
            var target = Path.GetFullPath(parse.GetValue(output)!);
            await VideoStills.ExtractSourceAsync(clip, parse.GetValue(at), target, ct).ConfigureAwait(false);
            Console.WriteLine(target);
            return 0;
        });
        return cmd;
    }
}
