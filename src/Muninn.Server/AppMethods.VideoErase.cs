using Muninn.Core.Localization;
using System.Diagnostics;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Erase.Video;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <param name="Time">Seconds into the source file.</param>
public sealed record VideoEraseSelectParams(string Source, double Time, List<ErasePoint>? Points = null, Rect? Box = null, List<EraseStroke>? Strokes = null);

/// <param name="Op">The removal to follow (its marked frames, start and end).</param>
/// <param name="Samples">How many frames to send back with the followed mask drawn on them (default 6, at most 12).</param>
public sealed record VideoEraseTrackParams(string Source, VideoEraseOp Op, int? Samples = null);

/// <param name="Removals">All the removals of the clip; the ones that are switched on are filled together.</param>
public sealed record VideoEraseRunParams(string Source, List<VideoEraseOp> Removals);

/// <param name="Clip">The clip as it is in the film now (its source, in point, length, speed and removals).</param>
public sealed record VideoEraseStatusParams(Clip Clip);

/// <summary>Methods of "Borrar objetos del vídeo": the optional ProPainter pack, marking an object on a frame, following it and filling the hole (docs/APP_API.md).</summary>
public sealed partial class AppMethods
{
    private static readonly SemaphoreSlim VideoEraseGate = new(1, 1);
    private static readonly object VideoEraserLock = new();
    private static VideoEraser? _videoEraser;
    private static string? _videoEraserParts;

    /// <summary>
    /// The video eraser with the runners of the pack as it is installed now: installing the pack (or its MiniMax or scene parts) after a first
    /// <c>videoErase.*</c> call takes effect at once instead of after a restart.
    /// </summary>
    internal static VideoEraser VideoEraserNow()
    {
        lock (VideoEraserLock)
        {
            var parts = $"{VideoErasePack.Installed}|{VideoErasePack.MiniMaxInstalled}|{ScenePrepRunner.Available}|{Environment.GetEnvironmentVariable("MUNINN_VIDEOERASE_ENGINE")}";
            if (_videoEraser is null || parts != _videoEraserParts)
            {
                _videoEraser = new VideoEraser(VideoErasePack.Runner(), (path, points, box) => Segmenter.Select(path, points, box, null), Segmenter.Release, scene: VideoErasePack.Scene(), alternate: VideoErasePack.AlternateRunner());
                _videoEraserParts = parts;
            }

            return _videoEraser;
        }
    }

    private void RegisterVideoErase(RpcDispatcher rpc)
    {
        rpc.Register("videoErase.info", VideoEraseInfo);
        rpc.Register("videoErase.select", VideoEraseSelect);
        rpc.Register("videoErase.propagate", VideoEraseTrack);
        rpc.Register("videoErase.run", VideoEraseRun);
        rpc.Register("videoErase.status", VideoEraseStatus);
        rpc.Register("videoErase.cleanup", VideoEraseCleanup);
    }

    /// <summary><c>{ state }</c> for a clip with removals: <c>none</c> (nothing switched on), <c>ready</c>, <c>missing</c> (never run, or the cache no longer has the result) or <c>outOfDate</c> (the clip now shows a stretch the result does not cover). The preview marks the last two and the export stops on them.</summary>
    private Task<object?> VideoEraseStatus(RpcContext ctx)
    {
        var p = ctx.Get<VideoEraseStatusParams>();
        var state = VideoEraseResult.StateOf(p.Clip, _cacheDir);
        return Task.FromResult<object?>(new { state = state switch { VideoEraseState.Ready => "ready", VideoEraseState.Missing => "missing", VideoEraseState.OutOfDate => "outOfDate", _ => "none" } });
    }

    /// <summary>Deletes the temporary frames of removals that were followed but never filled (the dialog was closed). Skipped while a job is running.</summary>
    private async Task<object?> VideoEraseCleanup(RpcContext ctx)
    {
        if (await VideoEraseGate.WaitAsync(0, ctx.Cancellation).ConfigureAwait(false))
        {
            try
            {
                await Task.Run(() => VideoEraser.SweepOrphans(_cacheDir), ctx.Cancellation).ConfigureAwait(false);
            }
            finally
            {
                VideoEraseGate.Release();
            }
        }

        return new { ok = true };
    }

