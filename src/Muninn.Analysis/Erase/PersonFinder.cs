using System.Globalization;
using System.Text;
using Muninn.Analysis.Captioning;
using Muninn.Core.Model;

namespace Muninn.Analysis.Erase;

/// <summary>How SAM 2 is asked for one whole person: the person's box and clicks (one on the torso, and "not this" clicks on neighbours inside the box).</summary>
public sealed record PersonPrompt(Rect Box, List<ErasePoint> Points);

/// <summary>A person found in a photo: the prompt that selects them, their outline (SVG path in 0..1 of the photo) and their share of the photo.</summary>
public sealed record FoundPerson(PersonPrompt Prompt, string Outline, double Coverage);

/// <summary>
/// "Personas" of "Borrar objetos": which of the objects Florence-2 detects are people, how SAM 2 is prompted so the mask covers the whole person
/// (legs and feet included, not the neighbour) and the outline the editor draws for each one.
/// </summary>
public static class PersonFinder
{
    /// <summary>Florence-2 labels (first word, lower case) that name a person.</summary>
    private static readonly HashSet<string> PersonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "person", "man", "woman", "boy", "girl", "child", "kid", "baby", "toddler", "lady", "gentleman", "human", "player", "bride", "groom",
    };

    /// <summary>Boxes smaller than this share of the photo are noise (a face on a poster, a tiny figure far away).</summary>
    public const double MinArea = 0.002;

    /// <summary>Two boxes overlapping more than this (intersection over union) are the same person.</summary>
    public const double SameIou = 0.6;

    /// <summary>How far the mask may reach outside the person's box (share of the box's size): hair and shoes the detector cut off.</summary>
    public const double ClipMargin = 0.06;

    /// <summary>Height of the torso click in the box (0 = top): below the head, on the chest, almost always on the person.</summary>
    public const double TorsoAt = 0.35;

    /// <summary>
    /// True when a Florence-2 label names a person ("person", "woman", "little girl"...). The last word decides, so parts of a person ("human face",
    /// "human hand") and groups ("people") are not people.
    /// </summary>
    public static bool IsPerson(string label)
    {
        var words = label.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 && PersonWords.Contains(words[^1]);
    }

    /// <summary>The people among the detected objects: person labels only, without specks and duplicates, from left to right.</summary>
    public static List<Rect> People(IEnumerable<DetectedObject> objects)
    {
        var boxes = objects
            .Where(o => IsPerson(o.Label))
            .Select(o => Clamp(new Rect(o.X, o.Y, o.W, o.H)))
            .Where(b => b.W * b.H >= MinArea)
            .OrderByDescending(b => b.W * b.H)
            .ToList();
        var kept = new List<Rect>();
        foreach (var b in boxes)
        {
            if (kept.All(k => Iou(k, b) < SameIou))
            {
                kept.Add(b);
            }
        }

        return kept.OrderBy(b => b.X + (b.W / 2)).ToList();
    }

    /// <summary>
    /// The prompt for the person in <paramref name="box"/>: the box, a click on the torso, and a "not this" click on the torso of every other person
    /// whose torso falls inside this box (so a hug or a child in front does not drag the neighbour into the mask).
    /// </summary>
    public static PersonPrompt Prompt(Rect box, IEnumerable<Rect> others)
    {
        var torso = Torso(box);
        var points = new List<ErasePoint> { new(torso.X, torso.Y) };
        foreach (var other in others)
        {
            if (other == box)
            {
                continue;
            }

            var t = Torso(other);
            var apart = Math.Abs(t.X - torso.X) > box.W * 0.15 || Math.Abs(t.Y - torso.Y) > box.H * 0.15;
            if (Inside(box, t.X, t.Y) && apart)
            {
                points.Add(new ErasePoint(t.X, t.Y, Add: false));
            }
        }

        return new PersonPrompt(box, points);
    }

    /// <summary>The prompts for all the people of a photo.</summary>
    public static List<PersonPrompt> Prompts(IReadOnlyList<Rect> people)
    {
        return people.Select(p => Prompt(p, people)).ToList();
    }

    /// <summary>Clears the mask outside the person's box grown by <see cref="ClipMargin"/>: SAM sometimes spills onto the wall or the next person.</summary>
    public static void Clip(byte[] mask, int width, int height, Rect box, double margin = ClipMargin)
    {
        var x0 = (int)Math.Floor((box.X - (box.W * margin)) * width);
        var x1 = (int)Math.Ceiling((box.X + box.W + (box.W * margin)) * width);
        var y0 = (int)Math.Floor((box.Y - (box.H * margin)) * height);
        var y1 = (int)Math.Ceiling((box.Y + box.H + (box.H * margin)) * height);
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            var rowOut = y < y0 || y >= y1;
            for (var x = 0; x < width; x++)
            {
                if (rowOut || x < x0 || x >= x1)
                {
                    mask[row + x] = 0;
                }
            }
        }
    }

    /// <summary>Union of the masks of <paramref name="prompts"/> (each segmented and clipped to its box) into <paramref name="mask"/>.</summary>
    public static void AddPeople(byte[] mask, int width, int height, IEnumerable<PersonPrompt> prompts, Func<PersonPrompt, byte[]> segment)
    {
        foreach (var prompt in prompts)
        {
            var one = segment(prompt);
            Clip(one, width, height, prompt.Box);
            for (var i = 0; i < mask.Length; i++)
            {
                mask[i] |= one[i];
            }
        }
    }

    /// <summary>
    /// The outline of a mask as an SVG path in 0..1 of the picture (one closed sub-path per piece, outer edge only), traced on a grid of at most
    /// <paramref name="maxSide"/> cells on the long side and simplified so the editor gets a few hundred points per person, not thousands.
    /// </summary>
    public static string Outline(byte[] mask, int width, int height, int maxSide = 160)
    {
        var scale = Math.Min(1.0, maxSide / (double)Math.Max(width, height));
        var gw = Math.Max(1, (int)Math.Round(width * scale));
        var gh = Math.Max(1, (int)Math.Round(height * scale));
        var grid = gw == width && gh == height ? mask : MaskOps.Resize(mask, width, height, gw, gh);
        var sb = new StringBuilder();
        foreach (var part in MaskOps.Components(grid, gw, gh, minPixels: 6))
        {
            var ring = Trace(part, gw, gh);
            if (ring.Count < 3)
            {
                continue;
            }

            var simple = Simplify(ring, 0.8);
            for (var i = 0; i < simple.Count; i++)
            {
                var (x, y) = simple[i];
                sb.Append(i == 0 ? 'M' : 'L');
                sb.Append(((x + 0.5) / gw).ToString("0.####", CultureInfo.InvariantCulture));
                sb.Append(',');
                sb.Append(((y + 0.5) / gh).ToString("0.####", CultureInfo.InvariantCulture));
            }

            sb.Append('Z');
        }

        return sb.ToString();
    }

    /// <summary>Outer boundary of a single 8-connected piece (Moore neighbour tracing), as cell centres in order.</summary>
    public static List<(int X, int Y)> Trace(byte[] part, int width, int height)
    {
        var start = Array.FindIndex(part, v => v != 0);
        if (start < 0)
        {
            return new List<(int, int)>();
        }

        bool On(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && part[(y * width) + x] != 0;

        // clockwise from west: W, NW, N, NE, E, SE, S, SW
        int[] dx = { -1, -1, 0, 1, 1, 1, 0, -1 };
        int[] dy = { 0, -1, -1, -1, 0, 1, 1, 1 };
        var sx = start % width;
        var sy = start / width;
        var ring = new List<(int, int)> { (sx, sy) };
        var cx = sx;
        var cy = sy;
        // the start is the first cell in row order, so its west neighbour is empty: begin the sweep there
        var back = 0;
        var limit = part.Length * 4;
        for (var steps = 0; steps < limit; steps++)
        {
            var found = -1;
            for (var k = 1; k <= 8; k++)
            {
                var d = (back + k) % 8;
                if (On(cx + dx[d], cy + dy[d]))
                {
                    found = d;
                    break;
                }
            }

            if (found < 0)
            {
                // a lone cell
                return ring;
            }

            cx += dx[found];
            cy += dy[found];
            // the next sweep starts just after the cell we came from, seen from the new cell
            back = (found + 4) % 8;
            if (cx == sx && cy == sy)
            {
                break;
            }

            ring.Add((cx, cy));
        }

        return ring;
    }

    /// <summary>Douglas-Peucker simplification of a closed ring (tolerance in grid cells).</summary>
    public static List<(int X, int Y)> Simplify(List<(int X, int Y)> ring, double tolerance)
    {
        if (ring.Count <= 4)
        {
            return ring;
        }

        // split the ring at the point farthest from the start, simplify both halves as open lines
        var far = 0;
        var best = -1.0;
        for (var i = 1; i < ring.Count; i++)
        {
            var d = Math.Pow(ring[i].X - ring[0].X, 2) + Math.Pow(ring[i].Y - ring[0].Y, 2);
            if (d > best)
            {
                best = d;
                far = i;
            }
        }

        var keep = new bool[ring.Count + 1];
        keep[0] = keep[far] = keep[ring.Count] = true;
        (int X, int Y) At(int i) => ring[i % ring.Count];
        var stack = new Stack<(int A, int B)>();
        stack.Push((0, far));
        stack.Push((far, ring.Count));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            if (b - a < 2)
            {
                continue;
            }

            var pa = At(a);
            var pb = At(b);
            var len = Math.Max(1e-9, Math.Sqrt(Math.Pow(pb.X - pa.X, 2) + Math.Pow(pb.Y - pa.Y, 2)));
            var worst = -1;
            var worstDistance = 0.0;
            for (var i = a + 1; i < b; i++)
            {
                var p = At(i);
                var distance = Math.Abs(((pb.X - pa.X) * (pa.Y - p.Y)) - ((pa.X - p.X) * (pb.Y - pa.Y))) / len;
                if (distance > worstDistance)
                {
                    worstDistance = distance;
                    worst = i;
                }
            }

            if (worst >= 0 && worstDistance > tolerance)
            {
                keep[worst] = true;
                stack.Push((a, worst));
                stack.Push((worst, b));
            }
        }

        var result = new List<(int X, int Y)>();
        for (var i = 0; i < ring.Count; i++)
        {
            if (keep[i])
            {
                result.Add(ring[i]);
            }
        }

        return result;
    }

    public static double Iou(Rect a, Rect b)
    {
        var w = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X);
        var h = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y);
        if (w <= 0 || h <= 0)
        {
            return 0;
        }

        var inter = w * h;
        return inter / ((a.W * a.H) + (b.W * b.H) - inter);
    }

    private static (double X, double Y) Torso(Rect box) => (box.X + (box.W / 2), box.Y + (box.H * TorsoAt));

    private static bool Inside(Rect box, double x, double y) => x >= box.X && x <= box.X + box.W && y >= box.Y && y <= box.Y + box.H;

    private static Rect Clamp(Rect r)
    {
        var x0 = Math.Clamp(r.X, 0, 1);
        var y0 = Math.Clamp(r.Y, 0, 1);
        var x1 = Math.Clamp(r.X + r.W, 0, 1);
        var y1 = Math.Clamp(r.Y + r.H, 0, 1);
        return new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }
}
