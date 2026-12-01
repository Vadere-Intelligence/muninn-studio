using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;

namespace Muninn.Analysis.Enhance;

/// <summary>One eye found by YuNet: centre (0..1 of the upright image), radius as a fraction of the image height, and whether the pupil looks red.</summary>
public sealed record EyeCandidate(double X, double Y, double R, bool Red);

/// <summary>
/// Red-eye detection: the eyes come from the 5 landmarks YuNet already gives for every face; around each one the pixels that are strongly
/// red (red far above green and blue) are counted. A compact cluster of them is a red pupil.
/// </summary>
public static class RedEyeDetector
{
    /// <summary>The correction fades from the full radius of the spot to 0.55 of it, so the spot is drawn about 1.7 times the pupil.</summary>
    private const double PupilToSpot = 1.7;

    /// <summary>Pupil radius as a fraction of the distance between the eyes (a human pupil is about 0.05 to 0.09).</summary>
    private const double DefaultPupil = 0.07;

    /// <summary>How red a pixel is steps: 0.55 catches dim red pupils, 0.7 and 0.82 separate them from reddish skin.</summary>
    private static readonly double[] Strictness = { 0.55, 0.7, 0.82 };

    public static bool IsRedPixel(int r, int g, int b, double minRedness = 0.55)
    {
        var top = Math.Max(g, b);
        return r >= 70 && ((double)(r - top) / (r + 1)) >= minRedness;
    }

    public static List<EyeCandidate> Analyze(RgbImage image, IReadOnlyList<DetectedFace> faces)
    {
        var result = new List<EyeCandidate>();
        foreach (var face in faces)
        {
            if (face.Landmarks.Length < 4)
            {
                continue;
            }

            var eyes = new[]
            {
                (X: face.Landmarks[0] * image.Width, Y: face.Landmarks[1] * image.Height),
                (X: face.Landmarks[2] * image.Width, Y: face.Landmarks[3] * image.Height),
            };
            var distance = Math.Sqrt(Math.Pow(eyes[1].X - eyes[0].X, 2) + Math.Pow(eyes[1].Y - eyes[0].Y, 2));
            if (distance < 8)
            {
                continue;
            }

            foreach (var eye in eyes)
            {
                result.Add(Measure(image, eye.X, eye.Y, distance));
            }
        }

        return result;
    }

    private static EyeCandidate Measure(RgbImage image, double cx, double cy, double eyeDistance)
    {
        foreach (var strictness in Strictness)
        {
            if (FindBlob(image, cx, cy, eyeDistance, strictness) is { } blob)
            {
                return new EyeCandidate(blob.Mx / image.Width, blob.My / image.Height, Radius(Math.Sqrt(blob.Area / Math.PI), image.Height), true);
            }
        }

        return new EyeCandidate(cx / image.Width, cy / image.Height, Radius(eyeDistance * DefaultPupil, image.Height), false);
    }

    private static (double Area, double Mx, double My)? FindBlob(RgbImage image, double cx, double cy, double eyeDistance, double strictness)
    {
        var window = Math.Max(3, eyeDistance * 0.24);
        var x0 = Math.Max(0, (int)Math.Floor(cx - window));
        var x1 = Math.Min(image.Width - 1, (int)Math.Ceiling(cx + window));
        var y0 = Math.Max(0, (int)Math.Floor(cy - window));
        var y1 = Math.Min(image.Height - 1, (int)Math.Ceiling(cy + window));
        var w = x1 - x0 + 1;
        var h = y1 - y0 + 1;
        var red = new bool[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (Math.Pow(x0 + x - cx, 2) + Math.Pow(y0 + y - cy, 2) > window * window)
                {
                    continue;
                }

                var i = (((y0 + y) * image.Width) + x0 + x) * 3;
                red[(y * w) + x] = IsRedPixel(image.Data[i], image.Data[i + 1], image.Data[i + 2], strictness);
            }
        }

        // The pupil is the biggest compact blob of red pixels; red skin or lips make ragged, elongated ones.
        var minPupil = Math.Max(1.5, eyeDistance * 0.02);
        var minArea = Math.PI * minPupil * minPupil;
        var seen = new bool[w * h];
        (double Area, double Mx, double My)? best = null;
        var stack = new Stack<int>();
        for (var start = 0; start < red.Length; start++)
        {
            if (!red[start] || seen[start])
            {
                continue;
            }

            double area = 0, sx = 0, sy = 0;
            int minX = w, maxX = 0, minY = h, maxY = 0;
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                var k = stack.Pop();
                var px = k % w;
                var py = k / w;
                area++;
                sx += px;
                sy += py;
                minX = Math.Min(minX, px);
                maxX = Math.Max(maxX, px);
                minY = Math.Min(minY, py);
                maxY = Math.Max(maxY, py);
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = px + dx;
                        var ny = py + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        {
                            continue;
                        }

                        var n = (ny * w) + nx;
                        if (red[n] && !seen[n])
                        {
                            seen[n] = true;
                            stack.Push(n);
                        }
                    }
                }
            }

            var bw = maxX - minX + 1;
            var bh = maxY - minY + 1;
            var pupilRadius = Math.Sqrt(area / Math.PI);
            var round = bw <= bh * 2.2 && bh <= bw * 2.2 && area >= bw * bh * 0.5;
            if (area >= minArea && round && pupilRadius <= eyeDistance * 0.16 && (best is null || area > best.Value.Area))
            {
                best = (area, x0 + (sx / area) + 0.5, y0 + (sy / area) + 0.5);
            }
        }

        return best;
    }

    private static double Radius(double pupilPx, int imageHeight)
    {
        return Math.Round(Math.Max(pupilPx * PupilToSpot, 2.5) / imageHeight, 5);
    }
}
