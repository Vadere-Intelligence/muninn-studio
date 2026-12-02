using Muninn.Core.Model;

namespace Muninn.Core.Tracking;

/// <summary>
/// Turns the keyframes of a <see cref="TrackSpec"/> (positions of an object in the source picture, in source seconds) into the path of a text or an
/// overlay in the output frame: one point per frame of the item, smoothed, with the picture fit of the scene and the offset applied.
/// The renderer then only reads the path, so the preview and the export agree.
/// </summary>
public static class TrackBaker
{
    /// <summary>Longest smoothing window (seconds) that the 0..1 smoothing setting reaches.</summary>
    public const double MaxSmoothSeconds = 0.8;

    /// <summary>Linear interpolation of the keyframes at a source offset (clamped at both ends).</summary>
    public static (double X, double Y) Sample(IReadOnlyList<TrackKeyframe> keyframes, double t)
    {
        if (keyframes.Count == 0)
        {
            return (0.5, 0.5);
        }

        if (t <= keyframes[0].T)
        {
            return (keyframes[0].X, keyframes[0].Y);
        }

        var last = keyframes[^1];
        if (t >= last.T)
        {
            return (last.X, last.Y);
        }

        // Binary search for the keyframe at or before t.
        int lo = 0;
        int hi = keyframes.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (keyframes[mid].T <= t)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var a = keyframes[lo];
        var b = keyframes[hi];
        var span = b.T - a.T;
        var k = span <= 1e-9 ? 0 : (t - a.T) / span;
        return (a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k);
    }

    /// <summary>Gaussian smoothing of a sequence (sigma in samples). The kernel is cut and renormalised at the ends, so nothing drifts toward zero.</summary>
    public static double[] Smooth(IReadOnlyList<double> values, double sigma)
    {
        var n = values.Count;
        var result = new double[n];
        if (sigma < 0.05 || n < 3)
        {
            for (var i = 0; i < n; i++)
            {
                result[i] = values[i];
            }

            return result;
        }

        var radius = (int)Math.Ceiling(sigma * 3);
        var kernel = new double[radius + 1];
        for (var k = 0; k <= radius; k++)
        {
            kernel[k] = Math.Exp(-0.5 * k * k / (sigma * sigma));
        }

        for (var i = 0; i < n; i++)
        {
            double sum = 0;
            double weight = 0;
            for (var k = -radius; k <= radius; k++)
            {
                var j = i + k;
                if (j < 0 || j >= n)
                {
                    continue;
                }

                var w = kernel[Math.Abs(k)];
                sum += values[j] * w;
                weight += w;
            }

            result[i] = sum / weight;
        }

        return result;
    }

    /// <summary>Position of a point of the source picture in the output frame (0..1) for the way the scene fills the frame.</summary>
    public static (double X, double Y) ToFrame(double x, double y, int sourceWidth, int sourceHeight, FitMode fit, int frameWidth, int frameHeight)
    {
        var sx = (double)frameWidth / sourceWidth;
        var sy = (double)frameHeight / sourceHeight;
        var scale = fit == FitMode.Cover ? Math.Max(sx, sy) : Math.Min(sx, sy);
        return (0.5 + (x - 0.5) * sourceWidth * scale / frameWidth, 0.5 + (y - 0.5) * sourceHeight * scale / frameHeight);
    }

    /// <summary>
    /// The path of an item that follows <paramref name="track"/>. <paramref name="localStart"/> is the time, in seconds from the first frame of the scene,
    /// at which the item appears; <paramref name="frames"/> its length. Null when there is nothing to follow (no keyframes or the scene is not a video).
    /// </summary>
    public static List<TrackPoint>? Bake(TrackSpec track, Clip clip, double localStart, int frames, double fps, int frameWidth, int frameHeight)
    {
        if (track.Keyframes.Count == 0 || clip.Kind != ClipKind.Video || clip.SourceWidth <= 0 || clip.SourceHeight <= 0 || frames < 1 || fps <= 0)
        {
            return null;
        }

        var keyframes = track.Keyframes.OrderBy(k => k.T).ToList();
        var speed = clip.Freeze ? 0 : Math.Clamp(clip.Speed, 0.25, 4);
        var sigma = Math.Clamp(track.Smoothing, 0, 1) * MaxSmoothSeconds * fps;
        var margin = sigma < 0.05 ? 0 : (int)Math.Ceiling(sigma * 3);
        var count = frames + margin * 2;
        var xs = new double[count];
        var ys = new double[count];
        for (var i = 0; i < count; i++)
        {
            var local = localStart + (i - margin) / fps;
            var source = clip.In - track.SourceIn + Math.Max(0, local) * speed;
            var (px, py) = Sample(keyframes, source);
            var (fx, fy) = ToFrame(px, py, clip.SourceWidth, clip.SourceHeight, clip.Fit, frameWidth, frameHeight);
            xs[i] = fx;
            ys[i] = fy;
        }

        var sx = Smooth(xs, sigma);
        var sy = Smooth(ys, sigma);
        var path = new List<TrackPoint>(frames);
        for (var i = 0; i < frames; i++)
        {
            path.Add(new TrackPoint(Math.Round(i / fps, 4), Math.Round(sx[i + margin] + track.OffsetX, 5), Math.Round(sy[i + margin] + track.OffsetY, 5)));
        }

        return path;
    }
}
