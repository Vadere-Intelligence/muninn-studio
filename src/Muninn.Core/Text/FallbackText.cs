using System.Globalization;
using SkiaSharp;

namespace Muninn.Core.Text;

/// <summary>One character of a line as it is drawn: the face that has it, its glyph and its advance at the size of the font.</summary>
public readonly record struct ShapedGlyph(int CodePoint, SKTypeface Face, ushort Glyph, float Advance);

/// <summary>
/// Text in any script on covers, book pages and map labels. The embedded print fonts only hold Latin-1, so every character they lack is drawn with the first
/// face that has it: first the wider fonts that travel with the app (Noto Sans and Noto Serif, also used for the disc menus: Latin Extended, Greek, Cyrillic),
/// then whatever font of the machine Skia finds for it (CJK, emoji, other scripts). Łódź, İstanbul, Ελλάδα or 東京 never print as empty boxes when any installed
/// font has the letters. Everything stays on this machine.
/// </summary>
public static class FallbackText
{
    private static readonly object Gate = new();
    private static readonly Dictionary<(IntPtr Face, int CodePoint), SKTypeface> ByChar = new();
    private static readonly Dictionary<string, SKTypeface?> Files = new(StringComparer.Ordinal);
    private static readonly Dictionary<IntPtr, SKFont> Reference = new();

    /// <summary>Folders searched for the bundled wider fonts, in order (the packaged app sets <c>MUNINN_FONT_DIR</c>).</summary>
    private static IEnumerable<string> FontFolders()
    {
        if (Environment.GetEnvironmentVariable("MUNINN_FONT_DIR") is { Length: > 0 } dir)
        {
            yield return dir;
        }

        yield return Path.Combine(AppContext.BaseDirectory, "fonts");
        yield return "/usr/share/fonts/noto";
        yield return "/usr/share/fonts/truetype/noto";
        yield return "/usr/share/fonts/google-noto";
        yield return "/usr/share/fonts/google-noto-vf";
    }

    /// <summary>The face that draws a character: the primary one when it has it, else a bundled wider font, else a font of the machine, else the primary (a box).</summary>
    public static SKTypeface FaceFor(SKTypeface primary, int codePoint)
    {
        if (codePoint < 0x20 || primary.ContainsGlyph(codePoint))
        {
            return primary;
        }

        var key = (primary.Handle, codePoint);
        lock (Gate)
        {
            if (ByChar.TryGetValue(key, out var known))
            {
                return known;
            }

            var face = Bundled(primary, codePoint) ?? Installed(primary, codePoint) ?? primary;
            ByChar[key] = face;
            return face;
        }
    }

