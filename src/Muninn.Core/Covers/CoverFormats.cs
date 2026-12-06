namespace Muninn.Core.Covers;

/// <summary>The printable pieces a film can get.</summary>
public enum CoverFormat
{
    /// <summary>Wrap-around insert of a standard Amaray-style Blu-ray case (back, spine, front).</summary>
    BluRayCase,

    /// <summary>Wrap-around insert of a standard 14 mm DVD case.</summary>
    DvdCase,

    /// <summary>Front booklet cover of a CD jewel case (one page; the outer cover of the booklet).</summary>
    CdFront,

    /// <summary>Back tray inlay of a CD jewel case with its two spines.</summary>
    CdBack,

    /// <summary>Artwork for direct disc printing (120 mm disc, printable ring).</summary>
    DiscPrint,

    /// <summary>A4 sheet with two adhesive disc labels.</summary>
    DiscLabelSheet,

    /// <summary>YouTube thumbnail, 1280 x 720 pixels.</summary>
    YouTube,
}

public enum PanelRole
{
    Front,
    Spine,
    Back,

    /// <summary>The whole disc face (a square holding the printable circle).</summary>
    Disc,

    /// <summary>The thumbnail.</summary>
    Thumb,
}

/// <summary>A rectangle in millimetres, origin at the top-left corner of the trim (finished size), x to the right, y down.</summary>
public sealed record MmRect(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + (W / 2);
    public double CenterY => Y + (H / 2);
}

public sealed record CoverPanel(PanelRole Role, MmRect Rect, bool Mirrored = false);

/// <summary>Sizes a person can change: the spine of the Blu-ray case (11 to 14 mm) and the disc geometry.</summary>
public sealed record CoverOptions
{
    /// <summary>Blu-ray case spine in mm, 11 to 14.</summary>
    public double BluRaySpineMm { get; init; } = CoverFormats.BluRaySpineDefault;

    /// <summary>Diameter of the inner edge of the printable ring on discs printed directly (22 to 24 mm is "hub printable" media; about 41 mm is standard printable).</summary>
    public double DiscInnerMm { get; init; } = CoverFormats.DiscInnerDefault;

    /// <summary>Diameter of the hole of an adhesive label.</summary>
    public double LabelHoleMm { get; init; } = CoverFormats.LabelHoleDefault;

    /// <summary>Diameter of an adhesive label (116 or 117 mm).</summary>
    public double LabelOuterMm { get; init; } = CoverFormats.LabelOuterDefault;
}

/// <summary>Where the artwork goes and how big it is, for one format. Everything in millimetres in trim space unless <see cref="IsScreen"/>.</summary>
public sealed record FormatSpec
{
    public required CoverFormat Format { get; init; }
    public required string Id { get; init; }

    /// <summary>Finished size.</summary>
    public required double TrimW { get; init; }
    public required double TrimH { get; init; }

    /// <summary>Extra artwork beyond the trim on every side.</summary>
    public required double BleedMm { get; init; }
    public required IReadOnlyList<CoverPanel> Panels { get; init; }

    /// <summary>Vertical folds (x positions) of a wrap or tray, for the guides.</summary>
    public IReadOnlyList<double> FoldsX { get; init; } = Array.Empty<double>();

    /// <summary>Round pieces: centre of each, outer diameter and hole (inner) diameter.</summary>
    public IReadOnlyList<(double Cx, double Cy)> Circles { get; init; } = Array.Empty<(double, double)>();
    public double OuterDiameter { get; init; }
    public double InnerDiameter { get; init; }

    /// <summary>Screen formats (the thumbnail) are measured in pixels, not millimetres.</summary>
    public bool IsScreen { get; init; }

    /// <summary>Which sides of a panel carry the bleed (the outer edges of the sheet).</summary>
    public CoverPanel? Panel(PanelRole role) => Panels.FirstOrDefault(p => p.Role == role);

    public double SheetW => TrimW + (2 * BleedMm);
    public double SheetH => TrimH + (2 * BleedMm);
}

