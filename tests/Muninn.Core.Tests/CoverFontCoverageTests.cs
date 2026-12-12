using Muninn.Core.Covers;

namespace Muninn.Core.Tests;

/// <summary>The cover fonts draw the names of Polish, Czech, Turkish, Romanian, Hungarian and Croatian places (review follow-up, item 10).</summary>
public sealed class CoverFontCoverageTests
{
    /// <summary>Letters of Latin Extended-A and the Romanian comma-below letters of Latin Extended-B, plus the Spanish and Western European ones.</summary>
    public const string Letters = "ÁÉÍÓÚÑÜáéíóúñüÀÇÈÊËÎÏÔÖÙÛŸàçèêëîïôöùûÿ¿¡ŁłČčĆćŠšŽžĐđŘřĚěŮůŇňŤťĎďİıŞşĞğȘșȚțŢţĂăÂâŐőŰűĘęĄąŚśŹźŻżŃńØøÅåÆæßŒœ€";

    public static TheoryData<string> Faces()
    {
        var data = new TheoryData<string>();
        foreach (var f in CoverFonts.All)
        {
            data.Add(f.Id + ":regular");
            if (f.Bold is not null)
            {
                data.Add(f.Id + ":bold");
            }

            if (f.Italic is not null)
            {
                data.Add(f.Id + ":italic");
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Faces))]
    public void EveryCoverFaceHasTheLatinExtendedLetters(string face)
    {
        var parts = face.Split(':');
        var typeface = parts[1] switch
        {
            "bold" => CoverFonts.Bold(parts[0]),
            "italic" => CoverFonts.Italic(parts[0]),
            _ => CoverFonts.Regular(parts[0]),
        };
        var missing = Letters.Where(c => typeface.GetGlyph(c) == 0).ToArray();
        Assert.True(missing.Length == 0, $"{face} has no glyph for: {new string(missing)}");
    }
}
