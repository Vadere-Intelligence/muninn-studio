using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Timeline;

public sealed record ResolvedAsset(string Path, int Width, int Height)
{
    /// <summary>The part of the photo the scene enlarges, when <see cref="Path"/> does not have the pixels the frame needs there.</summary>
    public PhotoDetail? Detail { get; init; }
}

/// <summary>Turns a film into a frame-accurate render plan and answers "what is visible at frame N".</summary>
public static class TimelineResolver
{
    /// <summary>Id of the synthetic clip that carries the opening slide.</summary>
    public const string IntroClipId = "intro";

    /// <summary>
    /// The corner inset of a clip: where on the film's GPX track it was taken (by capture time, else by its GPS), and for a video where it ended.
    /// Null when the clip has no inset, the film no track or the clip cannot be placed on it.
    /// </summary>
    public static PlanMiniMap? MiniMapFor(Film film, Clip clip)
    {
        if (clip.MiniMap is null || clip.Kind == ClipKind.Map || film.Map.Track is not { Count: > 1 } stored)
        {
            return null;
        }

        var points = Gpx.OnCaptureClock(Gpx.FromPairs(stored));
        (double Lat, double Lon)? from = null;
        (double Lat, double Lon)? to = null;
        if (clip.TakenAt is { } taken)
        {
            from = Gpx.PositionAt(points, taken);
            to = clip.Kind == ClipKind.Video ? Gpx.PositionAt(points, taken.AddSeconds(clip.Duration)) : from;
        }

        if (from is null && clip.Place is { Lat: { } lat, Lon: { } lon })
        {
            var xy = points.Select(p => (p.Lat, p.Lon)).ToList();
            var near = xy[Gpx.NearestIndex(xy, lat, lon)];
            from = near;
            to = near;
        }

        if (from is null)
        {
            return null;
        }

        return new PlanMiniMap
        {
            Corner = clip.MiniMap.Corner,
            Style = film.Map.Style,
            Color = film.Map.Color,
            Transport = film.Map.Transport,
            Track = stored.Select(s => new[] { s[0], s[1] }).ToList(),
            From = new[] { from.Value.Lat, from.Value.Lon },
            To = new[] { (to ?? from).Value.Lat, (to ?? from).Value.Lon },
        };
    }

    /// <summary>The opening slide as a clip (normalised like a photo, drawn by the renderer as a blurred backdrop with text), or null when the film has none.</summary>
    public static Clip? IntroClip(Film film)
    {
        if (film.Intro is not { Active: true } intro || film.Tracks.Visual.Count == 0)
        {
            return null;
        }

        var backdrop = film.Tracks.Visual.FirstOrDefault(c => c.Kind == ClipKind.Photo && c.Source == intro.Backdrop)
            ?? film.Tracks.Visual.FirstOrDefault(c => c.Kind == ClipKind.Photo);
        return new Clip
        {
            Id = IntroClipId,
            Kind = ClipKind.Photo,
            Source = backdrop?.Source ?? string.Empty,
            SourceWidth = backdrop?.SourceWidth ?? 0,
            SourceHeight = backdrop?.SourceHeight ?? 0,
            Duration = intro.Duration,
            Fit = FitMode.Cover,
            Transition = intro.Transition,
        };
    }

    /// <summary>Seconds before the first clip starts: the length of the opening slide minus its transition overlap.</summary>
    public static double IntroOffset(Film film)
    {
        return IntroClip(film) is { } intro ? Math.Max(0, intro.Duration - (intro.Transition?.Duration ?? 0)) : 0;
    }

    /// <summary>Start time in seconds of every clip: clip i+1 starts when clip i ends minus the transition overlap.</summary>
    public static double[] ClipStarts(Film film)
    {
        var clips = film.Tracks.Visual;
        var starts = new double[clips.Count];
        if (clips.Count > 0)
        {
            starts[0] = IntroOffset(film);
        }

        for (var i = 1; i < clips.Count; i++)
        {
            var overlap = clips[i - 1].Transition?.Duration ?? 0;
            starts[i] = starts[i - 1] + clips[i - 1].Duration - overlap;
        }

        return starts;
    }

    public static double TotalDuration(Film film)
    {
        var clips = film.Tracks.Visual;
        if (clips.Count == 0)
        {
            return 0;
        }

        var starts = ClipStarts(film);
        return starts[^1] + clips[^1].Duration;
    }

