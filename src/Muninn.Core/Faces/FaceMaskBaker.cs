using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using Muninn.Core.Tracking;

namespace Muninn.Core.Faces;

/// <summary>
/// Turns the faces a scene knows (<see cref="FaceBlurSpec"/>) into what the renderer draws: one tracked ellipse per face, per key, in the picture of the scene's
/// asset, with the user's choices (which people, the margin) applied, the scene's speed / direction / turn mapped and the positions smoothed.
/// Also bakes the crop window path of a smart reframe. The renderer only reads the result, so the preview and the export agree.
/// </summary>
public static class FaceMaskBaker
{
    /// <summary>Keys per second of the baked masks (the renderer interpolates between them).</summary>
    public const double KeyHz = 15;

    /// <summary>A face is hidden this long (seconds) before and after its first and last sighting.</summary>
    public const double Lead = 0.1;

    /// <summary>The tracks that are to be hidden: the scope's people plus the manual regions, minus what was removed.</summary>
    public static List<FaceTrackData> SelectedTracks(FaceBlurSpec spec)
    {
        var tracks = new List<FaceTrackData>();
        if (spec.Analysis is { } analysis)
        {
            foreach (var track in analysis.Tracks)
            {
                if (spec.Removed.Contains(track.Id))
                {
                    continue;
                }

                var listed = spec.People.Contains(track.PersonId);
                var hide = spec.Scope switch
                {
                    FaceBlurScope.Only => listed,
                    FaceBlurScope.Except => !listed,
                    _ => true,
                };
                if (hide)
                {
                    tracks.Add(track);
                }
            }
        }

        tracks.AddRange(spec.Manual.Where(m => !spec.Removed.Contains(m.Id)));
        return tracks;
    }

    /// <summary>The ellipse radii for a face of size (w, h) with the margin: the face box is tight, so it is made roomier for hair and chin.</summary>
    public static (double Rx, double Ry) Radii(double w, double h, double margin)
    {
        var grow = 1 + Math.Clamp(margin, 0, 1);
        return (0.5 * w * grow * 1.12, 0.5 * h * grow * 1.18);
    }

    /// <summary>True when the video's asset keeps the whole picture (it is cropped by the renderer, following the subject), so asset and source share their coordinates.</summary>
    public static bool UncroppedAsset(Clip clip)
    {
        return clip.Kind == ClipKind.Video && clip.Fit == FitMode.Cover && clip.Reframe is { Keys.Count: > 0 };
    }

    /// <summary>A point of the upright source picture as it is after the scene's own turn and flips.</summary>
    public static (double X, double Y) Orient(Clip clip, double x, double y)
    {
        if (clip.Kind != ClipKind.Video)
        {
            return (x, y);
        }

        var edit = VideoFx.EditOf(clip);
        (double X, double Y) p = (((edit.Rotate % 360) + 360) % 360) switch
        {
            90 => (1 - y, x),
            180 => (1 - x, 1 - y),
            270 => (y, 1 - x),
            _ => (x, y),
        };
        if (edit.FlipHorizontal)
        {
            p.X = 1 - p.X;
        }

        if (edit.FlipVertical)
        {
            p.Y = 1 - p.Y;
        }

        return p;
    }

    private static bool Turned(Clip clip)
    {
        return clip.Kind == ClipKind.Video && VideoFx.EditOf(clip).Rotate is 90 or 270 or -90 or -270;
    }

    /// <summary>Position and size of a face in the picture of the clip's asset (0..1).</summary>
    public static (double X, double Y, double W, double H) ToAsset(Clip clip, OutputSettings output, double x, double y, double w, double h)
    {
        var (ox, oy) = Orient(clip, x, y);
        var (ow, oh) = Turned(clip) ? (h, w) : (w, h);
        if (clip.Kind == ClipKind.Video && clip.Fit == FitMode.Cover && !UncroppedAsset(clip))
        {
            // The normaliser cropped the scene to the frame: the asset is the frame.
            var (dw, dh) = VideoFx.DisplaySize(clip);
            var sx = (double)output.Width / Math.Max(1, dw);
            var sy = (double)output.Height / Math.Max(1, dh);
            var scale = Math.Max(sx, sy);
            var kx = dw * scale / output.Width;
            var ky = dh * scale / output.Height;
            return (0.5 + ((ox - 0.5) * kx), 0.5 + ((oy - 0.5) * ky), ow * kx, oh * ky);
        }

        return (ox, oy, ow, oh);
    }

    private static (double T, double X, double Y, double W, double H) Interpolate(IReadOnlyList<FaceKey> keys, double t)
    {
        if (t <= keys[0].T)
        {
            var k = keys[0];
            return (t, k.X, k.Y, k.W, k.H);
        }

        if (t >= keys[^1].T)
        {
            var k = keys[^1];
            return (t, k.X, k.Y, k.W, k.H);
        }

        var lo = 0;
        var hi = keys.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (keys[mid].T <= t)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var a = keys[lo];
        var b = keys[hi];
        var f = b.T - a.T <= 1e-9 ? 0 : (t - a.T) / (b.T - a.T);
        return (t, a.X + ((b.X - a.X) * f), a.Y + ((b.Y - a.Y) * f), a.W + ((b.W - a.W) * f), a.H + ((b.H - a.H) * f));
    }