    /// <summary>True when every character of the text can be drawn by some face (nothing will print as a box).</summary>
    public static bool CanDraw(SKTypeface primary, string text)
    {
        foreach (var cp in CodePoints(text))
        {
            if (cp >= 0x20 && !char.IsWhiteSpace(char.ConvertFromUtf32(cp), 0) && !FaceFor(primary, cp).ContainsGlyph(cp) && !IsJoiner(cp))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True when the text holds a script that needs shaping (letters joined or reordered: Hebrew, Arabic, Syriac, Thaana, N'Ko, the Indic scripts, Thai,
    /// Lao, Tibetan, Myanmar, Khmer). They are drawn letter by letter, left to right and unjoined, which is wrong for those scripts.
    /// </summary>
    public static bool NeedsShaping(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var cp in CodePoints(text))
        {
            if (cp is (>= 0x0590 and <= 0x08FF) or (>= 0x0900 and <= 0x0DFF) or (>= 0x0E00 and <= 0x0FFF) or (>= 0x1000 and <= 0x109F) or (>= 0x1780 and <= 0x17FF)
                or (>= 0xA8E0 and <= 0xA8FF) or (>= 0xFB1D and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF) or (>= 0x10E60 and <= 0x10E7F) or (>= 0x1EE00 and <= 0x1EEFF))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What would go wrong printing these texts: some character no face can draw (it would print as a box), and some text in a script that needs shaping.
    /// </summary>
    public static (bool MissingGlyphs, bool NeedsShaping) Check(SKTypeface primary, IEnumerable<string?> texts)
    {
        var missing = false;
        var shaping = false;
        foreach (var text in texts)
        {
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            missing = missing || !CanDraw(primary, text);
            shaping = shaping || NeedsShaping(text);
            if (missing && shaping)
            {
                break;
            }
        }

        return (missing, shaping);
    }

    /// <summary>The characters of a line with their face, glyph and advance at the size of <paramref name="font"/> (measured on a big copy and scaled, so small sizes in millimetres are not rounded).</summary>
    public static IReadOnlyList<ShapedGlyph> Shape(string text, SKFont font)
    {
        var result = new List<ShapedGlyph>(text.Length);
        var k = font.Size / 1000f;
        foreach (var cp in CodePoints(text))
        {
            if (cp < 0x20 || (IsJoiner(cp) && !font.Typeface.ContainsGlyph(cp)))
            {
                // control characters, the zero-width joiner and variation selectors (inside emoji sequences) are never drawn as boxes
                continue;
            }

            var face = FaceFor(font.Typeface, cp);
            var reference = ReferenceFor(face);
            var glyph = face.GetGlyph(cp);
            var advance = reference.GetGlyphWidths(new[] { glyph })[0] * k;
            result.Add(new ShapedGlyph(cp, face, glyph, advance));
        }

        return result;
    }

    /// <summary>
    /// Width of a line: the advances, plus <paramref name="tracking"/> (canvas units) between characters and <paramref name="spaceExtra"/> after each space.
    /// </summary>
    public static float Measure(string text, SKFont font, float tracking = 0, float spaceExtra = 0)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var glyphs = Shape(text, font);
        var sum = 0f;
        foreach (var g in glyphs)
        {
            sum += g.Advance + tracking + (g.CodePoint == ' ' ? spaceExtra : 0);
        }

        return sum - tracking;
    }

    /// <summary>Draws a line with its left end at <paramref name="x"/> on the baseline <paramref name="y"/>, each run of characters in the face that has them.</summary>
    public static void Draw(SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint, float tracking = 0, float spaceExtra = 0)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var glyphs = Shape(text, font);
        using var builder = new SKTextBlobBuilder();
        var at = x;
        var start = 0;
        while (start < glyphs.Count)
        {
            var face = glyphs[start].Face;
            var end = start;
            while (end < glyphs.Count && glyphs[end].Face.Handle == face.Handle)
            {
                end++;
            }

            var ids = new ushort[end - start];
            var positions = new SKPoint[end - start];
            for (var i = start; i < end; i++)
            {
                ids[i - start] = glyphs[i].Glyph;
                positions[i - start] = new SKPoint(at, y);
                at += glyphs[i].Advance + tracking + (glyphs[i].CodePoint == ' ' ? spaceExtra : 0);
            }

            using var runFont = new SKFont(face, font.Size, font.ScaleX, font.SkewX)
            {
                Edging = font.Edging,
                Subpixel = font.Subpixel,
                Hinting = font.Hinting,
                LinearMetrics = font.LinearMetrics,
                Embolden = font.Embolden,
            };
            builder.AddPositionedRun(ids, runFont, positions);
            start = end;
        }

        using var blob = builder.Build();
        if (blob is not null)
        {
            canvas.DrawText(blob, 0, 0, paint);
        }
    }

    /// <summary>The same as <see cref="SKCanvas.DrawText(string, float, float, SKTextAlign, SKFont, SKPaint)"/>, with the fallback faces.</summary>
    public static void Draw(SKCanvas canvas, string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint)
    {
        var w = align == SKTextAlign.Left ? 0 : Measure(text, font);
        var left = align switch { SKTextAlign.Center => x - (w / 2), SKTextAlign.Right => x - w, _ => x };
        Draw(canvas, text, left, y, font, paint);
    }

    /// <summary>The code points of a string (a pair of surrogates is one character; a lone surrogate becomes U+FFFD).</summary>
    public static IEnumerable<int> CodePoints(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                yield return char.ConvertToUtf32(c, text[i + 1]);
                i++;
            }
            else if (char.IsSurrogate(c))
            {
                yield return 0xFFFD;
            }
            else
            {
                yield return c;
            }
        }
    }