    /// <summary>
    /// The frames shown with the followed mask: <paramref name="count"/> spread over the range, and where the identity check gave up following the
    /// object, the first frame of each stretch takes the place of the nearest sample, so the user sees it.
    /// </summary>
    internal static List<int> SamplePicks(int count, int frameCount, IReadOnlyList<int> flaggedFrames)
    {
        var picks = Enumerable.Range(0, count).Select(s => count == 1 ? 0 : (int)Math.Round(s * (frameCount - 1) / (double)(count - 1))).ToList();
        var starts = flaggedFrames.Where((f, i) => i == 0 || flaggedFrames[i - 1] != f - 1).ToList();
        foreach (var start in starts.Take(count))
        {
            if (picks.Contains(start))
            {
                continue;
            }

            // nullable: the real candidate (frame 0, index 0) is not "none"
            var nearest = picks.Select((v, i) => ((int V, int I)?)(v, i)).Where(x => !flaggedFrames.Contains(x!.Value.V)).OrderBy(x => Math.Abs(x!.Value.V - start)).FirstOrDefault();
            if (nearest is { } pick)
            {
                picks[pick.I] = start;
            }
        }

        picks.Sort();
        return picks;
    }

    /// <summary><c>{ pack, select, device, licence, cached? }</c>: whether the ProPainter pack and SAM 2 are installed, the device PyTorch uses  and the licence line to show.</summary>
    private static Task<object?> VideoEraseInfo(RpcContext ctx)
    {
        var pack = VideoErasePack.Installed;
        return Task.FromResult<object?>(new
        {
            pack,
            select = Sam2Segmenter.ModelsInstalled,
            device = pack ? VideoErasePack.CachedDevice() : null,
            licence = VideoErasePack.LicenceNote,
            workWidth = VideoEraseSettings.WorkWidth,
            maxSeconds = VideoEraseSettings.MaxSeconds,
            largeCoverage = VideoEraseSettings.LargeCoverage,
        });
    }