    /// <summary>The source second shown <paramref name="u"/> seconds into the scene (0 for a photo).</summary>
    private static double SourceTime(Clip clip, double u)
    {
        return clip.Kind == ClipKind.Video ? VideoFx.SourceTimeAt(clip, u) : 0;
    }

    /// <summary>
    /// The faces to hide on one still picture of the scene (the photo itself, or the frame of a video at <paramref name="sourceSeconds"/> taken out
    /// turned and flipped like the film shows it): centre and ellipse radii, with the margin, as fractions of that picture. Empty when it hides nothing.
    /// The photobook uses it so a printed page never shows a face the film hides.
    /// </summary>
    public static List<(double X, double Y, double Rx, double Ry)> StillMasks(Clip clip, double sourceSeconds)
    {
        var masks = new List<(double X, double Y, double Rx, double Ry)>();
        if (clip.FaceBlur is not { Enabled: true } spec)
        {
            return masks;
        }

        var photo = clip.Kind != ClipKind.Video;
        var t = photo ? 0 : sourceSeconds;
        foreach (var track in SelectedTracks(spec))
        {
            if (track.Keys.Count == 0)
            {
                continue;
            }

            var keys = track.Keys.OrderBy(k => k.T).ToList();
            if (!photo && (t < keys[0].T - Lead || t > keys[^1].T + Lead))
            {
                continue;
            }

            var f = Interpolate(keys, t);
            var (x, y) = Orient(clip, f.X, f.Y);
            var (w, h) = Turned(clip) ? (f.H, f.W) : (f.W, f.H);
            var (rx, ry) = Radii(w, h, spec.Margin);
            masks.Add((x, y, rx, ry));
        }

        return masks;
    }

    /// <summary>The masks of a scene for the render plan, or null when it hides nothing.</summary>
    public static PlanFaceBlur? Bake(Clip clip, OutputSettings output, int frames, double fps)
    {
        if (clip.FaceBlur is not { Enabled: true } spec || frames < 1 || fps <= 0)
        {
            return null;
        }

        var duration = frames / fps;
        var photo = clip.Kind != ClipKind.Video;
        var step = 1.0 / Math.Min(KeyHz, fps);
        var count = photo ? 2 : Math.Max(2, (int)Math.Ceiling(duration / step) + 1);
        var masks = new List<PlanFaceMask>();
        foreach (var track in SelectedTracks(spec))
        {
            if (track.Keys.Count == 0)
            {
                continue;
            }

            var keys = track.Keys.OrderBy(k => k.T).ToList();
            var xs = new List<double>();
            var ys = new List<double>();
            var ws = new List<double>();
            var hs = new List<double>();
            var ts = new List<double>();
            for (var i = 0; i < count; i++)
            {
                var u = photo ? (i == 0 ? 0 : duration + 2) : Math.Min(duration, i * step);
                var source = SourceTime(clip, u);
                if (!photo && (source < keys[0].T - Lead || source > keys[^1].T + Lead))
                {
                    continue;
                }

                var f = Interpolate(keys, source);
                ts.Add(u);
                xs.Add(f.X);
                ys.Add(f.Y);
                ws.Add(f.W);
                hs.Add(f.H);
            }

            if (ts.Count == 0)
            {
                continue;
            }

            // A little smoothing of the sampled path (the tracker already filtered; this takes out the steps between 5 Hz detections).
            var sigma = photo ? 0 : 1.3;
            var sx = TrackBaker.Smooth(xs, sigma);
            var sy = TrackBaker.Smooth(ys, sigma);
            var sw = TrackBaker.Smooth(ws, sigma * 1.5);
            var sh = TrackBaker.Smooth(hs, sigma * 1.5);
            var mask = new PlanFaceMask();
            for (var i = 0; i < ts.Count; i++)
            {
                var (ax, ay, aw, ah) = ToAsset(clip, output, sx[i], sy[i], sw[i], sh[i]);
                var (rx, ry) = Radii(aw, ah, spec.Margin);
                mask.Keys.Add(new[] { Math.Round(ts[i], 4), Math.Round(ax, 5), Math.Round(ay, 5), Math.Round(rx, 5), Math.Round(ry, 5) });
            }

            masks.Add(mask);
        }

        return masks.Count == 0 ? null : new PlanFaceBlur { Style = spec.Style.ToString().ToLowerInvariant(), Strength = Math.Clamp(spec.Strength, 0.1, 1), Masks = masks };
    }

    /// <summary>The crop window path of a scene for the render plan, or null when its crop is not moved.</summary>
    public static PlanReframe? BakeReframe(Clip clip, int frames, double fps)
    {
        if (clip.Reframe is not { Keys.Count: > 0 } spec || clip.Fit != FitMode.Cover || frames < 1 || fps <= 0)
        {
            return null;
        }

        var photo = clip.Kind != ClipKind.Video;
        var duration = frames / fps;
        var step = 1.0 / Math.Min(10, fps);
        var count = photo ? 1 : Math.Max(2, (int)Math.Ceiling(duration / step) + 1);
        var keys = new List<double[]>(count);
        for (var i = 0; i < count; i++)
        {
            var u = photo ? 0 : Math.Min(duration, i * step);
            var (x, y) = ReframePath.Sample(spec.Keys, SourceTime(clip, u));
            var (ox, oy) = Orient(clip, x, y);
            keys.Add(new[] { Math.Round(u, 4), Math.Round(ox, 5), Math.Round(oy, 5) });
        }

        return new PlanReframe { Keys = keys };
    }
}