    public static RenderPlan Resolve(Film film, OutputSettings output, Func<Clip, ResolvedAsset> assetFor, Func<string, ResolvedAsset?>? extraAssetFor = null)
    {
        var clips = film.Tracks.Visual;
        var fps = output.Fps.Value;
        var starts = ClipStarts(film);
        var duration = TotalDuration(film);
        var total = (int)Math.Round(duration * fps);

        var startFrames = new int[clips.Count];
        var endFrames = new int[clips.Count];
        for (var i = 0; i < clips.Count; i++)
        {
            startFrames[i] = (int)Math.Round(starts[i] * fps);
            endFrames[i] = i == clips.Count - 1 ? total : (int)Math.Round((starts[i] + clips[i].Duration) * fps);
        }

        var plan = new RenderPlan
        {
            FilmId = film.Id,
            Width = output.Width,
            Height = output.Height,
            Fps = output.Fps,
            TotalFrames = total,
            Duration = Math.Round(total / fps, 4),
            FadeInFrames = (int)Math.Round(film.FadeIn * fps),
            FadeOutFrames = (int)Math.Round(film.FadeOut * fps),
            Look = film.Look,
        };

        var introClip = IntroClip(film);
        if (introClip is not null && clips.Count > 0)
        {
            var introAsset = string.IsNullOrEmpty(introClip.Source) ? new ResolvedAsset(string.Empty, 0, 0) : assetFor(introClip);
            var introFrames = Math.Max(1, (int)Math.Round(introClip.Duration * fps));
            plan.Clips.Add(new PlanClip
            {
                Id = introClip.Id,
                Kind = ClipKind.Photo,
                Asset = introAsset.Path,
                AssetWidth = introAsset.Width,
                AssetHeight = introAsset.Height,
                StartFrame = 0,
                Frames = introFrames,
                Fit = FitMode.Cover,
                Intro = new PlanIntro { Place = IntroText.BigLine(film.Intro!, film.Name), Date = film.Intro.Date, Style = film.Intro.Style },
            });
            if (introClip.Transition is { } introTransition)
            {
                var frames = introFrames - startFrames[0];
                if (frames >= 1)
                {
                    plan.Transitions.Add(new PlanTransition
                    {
                        FromClip = introClip.Id,
                        ToClip = clips[0].Id,
                        StartFrame = startFrames[0],
                        Frames = frames,
                        Name = introTransition.Name,
                        Params = introTransition.Params,
                    });
                }
            }
        }

        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            var asset = clip.Kind is ClipKind.Map or ClipKind.Collage ? new ResolvedAsset(string.Empty, 0, 0) : assetFor(clip);
            var planned = new PlanClip
            {
                Id = clip.Id,
                Kind = clip.Kind,
                Asset = asset.Path,
                AssetWidth = asset.Width,
                AssetHeight = asset.Height,
                StartFrame = startFrames[i],
                Frames = Math.Max(1, endFrames[i] - startFrames[i]),
                Fit = clip.Fit,
                KenBurns = clip.KenBurns,
                Map = clip.Kind == ClipKind.Map ? clip.Map with { Online = film.Map.OnlineTiles, Track = clip.Map?.Track ?? film.Map.Track } : null,
                Pair = clip.Kind == ClipKind.Photo && clip.Pair is not null ? PlanPairOf(clip, output, Math.Max(1, endFrames[i] - startFrames[i]), fps, extraAssetFor) : null,
                Collage = clip.Kind == ClipKind.Collage && clip.Collage is { } collage ? PlanCollageOf(clip, collage, extraAssetFor) : null,
                MiniMap = MiniMapFor(film, clip),
                Look = clip.Look,
                FaceBlur = clip.Kind is ClipKind.Photo or ClipKind.Video ? Faces.FaceMaskBaker.Bake(clip, clip.Pair is not null ? PairLayout.HalfOutput(output) : output, Math.Max(1, endFrames[i] - startFrames[i]), fps) : null,
                Reframe = clip.Kind is ClipKind.Photo or ClipKind.Video ? Faces.FaceMaskBaker.BakeReframe(clip, Math.Max(1, endFrames[i] - startFrames[i]), fps) : null,
                Planet = clip.Kind == ClipKind.Photo && Directing.PanoramaModes.IsProjected(clip.Panorama) ? clip.Panorama : null,
                Motion = MotionOf(film, clip, Math.Max(1, endFrames[i] - startFrames[i]), fps, extraAssetFor),
                Depth3d = Depth3dOf(film, clip, extraAssetFor),
                Detail = asset.Detail,
            };

            // The hold on the still after a clip always has a gentle camera move, even when the director gave the photo none.
            plan.Clips.Add(planned.Motion is { Mode: MotionModes.MotionStill } && planned.KenBurns is null ? planned with { KenBurns = MotionScenes.GentleKenBurns } : planned);

            if (i < clips.Count - 1 && clip.Transition is { } transition)
            {
                var frames = endFrames[i] - startFrames[i + 1];
                if (frames >= 1)
                {
                    plan.Transitions.Add(new PlanTransition
                    {
                        FromClip = clip.Id,
                        ToClip = clips[i + 1].Id,
                        StartFrame = startFrames[i + 1],
                        Frames = frames,
                        Name = transition.Name,
                        Params = transition.Params,
                    });
                }
            }
        }

