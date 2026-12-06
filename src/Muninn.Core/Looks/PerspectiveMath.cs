using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>The three coefficients of the geometry: the homography's <c>Kv</c> and <c>Kh</c> and the lens term <c>Kd</c>. All zero = no correction.</summary>
public readonly record struct Geometry(double Kv, double Kh, double Kd)
{
    public static readonly Geometry None = new(0, 0, 0);

    public bool IsNeutral => Kv == 0 && Kh == 0 && Kd == 0;
}

/// <summary>The zoom and the shift of the window (fractions of the picture, along the rotated axes) that fill the frame with the corrected picture.</summary>
public readonly record struct GeometryFit(double Zoom, double Tx, double Ty);

/// <summary>
/// Perspective correction and lens distortion, the maths behind <see cref="PerspectiveFix"/>. The renderer's shader (renderer/src/geometry.ts) does the same
/// thing per pixel; keep both identical (the tests feed the two the same cases).
/// <para>
/// Coordinates are those of the picture after the quarter turns, centred and normalised: x and y in -0.5..0.5 (y down), <c>aspect</c> = width / height.
/// Output to source: <c>D = 1 + kv * y + kh * x</c>, <c>(sx, sy) = (x, y) / D</c> (a homography, so straight lines stay straight), then the radial lens term
/// <c>(sx, sy) *= 1 + kd * rho2</c> with <c>rho2</c> = 0 in the middle and 1 in the corners.
/// </para>
/// </summary>
public static class PerspectiveMath
{
    public const double KvScale = 0.7;
    public const double KhScale = 0.7;
    public const double KdScale = 0.3;

    /// <summary>Smallest denominator the homography keeps: below it the point is treated as outside the picture.</summary>
    public const double MinDenominator = 0.05;

    private const int EdgeSamples = 48;
    private const double MaxZoom = 4;
    private const int BisectionSteps = 22;

    public static Geometry Resolve(PerspectiveFix? fix)
    {
        if (fix is null)
        {
            return Geometry.None;
        }

        // Stretching the top (vertical > 0) means reading a narrower strip of the source there: a denominator above 1, so kv is negative.
        return new Geometry(-Clamp(fix.Vertical) * KvScale, -Clamp(fix.Horizontal) * KhScale, Clamp(fix.Distortion) * KdScale);
    }

    /// <summary>True when the fix changes nothing.</summary>
    public static bool IsNeutral(PerspectiveFix? fix) => Resolve(fix).IsNeutral;

    /// <summary>Where an output point is read from in the source; null when it falls on the far side of the vanishing line.</summary>
    public static (double X, double Y)? ToSource(double x, double y, Geometry g, double aspect)
    {
        var d = 1 + (g.Kv * y) + (g.Kh * x);
        if (d < MinDenominator)
        {
            return null;
        }

        var sx = x / d;
        var sy = y / d;
        if (g.Kd != 0)
        {
            var rho2 = (((sx * aspect) * (sx * aspect)) + (sy * sy)) / (((aspect * aspect) + 1) / 4);
            var f = 1 + (g.Kd * rho2);
            sx *= f;
            sy *= f;
        }

        return (sx, sy);
    }

    /// <summary>The homography's inverse (no lens term): where a source point ends up in the corrected picture.</summary>
    public static (double X, double Y)? ToOutput(double sx, double sy, Geometry g)
    {
        var d = 1 - (g.Kv * sy) - (g.Kh * sx);
        if (d < MinDenominator)
        {
            return null;
        }

        return (sx / d, sy / d);
    }

    /// <summary>Zoom of the plain straighten angle (the closed form the renderer always used).</summary>
    public static double StraightenZoom(double angleDeg, double w, double h)
    {
        var a = Math.Abs(angleDeg * Math.PI / 180);
        var longRatio = Math.Max(w / h, h / w);
        return Math.Cos(a) + (Math.Sin(a) * longRatio);
    }

