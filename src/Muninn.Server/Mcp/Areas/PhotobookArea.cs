using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Photobook;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The photobook and the booklet of the disc: a PDF to print, laid out from the film.</summary>
internal static class PhotobookArea
{
    private const int PagesShown = 40;

    private const int MostText = 200;

    public sealed record OptionsArgs;

    public sealed record ProposeArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("One of photobook.options: a book (a4-landscape, a4-portrait, square-30, square-21) or a booklet for the case of the disc (booklet-cd, booklet-dvd, booklet-bluray).")]
        [AgentText]
        public string Format { get; init; } = "a4-landscape";

        [Description("Fewest pages. It is rounded up to what can be bound: even for a book, a multiple of 4 for a booklet. Without it, 24 for a book and 8 for a booklet.")]
        [Range(4, 400)]
        public int? MinPages { get; init; }

        [Description("Most pages; photos that do not fit are left out. Without it, 60 for a book and 16 for a booklet.")]
        [Range(4, 400)]
        public int? MaxPages { get; init; }

        [Description("0 is few and large photos on each page, 1 many and small.")]
        [Range(0, 1)]
        public double Density { get; init; } = 0.5;

        [Description("Title of the cover. Without it, that of the film.")]
        [AgentText]
        public string? Title { get; init; }

        [AgentText]
        public string? Subtitle { get; init; }

        [Description("Cutting marks around the page, when the printing shop asks for them.")]
        public bool CropMarks { get; init; }

        [Description("Booklets only: order the pages to print them on both sides, fold and staple.")]
        public bool Imposed { get; init; }

        [Description("Booklets only: take the look of the cover saved with covers.save.")]
        public bool MatchCover { get; init; } = true;
    }

    public record BookArgs
    {
        [Description("Id of the book, book-…, from photobook.propose or photobook.edit.")]
        [AgentText]
        public required string Book { get; init; }
    }

    public sealed record ViewArgs : BookArgs
    {
        [Description("First page to tell about.")]
        [Range(1, 400)]
        public int FromPage { get; init; } = 1;
    }

    public sealed record PreviewArgs : BookArgs
    {
        [Description("The page to look at; the one facing it comes too.")]
        [Range(1, 400)]
        public int Page { get; init; } = 1;

        [Description("How many spreads, from that one: more than one come together in a sheet.")]
        [Range(1, 12)]
        public int Spreads { get; init; } = 1;

        [Description("Width of a spread in pixels, when there is only one.")]
        [Range(200, 3000)]
        public int Width { get; init; } = 1400;
    }

    /// <summary>One change of a book.</summary>
    public sealed record Change
    {
        [Description("template: lay out 'page' in another way ('template', or the next one without it). swap: the photo of 'page' and 'slot' for that of 'with_page' and 'with_slot'. remove: take the photo of 'page' and 'slot' out of the book.")]
        [AgentText]
        public required string Kind { get; init; }

        [Range(1, 400)]
        public required int Page { get; init; }

        [Description("A template of the page, from photobook.view.")]
        [AgentText]
        public string? Template { get; init; }

        [Description("Which photo of the page, from 1.")]
        [Range(1, 50)]
        public int? Slot { get; init; }

        [Range(1, 400)]
        public int? WithPage { get; init; }

        [Range(1, 50)]
        public int? WithSlot { get; init; }
    }

    public sealed record EditArgs : BookArgs
    {
        [Description("The changes, in order: each one sees the book as the one before left it.")]
        public required IReadOnlyList<Change> Changes { get; init; }
    }

    public sealed record ExportArgs : LongJobArgs
    {
        [Description("Id of the book, book-….")]
        [AgentText]
        public required string Book { get; init; }

        [Description("Name of the .pdf file, in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewFile, ".pdf")]
        public required CheckedPath Out { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<OptionsArgs>("photobook.options", "Sizes a photobook and the booklet of a disc can have.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Planned<ProposeArgs>("photobook.propose", "Lays out a photobook, or the booklet of the disc, from the photos of the film. It gives the id of the book; nothing is written yet.", AgentEffect.Reads, longJob: true, PlanProposeAsync);
        yield return AgentAction.Create<ViewArgs>("photobook.view", "The pages of a book: which photos, which template and which others it could have, and what to know before printing.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<PreviewArgs>("photobook.preview", "Draws pages of a book.", AgentEffect.Reads, PreviewAsync);
        yield return AgentAction.Create<EditArgs>("photobook.edit", "Changes a book. The answer has the id of the changed one; the one before stays as it was.", AgentEffect.Reads, EditAsync);
        yield return AgentAction.Planned<ExportArgs>("photobook.export", "Writes the PDF of a book, ready to print, in the output folder.", AgentEffect.MakesFiles, longJob: true, PlanExportAsync);
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, OptionsArgs args, CancellationToken ct)
    {
        var formats = (await context.Engine.CallAsync("photobook.formats", new { }, null, ct).ConfigureAwait(false)).GetProperty("formats").EnumerateArray().Select(f => f.Clone()).ToList();
        var known = new List<object>();
        foreach (var f in formats)
        {
            var pages = await context.Rules.QueryAsync("photobook.pages", new { format = f.Str("id") }, ct).ConfigureAwait(false);
            known.Add(new { format = f.Str("id"), name = f.Str("name"), kind = f.Str("family"), size = $"{f.GetProperty("widthMm")}x{f.GetProperty("heightMm")} mm", min_pages = pages.GetProperty("min").GetInt32(), max_pages = pages.GetProperty("max").GetInt32(), pages_in_steps_of = pages.GetProperty("step").GetInt32(), most_pages = pages.GetProperty("most").GetInt32() });
        }

        return new AgentReply(new { formats = known });
    }

    private static async Task<AgentPlan> PlanProposeAsync(AgentContext context, ProposeArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        AreaTools.OneOf("format", args.Format, BookFormats.All.Select(f => f.Id));
        foreach (var (name, text) in new[] { ("title", args.Title), ("subtitle", args.Subtitle) })
        {
            if (text?.Length > MostText)
            {
                throw AgentException.Say("too-long", ("name", name), ("max", MostText));
            }
        }

        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        Preflight.RequireMedia(film);
        var pages = await context.Rules.QueryAsync("photobook.pages", new { format = args.Format, min = args.MinPages, max = args.MaxPages }, ct).ConfigureAwait(false);
        var booklet = pages.Str("family") == "booklet";
        if (args.Imposed && !booklet)
        {
            throw AgentException.Say("booklets-only");
        }

        var cover = booklet && args.MatchCover ? await Drafts.SavedCoverAsync(context, film, ct).ConfigureAwait(false) : null;
        var options = new BookOptions
        {
            Format = args.Format,
            MinPages = pages.GetProperty("min").GetInt32(),
            MaxPages = pages.GetProperty("max").GetInt32(),
            Density = args.Density,
            Title = Blank(args.Title),
            Subtitle = Blank(args.Subtitle),
            CropMarks = args.CropMarks,
            Imposed = args.Imposed,
            CoverPath = cover,
        };
        var view = OnlineMaps.Drawn(context.Settings, film.View(args.Section));
        return new AgentPlan(async token =>
        {
            var reply = await context.Engine.CallAsync("photobook.plan", new { project = view, options, projectPath = film.Path }, AreaTools.Follow(context), token).ConfigureAwait(false);
            var draft = Drafted(film.Handle, reply, reply.GetProperty("skipped").GetInt32(), new[] { options.Title, options.Subtitle, reply.GetProperty("layout").Str("title") is { } named && CoversArea.IsTyped(film, named) ? named : null }.OfType<string>().ToList(), PaintedPlaces.NamesIn(film.Project));
            return new AgentReply(await ViewOfAsync(context, Drafts.Keep(context, "book", draft), draft, 1, token).ConfigureAwait(false));
        }, Binding: $"{film.Handle} {film.Revision} {cover}");
    }

    private static string? Blank(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static Drafts.Book Drafted(string film, JsonElement reply, int skipped, IReadOnlyList<string> own, IReadOnlyList<string> places)
    {
        return new Drafts.Book(film, reply.GetProperty("layout").Clone(), reply.GetProperty("spreads").As<List<List<int>>>(), skipped, own, places);
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, ViewArgs args, CancellationToken ct)
    {
        return new AgentReply(await ViewOfAsync(context, args.Book, Drafts.GetBook(context, args.Book), args.FromPage, ct).ConfigureAwait(false));
    }

    private static async Task<object> ViewOfAsync(AgentContext context, string id, Drafts.Book draft, int from, CancellationToken ct)
    {
        var look = await context.Rules.QueryAsync("photobook.look", new { layout = draft.Layout }, ct).ConfigureAwait(false);
        var changeable = look.GetProperty("changeable").EnumerateArray().Select(n => n.GetInt32()).ToHashSet();
        var layout = draft.Layout.As<BookLayout>();
        return new
        {
            book = id,
            film = draft.Film,
            format = layout.Format,
            size = $"{layout.WidthMm}x{layout.HeightMm} mm",
            // the place of the opening card, when nobody gave the book a title
            title = PaintedPlaces.IsTitleNamed(draft) && !context.Settings.Allows(AgentSetting.PlaceNames) ? null : layout.Title,
            photos = layout.Pages.SelectMany(p => p.Slots).Select(s => s.PhotoId).Distinct().Count(),
            photos_left_out = layout.Dropped.Count + draft.Skipped is > 0 and var left ? left : (int?)null,
            total_pages = layout.Pages.Count,
            spreads = draft.Spreads,
            pages = layout.Pages.Skip(from - 1).Take(PagesShown).Select(p => new
            {
                page = p.Index,
                kind = p.Kind,
                template = p.TemplateId,
                other_templates = changeable.Contains(p.Index) && p.Alternatives.Count > 0 ? p.Alternatives : null,
                photos = p.Slots.Count == 0 ? null : p.Slots.Select((s, i) => layout.Photos.GetValueOrDefault(s.PhotoId) is { } photo
                    ? new { slot = i + 1, file = photo.IsVideo ? null : Path.GetFileName(photo.Path), from_video = photo.IsVideo ? true : (bool?)null, dpi = (int)Math.Round(s.Dpi) }
                    : new { slot = i + 1, file = (string?)null, from_video = (bool?)null, dpi = 0 }),
            }),
            next_page = from - 1 + PagesShown < layout.Pages.Count ? from + PagesShown : (int?)null,
            warnings = layout.Warnings.Select(w => new { kind = w.Kind, page = w.Page > 0 ? w.Page : (int?)null, value = w.Value != 0 ? Math.Round(w.Value) : (double?)null, count = w.Count > 0 ? w.Count : (int?)null }),
        };
    }

    private static async Task<AgentReply> PreviewAsync(AgentContext context, PreviewArgs args, CancellationToken ct)
    {
        var draft = Drafts.GetBook(context, args.Book);
        var first = draft.Spreads.ToList().FindIndex(s => s.Contains(args.Page));
        if (first < 0)
        {
            throw AgentException.Say("out-of-range", ("name", "page"), ("min", 1), ("max", draft.Spreads.Max(s => s.Max())));
        }

        var spreads = draft.Spreads.Skip(first).Take(args.Spreads).ToList();
        var drawn = new List<string>();
        foreach (var pages in spreads)
        {
            drawn.Add((await context.Engine.CallAsync("photobook.preview", new { layout = draft.Layout, pages, width = spreads.Count == 1 ? args.Width : 700 }, null, ct).ConfigureAwait(false)).Str("path")!);
        }

        var noPlaces = !PaintedPlaces.InBook(draft, spreads.SelectMany(s => s));
        if (drawn.Count == 1)
        {
            return AreaTools.Pictured(context, AreaTools.Keep(context, drawn[0]), "image/png", noPlaces, new { book = args.Book, spreads });
        }

        var sheet = await AreaTools.SheetAsync(context, drawn, "spreads", ct, 700, 360).ConfigureAwait(false);
        return AreaTools.Pictured(context, sheet, "image/jpeg", noPlaces, new { book = args.Book, spreads });
    }

    private static async Task<AgentReply> EditAsync(AgentContext context, EditArgs args, CancellationToken ct)
    {
        var draft = Drafts.GetBook(context, args.Book);
        if (args.Changes.Count == 0)
        {
            throw AgentException.Say("no-changes");
        }

        foreach (var change in args.Changes)
        {
            var layout = draft.Layout.As<BookLayout>();
            object op;
            switch (AreaTools.OneOf("kind", change.Kind, new[] { "template", "swap", "remove" }))
            {
                case "template":
                    var page = Page(layout, change.Page);
                    if (page.Alternatives.Count == 0)
                    {
                        throw AgentException.Say("no-other-template", ("page", change.Page));
                    }

                    op = new { kind = "template", page = change.Page, templateId = change.Template is null ? null : AreaTools.OneOf("template", change.Template, page.Alternatives) };
                    break;
                case "swap":
                    Slot(layout, change.Page, change.Slot);
                    Slot(layout, change.WithPage ?? change.Page, change.WithSlot);
                    op = new { kind = "swap", page = change.Page, slot = change.Slot - 1, page2 = change.WithPage ?? change.Page, slot2 = change.WithSlot - 1 };
                    break;
                default:
                    op = new { kind = "remove", photoId = Slot(layout, change.Page, change.Slot).PhotoId };
                    break;
            }

            var reply = await context.Engine.CallAsync("photobook.edit", new { layout = draft.Layout, op }, null, ct).ConfigureAwait(false);
            draft = Drafted(draft.Film, reply, draft.Skipped, draft.Own, draft.Places);
        }

        return new AgentReply(await ViewOfAsync(context, Drafts.Keep(context, "book", draft), draft, 1, ct).ConfigureAwait(false));
    }

    private static BookPage Page(BookLayout layout, int number)
    {
        return layout.Pages.FirstOrDefault(p => p.Index == number) ?? throw AgentException.Say("out-of-range", ("name", "page"), ("min", 1), ("max", layout.Pages.Count));
    }

    private static BookSlot Slot(BookLayout layout, int page, int? slot)
    {
        var slots = Page(layout, page).Slots;
        return slot is { } n && n >= 1 && n <= slots.Count ? slots[n - 1] : throw AgentException.Say("no-such-slot", ("page", page), ("count", slots.Count));
    }

    private static Task<AgentPlan> PlanExportAsync(AgentContext context, ExportArgs args, CancellationToken ct)
    {
        var draft = Drafts.GetBook(context, args.Book);
        AppMethods.CheckWritable(args.Out);
        return Task.FromResult(new AgentPlan(async token =>
        {
            var pages = 0;
            var path = await AreaTools.MakeAsync(context, args.Out, async part =>
            {
                pages = (await context.Engine.CallAsync("photobook.export", new { layout = draft.Layout, @out = part }, AreaTools.Follow(context), token).ConfigureAwait(false)).GetProperty("pages").GetInt32();
            }).ConfigureAwait(false);
            return new AgentReply(new { path = Out.Path(path), pages, bytes = context.Files.Length(path), note = Out.Say(Loc.T("mcp.photobook.print")) });
        }));
    }
}