        foreach (var title in film.Titles)
        {
            plan.Titles.Add(new PlanTitle
            {
                Text = title.Text,
                StartFrame = (int)Math.Round(title.Start * fps),
                Frames = Math.Max(1, (int)Math.Round(title.Duration * fps)),
                FadeFrames = (int)Math.Round(0.6 * fps),
            });
        }

        foreach (var item in film.TextItems)
        {
            var seconds = TextStart(item, film, starts, duration);
            if (seconds is not { } start)
            {
                continue;
            }

            var first = (int)Math.Round(Math.Max(0, start) * fps);
            var frames = Math.Min(total - first, Math.Max(1, (int)Math.Round(item.Duration * fps)));
            if (frames < 1 || string.IsNullOrWhiteSpace(item.Text))
            {
                continue;
            }

            plan.Texts.Add(new PlanText { Id = item.Id, StartFrame = first, Frames = frames, Item = item with { Path = BakePath(item.Track, clips, startFrames, first, frames, output) } });
        }

        // Subtitles painted on the picture go through the same text layer (drawn above the other texts).
        foreach (var item in Muninn.Core.Audio.SubtitleLayer.Items(film.Subtitles, output.Width, output.Height))
        {
            var first = (int)Math.Round(Math.Max(0, item.Start) * fps);
            var frames = Math.Min(total - first, Math.Max(1, (int)Math.Round(item.Duration * fps)));
            if (frames >= 1)
            {
                plan.Texts.Add(new PlanText { Id = item.Id, StartFrame = first, Frames = frames, Item = item });
            }
        }

        foreach (var overlay in film.Overlays)
        {
            var seconds = AnchorStart(overlay.Anchor, overlay.ClipId, overlay.Start, overlay.Duration, film, starts, duration);
            if (seconds is not { } start)
            {
                continue;
            }

            var first = (int)Math.Round(Math.Max(0, start) * fps);
            var frames = Math.Min(total - first, Math.Max(1, (int)Math.Round(overlay.Duration * fps)));
            if (frames < 1 || (overlay.Kind is not (OverlayKind.Sticker or OverlayKind.Blur or OverlayKind.Particles) && string.IsNullOrEmpty(overlay.Source)))
            {
                continue;
            }

            var asset = overlay.Kind is OverlayKind.Sticker or OverlayKind.Blur or OverlayKind.Particles ? null : extraAssetFor?.Invoke(OverlayKey(overlay.Id)) ?? new ResolvedAsset(overlay.Source, overlay.SourceWidth, overlay.SourceHeight);
            plan.Overlays.Add(new PlanOverlay
            {
                Id = overlay.Id,
                StartFrame = first,
                Frames = frames,
                Asset = asset?.Path ?? string.Empty,
                AssetWidth = asset?.Width ?? overlay.SourceWidth,
                AssetHeight = asset?.Height ?? overlay.SourceHeight,
                Item = overlay with { Path = BakePath(overlay.Track, clips, startFrames, first, frames, output) },
            });
        }

