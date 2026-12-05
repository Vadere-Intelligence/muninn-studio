using Muninn.Core.Model;
using Muninn.Core.Tracking;

namespace Muninn.Core.Faces;

/// <summary>Where the subject was at one moment: its centre as fractions of the picture along the axis the crop moves on. <see cref="Weight"/> 0 = nothing was seen.</summary>
public sealed record SubjectSample(double T, double Position, double Weight);

/// <summary>How a crop window may move: slowly, with eased starts and stops, and without chasing every small step of the subject.</summary>
public sealed record ReframeLimits
{
    /// <summary>Fastest the window moves, in widths of the whole picture per second.</summary>
    public double MaxSpeed { get; init; } = 0.22;

    /// <summary>How fast the speed may change, in widths per second squared (the easing of starts and stops).</summary>
    public double MaxAcceleration { get; init; } = 0.7;

    /// <summary>The window does not move while the subject stays this close to its centre (fraction of the window's width, each side).</summary>
    public double DeadZone { get; init; } = 0.14;

    /// <summary>How quickly the window catches up once the subject leaves the dead zone (1 / seconds).</summary>
    public double Response { get; init; } = 2.2;

    /// <summary>The window looks this far ahead (seconds) so it is already there when the subject arrives.</summary>
    public double Anticipation { get; init; } = 0.35;

    /// <summary>Keys per second.</summary>
    public double SampleHz { get; init; } = 10;

    /// <summary>Longest time (seconds) a missing subject is bridged by holding the last place; after it the window drifts back to the centre.</summary>
    public double HoldGap { get; init; } = 2.5;
}

/// <summary>The path of a crop window (a vertical crop of a wide video) from where the subject was found.</summary>
public static class ReframePath
{
    /// <summary>
    /// Positions of the window's centre along the axis it moves on, every <c>1 / SampleHz</c> seconds over <c>[from, from + seconds]</c>.
    /// <paramref name="crop"/> is the window's size as a fraction of the picture on that axis (so its centre stays within <c>crop / 2 .. 1 - crop / 2</c>).
    /// </summary>
    public static List<(double T, double P)> Build(IReadOnlyList<SubjectSample> samples, double crop, double from, double seconds, ReframeLimits? limits = null)
    {
        limits ??= new ReframeLimits();
        crop = Math.Clamp(crop, 0.01, 1);
        var lo = crop / 2;
        var hi = 1 - (crop / 2);
        var step = 1.0 / limits.SampleHz;
        var count = Math.Max(2, (int)Math.Ceiling(seconds / step) + 1);
        var valid = samples.Where(s => s.Weight > 0).OrderBy(s => s.T).ToList();

        // 1. The subject's position at every step: linear between sightings, held for a while, then eased back to the middle.
        var target = new double[count];
        for (var i = 0; i < count; i++)
        {
            target[i] = Math.Clamp(SubjectAt(valid, from + (i * step), limits), lo, hi);
        }

        // 2. Calm the detector's jitter and look ahead.
        var calm = TrackBaker.Smooth(target, 1.5);
        var ahead = (int)Math.Round(limits.Anticipation / step);
        var aimed = new double[count];
        for (var i = 0; i < count; i++)
        {
            aimed[i] = calm[Math.Min(count - 1, i + ahead)];
        }

        // 3. A camera operator: it holds still while the subject is near the middle, then glides with a speed and an acceleration limit.
        var pos = new double[count];
        pos[0] = aimed[0];
        var velocity = 0.0;
        var dead = limits.DeadZone * crop;
        for (var i = 1; i < count; i++)
        {
            var error = aimed[i] - pos[i - 1];
            var wanted = 0.0;
            if (Math.Abs(error) > dead)
            {
                var beyond = error - (Math.Sign(error) * dead);
                wanted = Math.Clamp(limits.Response * beyond, -limits.MaxSpeed, limits.MaxSpeed);
            }

            var change = Math.Clamp(wanted - velocity, -limits.MaxAcceleration * step, limits.MaxAcceleration * step);
            velocity += change;
            pos[i] = Math.Clamp(pos[i - 1] + (velocity * step), lo, hi);
            if (pos[i] <= lo || pos[i] >= hi)
            {
                velocity = 0;
            }
        }

        var result = new List<(double, double)>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add((Math.Round(from + (i * step), 3), Math.Round(pos[i], 4)));
        }

        return result;
    }

    private static double SubjectAt(IReadOnlyList<SubjectSample> valid, double t, ReframeLimits limits)
    {
        if (valid.Count == 0)
        {
            return 0.5;
        }

        if (t <= valid[0].T)
        {
            return valid[0].Position;
        }

        for (var i = 1; i < valid.Count; i++)
        {
            var a = valid[i - 1];
            var b = valid[i];
            if (t > b.T)
            {
                continue;
            }

            var gap = b.T - a.T;
            if (gap <= limits.HoldGap)
            {
                var k = gap <= 1e-9 ? 1 : (t - a.T) / gap;
                return a.Position + ((b.Position - a.Position) * k);
            }

            // Lost for long: hold, then drift to the middle, then (if it shows again) head for it ahead of time.
            if (t - a.T <= limits.HoldGap)
            {
                return a.Position;
            }

            var back = Math.Clamp((t - a.T - limits.HoldGap) / 1.5, 0, 1);
            var toNext = Math.Clamp((b.T - t) / 1.0, 0, 1);
            var drift = a.Position + ((0.5 - a.Position) * back);
            return (drift * toNext) + (b.Position * (1 - toNext));
        }

        var last = valid[^1];
        if (t - last.T <= limits.HoldGap)
        {
            return last.Position;
        }

        var away = Math.Clamp((t - last.T - limits.HoldGap) / 1.5, 0, 1);
        return last.Position + ((0.5 - last.Position) * away);
    }

    /// <summary>The window's centre at <paramref name="t"/> (linear between keys, held at both ends).</summary>
    public static (double X, double Y) Sample(IReadOnlyList<ReframeKey> keys, double t)
    {
        if (keys.Count == 0)
        {
            return (0.5, 0.5);
        }

        if (t <= keys[0].T)
        {
            return (keys[0].X, keys[0].Y);
        }

        if (t >= keys[^1].T)
        {
            return (keys[^1].X, keys[^1].Y);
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
        var k = b.T - a.T <= 1e-9 ? 0 : (t - a.T) / (b.T - a.T);
        return (a.X + ((b.X - a.X) * k), a.Y + ((b.Y - a.Y) * k));
    }
}
