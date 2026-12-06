using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Erase.Video;
using Muninn.Analysis.Imaging;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Cli;

/// <summary><c>muninn video-erase</c>: take an object out of a video clip (SAM 2 follows it, the optional ProPainter pack fills it), for trying the engine without the app.</summary>
public static class VideoEraseCommand
{
    public static Command Build()
    {
        var video = new Argument<string>("video") { Description = "The video." };
        var output = new Option<string>("--out") { Description = "Where to copy the result.", Required = true };
        var start = new Option<double>("--start") { Description = "Start of the part to clean (seconds).", DefaultValueFactory = _ => 0 };
        var end = new Option<double>("--end") { Description = "End of the part to clean (seconds).", Required = true };
        var keys = new Option<string[]>("--key") { Description = "Marked frame: t:x,y for a click or t:x,y,w,h for a box (t in seconds, the rest 0..1). Repeat for corrections on other frames; several clicks on one frame: repeat with the same t.", AllowMultipleArgumentsPerToken = false };
        var grow = new Option<double>("--grow") { Description = "Pixels the mask is grown at the working size.", DefaultValueFactory = _ => VideoEraseSettings.DefaultGrow };
        var cache = new Option<string>("--cache") { Description = "Cache folder.", DefaultValueFactory = _ => System.IO.Path.Combine(AppContext.BaseDirectory, "cache-video-erase") };
        var overlays = new Option<string?>("--overlays") { Description = "Write JPEGs with the followed mask tinted (every 5th frame) here, to check the tracking." };
        var maskOnly = new Option<bool>("--mask-only") { Description = "Only follow the object (no fill)." };
        var cmd = new Command("video-erase", "Remove an object from a video: SAM 2 follows it, ProPainter (optional pack, non-commercial) fills the hole.");
        cmd.Arguments.Add(video);
        foreach (Option o in new Option[] { output, start, end, keys, grow, cache, overlays, maskOnly })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var source = System.IO.Path.GetFullPath(parse.GetValue(video)!);
            var cacheDir = System.IO.Path.GetFullPath(parse.GetValue(cache)!);
            var sam = new Sam2Segmenter();
            var grouped = new Dictionary<double, (List<ErasePoint> Points, Rect? Box)>();
            foreach (var k in parse.GetValue(keys) ?? Array.Empty<string>())
            {
                var colon = k.IndexOf(':');
                var t = double.Parse(k[..colon], CultureInfo.InvariantCulture);
                var v = k[(colon + 1)..].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                var entry = grouped.TryGetValue(t, out var known) ? known : (new List<ErasePoint>(), null);
                if (v.Length >= 4)
                {
                    entry.Box = new Rect(v[0], v[1], v[2], v[3]);
                }
                else
                {
                    entry.Points.Add(new ErasePoint(v[0], v[1]));
                }

                grouped[t] = entry;
            }

            var marks = new List<VideoEraseKey>();
            foreach (var (t, entry) in grouped.OrderBy(g => g.Key))
            {
                var frame = await VideoEraser.ExtractFrameAsync(source, t, cacheDir, ct).ConfigureAwait(false);
                var (mask, w, h) = sam.Select(frame.Path, entry.Points, entry.Box, null);
                marks.Add(new VideoEraseKey(t, w, h, MaskOps.Encode(mask)));
                Console.WriteLine($"key t={t}: {MaskOps.Count(mask) * 100.0 / mask.Length:0.0}% of the frame");
            }

            var op = new VideoEraseOp { Id = "cli", Start = parse.GetValue(start), End = parse.GetValue(end), Keys = marks, Grow = parse.GetValue(grow) };
            var eraser = new VideoEraser(VideoErasePack.Runner(), (path, points, box) => sam.Select(path, points, box, null), sam.Release, scene: VideoErasePack.Scene(), alternate: VideoErasePack.AlternateRunner());
            var watch = Stopwatch.StartNew();
            var last = "";
            void Report(VideoEraseProgress p)
            {
                var line = $"{p.Stage} {p.Fraction * 100:0}%{(p.EtaSeconds is { } eta ? $" (~{eta:0}s left)" : string.Empty)}";
                if (line != last)
                {
                    last = line;
                    Console.Error.WriteLine(line);
                }
            }

            var masks = await eraser.TrackAsync(source, new[] { op }, cacheDir, Report, ct).ConfigureAwait(false);
            var cov = masks.Coverage();
            Console.WriteLine($"tracking: {watch.Elapsed.TotalSeconds:0.0}s for {masks.FrameCount} frames; coverage mean {cov.Mean:P1}, peak {cov.Peak:P1}, large on {cov.LargeShare:P0} of the frames");
            if (masks.FlaggedFrames.Count > 0)
            {
                Console.WriteLine("flagged (identity check gave up): " + string.Join(',', masks.FlaggedFrames));
            }

            if (parse.GetValue(overlays) is { } dir)
            {
                Directory.CreateDirectory(dir);
                var range = VideoEraseResult.Range(new[] { op })!.Value;
                for (var i = 0; i < masks.FrameCount; i += 5)
                {
                    var frame = await VideoEraser.ExtractFrameAsync(source, range.Start + (i / masks.Fps), cacheDir, ct).ConfigureAwait(false);
                    var img = ImageLoader.Load(frame.Path, 4096);
                    for (var p = 0; p < masks.Frames[i].Length && p * 3 + 2 < img.Data.Length; p++)
                    {
                        if (masks.Frames[i][p] != 0)
                        {
                            img.Data[p * 3] = (byte)((img.Data[p * 3] + 255) / 2);
                            img.Data[(p * 3) + 1] = (byte)(img.Data[(p * 3) + 1] / 2);
                            img.Data[(p * 3) + 2] = (byte)(img.Data[(p * 3) + 2] / 2);
                        }
                    }

                    Muninn.Analysis.Enhance.FaceRestorer.SaveJpeg(img, System.IO.Path.Combine(dir, $"mask{i:D4}.jpg"), 88);
                }
            }

            if (parse.GetValue(maskOnly))
            {
                return;
            }

            watch.Restart();
            var outcome = await eraser.RunAsync(source, new[] { op }, cacheDir, Report, ct).ConfigureAwait(false);
            File.Copy(outcome.File, parse.GetValue(output)!, overwrite: true);
            Console.WriteLine($"done in {outcome.Seconds:0.0}s for {outcome.VideoSeconds:0.0}s of video ({outcome.Seconds / Math.Max(0.01, outcome.VideoSeconds):0.0} s per second), {outcome.Chunks} chunks -> {parse.GetValue(output)}");
        });
        return cmd;
    }
}