/// <summary>
/// The format table: the one place with the print sizes. Millimetres, finished (trim) size; artwork also runs 3 mm past the trim (bleed) on paper.
/// Sources (checked 06/12/2026):
/// Blu-ray case: height 148 mm, panels 128.5 to 129 mm, spine 11 to 14 mm (US and German cases 11 to 12, UK 14):
///   RonyaSoft «Popular DVD Case Dimensions &amp; Cover Sizes» (ronyasoft.com/products/cd-dvd-label-maker/articles/popular_dvd_case_dimensions),
///   Kunaki artwork specification (kunaki.com/artwork.htm), DVD Talk «Blu-ray cover dimensions» (forum.dvdtalk.com/.../581715).
/// DVD case (14 mm): wrap 273 x 183 mm, spine 14 mm, panels 129.5 mm: Avery «DVD Case Inserts J8437» (273 x 183 mm), 4over4 «DVD cover size and print specs».
/// CD jewel case: front booklet page 120 x 120 mm; back tray card 150 x 118 mm = 137 mm centre panel + two 6.5 mm spines: Disc Makers jewel-case templates
///   (discmakers.com/templates/jewelcase), madegooddesigns «CD Case Template».
/// Bleed: 3 mm (4over4 and print shops ask for 1/8 inch = 3.2 mm; 3 mm is the usual metric value).
/// Printed disc: printable face up to 118 mm outer; hub-printable media start at 22 to 24 mm inner (Rimage printable-area manual: 118 / 24 mm; Canon printer manual
///   for the area limits). The inner diameter is a setting because every brand differs: measure the media.
/// Adhesive labels: A4 sheet, two labels of 116 mm (Herma 4471/5079) or 117 mm (Avery J8676/L7676) with a 41 mm hole (Herma).
///   The two centres on the sheet are the common 2-up layout; check them against the sheet's own template.
/// YouTube thumbnail: 1280 x 720 px (16:9), JPG, PNG or GIF, under 2 MB: YouTube Help «Add video thumbnails».
/// </summary>
public static class CoverFormats
{
    public const double BleedMm = 3;
    public const double BleedDiscMm = 1;
    public const double BluRayHeight = 148;
    public const double BluRayPanel = 129;
    public const double BluRaySpineDefault = 11;
    public const double DvdHeight = 183;
    public const double DvdPanel = 129.5;
    public const double DvdSpine = 14;
    public const double CdFrontSize = 120;
    public const double CdTrayCentre = 137;
    public const double CdTraySpine = 6.5;
    public const double CdTrayHeight = 118;
    public const double DiscOuterDefault = 118;
    public const double DiscInnerDefault = 24;
    public const double LabelOuterDefault = 116;
    public const double LabelHoleDefault = 41;
    public const double A4W = 210;
    public const double A4H = 297;
    public const int YouTubeWidth = 1280;
    public const int YouTubeHeight = 720;
    public const long YouTubeMaxBytes = 2_000_000;

    /// <summary>Centres of the two labels on the A4 sheet (millimetres from the top).</summary>
    public static readonly double[] LabelCentresY = { 74, 223 };

    public static IReadOnlyList<CoverFormat> All { get; } = Enum.GetValues<CoverFormat>();

    public static string IdOf(CoverFormat format)
    {
        return format switch
        {
            CoverFormat.BluRayCase => "bluray-case",
            CoverFormat.DvdCase => "dvd-case",
            CoverFormat.CdFront => "cd-front",
            CoverFormat.CdBack => "cd-back",
            CoverFormat.DiscPrint => "disc-print",
            CoverFormat.DiscLabelSheet => "disc-label",
            _ => "youtube",
        };
    }

    public static bool TryParse(string? id, out CoverFormat format)
    {
        foreach (var f in All)
        {
            if (string.Equals(IdOf(f), id, StringComparison.OrdinalIgnoreCase))
            {
                format = f;
                return true;
            }
        }

        format = default;
        return false;
    }

