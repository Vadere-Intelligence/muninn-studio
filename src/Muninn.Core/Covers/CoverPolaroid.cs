using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>One instant photo of the stack: which picture, where its middle is, how wide, how tilted. The list is in drawing order (the last one is on top).</summary>
public sealed record PolaroidSpot(int Pic, float Cx, float Cy, float FrameW, float Angle)
{
    public float FrameH => FrameW * 1.2f;

    public float Border => FrameW * 0.06f;

    /// <summary>The picture inside the frame, in the frame's own coordinates (origin at the middle of the frame, before it is tilted).</summary>
    public SKRect Photo
    {
        get
        {
            var photo = FrameW - (2 * Border);
            return new SKRect(-FrameW / 2 + Border, -FrameH / 2 + Border, (-FrameW / 2) + Border + photo, (-FrameH / 2) + Border + photo);
        }
    }

    public SKPoint ToCanvas(float x, float y)
    {
        var rad = Angle * Math.PI / 180;
        var cos = (float)Math.Cos(rad);
        var sin = (float)Math.Sin(rad);
        return new SKPoint(Cx + (x * cos) - (y * sin), Cy + (x * sin) + (y * cos));
    }

    public SKPoint ToLocal(SKPoint p)
    {
        var rad = -Angle * Math.PI / 180;
        var cos = (float)Math.Cos(rad);
        var sin = (float)Math.Sin(rad);
        var dx = p.X - Cx;
        var dy = p.Y - Cy;
        return new SKPoint((dx * cos) - (dy * sin), (dx * sin) + (dy * cos));
    }

    /// <summary>The frame's four corners on the canvas (the shadow is not counted).</summary>
    public SKPoint[] Corners() => new[] { ToCanvas(-FrameW / 2, -FrameH / 2), ToCanvas(FrameW / 2, -FrameH / 2), ToCanvas(FrameW / 2, FrameH / 2), ToCanvas(-FrameW / 2, FrameH / 2) };

    public bool Contains(SKPoint p)
    {
        var l = ToLocal(p);
        return Math.Abs(l.X) <= FrameW / 2 && Math.Abs(l.Y) <= FrameH / 2;
    }
}

/// <summary>Where the prints of the polaroid style go: no print may hide a face of another one, and on a disc none may touch the hole.</summary>
public static class CoverPolaroid
{
    /// <summary>The faces of a picture where they fall in a print (canvas units), grown a little for hair and chin.</summary>
    public static List<SKRect> FacesInPrint(CoverImage image, PolaroidSpot spot)
    {
        var photo = spot.Photo;
        var crop = CoverPainter.AutoCrop(image, 0).Crop;
        return CoverPainter.FaceBoxes(image, crop, photo, 0.1);
    }

    /// <summary>The largest share (0..1) of any face that the prints drawn after its own cover.</summary>
    public static double CoveredFaces(IReadOnlyList<PolaroidSpot> spots, IReadOnlyList<CoverImage> pics)
    {
        var worst = 0.0;
        for (var a = 0; a < spots.Count; a++)
        {
            foreach (var face in FacesInPrint(pics[spots[a].Pic], spots[a]))
            {
                const int n = 7;
                for (var b = a + 1; b < spots.Count; b++)
                {
                    var hidden = 0;
                    for (var i = 0; i < n; i++)
                    {
                        for (var j = 0; j < n; j++)
                        {
                            var p = spots[a].ToCanvas(face.Left + ((i + 0.5f) / n * face.Width), face.Top + ((j + 0.5f) / n * face.Height));
                            if (spots[b].Contains(p))
                            {
                                hidden++;
                            }
                        }
                    }

                    worst = Math.Max(worst, hidden / (double)(n * n));
                }
            }
        }

        return worst;
    }

