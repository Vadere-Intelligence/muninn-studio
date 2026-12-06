namespace Muninn.Core.Photobook;

public enum BookFamily
{
    /// <summary>A bound photobook: cover, spreads, back cover. The page count is even.</summary>
    Photobook,

    /// <summary>A saddle-stitched booklet for a disc case. The page count is a multiple of 4.</summary>
    Booklet,
}

/// <summary>One paper format of the book (trim size in millimetres, before the bleed).</summary>
public sealed record BookFormat(string Id, BookFamily Family, double WidthMm, double HeightMm)
{
    public bool Landscape => WidthMm > HeightMm * 1.05;

    public bool Portrait => HeightMm > WidthMm * 1.05;

    public bool Square => !Landscape && !Portrait;

    public double Aspect => WidthMm / HeightMm;
}

/// <summary>
/// The format table. Add a row to offer another size; nothing else needs to change (the layout follows the shape of the page).
/// Booklet sizes (trim of one page of the folded booklet, the part that slides into the case):
/// * CD jewel case booklet: 120 x 120 mm (4.724 in square), the front insert of the standard jewel case
///   (https://v2.4over4.com/guide/dvd-and-cd-case-dimensions-template-and-setup-guide, ECMA-331 jewel case).
/// * DVD case (Amaray) booklet: 129 x 183 mm, one panel of the 273 x 183 mm wrap-around insert (129.5 front + 14 spine + 129.5 back)
///   (https://www.avery.co.uk/product/dvd-case-inserts-j8437-25, https://www.4over4.com/guide/dvd-cover-size-dimensions-and-print-specs).
/// * Blu-ray case booklet: 130 x 148 mm, one panel of the 273 x 148 mm Blu-ray wrap-around insert; sources give 126 to 130 mm for the width and
///   148 mm for the height (https://cdrom2go.com/dimensions-blu-ray-case, https://www.bpg-usa.com/fileadmin/downloads/Templates/Blu-Ray/CL118_Blu-Ray_Book/CL118_Blu-Ray_Book.pdf).
/// </summary>
public static class BookFormats
{
    public const double DefaultBleedMm = 3;

    public static readonly IReadOnlyList<BookFormat> All = new[]
    {
        new BookFormat("a4-landscape", BookFamily.Photobook, 297, 210),
        new BookFormat("a4-portrait", BookFamily.Photobook, 210, 297),
        new BookFormat("square-30", BookFamily.Photobook, 300, 300),
        new BookFormat("square-21", BookFamily.Photobook, 210, 210),
        new BookFormat("booklet-cd", BookFamily.Booklet, 120, 120),
        new BookFormat("booklet-dvd", BookFamily.Booklet, 129, 183),
        new BookFormat("booklet-bluray", BookFamily.Booklet, 130, 148),
    };

    public static BookFormat Find(string? id)
    {
        return All.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal)) ?? throw new ArgumentException($"Unknown book format '{id}'.");
    }

    public static BookFormat? TryFind(string? id)
    {
        return All.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));
    }

    /// <summary>The margin of the live area (where text and photos stay clear of the trim edge), in millimetres.</summary>
    public static double MarginMm(BookFormat format)
    {
        var short_ = Math.Min(format.WidthMm, format.HeightMm);
        return format.Family == BookFamily.Booklet ? Math.Round(short_ * 0.075, 1) : Math.Round(Math.Clamp(short_ * 0.06, 9, 17), 1);
    }

    /// <summary>Extra margin on the side of the binding, in millimetres.</summary>
    public static double GutterMm(BookFormat format)
    {
        return format.Family == BookFamily.Booklet ? 1.5 : Math.Round(Math.Min(format.WidthMm, format.HeightMm) * 0.02, 1);
    }

    /// <summary>Gap between two photos on a page.</summary>
    public static double GapMm(BookFormat format)
    {
        return format.Family == BookFamily.Booklet ? 3 : Math.Round(Math.Clamp(Math.Min(format.WidthMm, format.HeightMm) * 0.025, 4, 7), 1);
    }

    /// <summary>Type scale: 1 at A4 height (210 mm), bigger for the small booklet pages (larger type relative to the page).</summary>
    public static double TypeScale(BookFormat format)
    {
        var short_ = Math.Min(format.WidthMm, format.HeightMm);
        return format.Family == BookFamily.Booklet ? Math.Clamp(short_ / 120.0, 0.9, 1.15) * 1.0 : Math.Clamp(short_ / 210.0, 0.85, 1.35);
    }
}
