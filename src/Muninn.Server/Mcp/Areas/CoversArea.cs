using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Covers;
using Muninn.Core.Localization;
using Muninn.Core.Photobook;
using Muninn.Disc;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Covers for the case, the disc and the video, drawn from the pictures of the film.</summary>
internal static class CoversArea
{
    private const int MostText = SentenceText.Longest;

    private static readonly string[] Backs = { "chapters", "grid", "none" };

    public sealed record OptionsArgs;

    public sealed record ProposeArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("How many designs.")]
        [Range(1, 6)]
        public int Count { get; init; } = 6;

        [Description("Another number gives other designs.")]
        [Range(1, 9999)]
        public int? Seed { get; init; }

        [Description("A menu theme of muninn_check, to match the colours of the disc menu.")]
        [AgentText]
        public string? MenuTheme { get; init; }
    }

    public sealed record OpenArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }
    }

    public record DesignArgs
    {
        [Description("Id of the design, cover-…, from covers.propose, covers.open or covers.edit.")]
        [AgentText]
        public required string Design { get; init; }
    }

    /// <summary>What a disc case and a printer need to fit.</summary>
    public sealed record Measures
    {
        [Description("Width of the spine of a Blu-ray case, in mm.")]
        [Range(11, 14)]
        public double? BluraySpineMm { get; init; }

        [Description("Diameter of the printed ring's hole on a printable disc, in mm.")]
        [Range(15, 45)]
        public double? DiscInnerMm { get; init; }

        [Description("Diameter of the hole of a paper label, in mm.")]
        [Range(15, 45)]
        public double? LabelHoleMm { get; init; }

        [Description("Outer diameter of a paper label, in mm.")]
        [Range(110, 120)]
        public double? LabelOuterMm { get; init; }
    }

    public sealed record DesignColors
    {
        [Description("Dark background, as #15171d. The other colours are written the same way.")]
        [AgentText]
        public string? Bg { get; init; }

        [Description("Light text on the background.")]
        [AgentText]
        public string? Ink { get; init; }

        [AgentText]
        public string? Accent { get; init; }

        [Description("Light paper of the minimal styles.")]
        [AgentText]
        public string? Paper { get; init; }

        [Description("Dark text on the paper.")]
        [AgentText]
        public string? PaperInk { get; init; }
    }

    public sealed record EditArgs : DesignArgs
    {
        [Description("One of the styles of covers.view (mosaic and polaroid need more pictures; map needs a route).")]
        [AgentText]
        public string? Style { get; init; }

        [Description("A font of covers.options, or auto for that of the style.")]
        [AgentText]
        public string? Font { get; init; }

        [AgentText]
        public string? Title { get; init; }

        [AgentText]
        public string? Subtitle { get; init; }

        [Description("The text of the back.")]
        [AgentText]
        public string? Synopsis { get; init; }

        [Description("Take the text Muninn writes for the back instead.")]
        public bool AutoSynopsis { get; init; }

        [Description("The line about the disc, as 'Blu-ray · 4K UHD'.")]
        [AgentText]
        public string? Tech { get; init; }

        [Description("What the back shows beside the text: chapters, grid (pictures) or none.")]
        [AgentText]
        public string? Back { get; init; }

        [Description("Number of the main picture, from covers.view.")]
        [Range(1, 1000)]
        public int? Picture { get; init; }

        [Description("Or the full path of any other photo, for the main picture.")]
        [AgentPath(PathRole.Photo)]
        public CheckedPath? Photo { get; init; }

        [Description("How much closer the main picture is.")]
        [Range(1, 3)]
        public double? Zoom { get; init; }

        [Description("Which part of the main picture shows: 0 is the left edge, 1 the right one.")]
        [Range(0, 1)]
        public double? CropX { get; init; }

        [Description("0 is the top edge, 1 the bottom one.")]
        [Range(0, 1)]
        public double? CropY { get; init; }

        [Description("Number of a palette of covers.view.")]
        [Range(1, 50)]
        public int? Palette { get; init; }

        [Description("Colours to change; the others stay.")]
        public DesignColors? Colors { get; init; }
    }

    public sealed record PreviewArgs : DesignArgs
    {
        [Description("bluray-case, dvd-case, cd-front, cd-back, disc-print, disc-label or youtube.")]
        [AgentText]
        public string Format { get; init; } = "bluray-case";

        [Description("The longest side of the picture, in pixels.")]
        [Range(200, 2400)]
        public int Size { get; init; } = 1200;

        [Description("Draw where it is cut and folded.")]
        public bool Guides { get; init; }

        public Measures? Measures { get; init; }
    }

    public sealed record PicturesArgs : DesignArgs;

    public sealed record ExportArgs : LongJobArgs
    {
        [Description("Id of the design, cover-….")]
        [AgentText]
        public required string Design { get; init; }

        [Description("Name of a folder of the output folder, new or not. The files are called '<name>-<format>'; none that exists is written over.")]
        [AgentPath(PathRole.NewFolder)]
        public required CheckedPath OutFolder { get; init; }

        [Description("Name of the files. Without it, the title of the cover.")]
        [AgentText]
        public string? Name { get; init; }

        [Description("Any of bluray-case, dvd-case, cd-front, cd-back, disc-print, disc-label and youtube. Without it, all of them.")]
        [AgentText]
        public IReadOnlyList<string>? Formats { get; init; }

        [Description("A PDF of the exact size, to print.")]
        public bool Pdf { get; init; } = true;

        [Description("A PNG at 300 dpi.")]
        public bool Png { get; init; } = true;

        [Description("Cutting and folding marks in the PDF.")]
        public bool Marks { get; init; } = true;

        [Description("jpg or png, for the YouTube thumbnail.")]
        [AgentText]
        public string Thumbnail { get; init; } = "jpg";

        public Measures? Measures { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<OptionsArgs>("covers.options", "Kinds of cover with their size, styles and fonts.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Planned<ProposeArgs>("covers.propose", "Designs a few covers from the film: it looks for the best pictures and tries several styles. It gives the id of each design and a picture with all of them.", AgentEffect.Reads, longJob: true, PlanProposeAsync);
        yield return AgentAction.Create<OpenArgs>("covers.open", "Opens the design saved beside the film.", AgentEffect.Reads, OpenAsync);
        yield return AgentAction.Create<DesignArgs>("covers.view", "What a design has: texts, style and the ones it could have, colours, palettes and the pictures of the film to choose from.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<PicturesArgs>("covers.pictures", "A sheet with the pictures of the film the cover can have, numbered as in covers.view from left to right and from top to bottom.", AgentEffect.Reads, PicturesAsync);
        yield return AgentAction.Create<PreviewArgs>("covers.preview", "Draws one format of a design.", AgentEffect.Reads, PreviewAsync);
        yield return AgentAction.Create<EditArgs>("covers.edit", "Changes a design. The answer has the id of the changed one; the one before stays as it was.", AgentEffect.Reads, EditAsync);
        yield return AgentAction.Planned<ExportArgs>("covers.export", "Writes the covers to print and the thumbnail, in the output folder.", AgentEffect.MakesFiles, longJob: true, PlanExportAsync);
        yield return AgentAction.Planned<DesignArgs>("covers.save", "Saves the design beside the film, where Muninn finds it and the booklet takes its look from.", AgentEffect.Overwrites, longJob: false, PlanSaveAsync);
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, OptionsArgs args, CancellationToken ct)
    {
        var known = await context.Engine.CallAsync("covers.formats", new { }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            formats = known.GetProperty("formats").EnumerateArray().Select(f => new { format = f.Str("id"), name = f.Str("name"), size = f.GetProperty("screen").GetBoolean() ? "1280x720" : $"{f.GetProperty("trimW")}x{f.GetProperty("trimH")} mm" }),
            styles = known.GetProperty("styles").EnumerateArray().Select(s => new { style = s.Str("id"), name = s.Str("name"), works_here = s.GetProperty("mapAvailable").GetBoolean() }),
            fonts = known.GetProperty("fonts").EnumerateArray().Select(f => new { font = f.Str("id"), name = f.Str("name") }),
            backs = Backs,
        });
    }

    // ---- to get a design ----

    private static async Task<AgentPlan> PlanProposeAsync(AgentContext context, ProposeArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        if (args.MenuTheme is not null)
        {
            AreaTools.OneOf("menu_theme", args.MenuTheme, MenuThemes.All.Select(t => t.Id));
        }

        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        Preflight.RequireMedia(film);
        var view = OnlineMaps.Drawn(context.Settings, film.View(args.Section));
        return new AgentPlan(async token =>
        {
            context.Progress(new JobProgress("covers"));
            var reply = await context.Engine.CallAsync("covers.propose", new { project = view, count = args.Count, seed = args.Seed, menuTemplate = args.MenuTheme, language = Loc.Current }, AreaTools.Follow(context), token).ConfigureAwait(false);
            var places = PaintedPlaces.NamesIn(view);
            var pictures = reply.GetProperty("candidates").EnumerateArray().Select(c => c.Clone()).ToList();
            var made = reply.GetProperty("proposals").EnumerateArray().Select(p => new Drafts.Cover(film.Handle, p.GetProperty("design").Clone(), reply.GetProperty("basics").Clone(), pictures, reply.GetProperty("mapAvailable").GetBoolean(), OwnIn(film, p.GetProperty("design")), places)).ToList();
            var ids = made.Select(d => Drafts.Keep(context, "cover", d)).ToList();
            var shots = new List<string>();
            for (var i = 0; i < made.Count; i++)
            {
                context.Progress(new JobProgress("covers", i, made.Count));
                shots.Add((await DrawAsync(context, made[i].Design, "bluray-case", 900, false, null, token).ConfigureAwait(false)).Png);
            }

            var sheet = await AreaTools.SheetAsync(context, shots, "covers", token, 640, 360).ConfigureAwait(false);
            return AreaTools.Pictured(context, sheet, "image/jpeg", !made.Any(PaintedPlaces.InCover), new { designs = made.Select((d, i) => new { n = i + 1, design = ids[i], style = d.Design.Str("style"), font = d.Design.Str("font"), title = TitleOf(context, d) }), pictures = pictures.Count });
        }, Binding: $"{film.Handle} {film.Revision}");
    }

    private static async Task<AgentReply> OpenAsync(AgentContext context, OpenArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var path = await Drafts.SavedCoverAsync(context, film, ct).ConfigureAwait(false) ?? throw AgentException.Say("no-saved-cover");
        var reply = await context.Engine.CallAsync("covers.load", new { path }, null, ct).ConfigureAwait(false);
        var saved = await context.Rules.QueryAsync("covers.saved", new { reply }, ct).ConfigureAwait(false);
        var design = saved.Maybe("design")?.Clone() ?? throw AgentException.Say("no-saved-cover");
        var basics = (await context.Engine.CallAsync("covers.basics", new { project = film.Json, language = Loc.Current }, null, ct).ConfigureAwait(false)).GetProperty("basics").Clone();
        var pictures = design.GetProperty("images").EnumerateArray().Prepend(design.GetProperty("hero")).Select(i => i.Clone()).DistinctBy(i => i.Str("path")).ToList();
        var map = (await context.Engine.CallAsync("covers.formats", new { }, null, ct).ConfigureAwait(false)).GetProperty("styles").EnumerateArray().Any(s => s.Str("id") == "map" && s.GetProperty("mapAvailable").GetBoolean());
        var draft = new Drafts.Cover(film.Handle, design, basics, pictures, map, OwnIn(film, design), PaintedPlaces.NamesIn(film.Project));
        return await ViewOfAsync(context, Drafts.Keep(context, "cover", draft), draft, ct, saved.Str("notice") == "picturesMissing").ConfigureAwait(false);
    }

    /// <summary>The title, when it is one that the agent gave the film.</summary>
    private static IReadOnlyList<string> OwnIn(OpenFilm film, JsonElement design)
    {
        return IsTyped(film, design.Str("title")) ? new[] { "title" } : Array.Empty<string>();
    }

    /// <summary>Whether a title that Muninn took from a film is there because the agent wrote it.</summary>
    internal static bool IsTyped(OpenFilm film, string? title)
    {
        return film.Typed.Has("title", title) || film.Project.Films.Any(f => film.Typed.Has($"{f.Id}/name", title) || film.Typed.Has($"{f.Id}/intro", title));
    }

    // ---- to look at it ----

    private static Task<AgentReply> ViewAsync(AgentContext context, DesignArgs args, CancellationToken ct)
    {
        return ViewOfAsync(context, args.Design, Drafts.GetCover(context, args.Design), ct);
    }

    private static async Task<AgentReply> ViewOfAsync(AgentContext context, string id, Drafts.Cover draft, CancellationToken ct, bool? missing = null)
    {
        var d = draft.Design.As<CoverDesign>();
        // what Muninn writes there names places
        string? Text(string name, string value)
        {
            return draft.Own.Contains(name) || context.Settings.Allows(AgentSetting.PlaceNames) ? value : null;
        }

        var hidden = !context.Settings.Allows(AgentSetting.PlaceNames) && (PaintedPlaces.IsTitleNamed(draft) || (d.Subtitle.Length > 0 && !draft.Own.Contains("subtitle")) || (d.Synopsis.Length > 0 && !draft.Own.Contains("synopsis")) || (d.Chapters.Count > 0));
        return new AgentReply(new
        {
            design = id,
            film = draft.Film,
            style = d.Style,
            styles = await StylesAsync(context, draft, ct).ConfigureAwait(false),
            font = d.Font,
            title = TitleOf(context, draft),
            subtitle = Text("subtitle", d.Subtitle),
            synopsis = Text("synopsis", d.Synopsis),
            // it goes cut, as any text of a film
            synopsis_characters = d.Synopsis.Length > Untrusted.MaxLength ? d.Synopsis.Length : (int?)null,
            tech = d.Tech,
            duration = d.Duration,
            back = d.BackMode,
            chapters = d.Chapters.Count,
            texts_hidden = hidden ? Out.Say(Loc.T("mcp.covers.textsHidden", ("argument", McpSettings.PlaceNamesArg))) : null,
            colors = ColorsOf(d.Palette),
            palettes = (await PalettesAsync(context, draft, ct).ConfigureAwait(false)).Select((p, i) => new { palette = i + 1, colors = ColorsOf(p.As<CoverPalette>()) }),
            main = new { picture = Number(draft, d.Hero), zoom = d.Hero?.Crop.Zoom, crop_x = d.Hero?.Crop.X, crop_y = d.Hero?.Crop.Y },
            pictures = draft.Pictures.Select((p, i) => (Image: p.As<CoverImage>(), N: i + 1)).Select(p => new { picture = p.N, file = Path.GetFileName(p.Image.VideoSource ?? p.Image.Path), second = p.Image.VideoAt, size = $"{p.Image.Width}x{p.Image.Height}", faces = p.Image.Faces.Count }),
            missing_pictures = missing,
        });
    }

    /// <summary>A film without a name has the place of its opening on its cover.</summary>
    private static string? TitleOf(AgentContext context, Drafts.Cover draft)
    {
        return PaintedPlaces.IsTitleNamed(draft) && !context.Settings.Allows(AgentSetting.PlaceNames) ? null : draft.Design.Str("title");
    }

    private static object ColorsOf(CoverPalette p)
    {
        return new { bg = p.Bg, ink = p.Ink, accent = p.Accent, paper = p.Paper, paper_ink = p.PaperInk };
    }

    private static int? Number(Drafts.Cover draft, CoverImage? image)
    {
        var at = draft.Pictures.ToList().FindIndex(p => p.Str("path") == image?.Path);
        return at < 0 ? null : at + 1;
    }

    private static async Task<IReadOnlyList<string>> StylesAsync(AgentContext context, Drafts.Cover draft, CancellationToken ct)
    {
        return (await context.Rules.QueryAsync("covers.styles", new { styles = CoverStyles.All.Select(s => s.Id), design = draft.Design, mapAvailable = draft.MapAvailable }, ct).ConfigureAwait(false)).Lines("styles");
    }

    /// <summary>The colours of the main picture and the ones the design has, as the editor offers them.</summary>
    private static async Task<IReadOnlyList<JsonElement>> PalettesAsync(AgentContext context, Drafts.Cover draft, CancellationToken ct)
    {
        var path = draft.Design.Maybe("hero")?.Str("path");
        var drawn = path is null ? Array.Empty<JsonElement>() : (await context.Engine.CallAsync("covers.palettes", new { path }, null, ct).ConfigureAwait(false)).GetProperty("palettes").EnumerateArray().ToArray();
        return (await context.Rules.QueryAsync("covers.palettes", new { palettes = drawn.Prepend(draft.Design.GetProperty("palette")) }, ct).ConfigureAwait(false)).GetProperty("palettes").EnumerateArray().ToList();
    }

    private static async Task<AgentReply> PicturesAsync(AgentContext context, PicturesArgs args, CancellationToken ct)
    {
        var draft = Drafts.GetCover(context, args.Design);
        var paths = draft.Pictures.Select(p => p.Str("path")!).ToList();
        context.Paths.CheckFiles(paths);
        var known = new List<string>();
        for (var i = 0; i < paths.Count; i++)
        {
            // the reader of thumbnails knows every kind of photo, HEIC and RAW included
            var small = context.Files.Exists(paths[i]) ? (await context.Engine.CallAsync("media.thumbnail", new { path = paths[i], size = 480 }, null, ct).ConfigureAwait(false)).Str("path") : null;
            known.Add(small ?? throw AgentException.Say("file-missing", ("path", Untrusted.Text(paths[i], 300))));
        }

        var sheet = await AreaTools.SheetAsync(context, known, "pictures", ct, 320, 240).ConfigureAwait(false);
        return AreaTools.Pictured(context, sheet, "image/jpeg", noPlaces: true, new { design = args.Design, pictures = paths.Count });
    }

    private static async Task<AgentReply> PreviewAsync(AgentContext context, PreviewArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("format", args.Format, CoverFormats.All.Select(CoverFormats.IdOf));
        var draft = Drafts.GetCover(context, args.Design);
        var (png, warnings) = await DrawAsync(context, draft.Design, args.Format, args.Size, args.Guides, args.Measures, ct).ConfigureAwait(false);
        return AreaTools.Pictured(context, AreaTools.Keep(context, png), "image/png", !PaintedPlaces.InCover(draft), new { design = args.Design, format = args.Format, warnings });
    }

    private static async Task<(string Png, IReadOnlyList<SentenceText> Warnings)> DrawAsync(AgentContext context, JsonElement design, string format, int size, bool guides, Measures? measures, CancellationToken ct)
    {
        var reply = await context.Engine.CallAsync("covers.preview", new { design, format, maxSide = size, guides, options = Options(measures) }, null, ct).ConfigureAwait(false);
        return (reply.Str("png")!, reply.Said("warnings"));
    }

    private static object? Options(Measures? m)
    {
        return m is null ? null : new { bluraySpineMm = m.BluraySpineMm, discInnerMm = m.DiscInnerMm, labelHoleMm = m.LabelHoleMm, labelOuterMm = m.LabelOuterMm };
    }

    // ---- to change it ----

    private static async Task<AgentReply> EditAsync(AgentContext context, EditArgs args, CancellationToken ct)
    {
        var draft = Drafts.GetCover(context, args.Design);
        var own = draft.Own.ToHashSet(StringComparer.Ordinal);
        if (args.Picture is not null && args.Photo is not null)
        {
            throw AgentException.Say("one-picture");
        }

        if (args.Picture is { } n && n > draft.Pictures.Count)
        {
            throw AgentException.Say("out-of-range", ("name", "picture"), ("min", 1), ("max", draft.Pictures.Count));
        }

        // the main picture first: the styles that can be had and the palettes depend on it
        var pictures = draft.Pictures;
        JsonElement? hero = args.Picture is { } picture ? draft.Pictures[picture - 1] : null;
        if (args.Photo is { } photo)
        {
            hero = (await context.Engine.CallAsync("covers.analyze", new { paths = new[] { photo.Value } }, null, ct).ConfigureAwait(false)).GetProperty("images").EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } image
                ? image.Clone()
                : throw AgentException.Say("not-a-photo", ("path", Untrusted.Text(photo, 300)));
            pictures = pictures.Where(p => p.Str("path") != photo.Value).Append(hero.Value).ToList();
        }

        var crop = new[] { ("zoom", args.Zoom), ("x", args.CropX), ("y", args.CropY) }.Where(c => c.Item2 is not null).ToDictionary(c => c.Item1, c => c.Item2!.Value);
        var design = (await context.Rules.QueryAsync("covers.change", new { design = draft.Design, hero, crop = crop.Count > 0 ? crop : null }, ct).ConfigureAwait(false)).GetProperty("design");
        var changed = draft with { Design = design.Clone(), Pictures = pictures };
        var node = JsonNode.Parse(design.GetRawText())!.AsObject();
        void Write(string name, string? text)
        {
            if (text is not null)
            {
                node[name] = text.Length <= MostText ? text : throw AgentException.Say("too-long", ("name", name), ("max", MostText));
                own.Add(name);
            }
        }

        Write("title", args.Title);
        Write("subtitle", args.Subtitle);
        Write("tech", args.Tech);
        Write("synopsis", args.Synopsis);
        if (args.AutoSynopsis)
        {
            node["synopsis"] = draft.Basics?.Str("synopsis") ?? string.Empty;
            own.Remove("synopsis");
        }

        if (args.Style is not null)
        {
            AreaTools.OneOf("style", args.Style, CoverStyles.All.Select(s => s.Id));
            node["style"] = AreaTools.OneOf("style", args.Style, await StylesAsync(context, changed, ct).ConfigureAwait(false));
        }

        if (args.Font is not null)
        {
            node["font"] = AreaTools.OneOf("font", args.Font, CoverFonts.All.Select(f => f.Id).Prepend("auto"));
        }

        if (args.Back is not null)
        {
            node["backMode"] = AreaTools.OneOf("back", args.Back, Backs);
        }

        if (args.Palette is { } number)
        {
            var palettes = await PalettesAsync(context, changed, ct).ConfigureAwait(false);
            node["palette"] = number <= palettes.Count ? JsonNode.Parse(palettes[number - 1].GetRawText()) : throw AgentException.Say("out-of-range", ("name", "palette"), ("min", 1), ("max", palettes.Count));
        }

        if (args.Colors is { } colors)
        {
            foreach (var (name, value) in new[] { ("bg", colors.Bg), ("ink", colors.Ink), ("accent", colors.Accent), ("paper", colors.Paper), ("paperInk", colors.PaperInk) })
            {
                if (value is not null)
                {
                    node["palette"]![name] = value.StartsWith('#') && BookColors.TryParse(value, out var rgb) ? BookColors.ToHex(rgb) : throw AgentException.Say("bad-colour", ("value", Untrusted.Text(value)));
                }
            }
        }

        changed = changed with { Design = JsonSerializer.SerializeToElement(node), Own = own.ToList() };
        return await ViewOfAsync(context, Drafts.Keep(context, "cover", changed), changed, ct).ConfigureAwait(false);
    }

    // ---- to keep it ----

    private static async Task<AgentPlan> PlanExportAsync(AgentContext context, ExportArgs args, CancellationToken ct)
    {
        var draft = Drafts.GetCover(context, args.Design);
        var all = CoverFormats.All.Select(CoverFormats.IdOf).ToList();
        var formats = (args.Formats is { Count: > 0 } asked ? asked : all).Select(f => AreaTools.OneOf("formats", f, all)).Distinct().ToList();
        AreaTools.OneOf("thumbnail", args.Thumbnail, new[] { "jpg", "png" });
        if ((await context.Rules.QueryAsync("covers.exportPlan", new { formats, pdf = args.Pdf, png = args.Png }, ct).ConfigureAwait(false)).Str("plan") == "noOutput")
        {
            throw AgentException.Say("nothing-to-write");
        }

        var name = AreaTools.FileName(args.Name ?? draft.Design.Str("title") ?? string.Empty);
        var targets = formats.SelectMany(f => f == "youtube" ? new[] { $"{name}-{f}.{args.Thumbnail}" } : new[] { args.Pdf ? $"{name}-{f}.pdf" : null, args.Png ? $"{name}-{f}.png" : null }).Where(t => t is not null).Select(t => Path.Combine(args.OutFolder, t!));
        if (targets.FirstOrDefault(PathGate.Exists) is { } taken)
        {
            throw AgentException.Say("already-exists", ("path", taken));
        }

        return new AgentPlan(async token =>
        {
            context.Progress(new JobProgress("covers"));
            var part = Path.Combine(context.Job!.Staging(args.OutFolder), "covers");
            var reply = await context.Engine.CallAsync("covers.export", new { design = draft.Design, outDir = part, formats, pdf = args.Pdf, png = args.Png, marks = args.Marks, thumbnailFormat = args.Thumbnail, name, options = Options(args.Measures), overwrite = false }, AreaTools.Follow(context), token).ConfigureAwait(false);
            var files = reply.GetProperty("files").EnumerateArray().Select(f => new { format = f.Str("format"), path = Out.Path(AreaTools.Name(context, f.Str("path")!, Path.Combine(args.OutFolder, Path.GetFileName(f.Str("path")!)))), bytes = f.GetProperty("bytes").GetInt64() }).ToList();
            return new AgentReply(new { files, warnings = reply.Said("warnings") });
        });
    }

    private static async Task<AgentPlan> PlanSaveAsync(AgentContext context, DesignArgs args, CancellationToken ct)
    {
        var draft = Drafts.GetCover(context, args.Design);
        var film = await context.OpenAsync(context.Paths.Check(PathRole.Film, draft.Film), ct).ConfigureAwait(false);
        var path = (await context.Rules.QueryAsync("covers.sidecar", new { film = film.Path }, ct).ConfigureAwait(false)).Str("path")!;
        // the engine writes beside the file first; a link with that name would take the text elsewhere
        if (!context.Paths.IsAllowed(path) || PathGate.Exists(path + ".tmp"))
        {
            throw AgentException.Say("path-not-allowed", ("path", Untrusted.Text(path, 300)));
        }

        var replaces = context.Files.Exists(path);
        return new AgentPlan(
            async token =>
            {
                await context.Engine.CallAsync("covers.save", new { design = draft.Design, path }, null, token).ConfigureAwait(false);
                return new AgentReply(new { path = Out.Path(path) });
            },
            new[] { Question.Say(replaces ? "mcp.ask.replaceCover" : "mcp.ask.saveCover", ("path", Question.Path(path))) },
            $"{path} {replaces}",
            path);
    }
}