    /// <summary>The distance from the middle of a disc to the nearest point of a print's frame (0 when the middle is inside it).</summary>
    public static float DistanceTo(PolaroidSpot spot, SKPoint centre)
    {
        var l = spot.ToLocal(centre);
        var dx = Math.Max(Math.Max((-spot.FrameW / 2) - l.X, 0), l.X - (spot.FrameW / 2));
        var dy = Math.Max(Math.Max((-spot.FrameH / 2) - l.Y, 0), l.Y - (spot.FrameH / 2));
        return (float)Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static readonly int[][] Permutations3 = { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };

    private static IEnumerable<int[]> Permutations(int n)
    {
        if (n >= 3)
        {
            return Permutations3.Select(p => p.Concat(Enumerable.Range(3, n - 3)).ToArray());
        }

        return n == 2 ? new[] { new[] { 0, 1 }, new[] { 1, 0 } } : new[] { new[] { 0 } };
    }

    /// <summary>
    /// The prints of a case front: three overlapping photos in the area under the title, at the biggest size at which the order and the places can be arranged so that
    /// no face is covered. The hero goes on top when it can.
    /// </summary>
    public static IReadOnlyList<PolaroidSpot> PlaceOnCase(IReadOnlyList<CoverImage> pics, int seed, float width, SKRect area, float frameW)
    {
        var count = Math.Min(3, pics.Count);
        var rng = new Random(seed * 7919);
        var tilt = new[] { -4f, 5f, 0.5f };
        var angles = Enumerable.Range(0, count).Select(i => ((float)((rng.NextDouble() * 6) - 3)) + tilt[i]).ToArray();
        var baseSpots = new (float X, float T)[] { (0.33f, 0f), (0.67f, 0.45f), (0.45f, 1f) };
        IReadOnlyList<PolaroidSpot>? best = null;
        var bestScore = double.MaxValue;
        var sizeRank = 0;
        foreach (var shrink in new[] { 1f, 0.94f, 0.88f, 0.82f, 0.76f, 0.7f })
        {
            var fw = frameW * shrink;
            var fh = fw * 1.2f;
            var span = Math.Max(0, area.Height - fh);
            foreach (var spread in new[] { 1f, 1.18f })
            {
                foreach (var assign in Permutations(count))
                {
                    foreach (var order in Permutations(count))
                    {
                        // assign[slot] = the picture in that slot; order = slots from the back to the front.
                        var spots = order.Select(slot =>
                        {
                            var (x, t) = baseSpots[slot];
                            var cx = width * (0.5f + ((x - 0.5f) * spread));
                            cx = Math.Clamp(cx, (fw / 2) + 1, width - (fw / 2) - 1);
                            return new PolaroidSpot(assign[slot], cx, area.Top + (fh / 2) + (t * span), fw, angles[slot]);
                        }).ToList();
                        var covered = CoveredFaces(spots, pics);
                        var heroOnTop = spots[^1].Pic == 0 ? 0 : 0.03;
                        var original = assign.SequenceEqual(Enumerable.Range(0, count)) && order.SequenceEqual(new[] { 1, 2, 0 }.Where(v => v < count)) ? 0 : 0.01;
                        var score = (covered * 100) + (sizeRank * 0.5) + heroOnTop + original;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            best = spots;
                        }
                    }
                }

                sizeRank++;
            }
        }

        return best ?? Array.Empty<PolaroidSpot>();
    }

    /// <summary>
    /// The prints of a disc: fanned around the hub in the lower half, each as big as the ring allows with all of them clear of the hole's keep-out circle, inside the
    /// rim and below the title. Returns fewer prints when even the smallest size does not fit three.
    /// </summary>
    public static IReadOnlyList<PolaroidSpot> PlaceOnDisc(IReadOnlyList<CoverImage> pics, int seed, SKPoint centre, float keepRadius, float rimRadius, float titleBottom, float maxFrameW)
    {
        var rng = new Random(seed * 7919);
        for (var count = Math.Min(3, pics.Count); count >= 1; count--)
        {
            var angles = count == 3 ? new[] { 148f, 90f, 32f } : count == 2 ? new[] { 128f, 52f } : new[] { 90f };
            var tilt = new[] { -5f, 3f, 6f };
            var rotations = Enumerable.Range(0, count).Select(i => tilt[i] + (float)((rng.NextDouble() * 4) - 2)).ToArray();
            for (var fw = maxFrameW; fw >= maxFrameW * 0.45f; fw *= 0.95f)
            {
                IReadOnlyList<PolaroidSpot>? slots = Fan(count, angles, rotations, centre, keepRadius, rimRadius, titleBottom, fw);
                if (slots is null)
                {
                    continue;
                }

                IReadOnlyList<PolaroidSpot>? best = null;
                var bestScore = double.MaxValue;
                foreach (var assign in Permutations(count))
                {
                    foreach (var order in Permutations(count))
                    {
                        var spots = order.Select(slot => slots[slot] with { Pic = assign[slot] }).ToList();
                        var score = (CoveredFaces(spots, pics) * 100) + (spots[^1].Pic == 0 ? 0 : 0.03) + (assign.SequenceEqual(Enumerable.Range(0, count)) ? 0 : 0.01);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            best = spots;
                        }
                    }
                }

                return best!;
            }
        }

        return Array.Empty<PolaroidSpot>();
    }

    private static IReadOnlyList<PolaroidSpot>? Fan(int count, float[] angles, float[] rotations, SKPoint centre, float keepRadius, float rimRadius, float titleBottom, float frameW)
    {
        var slots = new List<PolaroidSpot>();
        for (var i = 0; i < count; i++)
        {
            var rad = angles[i] * Math.PI / 180;
            PolaroidSpot? found = null;
            for (var rho = keepRadius; rho <= rimRadius; rho += 0.5f)
            {
                var spot = new PolaroidSpot(i, centre.X + (float)(Math.Cos(rad) * rho), centre.Y + (float)(Math.Sin(rad) * rho), frameW, rotations[i]);
                if (DistanceTo(spot, centre) < keepRadius + 0.5f)
                {
                    continue;
                }

                found = spot;
                break;
            }

            if (found is null)
            {
                return null;
            }

            // The corners and the shadow stay inside the rim and below the title.
            var corners = found.Corners();
            if (corners.Any(p => Math.Sqrt(((p.X - centre.X) * (p.X - centre.X)) + ((p.Y - centre.Y) * (p.Y - centre.Y))) > rimRadius - (frameW * 0.03f) - 1f) || corners.Min(p => p.Y) < titleBottom)
            {
                return null;
            }

            slots.Add(found);
        }

        return slots;
    }
}
