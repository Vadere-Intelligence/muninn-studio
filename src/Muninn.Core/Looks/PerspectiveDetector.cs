namespace Muninn.Core.Looks;

/// <summary>What «Automático» found: the slider values to apply and how much to trust them.</summary>
/// <param name="Vertical">The vertical keystone slider (-1..1) that makes the converging verticals parallel.</param>
/// <param name="Straighten">Degrees clockwise for the straighten slider: the roll that is left once the verticals are parallel, or the horizon's tilt.</param>
/// <param name="Confidence">0..1, the share of the length of the near-vertical lines that ends up vertical (0 when nothing was found).</param>
/// <param name="Reason">Why nothing was applied (<c>noLines</c>, <c>alreadyStraight</c>, <c>unsure</c>), or null.</param>
public sealed record PerspectiveEstimate(double Vertical, double Straighten, double Confidence, int VerticalLines, int HorizonLines, bool HorizonFound, bool Applicable, string? Reason)
{
    public static PerspectiveEstimate None(string reason, int vertical = 0, int horizon = 0) => new(0, 0, 0, vertical, horizon, false, false, reason);
}

/// <summary>
/// Finds the keystone and the roll of a photo from its straight lines (<see cref="LineDetector"/>): the near-vertical ones are the edges of buildings and doors that
/// converge when the camera was tilted up or down, so the vertical slider is searched until they are parallel again, and what is left over (a roll) goes to the
/// straighten angle. A clear horizon (long, consistent near-horizontal lines) gives the roll when the verticals do not. Works on a grey copy of the photo, about 640 px.
/// </summary>
public static class PerspectiveDetector
{
    /// <summary>Largest roll «Automático» will correct by itself; more than this is probably on purpose.</summary>
    public const double MaxRoll = 8;

    /// <summary>Fewest lines that must agree, and the share of the picture's width they must be spread over: a fan of lines has to be seen from one side of the picture to the other (a waterfall or a striped cushion is not a building).</summary>
    private const int MinSupportLines = 3;

    /// <summary>Share of the near-vertical length that must end up within a degree of vertical before the verticals are trusted: a wrong correction is worse than none.</summary>
    private const double MinConfidence = 0.7;

    private const double MinSupportSpread = 0.35;

    /// <summary>The agreeing lines add up to at least this much of the picture's short side, and the longest one is at least this long (a building's edges run a good part of the picture; the stripes of a cushion do not).</summary>
    private const double MinSupportLength = 0.9;

    private const double MinLongest = 0.25;

    private const double VerticalWindow = 28;
    private const double HorizonWindow = 22;
    private const double InlierDegrees = 1.0;
    private const double Truncate = 3.0;

    /// <summary>
    /// The estimate for the picture as the look shows it: the photo is first turned clockwise by <paramref name="rotateDegrees"/> (the look's quarter turns),
    /// because the sliders work on the turned picture (its verticals are the ones to level), not on the file as it was shot.
    /// </summary>
    public static PerspectiveEstimate Analyze(float[] gray, int w, int h, int rotateDegrees)
    {
        var (turned, tw, th) = Turn(gray, w, h, rotateDegrees);
        return Analyze(turned, tw, th);
    }

    /// <summary>The grey picture turned clockwise by a multiple of 90 degrees (any other value counts as no turn). Returns the new pixels and size.</summary>
    public static (float[] Gray, int Width, int Height) Turn(float[] gray, int w, int h, int degrees)
    {
        var steps = (((degrees % 360) + 360) % 360) / 90;
        if (degrees % 90 != 0 || steps == 0)
        {
            return (gray, w, h);
        }

        var odd = steps % 2 == 1;
        var nw = odd ? h : w;
        var nh = odd ? w : h;
        var result = new float[gray.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var (tx, ty) = steps switch
                {
                    1 => (h - 1 - y, x),
                    2 => (w - 1 - x, h - 1 - y),
                    _ => (y, w - 1 - x),
                };
                result[(ty * nw) + tx] = gray[(y * w) + x];
            }
        }

