namespace Muninn.Analysis.Erase.Video;

/// <summary>How the picture of one frame sits on the reference picture (the frame the clean plate is built in): a point of the reference at <c>(x, y)</c> is at <see cref="ToFrame"/> in frame <c>i</c>.</summary>
public interface IFrameWarp
{
    int Count { get; }

    /// <summary>False when the alignment of frame <paramref name="frame"/> could not be trusted (the plate leaves it out).</summary>
    bool Usable(int frame);

    (double X, double Y) ToFrame(int frame, double x, double y);

    (double X, double Y) ToReference(int frame, double x, double y);

    /// <summary>True when every frame is the reference (a locked-off camera): the plate can take a faster path.</summary>
    bool IsIdentity { get; }
}

/// <summary>The v3 camera model: a translation per frame (a point at p on the reference is at p + shift[i] on frame i).</summary>
public sealed class TranslationWarp : IFrameWarp
{
    private readonly (double X, double Y)[] _shift;

    public TranslationWarp((double X, double Y)[] shift)
    {
        _shift = shift;
        IsIdentity = shift.All(s => Math.Abs(s.X) < 1e-9 && Math.Abs(s.Y) < 1e-9);
    }

    public int Count => _shift.Length;

    public bool IsIdentity { get; }

    public bool Usable(int frame)
    {
        return true;
    }

    public (double X, double Y) ToFrame(int frame, double x, double y)
    {
        return (x + _shift[frame].X, y + _shift[frame].Y);
    }

    public (double X, double Y) ToReference(int frame, double x, double y)
    {
        return (x - _shift[frame].X, y - _shift[frame].Y);
    }
}

/// <summary>A projective model per frame (3x3 homography, row-major, mapping reference to frame): follows zoom, rotation and perspective as well as translation.</summary>
public sealed class HomographyWarp : IFrameWarp
{
    private readonly double[][] _forward;
    private readonly double[][] _inverse;
    private readonly bool[] _usable;

    public HomographyWarp(IReadOnlyList<double[]> matrices, IReadOnlyList<bool>? usable = null)
    {
        _forward = matrices.Select(m => Normalise(m)).ToArray();
        _inverse = _forward.Select(Invert).ToArray();
        _usable = usable?.ToArray() ?? Enumerable.Repeat(true, _forward.Length).ToArray();
        IsIdentity = _forward.All(m => Math.Abs(m[0] - 1) < 1e-9 && Math.Abs(m[4] - 1) < 1e-9 && Math.Abs(m[2]) < 1e-9 && Math.Abs(m[5]) < 1e-9 && Math.Abs(m[1]) < 1e-9 && Math.Abs(m[3]) < 1e-9 && Math.Abs(m[6]) < 1e-12 && Math.Abs(m[7]) < 1e-12);
    }

    public int Count => _forward.Length;

    public bool IsIdentity { get; }

    public bool Usable(int frame)
    {
        return _usable[frame];
    }

    public (double X, double Y) ToFrame(int frame, double x, double y)
    {
        return Apply(_forward[frame], x, y);
    }

    public (double X, double Y) ToReference(int frame, double x, double y)
    {
        return Apply(_inverse[frame], x, y);
    }

    /// <summary>The same model for pictures <paramref name="scale"/> times bigger (the analysis pictures are smaller than the source frames).</summary>
    public HomographyWarp Scaled(double scale)
    {
        // S H S^-1 with S = diag(scale, scale, 1)
        var scaled = _forward.Select(m => new[] { m[0], m[1], m[2] * scale, m[3], m[4], m[5] * scale, m[6] / scale, m[7] / scale, m[8] }).ToList();
        return new HomographyWarp(scaled, _usable);
    }

    public double[] Matrix(int frame)
    {
        return (double[])_forward[frame].Clone();
    }

    private static (double X, double Y) Apply(double[] m, double x, double y)
    {
        var d = (m[6] * x) + (m[7] * y) + m[8];
        if (Math.Abs(d) < 1e-12)
        {
            d = 1e-12;
        }

        return (((m[0] * x) + (m[1] * y) + m[2]) / d, ((m[3] * x) + (m[4] * y) + m[5]) / d);
    }

    private static double[] Normalise(double[] m)
    {
        var s = Math.Abs(m[8]) < 1e-12 ? 1 : m[8];
        return m.Select(v => v / s).ToArray();
    }

    private static double[] Invert(double[] m)
    {
        var a = m[0];
        var b = m[1];
        var c = m[2];
        var d = m[3];
        var e = m[4];
        var f = m[5];
        var g = m[6];
        var h = m[7];
        var i = m[8];
        var det = (a * ((e * i) - (f * h))) - (b * ((d * i) - (f * g))) + (c * ((d * h) - (e * g)));
        if (Math.Abs(det) < 1e-18)
        {
            return new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        }

        var r = new[]
        {
            (e * i) - (f * h), (c * h) - (b * i), (b * f) - (c * e),
            (f * g) - (d * i), (a * i) - (c * g), (c * d) - (a * f),
            (d * h) - (e * g), (b * g) - (a * h), (a * e) - (b * d),
        };
        return Normalise(r.Select(v => v / det).ToArray());
    }
}
