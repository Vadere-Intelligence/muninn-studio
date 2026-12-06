using SkiaSharp;

namespace Muninn.Core.Covers;

public enum TextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>Lines of text that fit a box, ready to draw.</summary>
public sealed record TextBlock(IReadOnlyList<string> Lines, float Size, float LineHeight, float Width, float Height, float Tracking);

/// <summary>Setting type: balanced line breaks, the biggest size that fits, letter spacing, all in the units of the canvas (millimetres on paper).</summary>
public static class CoverText
{
    [ThreadStatic]
    private static List<float>? _recorder;

    /// <summary>When set (tests), every size a text is drawn at is added to the list, in the units of the canvas.</summary>
    public static List<float>? Recorder
    {
        get => _recorder;
        set => _recorder = value;
    }

    /// <summary>Draws text and notes its size for <see cref="Recorder"/>.</summary>
    public static void DrawText(SKCanvas canvas, string text, float x, float baseline, SKTextAlign align, SKFont font, SKPaint paint)
    {
        _recorder?.Add(font.Size);
        canvas.DrawText(text, x, baseline, align, font, paint);
    }

    public static SKFont Font(SKTypeface face, float size)
    {
        return new SKFont(face, size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.None, LinearMetrics = true };
    }

    /// <summary>Width of a text with <paramref name="tracking"/> em of extra space between letters.</summary>
    public static float Measure(SKFont font, string text, float tracking)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        return font.MeasureText(text) + (tracking * font.Size * (text.Length - 1));
    }

    public static string Prepare(string text, bool upper)
    {
        var t = (text ?? string.Empty).Trim();
        return upper ? t.ToUpperInvariant() : t;
    }

    /// <summary>The biggest size (down to <paramref name="minSize"/>) at which the title fits in the box with its lines balanced; the smallest size when none does (then the text is cut with an ellipsis).</summary>
    public static TextBlock Fit(string text, SKTypeface face, float maxW, float maxH, int maxLines, float maxSize, float minSize, float tracking = 0, float lineHeight = 1.1f)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return new TextBlock(Array.Empty<string>(), minSize, lineHeight * minSize, 0, 0, tracking);
        }

        for (var size = maxSize; size >= minSize - 0.001f; size *= 0.96f)
        {
            using var font = Font(face, size);
            for (var n = 1; n <= maxLines; n++)
            {
                var lines = Balanced(font, words, n, tracking);
                if (lines is null)
                {
                    continue;
                }

                var width = lines.Max(l => Measure(font, l, tracking));
                var height = size * lineHeight * lines.Count;
                if (width <= maxW && height <= maxH)
                {
                    return new TextBlock(lines, size, size * lineHeight, width, height, tracking);
                }
            }
        }

        using var small = Font(face, minSize);
        var fallback = Balanced(small, words, maxLines, tracking) ?? new List<string> { string.Join(' ', words) };
        fallback = fallback.Select(l => Ellipsize(small, l, maxW, tracking)).ToList();
        return new TextBlock(fallback, minSize, minSize * lineHeight, fallback.Max(l => Measure(small, l, tracking)), minSize * lineHeight * fallback.Count, tracking);
    }

    /// <summary>The words split in at most <paramref name="lineCount"/> lines of nearly equal length, or null when there are fewer words than needed to need that many.</summary>
    private static List<string>? Balanced(SKFont font, string[] words, int lineCount, float tracking)
    {
        if (lineCount == 1)
        {
            return new List<string> { string.Join(' ', words) };
        }

        var total = Measure(font, string.Join(' ', words), tracking);
        float lo = total / lineCount;
        var hi = total;
        List<string>? best = null;
        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) / 2;
            var lines = Greedy(font, words, mid, tracking);
            if (lines.Count <= lineCount)
            {
                best = lines;
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return best;
    }

    private static List<string> Greedy(SKFont font, string[] words, float width, float tracking)
    {
        var lines = new List<string>();
        var current = string.Empty;
        foreach (var word in words)
        {
            var next = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && Measure(font, next, tracking) > width)
            {
                lines.Add(current);
                current = word;
            }
            else
            {
                current = next;
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current);
        }

        return lines;
    }

    public static string Ellipsize(SKFont font, string text, float maxW, float tracking)
    {
        var t = text;
        if (Measure(font, t, tracking) <= maxW)
        {
            return t;
        }

        while (t.Length > 1 && Measure(font, t + "…", tracking) > maxW)
        {
            t = t[..^1].TrimEnd();
        }

        return t + "…";
    }

    /// <summary>A paragraph in a box: lines wrapped greedily, cut with an ellipsis when it does not fit. Returns the height used.</summary>
    public static float Paragraph(SKCanvas canvas, string text, SKTypeface face, float size, float x, float y, float width, float maxHeight, SKColor color, float lineHeight = 1.4f, TextAlign align = TextAlign.Left, bool draw = true)
    {
        using var font = Font(face, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var lines = new List<string>();
        foreach (var para in text.Split('\n'))
        {
            var words = para.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            lines.AddRange(words.Length == 0 ? new List<string> { string.Empty } : Greedy(font, words, width, 0));
        }

        var maxLines = Math.Max(1, (int)Math.Floor(maxHeight / (size * lineHeight)));
        if (lines.Count > maxLines)
        {
            lines = lines.Take(maxLines).ToList();
            lines[^1] = Ellipsize(font, lines[^1] + " …", width, 0);
        }

        if (draw)
        {
            var baseline = y + (size * 0.95f);
            foreach (var line in lines)
            {
                var w = font.MeasureText(line);
                var lx = align switch { TextAlign.Center => x + ((width - w) / 2), TextAlign.Right => x + width - w, _ => x };
                DrawText(canvas, line, lx, baseline, SKTextAlign.Left, font, paint);
                baseline += size * lineHeight;
            }
        }

        return lines.Count * size * lineHeight;
    }

    /// <summary>Draws a block: the top of the first line at <paramref name="top"/>, aligned inside [x, x + width].</summary>
    public static void Draw(SKCanvas canvas, TextBlock block, SKTypeface face, SKColor color, float x, float top, float width, TextAlign align, float shadow = 0, SKColor? shadowColor = null)
    {
        using var font = Font(face, block.Size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        using var shadowPaint = new SKPaint { Color = shadowColor ?? new SKColor(0, 0, 0, 120), IsAntialias = true };
        var baseline = top + (block.LineHeight * 0.5f) + (block.Size * 0.36f);
        foreach (var line in block.Lines)
        {
            var w = Measure(font, line, block.Tracking);
            var lx = align switch { TextAlign.Center => x + ((width - w) / 2), TextAlign.Right => x + width - w, _ => x };
            if (shadow > 0)
            {
                DrawTracked(canvas, line, font, shadowPaint, lx + (shadow * 0.4f), baseline + shadow, block.Tracking);
            }

            DrawTracked(canvas, line, font, paint, lx, baseline, block.Tracking);
            baseline += block.LineHeight;
        }
    }

    public static void DrawTracked(SKCanvas canvas, string text, SKFont font, SKPaint paint, float x, float baseline, float tracking)
    {
        if (tracking == 0)
        {
            DrawText(canvas, text, x, baseline, SKTextAlign.Left, font, paint);
            return;
        }

        _recorder?.Add(font.Size);

        var cx = x;
        foreach (var ch in text)
        {
            var s = ch.ToString();
            canvas.DrawText(s, cx, baseline, SKTextAlign.Left, font, paint);
            cx += font.MeasureText(s) + (tracking * font.Size);
        }
    }

    /// <summary>One line, tracked, fitted to a width by shrinking down to the minimum, then cut.</summary>
    public static void Line(SKCanvas canvas, string text, SKTypeface face, float size, float minSize, float maxW, SKColor color, float x, float baseline, TextAlign align = TextAlign.Left, float tracking = 0)
    {
        var s = size;
        using var font = Font(face, s);
        while (Measure(font, text, tracking) > maxW && s > minSize)
        {
            s *= 0.95f;
            font.Size = s;
        }

        var t = Ellipsize(font, text, maxW, tracking);
        var w = Measure(font, t, tracking);
        var lx = align switch { TextAlign.Center => x + ((maxW - w) / 2), TextAlign.Right => x + maxW - w, _ => x };
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        DrawTracked(canvas, t, font, paint, lx, baseline, tracking);
    }
}