        return (result, nw, nh);
    }

    public static PerspectiveEstimate Analyze(float[] gray, int w, int h)
    {
        return Estimate(LineDetector.Detect(gray, w, h), w, h);
    }

    public static PerspectiveEstimate Estimate(IReadOnlyList<LineSegment> lines, int w, int h)
    {
        var aspect = (double)w / h;
        var vertical = lines.Where(l => Math.Abs(l.AngleFromVertical) <= VerticalWindow).Select(l => Normalise(l, w, h)).ToList();
        var horizontal = lines.Where(l => Math.Abs(l.AngleFromVertical) >= 90 - HorizonWindow).Select(l => Normalise(l, w, h)).ToList();
        var verticalLength = vertical.Sum(l => l.Weight);
        var enough = vertical.Count >= 2 && verticalLength >= 0.55 * Math.Min(w, h);

        double kv = 0;
        double rollVertical = 0;
        var confidence = 0.0;
        if (enough)
        {
            var (bestV, bestRoll, bestShare) = Search(vertical, aspect);
            var (_, baseRoll, baseShare) = Evaluate(vertical, aspect, 0);
            // Only when the keystone really makes the lines more alike than the plain roll does.
            if (bestShare > baseShare + 0.1 && bestShare >= 0.55)
            {
                kv = bestV;
                rollVertical = bestRoll;
                confidence = bestShare;
            }
            else
            {
                rollVertical = baseRoll;
                confidence = baseShare;
            }
        }

        var g = new Geometry(kv, 0, 0);
        var (horizonTilt, horizonLength, horizonShare) = Horizon(horizontal, g, aspect, w);
        var horizonClear = horizontal.Count >= 1 && horizonLength >= 0.4 * w && horizonShare >= 0.6 && Math.Abs(horizonTilt) <= HorizonWindow;
        var verticalClear = enough && confidence >= MinConfidence && Supported(vertical, aspect, kv, rollVertical, Math.Min(w, h));

        double roll;
        if (verticalClear && horizonClear)
        {
            roll = Math.Abs(rollVertical - horizonTilt) <= 3
                ? ((rollVertical * verticalLength) + (horizonTilt * horizonLength)) / (verticalLength + horizonLength)
                : (verticalLength >= horizonLength ? rollVertical : horizonTilt);
        }
        else if (verticalClear)
        {
            roll = rollVertical;
        }
        else if (horizonClear)
        {
            roll = horizonTilt;
        }
        else
        {
            return PerspectiveEstimate.None(vertical.Count + horizontal.Count == 0 ? "noLines" : "unsure", vertical.Count, horizontal.Count);
        }

        var slider = Math.Round(-kv / PerspectiveMath.KvScale, 2);
        if (!verticalClear)
        {
            slider = 0;
        }

        roll = Math.Abs(roll) > MaxRoll ? 0 : Math.Round(roll, 1);
        if (Math.Abs(slider) < 0.02 && Math.Abs(roll) < 0.5)
        {
            return new PerspectiveEstimate(0, 0, confidence, vertical.Count, horizontal.Count, horizonClear, false, "alreadyStraight");
        }

        return new PerspectiveEstimate(Math.Clamp(slider, -1, 1), roll, Math.Round(confidence, 2), vertical.Count, horizontal.Count, horizonClear, true, null);
    }

    /// <summary>True when enough of the lines that agree after the correction are spread across the picture.</summary>
    private static bool Supported(List<Line> lines, double aspect, double kv, double roll, double shortSide)
    {
        var centres = new List<double>();
        double total = 0;
        double longest = 0;
        foreach (var l in lines)
        {
            if (Deviation(l, kv, aspect) is { } d && Math.Abs(d - roll) <= InlierDegrees)
            {
                centres.Add((l.X1 + l.X2) / 2);
                total += l.Weight;
                longest = Math.Max(longest, l.Weight);
            }
        }

        return centres.Count >= MinSupportLines && centres.Max() - centres.Min() >= MinSupportSpread && total >= MinSupportLength * shortSide && longest >= MinLongest * shortSide;
    }

    private readonly record struct Line(double X1, double Y1, double X2, double Y2, double Weight);

    private static Line Normalise(LineSegment l, int w, int h)
    {
        return new Line((l.X1 / w) - 0.5, (l.Y1 / h) - 0.5, (l.X2 / w) - 0.5, (l.Y2 / h) - 0.5, l.Length);
    }

    /// <summary>Degrees a near-vertical line is turned from vertical (clockwise) after the keystone <paramref name="kv"/>; null when it is beyond the vanishing line.</summary>
    private static double? Deviation(Line l, double kv, double aspect)
    {
        var g = new Geometry(kv, 0, 0);
        if (PerspectiveMath.ToOutput(l.X1, l.Y1, g) is not { } a || PerspectiveMath.ToOutput(l.X2, l.Y2, g) is not { } b)
        {
            return null;
        }

        var dx = (b.X - a.X) * aspect;
        var dy = b.Y - a.Y;
        var deg = Math.Atan2(dx, dy) * 180 / Math.PI;
        while (deg > 90)
        {
            deg -= 180;
        }

        while (deg <= -90)
        {
            deg += 180;
        }

        return deg;
    }

    /// <summary>The roll (weighted median deviation), the share of the length within a degree of it and the truncated cost for one keystone.</summary>
    private static (double Cost, double Roll, double Share) Evaluate(List<Line> lines, double aspect, double kv)
    {
        var dev = new List<(double Deg, double Weight)>();
        foreach (var l in lines)
        {
            if (Deviation(l, kv, aspect) is { } d)
            {
                dev.Add((d, l.Weight));
            }
        }

        if (dev.Count == 0)
        {
            return (double.MaxValue, 0, 0);
        }

        var total = dev.Sum(d => d.Weight);
        var roll = WeightedMedian(dev);
        var cost = dev.Sum(d => d.Weight * Math.Min((d.Deg - roll) * (d.Deg - roll), Truncate * Truncate));
        var inliers = dev.Where(d => Math.Abs(d.Deg - roll) <= InlierDegrees).Sum(d => d.Weight);
        return (cost / total, roll, inliers / total);
    }

    private static (double Kv, double Roll, double Share) Search(List<Line> lines, double aspect)
    {
        var best = (Cost: double.MaxValue, Kv: 0.0, Roll: 0.0, Share: 0.0);
        // The slider runs -1..1; a mild preference for the smaller correction breaks ties between equally good fits.
        for (var step = -100; step <= 100; step++)
        {
            var v = step / 100.0;
            var kv = -v * PerspectiveMath.KvScale;
            var (cost, roll, share) = Evaluate(lines, aspect, kv);
            if (cost == double.MaxValue)
            {
                continue;
            }

            var total = cost + (0.05 * v * v) - (4 * share);
            if (total < best.Cost)
            {
                best = (total, kv, roll, share);
            }
        }

        return (best.Kv, best.Roll, best.Share);
    }

    /// <summary>The tilt of the horizon (degrees clockwise to level it: the straighten value), the length of the lines that agree and their share.</summary>
    private static (double Tilt, double Length, double Share) Horizon(List<Line> lines, Geometry g, double aspect, int w)
    {
        var tilts = new List<(double Deg, double Weight)>();
        foreach (var l in lines)
        {
            if (PerspectiveMath.ToOutput(l.X1, l.Y1, g) is not { } a || PerspectiveMath.ToOutput(l.X2, l.Y2, g) is not { } b)
            {
                continue;
            }

            var dx = (b.X - a.X) * aspect;
            var dy = b.Y - a.Y;
            var deg = Math.Atan2(dy, dx) * 180 / Math.PI;
            while (deg > 90)
            {
                deg -= 180;
            }

            while (deg <= -90)
            {
                deg += 180;
            }

            // A line that runs down to the right (dy > 0) is to be turned back anticlockwise: the straighten value is minus its angle.
            tilts.Add((-deg, l.Weight));
        }

        if (tilts.Count == 0)
        {
            return (0, 0, 0);
        }

        var total = tilts.Sum(t => t.Weight);
        var median = WeightedMedian(tilts);
        var agree = tilts.Where(t => Math.Abs(t.Deg - median) <= 1.2).ToList();
        var length = agree.Sum(t => t.Weight);
        var tilt = length > 0 ? agree.Sum(t => t.Deg * t.Weight) / length : median;
        return (tilt, length, length / total);
    }

    private static double WeightedMedian(List<(double Deg, double Weight)> values)
    {
        var sorted = values.OrderBy(v => v.Deg).ToList();
        var half = sorted.Sum(v => v.Weight) / 2;
        double run = 0;
        foreach (var v in sorted)
        {
            run += v.Weight;
            if (run >= half)
            {
                return v.Deg;
            }
        }

        return sorted[^1].Deg;
    }
}