        return plan with { CustomShaders = Directing.UserShaders.ForPlan(plan), TransitionMasks = Directing.TransitionCatalog.MasksFor(plan.Transitions.Select(t => t.Name)) };
    }

    /// <summary>The clip of a motion photo as the plan carries it, or null for a still (see <see cref="MotionScenes.TimingFor"/>).</summary>
    private static PlanMotion? MotionOf(Film film, Clip clip, int frames, double fps, Func<string, ResolvedAsset?>? extraAssetFor)
    {
        if (MotionScenes.TimingFor(film, clip, frames, fps) is not { } timing || clip.Motion is not { } spec)
        {
            return null;
        }

        var asset = extraAssetFor is null
            ? (spec.Video is { Length: > 0 } raw ? new ResolvedAsset(raw, spec.Width, spec.Height) : null)
            : extraAssetFor(MotionScenes.Key(clip.Id));
        return asset is null ? null : new PlanMotion { Mode = timing.Mode, Asset = asset.Path, AssetWidth = asset.Width, AssetHeight = asset.Height, Frames = timing.Frames, Blend = timing.Blend, Source = spec.Video, In = MotionScenes.WindowFor(spec, timing.Mode).Start };
    }

    /// <summary>The path of an item that follows an object (null when it does not, or when the scene it follows is gone).</summary>
    private static List<TrackPoint>? BakePath(TrackSpec? track, IReadOnlyList<Clip> clips, int[] startFrames, int firstFrame, int frames, OutputSettings output)
    {
        if (track is null || string.IsNullOrEmpty(track.ClipId))
        {
            return null;
        }

        for (var i = 0; i < clips.Count; i++)
        {
            if (clips[i].Id == track.ClipId)
            {
                var fps = output.Fps.Value;
                return Tracking.TrackBaker.Bake(track, clips[i], (firstFrame - startFrames[i]) / fps, frames, fps, output.Width, output.Height);
            }
        }

        return null;
    }

    /// <summary>Key under which the media of an overlay is looked up (see <see cref="Resolve"/>).</summary>
    public static string OverlayKey(string overlayId)
    {
        return "ov:" + overlayId;
    }

    /// <summary>The layers of a «Foto en 3D»; null (the photo plays flat) when the scene does not ask for it or the layers were not baked (model missing, photo unreadable).</summary>
    private static PlanDepth3d? Depth3dOf(Film film, Clip clip, Func<string, ResolvedAsset?>? extraAssetFor)
    {
        if (extraAssetFor is null || !Looks.Depth3dPolicy.Wants(clip) || Directing.PortraitPairs.PlaysMotion(film, clip))
        {
            return null;
        }

        var depth = extraAssetFor(Looks.Depth3dPolicy.DepthKey(clip.Id));
        var background = extraAssetFor(Looks.Depth3dPolicy.BackgroundKey(clip.Id));
        if (depth is null || background is null)
        {
            return null;
        }

        return new PlanDepth3d
        {
            Depth = depth.Path,
            DepthWidth = depth.Width,
            DepthHeight = depth.Height,
            Background = background.Path,
            BackgroundWidth = background.Width,
            BackgroundHeight = background.Height,
            Amount = Looks.Depth3dPolicy.Amount(clip),
            Motion = Looks.Depth3dPolicy.Motion(clip),
        };
    }

    /// <summary>Key under which the companion photo of a diptych scene is looked up.</summary>
    public static string PairKey(string clipId)
    {
        return clipId + "#pair";
    }

    /// <summary>The right half of a diptych with its photo resolved, its framing and faces baked for the half frame, and where both halves sit in this output.</summary>
    private static PlanPair PlanPairOf(Clip clip, OutputSettings output, int frames, double fps, Func<string, ResolvedAsset?>? extraAssetFor)
    {
        var pair = clip.Pair!;
        var asset = extraAssetFor?.Invoke(PairKey(clip.Id)) ?? new ResolvedAsset(pair.Source, pair.SourceWidth, pair.SourceHeight);
        var half = PairLayout.HalfOutput(output);
        var companion = PairLayout.CompanionAsClip(clip);
        var (left, right) = PairLayout.HalfWidths(output.Width);
        return new PlanPair
        {
            Asset = asset.Path,
            AssetWidth = asset.Width,
            AssetHeight = asset.Height,
            Fit = pair.Fit,
            KenBurns = pair.KenBurns,
            Look = pair.Look,
            FaceBlur = Faces.FaceMaskBaker.Bake(companion, half, frames, fps),
            Reframe = Faces.FaceMaskBaker.BakeReframe(companion, frames, fps),
            Detail = asset.Detail,
            LeftWidth = left,
            RightWidth = right,
            Gutter = output.Width - left - right,
        };
    }

    /// <summary>Key under which the photo of a collage cell is looked up.</summary>
    public static string CellKey(string clipId, int index)
    {
        return clipId + "#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static PlanCollage PlanCollageOf(Clip clip, CollageSpec spec, Func<string, ResolvedAsset?>? extraAssetFor)
    {
        var cells = spec.Cells
            .Select((cell, i) =>
            {
                var asset = extraAssetFor?.Invoke(CellKey(clip.Id, i)) ?? new ResolvedAsset(cell.Source, cell.SourceWidth, cell.SourceHeight);
                return new PlanCollageCell { Asset = asset.Path, AssetWidth = asset.Width, AssetHeight = asset.Height };
            })
            .ToList();
        return new PlanCollage { Spec = spec, Cells = cells };
    }

    /// <summary>Start in seconds of something anchored like a text or an overlay; null when the clip it hangs on no longer exists.</summary>
    public static double? AnchorStart(TextAnchor anchor, string? clipId, double start, double length, Film film, double[] clipStarts, double total)
    {
        switch (anchor)
        {
            case TextAnchor.Time:
                return start;
            case TextAnchor.End:
                return Math.Max(0, total - length + start);
            default:
                var index = film.Tracks.Visual.FindIndex(c => c.Id == clipId);
                return index < 0 ? null : clipStarts[index] + start;
        }
    }

    /// <summary>Start of a text item on the film's timeline in seconds; null when the clip it hangs on no longer exists.</summary>
    public static double? TextStart(TextItem item, Film film, double[] clipStarts, double total)
    {
        switch (item.Anchor)
        {
            case TextAnchor.Time:
                return item.Start;
            case TextAnchor.End:
                return Math.Max(0, total - item.Duration + item.Start);
            default:
                var index = film.Tracks.Visual.FindIndex(c => c.Id == item.ClipId);
                return index < 0 ? null : clipStarts[index] + item.Start;
        }
    }

    /// <summary>Which layers are visible at <paramref name="frame"/>, with the transition progress and the fade-from/to-black factor.</summary>
    public static FrameState Describe(RenderPlan plan, int frame)
    {
        var transition = plan.Transitions.FirstOrDefault(t => frame >= t.StartFrame && frame < t.StartFrame + t.Frames);
        var layers = new List<LayerState>();
        double progress = 0;

        if (transition is not null)
        {
            var from = plan.Clips.First(c => c.Id == transition.FromClip);
            var to = plan.Clips.First(c => c.Id == transition.ToClip);
            layers.Add(new LayerState(from.Id, frame - from.StartFrame));
            layers.Add(new LayerState(to.Id, frame - to.StartFrame));
            progress = (frame - transition.StartFrame + 0.5) / transition.Frames;
        }
        else
        {
            var clip = plan.Clips.LastOrDefault(c => frame >= c.StartFrame && frame < c.StartFrame + c.Frames)
                ?? plan.Clips[^1];
            layers.Add(new LayerState(clip.Id, frame - clip.StartFrame));
        }

        var fade = 1.0;
        if (plan.FadeInFrames > 0 && frame < plan.FadeInFrames)
        {
            fade = Math.Min(fade, (frame + 0.5) / plan.FadeInFrames);
        }

        var framesFromEnd = plan.TotalFrames - frame;
        if (plan.FadeOutFrames > 0 && framesFromEnd <= plan.FadeOutFrames)
        {
            fade = Math.Min(fade, (framesFromEnd - 0.5) / plan.FadeOutFrames);
        }

        return new FrameState(layers, transition, progress, Math.Clamp(fade, 0, 1));
    }

    /// <summary>Ken Burns window at a given local frame (same maths as the renderer).</summary>
    public static Rect KenBurnsAt(KenBurns kb, int localFrame, int frames, double fps = 25)
    {
        if (kb.Timing is { Count: > 0 })
        {
            return KenBurnsPath.At(kb, localFrame, frames, fps);
        }

        var t = frames <= 1 ? 1.0 : Math.Clamp((double)localFrame / (frames - 1), 0, 1);
        var e = Ease(kb.Easing, t);
        if (kb.Via is { Count: > 0 } via)
        {
            // From, the waypoints and To split the eased time into equal parts.
            var points = new List<Rect>(via.Count + 2) { kb.From };
            points.AddRange(via);
            points.Add(kb.To);
            var scaled = e * (points.Count - 1);
            var i = Math.Min(points.Count - 2, (int)Math.Floor(scaled));
            var k = scaled - i;
            var (a, b) = (points[i], points[i + 1]);
            return new Rect(a.X + ((b.X - a.X) * k), a.Y + ((b.Y - a.Y) * k), a.W + ((b.W - a.W) * k), a.H + ((b.H - a.H) * k));
        }

        return new Rect(
            kb.From.X + ((kb.To.X - kb.From.X) * e),
            kb.From.Y + ((kb.To.Y - kb.From.Y) * e),
            kb.From.W + ((kb.To.W - kb.From.W) * e),
            kb.From.H + ((kb.To.H - kb.From.H) * e));
    }

    public static double Ease(Easing easing, double t)
    {
        return easing switch
        {
            Easing.EaseIn => t * t,
            Easing.EaseOut => 1 - ((1 - t) * (1 - t)),
            Easing.EaseInOut => 0.5 - (0.5 * Math.Cos(Math.PI * t)),
            Easing.EaseOutCubic => 1 - Math.Pow(1 - t, 3),
            Easing.EaseOutBack => 1 + (2.70158 * Math.Pow(t - 1, 3)) + (1.70158 * Math.Pow(t - 1, 2)),
            _ => t,
        };
    }
}