    /// <summary>
    /// The object on one frame of the source for some clicks, a box and brush strokes, like <c>erase.select</c>: <c>{ width, height, mask, coverage, overlay, frame, seconds }</c>.
    /// <c>frame</c> is the working-size picture of that moment as a data URL (the editor draws the overlay on it).
    /// </summary>
    private async Task<object?> VideoEraseSelect(RpcContext ctx)
    {
        var p = ctx.Get<VideoEraseSelectParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        var usesModel = p.Points is { Count: > 0 } || p.Box is not null;
        if (usesModel && !Sam2Segmenter.ModelsInstalled)
        {
            throw RpcException.Say(-32000, "server.erase.selectModelMissing");
        }

        var watch = Stopwatch.StartNew();
        var frame = await VideoEraser.ExtractFrameAsync(p.Source, p.Time, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var (mask, width, height) = await Task.Run(
            () =>
            {
                if (usesModel)
                {
                    return Segmenter.Select(frame.Path, p.Points, p.Box, p.Strokes);
                }

                var plain = new byte[frame.Width * frame.Height];
                Sam2Segmenter.ApplyStrokes(plain, frame.Width, frame.Height, p.Strokes);
                return (plain, frame.Width, frame.Height);
            },
            ctx.Cancellation).ConfigureAwait(false);
        return new
        {
            width,
            height,
            mask = MaskOps.Encode(mask),
            coverage = Math.Round(MaskOps.Count(mask) / (double)mask.Length, 4),
            overlay = OverlayDataUrl(mask, width, height),
            frame = "data:image/jpeg;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(frame.Path, ctx.Cancellation).ConfigureAwait(false)),
            seconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
        };
    }

    /// <summary>
    /// Follows the object through the removal's frames: <c>{ frames, fps, coverage: { mean, peak, largeShare }, warning, samples: [{ t, overlay, frame }], seconds }</c>.
    /// <c>warning</c> is set when the object covers a large part of the frame for most of the clip (nothing behind it to recover). Progress goes out as <c>progress</c>
    /// notifications (task <c>videoErase</c>); cancelling the call stops it. The masks are cached, so <c>videoErase.run</c> does not follow the object again.
    /// </summary>
    private async Task<object?> VideoEraseTrack(RpcContext ctx)
    {
        var p = ctx.Get<VideoEraseTrackParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        if (!Sam2Segmenter.ModelsInstalled)
        {
            throw RpcException.Say(-32000, "server.videoErase.trackModelMissing");
        }

        var ops = VideoEraseResult.Active(new[] { p.Op with { Enabled = true } });
        if (ops.Count == 0)
        {
            throw RpcException.Say(-32602, "server.videoErase.markObject");
        }

        var watch = Stopwatch.StartNew();
        VideoMasks masks;
        await VideoEraseGate.WaitAsync(ctx.Cancellation).ConfigureAwait(false);
        try
        {
            // A new follow replaces the previous one: its frames are no use any more (nothing else runs while the gate is held).
            VideoEraser.SweepOrphans(_cacheDir, VideoEraseResult.Key(p.Source, ops));
            masks = await Task.Run(() => VideoEraserNow().TrackAsync(p.Source, ops, _cacheDir, report => NotifyVideoErase(ctx, report), ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
        }
        finally
        {
            VideoEraseGate.Release();
        }

        var coverage = masks.Coverage();
        var range = VideoEraseResult.Range(ops)!.Value;
        var samples = new List<object>();
        var flaggedFrames = masks.FlaggedFrames;
        var picks = SamplePicks(Math.Clamp(p.Samples ?? 6, 1, 12), masks.FrameCount, flaggedFrames);
        foreach (var index in picks)
        {
            var t = range.Start + (index / masks.Fps);
            var frame = await VideoEraser.ExtractFrameAsync(p.Source, t, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
            samples.Add(new
            {
                t = Math.Round(t, 3),
                flagged = masks.Flagged is not null && masks.Flagged[index],
                overlay = OverlayDataUrl(masks.Frames[index], masks.Width, masks.Height),
                frame = "data:image/jpeg;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(frame.Path, ctx.Cancellation).ConfigureAwait(false)),
            });
        }

        NotifyVideoErase(ctx, new VideoEraseProgress(Loc.T("analysis.erase.done"), 1, 0));
        return new
        {
            frames = masks.FrameCount,
            fps = Math.Round(masks.Fps, 3),
            coverage = new { mean = Math.Round(coverage.Mean, 4), peak = Math.Round(coverage.Peak, 4), largeShare = Math.Round(coverage.LargeShare, 3) },
            warning = coverage.LargeShare >= 0.5 ? Loc.T("server.videoErase.noBackground") : null,
            samples,
            flaggedFrames = flaggedFrames.Count,
            flaggedFrom = flaggedFrames.Count > 0 ? Math.Round(range.Start + (flaggedFrames[0] / masks.Fps), 3) : (double?)null,
            seconds = Math.Round(watch.Elapsed.TotalSeconds, 1),
        };
    }

    /// <summary>
    /// Fills the removals (all the switched-on ones of the clip together) and caches the cleaned file: <c>{ file, cached, seconds, videoSeconds, warning }</c>. Slow (tens of
    /// seconds per second of video on a laptop GPU): progress goes out as <c>progress</c> notifications <c>{ task: "videoErase", stage, done, total: 1000, eta }</c>, and
    /// cancelling the call stops the job and removes its temporary files. The preview and the export then read this file, so they match. -32000 without the pack.
    /// </summary>
    private async Task<object?> VideoEraseRun(RpcContext ctx)
    {
        var p = ctx.Get<VideoEraseRunParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        var ops = VideoEraseResult.Active(p.Removals);
        if (ops.Count == 0)
        {
            throw RpcException.Say(-32602, "server.videoErase.noActive");
        }

        await VideoEraseGate.WaitAsync(ctx.Cancellation).ConfigureAwait(false);
        try
        {
            var outcome = await Task.Run(() => VideoEraserNow().RunAsync(p.Source, ops, _cacheDir, report => NotifyVideoErase(ctx, report), ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
            var flagged = outcome.QualityFlagged ?? Array.Empty<int>();
            var range = VideoEraseResult.Range(ops)!.Value;
            var fps = flagged.Count > 0 ? (await VideoEraser.ProbeAsync(p.Source, ctx.Cancellation).ConfigureAwait(false)).Fps : 25;
            return new
            {
                file = outcome.File,
                cached = outcome.Cached,
                seconds = Math.Round(outcome.Seconds, 1),
                videoSeconds = Math.Round(outcome.VideoSeconds, 2),
                warning = outcome.LargeShare >= 0.5
                    ? Loc.T("server.videoErase.noBackground")
                    : flagged.Count > 0 ? Loc.T("server.videoErase.flagged", ("time", (range.Start + (flagged[0] / fps)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))) : null,
                qualityFlaggedFrames = flagged.Count,
                usedProPainter = outcome.UsedProPainter,
            };
        }
        finally
        {
            VideoEraseGate.Release();
        }
    }

    private static void NotifyVideoErase(RpcContext ctx, VideoEraseProgress report)
    {
        ctx.Notify("progress", new { requestId = ctx.Id, task = "videoErase", stage = report.Stage, done = (int)Math.Round(report.Fraction * 1000), total = 1000, eta = report.EtaSeconds is { } eta ? Math.Round(eta) : (double?)null });
    }

    /// <summary>The optional video removal pack for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalVideoEraseChecks()
    {
        var pack = VideoErasePack.Installed;
        yield return new CheckItem("video-erase", Loc.T("check.videoErase.label"), false, pack, pack ? Loc.T("check.ready") : Loc.T("check.notInstalled"), pack ? null : Loc.T("check.videoErase.hint"));
    }
}
