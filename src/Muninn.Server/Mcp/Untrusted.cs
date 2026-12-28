using System.Globalization;
using System.Text;

namespace Muninn.Server.Mcp;

/// <summary>
/// File names and song tags are written by anyone: they are data for the agent and for the person who is asked, never part of a sentence of Muninn. Here they
/// lose what could make them look like something else: line breaks, control characters and the marks that turn the direction of the text.
/// </summary>
public static class Untrusted
{
    public const int MaxLength = 120;

    /// <param name="max">Characters of the longest answer, the mark of a cut one included.</param>
    public static string Text(string? value, int max = MaxLength)
    {
        var sb = new StringBuilder();
        var space = false;
        foreach (var rune in (value ?? string.Empty).EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control)
            {
                space = sb.Length > 0;
                continue;
            }

            if (IsHidden(rune))
            {
                continue;
            }

            if (sb.Length + (space ? 1 : 0) + rune.Utf16SequenceLength > max)
            {
                return Cut(sb, max);
            }

            if (space)
            {
                sb.Append(' ');
                space = false;
            }

            sb.Append(rune.ToString());
        }

        return sb.ToString();
    }

    /// <summary>The beginning of a text that does not fit, with its mark, in no more than was asked for.</summary>
    private static string Cut(StringBuilder text, int max)
    {
        while (text.Length > Math.Max(0, max - 1) || (text.Length > 0 && (char.IsHighSurrogate(text[^1]) || text[^1] == ' ')))
        {
            text.Length--;
        }

        return text.Append('…').ToString();
    }

    /// <summary>Whether a path can be handed over exactly as it is (the agent has to give it back): no control characters and no hidden marks.</summary>
    public static bool IsPlainPath(string path)
    {
        return path.EnumerateRunes().All(r => Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) && !IsHidden(r));
    }

    private static bool IsHidden(Rune rune)
    {
        // the zero-width joiner stays: emoji are written with it
        return rune.Value is 0x061C or 0x180E or 0x200B or 0x200E or 0x200F or (>= 0x202A and <= 0x202E) or (>= 0x2060 and <= 0x206F) or 0xFEFF or (>= 0xE0000 and <= 0xE007F)
            || Rune.GetUnicodeCategory(rune) is UnicodeCategory.PrivateUse;
    }
}