    /// <summary>
    /// How to place the corrected picture so that every pixel of the output frame lies inside the source once the straighten angle, the perspective and the lens
    /// correction are applied (<paramref name="w"/> and <paramref name="h"/> = size of the picture after the quarter turns): the smallest zoom, and the shift of the
    /// window that lets it be smallest (a keystone leaves a trapezoid of valid picture, and a frame that sits where it is widest needs less zoom). Exactly the old
    /// straighten zoom and no shift when the geometry is neutral. The search is deterministic and mirrored in <c>geometryFit</c> of renderer/src/geometry.ts.
    /// </summary>
    public static GeometryFit Fit(double angleDeg, Geometry g, double w, double h)
    {
        if (g.IsNeutral)
        {
            return new GeometryFit(StraightenZoom(angleDeg, w, h), 0, 0);
        }

        var border = new List<(double X, double Y)>();
        for (var i = 0; i <= EdgeSamples; i++)
        {
            var t = ((double)i / EdgeSamples) - 0.5;
            border.Add((t, -0.5));
            border.Add((t, 0.5));
            border.Add((-0.5, t));
            border.Add((0.5, t));
        }

        var best = new GeometryFit(ZoomForShift(angleDeg, g, w, h, 0, 0, border), 0, 0);
        foreach (var (step, half) in new[] { (0.1, 3), (0.025, 2), (0.006, 2) })
        {
            var cx = best.Tx;
            var cy = best.Ty;
            for (var iy = -half; iy <= half; iy++)
            {
                for (var ix = -half; ix <= half; ix++)
                {
                    var tx = cx + (ix * step);
                    var ty = cy + (iy * step);
                    if (Math.Abs(tx) > 0.35 || Math.Abs(ty) > 0.35 || (ix == 0 && iy == 0))
                    {
                        continue;
                    }

                    var z = ZoomForShift(angleDeg, g, w, h, tx, ty, border);
                    if (z < best.Zoom - 1e-6)
                    {
                        best = new GeometryFit(z, tx, ty);
                    }
                }
            }
        }

        return best;
    }

    /// <summary>The zoom of <see cref="Fit"/>.</summary>
    public static double Zoom(double angleDeg, Geometry g, double w, double h) => Fit(angleDeg, g, w, h).Zoom;

    private static double ZoomForShift(double angleDeg, Geometry g, double w, double h, double tx, double ty, List<(double X, double Y)> border)
    {
        var aspect = w / h;
        var a = angleDeg * Math.PI / 180;
        var c = Math.Cos(a);
        var s = Math.Sin(a);

        bool Fits(double z)
        {
            foreach (var (ox, oy) in border)
            {
                var px = ox * w / z;
                var py = oy * h / z;
                var rx = (((c * px) + (s * py)) / w) + tx;
                var ry = (((-s * px) + (c * py)) / h) + ty;
                if (ToSource(rx, ry, g, aspect) is not { } src || Math.Abs(src.X) > 0.5 + 1e-6 || Math.Abs(src.Y) > 0.5 + 1e-6)
                {
                    return false;
                }
            }

            return true;
        }

        if (Fits(1))
        {
            return 1;
        }

        if (!Fits(MaxZoom))
        {
            return MaxZoom;
        }

        double lo = 1;
        var hi = MaxZoom;
        for (var i = 0; i < BisectionSteps; i++)
        {
            var mid = (lo + hi) / 2;
            if (Fits(mid))
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return hi;
    }

    /// <summary>
    /// Where a point of the source picture lands in the output frame once the homography (no lens term), the straighten angle and the zoom are applied,
    /// both in normalised, centred coordinates of the picture after the quarter turns. Null when the point is beyond the vanishing line.
    /// </summary>
    public static (double X, double Y)? SourceToOutput(double sx, double sy, Geometry g, double angleDeg, double zoom, double w, double h)
    {
        if (ToOutput(sx, sy, g) is not { } r)
        {
            return null;
        }

        var a = angleDeg * Math.PI / 180;
        var c = Math.Cos(a);
        var s = Math.Sin(a);
        // The shader undoes the straighten with P' = R(a) P / zoom, so the way forward is P = zoom * R(-a) P'.
        var px = r.X * w;
        var py = r.Y * h;
        var ox = zoom * ((c * px) - (s * py)) / w;
        var oy = zoom * ((s * px) + (c * py)) / h;
        return (ox, oy);
    }

    private static double Clamp(double? v)
    {
        return v is { } x && double.IsFinite(x) ? Math.Clamp(x, -1, 1) : 0;
    }
}
