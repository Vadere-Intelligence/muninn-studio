namespace Muninn.Core.Photobook;

/// <summary>What a crop of a photo for a slot came to.</summary>
public sealed record CropResult(BoxN Crop, bool CutsFace, bool CutsSubject);

/// <summary>
/// Crops a photo to the shape of a slot without cutting the people in it: the window is as big as the photo allows and is moved so that every face (with room
/// for hair and chin) stays inside; then the main subject, then the salient region, as far as they fit. When even the faces do not fit the window says so
/// (<see cref="CropResult.CutsFace"/>) and the layout picks another slot, or shows the whole photo.
/// </summary>
public static class SafeCrop
{
    /// <summary>Room kept around a face: a fifth of its size at the sides, more above (hair) and a little below (chin).</summary>
    public static BoxN Padded(BoxN face)
    {
        var x0 = Math.Max(0, face.X - (0.22 * face.W));
        var x1 = Math.Min(1, face.Right + (0.22 * face.W));
        var y0 = Math.Max(0, face.Y - (0.4 * face.H));
        var y1 = Math.Min(1, face.Bottom + (0.2 * face.H));
        return new BoxN(x0, y0, x1 - x0, y1 - y0);
    }

    public static CropResult Compute(double photoAspect, double slotAspect, IReadOnlyList<BoxN> faces, BoxN? subject, BoxN? focus)
    {
        var whole = new BoxN(0, 0, 1, 1);
        if (Math.Abs(Math.Log(photoAspect / slotAspect)) < 0.004)
        {
            return new CropResult(whole, false, false);
        }

        var horizontal = photoAspect > slotAspect;
        var length = horizontal ? slotAspect / photoAspect : photoAspect / slotAspect;

        double Start(BoxN b)
        {
            return horizontal ? b.X : b.Y;
        }

        double End(BoxN b)
        {
            return horizontal ? b.Right : b.Bottom;
        }

        var keep = new List<BoxN>();
        var padded = faces.Select(Padded).ToList();
        var essential = padded.Count > 0 ? padded : new List<BoxN>();
        // Priorities: every face, then the subject, then the salient region. A lower priority is dropped when the window cannot hold it.
        var tiers = new List<List<BoxN>> { essential };
        if (subject is not null)
        {
            tiers.Add(new List<BoxN> { subject });
        }

        if (focus is not null)
        {
            tiers.Add(new List<BoxN> { focus });
        }

        foreach (var tier in tiers)
        {
            if (tier.Count == 0)
            {
                continue;
            }

            var trial = keep.Concat(tier).ToList();
            var min = trial.Min(Start);
            var max = trial.Max(End);
            if (max - min <= length + 1e-9)
            {
                keep = trial;
            }
            else if (ReferenceEquals(tier, essential) && padded.Count > 1)
            {
                // The faces do not all fit: keep the biggest ones that do (people close to the camera count most).
                var ordered = padded.OrderByDescending(b => b.W * b.H).ToList();
                var chosen = new List<BoxN>();
                foreach (var b in ordered)
                {
                    var t = chosen.Append(b).ToList();
                    if (t.Max(End) - t.Min(Start) <= length + 1e-9)
                    {
                        chosen = t;
                    }
                }

                keep = chosen;
            }
        }

        double position;
        if (keep.Count > 0)
        {
            var min = keep.Min(Start);
            var max = keep.Max(End);
            position = ((min + max) / 2) - (length / 2);
        }
        else
        {
            // Nothing known: the middle, a little high when the window is tall (people are in the upper half).
            position = (1 - length) * (horizontal ? 0.5 : 0.4);
        }

        position = Math.Clamp(position, 0, 1 - length);
        var crop = horizontal ? new BoxN(position, 0, length, 1) : new BoxN(0, position, 1, length);
        var cutsFace = faces.Any(f => Cuts(crop, f));
        var cutsSubject = subject is not null && Cuts(crop, subject) && Overlap(crop, subject) < 0.8;
        return new CropResult(crop, cutsFace, cutsSubject);
    }

    /// <summary>The box is partly inside the crop and partly out of it.</summary>
    public static bool Cuts(BoxN crop, BoxN box)
    {
        var inside = Overlap(crop, box);
        return inside > 0.0001 && inside < 0.97;
    }

    /// <summary>Fraction of the box that lies inside the crop.</summary>
    public static double Overlap(BoxN crop, BoxN box)
    {
        var w = Math.Min(crop.Right, box.Right) - Math.Max(crop.X, box.X);
        var h = Math.Min(crop.Bottom, box.Bottom) - Math.Max(crop.Y, box.Y);
        if (w <= 0 || h <= 0)
        {
            return 0;
        }

        return (w * h) / Math.Max(1e-9, box.W * box.H);
    }

    /// <summary>
    /// The bounding box of a mask (values above half), ignoring the thin stray pixels at the edges: rows and columns holding under 0.5 % of the
    /// subject are not counted. Null when the mask is empty.
    /// </summary>
    public static BoxN? BoxOfMask(byte[] plane, int width, int height)
    {
        if (plane.Length < width * height || width <= 0 || height <= 0)
        {
            return null;
        }

        var cols = new int[width];
        var rows = new int[height];
        long total = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (plane[(y * width) + x] > 127)
                {
                    cols[x]++;
                    rows[y]++;
                    total++;
                }
            }
        }

        if (total < (width * height) / 400)
        {
            return null;
        }

        var cut = Math.Max(1, (int)(total * 0.005));
        int First(int[] a, bool fromEnd)
        {
            var sum = 0;
            for (var k = 0; k < a.Length; k++)
            {
                var i = fromEnd ? a.Length - 1 - k : k;
                sum += a[i];
                if (sum >= cut)
                {
                    return i;
                }
            }

            return fromEnd ? a.Length - 1 : 0;
        }

        var x0 = First(cols, false);
        var x1 = First(cols, true) + 1;
        var y0 = First(rows, false);
        var y1 = First(rows, true) + 1;
        return new BoxN((double)x0 / width, (double)y0 / height, (double)(x1 - x0) / width, (double)(y1 - y0) / height);
    }
}
