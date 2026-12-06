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
/// * DVD case (Amaray) booklet: 120 x 180 mm. The booklet goes inside the case, under the clips, so it is narrower than one panel of the
///   273 x 183 mm wrap-around insert (that panel is the paper under the clear outer sleeve). Print-shop and replication templates:
///   120 x 180 mm (https://print24.com/ie/printing-products/brochures/brochures-dvd-booklet, https://saxoprint.co.uk/multimedia-printing/cd-dvd-booklets),
///   4.75 x 7.25 in = 120.7 x 184.2 mm (https://nextdayflyers.com/cd-dvd-products-printing/dvd-booklet-inserts.php),
///   4.875 x 7.3125 in = 123.8 x 185.7 mm (Coral Graphics CL141, https://www.bpg-usa.com/fileadmin/downloads/Templates/DVD/CL141_DVD_Book/CL141_DVD_book.pdf),
///   250 x 182 mm flat = 125 x 182 mm folded (https://www.duplication.com/printspecs/dvd.htm). The sources disagree by a few millimetres;
///   the smallest one is taken because it is the one sure to fit inside the case.
/// * Blu-ray case booklet: 117.5 x 145.3 mm. Sources: 4.625 x 5.75 in = 117.5 x 146 mm (Coral Graphics CL118,
///   https://www.bpg-usa.com/fileadmin/downloads/Templates/Blu-Ray/CL118_Blu-Ray_Book/CL118_Blu-Ray_Book.pdf),
///   117.5 x 145.3 mm (RonyaSoft «Blu-ray insert», https://www.ronyasoft.com/products/cd-dvd-label-maker/tutorials/how_to_make_a_blu_ray_cover/),
///   about 4.75 x 5.9 in = 120.7 x 150 mm (https://cdrom2go.com/knowledgebase-blu-ray-cases). Again the smallest is taken so it fits inside
///   the case; the 148 mm high wrap-around insert of the outer sleeve is a cover format (CoverFormats), not a booklet.
/// Case makers differ by a millimetre or so: print one copy and try it in the case before printing many.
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
        new BookFormat("booklet-dvd", BookFamily.Booklet, 120, 180),
        new BookFormat("booklet-bluray", BookFamily.Booklet, 117.5, 145.3),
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