    private static bool IsJoiner(int cp)
    {
        // zero-width joiner and variation selectors are part of an emoji sequence, never drawn on their own
        return cp is 0x200B or 0x200C or 0x200D or 0x2060 or 0xFEFF or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);
    }

    private static SKFont ReferenceFor(SKTypeface face)
    {
        lock (Gate)
        {
            if (!Reference.TryGetValue(face.Handle, out var font))
            {
                font = new SKFont(face, 1000) { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
                Reference[face.Handle] = font;
            }

            return font;
        }
    }

    private static SKTypeface? Bundled(SKTypeface primary, int codePoint)
    {
        var serif = IsSerif(primary.FamilyName);
        var bold = primary.FontWeight >= (int)SKFontStyleWeight.SemiBold;
        var style = bold ? "Bold" : "Regular";
        var families = serif ? new[] { "NotoSerif", "NotoSans" } : new[] { "NotoSans", "NotoSerif" };
        foreach (var family in families)
        {
            foreach (var dir in FontFolders())
            {
                var face = Load(Path.Combine(dir, $"{family}-{style}.ttf")) ?? Load(Path.Combine(dir, $"{family}-Regular.ttf"));
                if (face is not null && face.ContainsGlyph(codePoint))
                {
                    return face;
                }
            }
        }

        return null;
    }

    private static readonly Dictionary<(bool Serif, bool Bold), List<SKTypeface>> Found = new();

    private static SKTypeface? Installed(SKTypeface primary, int codePoint)
    {
        // No font draws an unassigned character. The platform fallback can still hand back a font for any code point (Core Text's last-resort face
        // draws a placeholder), which would print a box without the warning: an unassigned character is a box, so it is not looked up at all.
        if (CharUnicodeInfo.GetUnicodeCategory(codePoint) == UnicodeCategory.OtherNotAssigned)
        {
            return null;
        }

        // a face found for an earlier character usually has the next one too (the rest of a Japanese title); serif, sans and their bold keep their own
        var serif = IsSerif(primary.FamilyName);
        var bold = primary.FontWeight >= (int)SKFontStyleWeight.SemiBold;
        if (!Found.TryGetValue((serif, bold), out var found))
        {
            Found[(serif, bold)] = found = new List<SKTypeface>();
        }

        foreach (var known in found)
        {
            if (known.ContainsGlyph(codePoint))
            {
                return known;
            }
        }

        var face = FromFontManager(primary, codePoint, serif) ?? FromFontConfig(codePoint, serif, bold);
        if (face is not null)
        {
            found.Add(face);
        }

        return face;
    }

    /// <summary>The platform's own fallback (DirectWrite on Windows, Core Text on macOS; a Linux build of Skia without fontconfig finds nothing here).</summary>
    private static SKTypeface? FromFontManager(SKTypeface primary, int codePoint, bool serif)
    {
        try
        {
            var manager = SKFontManager.Default;
            var style = new SKFontStyle(primary.FontWeight, primary.FontWidth, primary.FontSlant);
            var languages = Languages();
            foreach (var family in new[] { serif ? "serif" : "sans-serif", primary.FamilyName, null })
            {
                var face = manager.MatchCharacter(family, style, languages, codePoint);
                if (face is not null && face.ContainsGlyph(codePoint))
                {
                    return face;
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // no font manager on this machine
        }

        return null;
    }

    /// <summary>
    /// On Linux the Skia that ships with the app has no fontconfig, so the installed fonts are asked for with <c>fc-match</c> (a local program; nothing leaves the
    /// machine). Null when fontconfig is not there or no font has the character.
    /// </summary>
    private static SKTypeface? FromFontConfig(int codePoint, bool serif, bool bold)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD())
        {
            return null;
        }

        var hex = codePoint.ToString("x", CultureInfo.InvariantCulture);
        var weight = bold ? ":weight=bold" : string.Empty;
        foreach (var pattern in new[] { $"{(serif ? "serif" : "sans-serif")}{weight}:charset={hex}", $"emoji:charset={hex}", $":charset={hex}" })
        {
            if (FcMatch(pattern) is not { } match)
            {
                return null;
            }

            var face = Load(match.File, match.Index);
            if (face is not null && face.ContainsGlyph(codePoint))
            {
                return face;
            }
        }

        return null;
    }

    private static bool _noFcMatch;

    private static (string File, int Index)? FcMatch(string pattern)
    {
        if (_noFcMatch)
        {
            return null;
        }

        try
        {
            var info = new System.Diagnostics.ProcessStartInfo("fc-match") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("--format=%{file}|%{index}");
            info.ArgumentList.Add(pattern);
            using var process = System.Diagnostics.Process.Start(info);
            if (process is null)
            {
                _noFcMatch = true;
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000))
            {
                process.Kill();
                return null;
            }

            var parts = output.Trim().Split('|');
            return parts.Length == 2 && parts[0].Length > 0 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? (parts[0], index) : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // fontconfig is not installed: only the bundled fonts help
            _noFcMatch = true;
            return null;
        }
    }

    private static string[] Languages()
    {
        // the culture of the machine first (Japanese, Chinese or Korean forms of the same Han character)
        var name = CultureInfo.CurrentUICulture.Name;
        return string.IsNullOrEmpty(name) ? Array.Empty<string>() : new[] { name };
    }

    private static SKTypeface? Load(string path, int index = 0)
    {
        var key = index == 0 ? path : $"{path}#{index}";
        if (Files.TryGetValue(key, out var known))
        {
            return known;
        }

        SKTypeface? face = null;
        try
        {
            face = File.Exists(path) ? SKTypeface.FromFile(path, index) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            face = null;
        }

        Files[key] = face;
        return face;
    }

    private static bool IsSerif(string? family)
    {
        if (string.IsNullOrEmpty(family))
        {
            return false;
        }

        return (family.Contains("Serif", StringComparison.OrdinalIgnoreCase) && !family.Contains("Sans", StringComparison.OrdinalIgnoreCase))
            || family.Contains("Playfair", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Cormorant", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Cinzel", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Garamond", StringComparison.OrdinalIgnoreCase);
    }
}