    public static FormatSpec Get(CoverFormat format, CoverOptions? options = null)
    {
        var o = options ?? new CoverOptions();
        switch (format)
        {
            case CoverFormat.BluRayCase:
            {
                var spine = Math.Clamp(o.BluRaySpineMm, 11, 14);
                return Wrap(format, BluRayPanel, spine, BluRayHeight);
            }

            case CoverFormat.DvdCase:
                return Wrap(format, DvdPanel, DvdSpine, DvdHeight);
            case CoverFormat.CdFront:
                return new FormatSpec
                {
                    Format = format,
                    Id = IdOf(format),
                    TrimW = CdFrontSize,
                    TrimH = CdFrontSize,
                    BleedMm = BleedMm,
                    Panels = new[] { new CoverPanel(PanelRole.Front, new MmRect(0, 0, CdFrontSize, CdFrontSize)) },
                };
            case CoverFormat.CdBack:
            {
                var w = CdTrayCentre + (2 * CdTraySpine);
                return new FormatSpec
                {
                    Format = format,
                    Id = IdOf(format),
                    TrimW = w,
                    TrimH = CdTrayHeight,
                    BleedMm = BleedMm,
                    Panels = new[]
                    {
                        // On a jewel-case tray card both spines read top to bottom when the case lies face up in its usual
                        // orientation, so on the flat sheet they run in opposite directions. The right spine is the hinge
                        // spine (the sheet is seen from the back of the case): it keeps the DVD/Blu-ray direction, a 90°
                        // clockwise turn with the letter tops outwards. The left one is that spine turned half round.
                        new CoverPanel(PanelRole.Spine, new MmRect(0, 0, CdTraySpine, CdTrayHeight), Mirrored: true),
                        new CoverPanel(PanelRole.Back, new MmRect(CdTraySpine, 0, CdTrayCentre, CdTrayHeight)),
                        new CoverPanel(PanelRole.Spine, new MmRect(CdTraySpine + CdTrayCentre, 0, CdTraySpine, CdTrayHeight)),
                    },
                    FoldsX = new[] { CdTraySpine, CdTraySpine + CdTrayCentre },
                };
            }

            case CoverFormat.DiscPrint:
            {
                var d = DiscOuterDefault;
                return new FormatSpec
                {
                    Format = format,
                    Id = IdOf(format),
                    TrimW = d,
                    TrimH = d,
                    BleedMm = BleedDiscMm,
                    Panels = new[] { new CoverPanel(PanelRole.Disc, new MmRect(0, 0, d, d)) },
                    Circles = new[] { (d / 2, d / 2) },
                    OuterDiameter = d,
                    InnerDiameter = Math.Clamp(o.DiscInnerMm, 15, 45),
                };
            }

            case CoverFormat.DiscLabelSheet:
            {
                var d = Math.Clamp(o.LabelOuterMm, 110, 118);
                return new FormatSpec
                {
                    Format = format,
                    Id = IdOf(format),
                    TrimW = A4W,
                    TrimH = A4H,
                    BleedMm = 0,
                    Panels = LabelCentresY.Select(cy => new CoverPanel(PanelRole.Disc, new MmRect((A4W - d) / 2, cy - (d / 2), d, d))).ToList(),
                    Circles = LabelCentresY.Select(cy => (A4W / 2, cy)).ToList(),
                    OuterDiameter = d,
                    InnerDiameter = Math.Clamp(o.LabelHoleMm, 15, 45),
                };
            }

            default:
                return new FormatSpec
                {
                    Format = CoverFormat.YouTube,
                    Id = IdOf(CoverFormat.YouTube),
                    TrimW = YouTubeWidth,
                    TrimH = YouTubeHeight,
                    BleedMm = 0,
                    IsScreen = true,
                    Panels = new[] { new CoverPanel(PanelRole.Thumb, new MmRect(0, 0, YouTubeWidth, YouTubeHeight)) },
                };
        }
    }

    private static FormatSpec Wrap(CoverFormat format, double panel, double spine, double height)
    {
        var w = (2 * panel) + spine;
        return new FormatSpec
        {
            Format = format,
            Id = IdOf(format),
            TrimW = w,
            TrimH = height,
            BleedMm = BleedMm,
            Panels = new[]
            {
                new CoverPanel(PanelRole.Back, new MmRect(0, 0, panel, height)),
                new CoverPanel(PanelRole.Spine, new MmRect(panel, 0, spine, height)),
                new CoverPanel(PanelRole.Front, new MmRect(panel + spine, 0, panel, height)),
            },
            FoldsX = new[] { panel, panel + spine },
        };
    }
}
