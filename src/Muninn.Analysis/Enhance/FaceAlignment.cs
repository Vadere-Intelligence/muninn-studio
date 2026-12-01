namespace Muninn.Analysis.Enhance;

/// <summary>A similarity transform (rotation, uniform scale, translation): <c>dst = [A -B; B A] * src + (Tx, Ty)</c>.</summary>
public readonly record struct Similarity(double A, double B, double Tx, double Ty)
{
    public static Similarity Identity => new(1, 0, 0, 0);

    public double Scale => Math.Sqrt((A * A) + (B * B));

    /// <summary>Rotation in radians (counter-clockwise in a y-up frame, clockwise on screen).</summary>
    public double Angle => Math.Atan2(B, A);

    public (double X, double Y) Apply(double x, double y)
    {
        return ((A * x) - (B * y) + Tx, (B * x) + (A * y) + Ty);
    }

    public Similarity Inverse()
    {
        var det = Math.Max((A * A) + (B * B), 1e-18);
        var ia = A / det;
        var ib = -B / det;
        return new Similarity(ia, ib, -((ia * Tx) - (ib * Ty)), -((ib * Tx) + (ia * Ty)));
    }

    /// <summary>Least-squares similarity (Umeyama) mapping the points <paramref name="src"/> onto <paramref name="dst"/>, both as x0,y0,x1,y1...</summary>
    public static Similarity Fit(ReadOnlySpan<double> src, ReadOnlySpan<double> dst)
    {
        var n = Math.Min(src.Length, dst.Length) / 2;
        if (n < 2)
        {
            throw new ArgumentException("At least two point pairs are needed.");
        }

        double mxs = 0, mys = 0, mxd = 0, myd = 0;
        for (var i = 0; i < n; i++)
        {
            mxs += src[2 * i];
            mys += src[(2 * i) + 1];
            mxd += dst[2 * i];
            myd += dst[(2 * i) + 1];
        }

        mxs /= n;
        mys /= n;
        mxd /= n;
        myd /= n;
        double dot = 0, cross = 0, norm = 0;
        for (var i = 0; i < n; i++)
        {
            var xs = src[2 * i] - mxs;
            var ys = src[(2 * i) + 1] - mys;
            var xd = dst[2 * i] - mxd;
            var yd = dst[(2 * i) + 1] - myd;
            dot += (xs * xd) + (ys * yd);
            cross += (xs * yd) - (ys * xd);
            norm += (xs * xs) + (ys * ys);
        }

        var a = dot / Math.Max(norm, 1e-12);
        var b = cross / Math.Max(norm, 1e-12);
        return new Similarity(a, b, mxd - ((a * mxs) - (b * mys)), myd - ((b * mxs) + (a * mys)));
    }
}

/// <summary>The FFHQ 512 face template GFPGAN was trained with, and the soft mask used to paste a restored face back.</summary>
public static class FaceAlignment
{
    public const int CropSize = 512;

    /// <summary>Eye (image left), eye (image right), nose tip, mouth corner (image left), mouth corner (image right): the same order as YuNet's landmarks.</summary>
    public static readonly double[] Ffhq512 =
    {
        192.98138, 239.94708,
        318.90277, 240.1936,
        256.63416, 314.01935,
        201.26117, 371.41043,
        313.08905, 371.15118,
    };

    /// <summary>Transform from image pixels to the 512x512 crop for a face whose 5 landmarks are given in image pixels.</summary>
    public static Similarity ToCrop(ReadOnlySpan<double> landmarksPx)
    {
        return Similarity.Fit(landmarksPx, Ffhq512);
    }

    /// <summary>Weight 0..1 of the restored face at crop coordinates (u, v): 1 over the face, fading to 0 towards the border of the crop.</summary>
    public static double MaskWeight(double u, double v)
    {
        // A rounded super-ellipse around the face (the template puts the eyes at y 240 and the mouth at y 371), with a wide soft edge.
        var du = Math.Abs(u - 256) / 232;
        var dv = Math.Abs(v - 292) / 236;
        var d = Math.Pow(Math.Pow(du, 4) + Math.Pow(dv, 4), 0.25);
        var t = Math.Clamp((1 - d) / 0.28, 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>Size in pixels of the crop's square footprint in the photo (how many photo pixels one crop pixel covers is 1 / this scale).</summary>
    public static double EyeDistance(ReadOnlySpan<double> landmarksPx)
    {
        return Math.Sqrt(Math.Pow(landmarksPx[2] - landmarksPx[0], 2) + Math.Pow(landmarksPx[3] - landmarksPx[1], 2));
    }
}
