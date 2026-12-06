namespace Muninn.Core.Covers;

/// <summary>A suggestion: a full design and why it was made.</summary>
public sealed record CoverProposal(string Id, CoverDesign Design);

/// <summary>
/// Builds the automatic proposals: picks the best pictures of the film as heroes (aesthetic score, sharpness, faces, a clear subject, enough pixels), and
/// makes five or six designs in different styles, each with a palette taken from its own hero, coherent with the film's theme and fonts.
/// </summary>
public static class CoverProposals
{
    /// <summary>How well a picture works as a cover hero, 0..1: pretty, sharp, big enough to print, people or a clear subject, and a crop that keeps them.</summary>
    public static double Score(CoverImage image)
    {
        var aesthetic = image.Aesthetic > 0 ? Math.Clamp((image.Aesthetic - 3.5) / 3.5, 0, 1) : 0.45;
        var sharp = image.Sharpness > 0 ? image.Sharpness : 0.5;
        var pixels = Math.Max(1, image.Width) * (double)Math.Max(1, image.Height);
        var size = Math.Clamp(pixels / 8_000_000.0, 0.05, 1);
        var subject = image.Faces.Count > 0 ? 0.12 : image.Subject is not null ? 0.08 : 0;
        var score = (0.46 * aesthetic) + (0.22 * sharp) + (0.2 * Math.Sqrt(size)) + subject;

        // A portrait cover shows a narrow slice of a landscape photo: faces and subject must fit in it.
        if (image.Width > 0 && image.Height > 0)
        {
            var visible = CoverAnalysis.Visible(image with { Crop = new CoverCrop() }, 0.7);
            foreach (var focus in new[] { Union(image.Faces) ?? image.Subject }.Where(f => f is not null))
            {
                if (focus!.W > visible.W * 0.95)
                {
                    score -= 0.12;
                }
            }
        }

        return score;
    }

    /// <summary>The picture has a place for a title on a portrait cover that is free of faces and of the subject.</summary>
    public static bool TitleFits(CoverImage image, CoverImageCache images)
    {
        var map = images.Importance(image);
        return map is null || CoverAnalysis.ChooseZone(CoverStyle.PortraitZones(true, 0.07), map, image, 0.7).Clear;
    }

    public static NRect? Union(IReadOnlyList<NRect> boxes)
    {
        if (boxes.Count == 0)
        {
            return null;
        }

        var x0 = boxes.Min(b => b.X);
        var y0 = boxes.Min(b => b.Y);
        var x1 = boxes.Max(b => b.Right);
        var y1 = boxes.Max(b => b.Bottom);
        return new NRect(x0, y0, x1 - x0, y1 - y0);
    }

    public static IReadOnlyList<CoverProposal> Build(CoverBasics basics, IReadOnlyList<CoverImage> candidates, CoverGeo? geo, CoverImageCache? cache = null)
    {
        var ranked = candidates.Where(c => File.Exists(c.Path)).GroupBy(c => c.Path, StringComparer.Ordinal).Select(g => g.First())
            .OrderByDescending(Score).ThenBy(c => c.Path, StringComparer.Ordinal).ToList();
        if (ranked.Count == 0)
        {
            return Array.Empty<CoverProposal>();
        }

        var own = cache is null ? new CoverImageCache() : null;
        var images = cache ?? own!;
        try
        {
            var proposals = new List<CoverProposal>();
            var filmFont = CoverContent.FontIdFor(basics.FilmFont);
            if (filmFont == "caveat")
            {
                filmFont = null;
            }

            var palettes = new Dictionary<string, List<CoverPalette>>(StringComparer.Ordinal);
            List<CoverPalette> PalettesOf(CoverImage image)
            {
                if (!palettes.TryGetValue(image.Path, out var list))
                {
                    var bitmap = images.Get(image.Path, 160);
                    list = bitmap is null ? new List<CoverPalette> { new() } : CoverAnalysis.PaletteVariants(bitmap);
                    palettes[image.Path] = list;
                }

                return list;
            }

            var withFaces = ranked.FirstOrDefault(c => c.Faces.Count > 0);
            var hasRoute = basics.Route.Count >= 2 && geo is not null;
            var plan = new List<(string Style, int HeroIndex, int Variant, string? Font)>
            {
                ("poster", 0, -1, filmFont),
                ("editorial", Math.Min(1, ranked.Count - 1), 0, filmFont),
                ("minimal", Math.Min(2, ranked.Count - 1), 2, null),
                ("mosaic", 0, 1, null),
                ("polaroid", Math.Min(3, ranked.Count - 1) % Math.Max(1, ranked.Count), 2, null),
            };
            if (hasRoute)
            {
                plan.Add(("map", Math.Min(1, ranked.Count - 1), 1, null));
            }

            var index = 0;
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (style, heroIndex, variant, font) in plan)
            {
                var hero = ranked[heroIndex];
                if (style == "poster")
                {
                    // The poster puts its title over the picture: take the best one that has a clear place for it.
                    hero = ranked.Take(8).FirstOrDefault(c => TitleFits(c, images)) ?? hero;
                }

                if (style != "mosaic" && used.Contains(hero.Path))
                {
                    hero = ranked.FirstOrDefault(c => !used.Contains(c.Path)) ?? hero;
                }

                if (style == "map")
                {
                    // The map's own picture is a place, not a portrait or a plate of food: a geotagged landscape first, then any landscape without faces.
                    hero = ranked.Where(c => c.Faces.Count == 0 && c.Width >= c.Height)
                        .OrderByDescending(c => c.Lat.HasValue && c.Lon.HasValue ? 1 : 0)
                        .FirstOrDefault() ?? hero;
                }

                used.Add(hero.Path);
                var rest = ranked.Where(c => c.Path != hero.Path).Take(8).ToList();
                var cs = CoverStyles.Find(style);
                var palette = variant < 0 ? (basics.ThemePalette ?? PalettesOf(hero)[0]) : PalettesOf(hero)[Math.Min(variant, PalettesOf(hero).Count - 1)];
                var chapters = basics.Chapters.Count >= 2;
                var back = style is "poster" or "editorial" or "minimal" ? (chapters ? "chapters" : "grid") : (rest.Count >= 3 ? "grid" : chapters ? "chapters" : "none");
                var design = new CoverDesign
                {
                    Style = style,
                    Font = font ?? "auto",
                    Title = basics.Title,
                    Subtitle = basics.Subtitle,
                    Synopsis = basics.Synopsis,
                    Tech = basics.Tech,
                    TechDvd = basics.TechDvd,
                    Duration = basics.Duration,
                    Lang = basics.Lang,
                    Hero = hero,
                    ThumbHero = hero.Faces.Count == 0 ? withFaces : null,
                    Images = rest,
                    Palette = palette,
                    Chapters = basics.Chapters,
                    Credits = basics.Credits,
                    BackMode = back,
                    Route = basics.Route,
                    Seed = basics.Seed + index,
                };
                if (cs.Available(design, geo))
                {
                    proposals.Add(new CoverProposal($"{style}-{index}", design));
                }

                index++;
            }

            return proposals;
        }
        finally
        {
            own?.Dispose();
        }
    }
}
