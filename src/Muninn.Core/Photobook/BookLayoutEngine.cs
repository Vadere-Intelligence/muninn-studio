using System.Globalization;
using Muninn.Core.Localization;

namespace Muninn.Core.Photobook;

/// <summary>
/// The automatic layout of a photobook or a disc-case booklet. The film's chapters and order become pages: a cover, an optional map, chapter openers,
/// pages of one to four pictures (full-page pictures for the best ones) and a closing page. Everything is deterministic: the same input and options give
/// the same pages. The pages are made from <see cref="BookGroup"/>s, so a hand edit changes a group and the pages are made again.
/// </summary>
public static class BookLayoutEngine
{
    public static BookLayout Create(BookInput input, BookOptions options, IEnumerable<string>? excluded = null)
    {
        var format = BookFormats.Find(options.Format);
        var excludedSet = (excluded ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        var photos = input.Photos.Where(p => !excludedSet.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var chapters = input.Chapters
            .Select(c => c with { PhotoIds = c.PhotoIds.Where(photos.ContainsKey).Distinct(StringComparer.Ordinal).ToList() })
            .Where(c => c.PhotoIds.Count > 0)
            .ToList();
        var seen = chapters.SelectMany(c => c.PhotoIds).ToHashSet(StringComparer.Ordinal);
        var loose = photos.Values.Where(p => !seen.Contains(p.Id)).OrderBy(p => p.TakenAt).ThenBy(p => p.Id, StringComparer.Ordinal).Select(p => p.Id).ToList();
        if (loose.Count > 0)
        {
            chapters.Add(new BookChapter { Title = string.Empty, PhotoIds = loose });
        }

        var cover = BookCover.Load(options.CoverPath);
        if (cover?.Hero is { } hero)
        {
            photos[hero.Id] = hero;
        }

        var title = !string.IsNullOrWhiteSpace(options.Title) ? options.Title!.Trim() : cover?.Title is { } coverTitle ? coverTitle : !string.IsNullOrWhiteSpace(input.Title) ? input.Title.Trim() : Loc.T(format.Family == BookFamily.Booklet ? "photobook.booklet.defaultTitle" : "photobook.defaultTitle");
        var subtitle = options.Subtitle is not null ? options.Subtitle.Trim() : cover?.Subtitle ?? input.Subtitle;
        var layout = new BookLayout
        {
            Format = format.Id,
            WidthMm = format.WidthMm,
            HeightMm = format.HeightMm,
            BleedMm = Math.Clamp(options.BleedMm, 0, 10),
            CropMarks = options.CropMarks,
            Imposed = options.Imposed && format.Family == BookFamily.Booklet,
            Dpi = Math.Clamp(options.Dpi, 72, 600),
            Title = title,
            Language = Loc.Current,
            Seed = options.Seed,
            Family = format.Family,
            Theme = cover?.Theme,
            Photos = photos,
            Stops = input.Stops,
            Track = input.Track,
            Excluded = excludedSet.OrderBy(x => x, StringComparer.Ordinal).ToList(),
        };
        var planner = new Planner(format, layout, input, chapters, options, title, subtitle);
        var (groups, dropped, warnings) = format.Family == BookFamily.Booklet ? planner.Booklet() : planner.Photobook();
        return Finish(format, layout with { Dropped = dropped }, groups, warnings);
    }

    private static BookLayout Finish(BookFormat format, BookLayout layout, List<BookGroup> groups, List<BookWarning> planWarnings)
    {
        // Only the pictures that are on a page stay in the layout (the rest of the film's photos are not needed to print or to edit it).
        var used = groups.SelectMany(g => g.PhotoIds).ToHashSet(StringComparer.Ordinal);
        var trimmed = layout with { Photos = layout.Photos.Where(p => used.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) };
        var composer = new BookComposer(format, trimmed);
        var pages = composer.Compose(groups, out var warnings);
        var all = planWarnings.Concat(warnings).ToList();
        if (trimmed.Dropped.Count > 0)
        {
            all.Add(new BookWarning("dropped", 0, null, 0, trimmed.Dropped.Count));
        }

        all.AddRange(TextWarnings(pages));
        return trimmed with { Groups = groups, Pages = pages, Warnings = all };
    }

    /// <summary>
    /// <c>glyphs</c> when some letter of the pages' texts or map labels has no face that can draw it (it would print as a box); <c>shaping</c> when a
    /// text is in a script that needs shaping (Arabic, Hebrew, the Indic scripts…), drawn letter by letter and unjoined. Each carries the first page.
    /// </summary>
    internal static List<BookWarning> TextWarnings(IReadOnlyList<BookPage> pages)
    {
        int? missingAt = null;
        int? shapingAt = null;
        foreach (var page in pages)
        {
            var pieces = page.Texts.Select(t => (Face: BookFonts.Get(t.Font), Text: t.Uppercase ? t.Text.ToUpperInvariant() : t.Text))
                .Concat((page.Map?.Stops ?? new List<BookStop>()).Select(s => (Face: BookFonts.Get("Sans-Regular"), Text: s.Label)));
            foreach (var (face, text) in pieces)
            {
                var (missing, shaping) = Muninn.Core.Text.FallbackText.Check(face, new[] { text });
                missingAt ??= missing ? page.Index : null;
                shapingAt ??= shaping ? page.Index : null;
            }

            if (missingAt is not null && shapingAt is not null)
            {
                break;
            }
        }

        var warnings = new List<BookWarning>();
        if (missingAt is { } m)
        {
            warnings.Add(new BookWarning("glyphs", m));
        }

        if (shapingAt is { } s)
        {
            warnings.Add(new BookWarning("shaping", s));
        }

        return warnings;
    }

    /// <summary>Makes the pages again from the groups of an edited layout.</summary>
    private static BookLayout Rebuild(BookLayout layout, List<BookGroup> groups, IEnumerable<string>? excluded = null)
    {
        var format = BookFormats.Find(layout.Format);
        groups = FixCount(format, groups);
        var keep = layout with { Excluded = (excluded ?? layout.Excluded).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList(), Language = Loc.Current };
        var planWarnings = layout.Warnings.Where(w => w.Kind is "few-pages").ToList();
        return Finish(format, keep, groups, planWarnings);
    }

    /// <summary>The same book with another template on a page (the next one that fits when <paramref name="templateId"/> is null).</summary>
    public static BookLayout ChangeTemplate(BookLayout layout, int pageIndex, string? templateId)
    {
        var page = layout.Pages.FirstOrDefault(p => p.Index == pageIndex) ?? throw new ArgumentException($"There is no page {pageIndex}.");
        var alternatives = page.Alternatives;
        if (alternatives.Count == 0)
        {
            return layout;
        }

        var next = templateId;
        if (string.IsNullOrEmpty(next))
        {
            var at = alternatives.IndexOf(page.TemplateId ?? string.Empty);
            next = alternatives[(at + 1) % alternatives.Count];
        }
        else if (!alternatives.Contains(next))
        {
            throw new ArgumentException($"The template '{next}' does not fit page {pageIndex}.");
        }

        var groups = layout.Groups.ToList();
        var group = groups[pageIndex - 1];
        // the pictures keep the slots they have now
        var inOrder = page.Slots.Select(s => s.PhotoId).ToList();
        groups[pageIndex - 1] = group with { Template = next, PhotoIds = inOrder.Count == group.PhotoIds.Count ? inOrder : group.PhotoIds, Locked = false };
        return Rebuild(layout, groups);
    }

    /// <summary>Swaps two pictures (slot <paramref name="slotA"/> of page <paramref name="pageA"/> with slot <paramref name="slotB"/> of <paramref name="pageB"/>, which may be the same page).</summary>
    public static BookLayout Swap(BookLayout layout, int pageA, int slotA, int pageB, int slotB)
    {
        var a = layout.Pages.FirstOrDefault(p => p.Index == pageA);
        var b = layout.Pages.FirstOrDefault(p => p.Index == pageB);
        if (a is null || b is null || slotA < 0 || slotB < 0 || slotA >= a.Slots.Count || slotB >= b.Slots.Count)
        {
            throw new ArgumentException("There is no such picture to swap.");
        }

        var groups = layout.Groups.ToList();
        var listA = a.Slots.Select(s => s.PhotoId).ToList();
        var listB = pageA == pageB ? listA : b.Slots.Select(s => s.PhotoId).ToList();
        (listA[slotA], listB[slotB]) = (listB[slotB], listA[slotA]);
        groups[pageA - 1] = groups[pageA - 1] with { PhotoIds = listA, Template = a.TemplateId, Locked = true };
        if (pageA != pageB)
        {
            groups[pageB - 1] = groups[pageB - 1] with { PhotoIds = listB, Template = b.TemplateId, Locked = true };
        }

        return Rebuild(layout, groups);
    }

    /// <summary>Takes a picture out of the book. The page is laid out again with one picture less; a page left empty goes away and the count is kept even.</summary>
    public static BookLayout Remove(BookLayout layout, string photoId)
    {
        var groups = new List<BookGroup>();
        foreach (var g in layout.Groups)
        {
            if (!g.PhotoIds.Contains(photoId))
            {
                groups.Add(g);
                continue;
            }

            var rest = g.PhotoIds.Where(id => id != photoId).ToList();
            if (rest.Count == 0 && g.Kind is PageKinds.Photos)
            {
                continue;
            }

            groups.Add(g with { PhotoIds = rest, Template = null, Locked = false });
        }

        return Rebuild(layout, groups, layout.Excluded.Append(photoId));
    }

    /// <summary>The number of pages the format asks for: even for a photobook, a multiple of 4 for a booklet.</summary>
    private static List<BookGroup> FixCount(BookFormat format, List<BookGroup> groups)
    {
        var inner = groups.Where(g => g.Kind is not (PageKinds.Cover or PageKinds.Back)).ToList();
        var cover = groups.Where(g => g.Kind == PageKinds.Cover).Take(1);
        var back = groups.Where(g => g.Kind == PageKinds.Back).Take(1);
        if (format.Family == BookFamily.Booklet)
        {
            while (inner.Count > 0 && inner[^1].Kind == PageKinds.Notes && (inner.Count + 2 - 1) % 4 == 0)
            {
                inner.RemoveAt(inner.Count - 1);
            }

            while ((inner.Count + 2) % 4 != 0)
            {
                inner.Add(new BookGroup { Kind = PageKinds.Notes });
            }
        }
        else if (inner.Count % 2 != 0)
        {
            EvenUp(inner, 0, int.MaxValue);
        }

        return cover.Concat(inner).Concat(back).ToList();
    }

    /// <summary>Makes the number of inner pages even: splits the fullest page, joins two sparse ones or, last, adds a blank page.</summary>
    internal static void EvenUp(List<BookGroup> inner, int minInner, int maxInner)
    {
        if (inner.Count % 2 == 0)
        {
            return;
        }

        var canSplit = inner.Count + 1 <= maxInner;
        var canJoin = inner.Count - 1 >= minInner;
        if (canSplit)
        {
            var at = -1;
            var most = 1;
            for (var i = 0; i < inner.Count; i++)
            {
                var g = inner[i];
                if (g.Kind == PageKinds.Photos && g.Template != "hero" && g.PhotoIds.Count > most)
                {
                    most = g.PhotoIds.Count;
                    at = i;
                }
            }

            if (at >= 0)
            {
                var g = inner[at];
                var half = (g.PhotoIds.Count + 1) / 2;
                inner[at] = g with { PhotoIds = g.PhotoIds.Take(half).ToList(), Template = null, Locked = false };
                inner.Insert(at + 1, g with { PhotoIds = g.PhotoIds.Skip(half).ToList(), Template = null, Locked = false });
                return;
            }
        }

        if (canJoin)
        {
            var at = -1;
            var least = 5;
            for (var i = 0; i + 1 < inner.Count; i++)
            {
                if (inner[i].Kind == PageKinds.Photos && inner[i + 1].Kind == PageKinds.Photos && inner[i].Template != "hero" && inner[i + 1].Template != "hero")
                {
                    var sum = inner[i].PhotoIds.Count + inner[i + 1].PhotoIds.Count;
                    if (sum <= 4 && sum < least)
                    {
                        least = sum;
                        at = i;
                    }
                }
            }

            if (at >= 0)
            {
                inner[at] = inner[at] with { PhotoIds = inner[at].PhotoIds.Concat(inner[at + 1].PhotoIds).ToList(), Template = null, Locked = false };
                inner.RemoveAt(at + 1);
                return;
            }
        }

        // a quiet page before the back cover
        inner.Add(new BookGroup { Kind = PageKinds.Blank });
    }

    private sealed class Planner
    {
        private readonly BookFormat _format;
        private readonly BookLayout _layout;
        private readonly BookInput _input;
        private readonly List<BookChapter> _chapters;
        private readonly BookOptions _options;
        private readonly string _title;
        private readonly string? _subtitle;

        public Planner(BookFormat format, BookLayout layout, BookInput input, List<BookChapter> chapters, BookOptions options, string title, string? subtitle)
        {
            _format = format;
            _layout = layout;
            _input = input;
            _chapters = chapters;
            _options = options;
            _title = title;
            _subtitle = subtitle;
        }

        private IReadOnlyDictionary<string, BookPhoto> Photos => _layout.Photos;

        private bool HasMap => _input.Stops.Count >= 2;

        private static double Aspect(BookPhoto p)
        {
            return EffectivePhoto.Of(p).Aspect;
        }

        /// <summary>The picture suits a page of its own: its shape is near the page's, no face would be cut and it holds enough dots.</summary>
        private bool HeroFit(BookPhoto p)
        {
            var e = EffectivePhoto.Of(p);
            var w = _format.WidthMm + (2 * _layout.BleedMm);
            var h = _format.HeightMm + (2 * _layout.BleedMm);
            if (Math.Abs(Math.Log(e.Aspect / (w / h))) > Math.Log(1.5))
            {
                return false;
            }

            var crop = SafeCrop.Compute(e.Aspect, w / h, e.Faces, e.Subject, e.Focus);
            var dpi = Math.Min(e.PixelsW * crop.Crop.W / (w / 25.4), e.PixelsH * crop.Crop.H / (h / 25.4));
            return !crop.CutsFace && !crop.CutsSubject && dpi >= _layout.Dpi * 0.66;
        }

        private double CoverScore(BookPhoto p)
        {
            var e = EffectivePhoto.Of(p);
            var crop = SafeCrop.Compute(e.Aspect, _format.WidthMm / _format.HeightMm, e.Faces, e.Subject, e.Focus);
            var w = _format.WidthMm + (2 * _layout.BleedMm);
            var dpi = e.PixelsW * crop.Crop.W / (w / 25.4);
            return p.Importance - (0.35 * Math.Abs(Math.Log(e.Aspect / _format.Aspect))) - (crop.CutsFace ? 1 : 0) - (dpi < _layout.Dpi * 0.5 ? 0.4 : 0);
        }

        private string? CoverPhoto(IEnumerable<string> ids)
        {
            if (_layout.Theme?.HeroPhotoId is { } hero && Photos.ContainsKey(hero))
            {
                return hero;
            }

            return ids.OrderByDescending(id => CoverScore(Photos[id])).ThenBy(id => id, StringComparer.Ordinal).FirstOrDefault();
        }

        private string? Dates()
        {
            var days = Photos.Values.Where(p => p.TakenAt is not null).Select(p => p.TakenAt!.Value.DateTime.Date).ToList();
            return Muninn.Core.Directing.IntroText.Date(days);
        }

        private string? Subtitle()
        {
            return _subtitle ?? Dates();
        }

        private static (int Min, int Max) PageRange(BookOptions o, bool booklet)
        {
            var min = o.MinPages > 0 ? o.MinPages : (booklet ? 4 : 8);
            var max = o.MaxPages > 0 ? o.MaxPages : (booklet ? 16 : 100);
            var step = booklet ? 4 : 2;
            min = Math.Max(booklet ? 4 : 4, (int)Math.Ceiling(min / (double)step) * step);
            max = Math.Max(min, (int)Math.Floor(max / (double)step) * step);
            return (min, max);
        }

        // ---------------- photobook ----------------

        public (List<BookGroup> Groups, List<string> Dropped, List<BookWarning> Warnings) Photobook()
        {
            var warnings = new List<BookWarning>();
            var (min, max) = PageRange(_options, false);
            var all = _chapters.SelectMany(c => c.PhotoIds).ToList();
            var cover = CoverPhoto(all);
            var coverGroup = new BookGroup { Kind = PageKinds.Cover, Title = _title, Subtitle = Subtitle(), PhotoIds = cover is null ? new List<string>() : new List<string> { cover } };
            // with a handful of pictures the cover keeps its own; with many it is not repeated inside
            var excludeFromInside = cover is not null && all.Count >= 10 ? cover : null;
            var dropped = new HashSet<string>(StringComparer.Ordinal);
            var d = Math.Clamp(_options.Density, 0, 1);
            var target = 1.4 + (d * 2.4);

            List<BookGroup> Plan(double ppp)
            {
                return PlanInner(ppp, d, excludeFromInside, dropped);
            }

            var best = (Ppp: target, Groups: Plan(target));
            int Total(List<BookGroup> g)
            {
                return g.Count + 2 + (g.Count % 2);
            }

            if (Total(best.Groups) < min || Total(best.Groups) > max)
            {
                (double Ppp, List<BookGroup> Groups)? chosen = null;
                var bestDistance = double.MaxValue;
                for (var step = 0; step <= 30; step++)
                {
                    var ppp = 1.0 + (step * 0.1);
                    var groups = Plan(ppp);
                    var total = Total(groups);
                    if (total >= min && total <= max && Math.Abs(ppp - target) < bestDistance)
                    {
                        bestDistance = Math.Abs(ppp - target);
                        chosen = (ppp, groups);
                    }
                }

                if (chosen is { } c)
                {
                    best = c;
                }
                else if (Total(Plan(4.0)) > max)
                {
                    // Too many pictures for the pages allowed: the least important ones stay out.
                    var ordered = all.Where(id => id != excludeFromInside).OrderBy(id => Photos[id].Importance).ThenByDescending(id => id, StringComparer.Ordinal).ToList();
                    var drop = 0;
                    var lo = 0;
                    var hi = ordered.Count;
                    while (lo < hi)
                    {
                        var mid = (lo + hi) / 2;
                        dropped.Clear();
                        foreach (var id in ordered.Take(mid))
                        {
                            dropped.Add(id);
                        }

                        if (Total(Plan(4.0)) <= max)
                        {
                            hi = mid;
                        }
                        else
                        {
                            lo = mid + 1;
                        }
                    }

                    drop = lo;
                    dropped.Clear();
                    foreach (var id in ordered.Take(drop))
                    {
                        dropped.Add(id);
                    }

                    best = (4.0, Plan(4.0));
                }
                else
                {
                    best = (1.0, Plan(1.0));
                    warnings.Add(new BookWarning("few-pages", 0, null, Total(best.Groups), min));
                }
            }

            var inner = best.Groups;
            EvenUp(inner, min - 2, max - 2);
            var back = new BookGroup { Kind = PageKinds.Back, Title = _title, Subtitle = Subtitle(), Lines = BackLines() };
            var result = new List<BookGroup> { coverGroup };
            result.AddRange(inner);
            result.Add(back);
            return (result, dropped.OrderBy(x => x, StringComparer.Ordinal).ToList(), warnings);
        }

        private List<string> BackLines()
        {
            var lines = new List<string>();
            if (_input.Music.Count > 0 || _input.MusicCredits.Count > 0)
            {
                lines.Add(Loc.T("photobook.music").ToUpperInvariant());
                lines.AddRange(_input.Music);
                if (_input.MusicCredits.Count > 0)
                {
                    lines.Add(string.Empty);
                    lines.AddRange(_input.MusicCredits);
                }
            }

            if (_input.CreditLines.Count > 0)
            {
                if (lines.Count > 0)
                {
                    lines.Add(string.Empty);
                }

                lines.AddRange(_input.CreditLines);
            }

            return lines;
        }

        private List<BookGroup> PlanInner(double ppp, double density, string? coverPhoto, HashSet<string> dropped)
        {
            var groups = new List<BookGroup>();
            if (HasMap)
            {
                groups.Add(new BookGroup { Kind = PageKinds.Map, Title = Loc.T("photobook.map"), Subtitle = MapSubtitle() });
            }

            var number = 0;
            foreach (var chapter in _chapters)
            {
                var ids = chapter.PhotoIds.Where(id => id != coverPhoto && !dropped.Contains(id)).ToList();
                if (ids.Count == 0)
                {
                    continue;
                }

                number++;
                var opener = _chapters.Count >= 2 && ids.Count >= 4;
                if (opener)
                {
                    var pick = ids.OrderByDescending(id => CoverScore(Photos[id])).ThenBy(id => id, StringComparer.Ordinal).First();
                    ids.Remove(pick);
                    groups.Add(new BookGroup { Kind = PageKinds.Opener, Title = string.IsNullOrWhiteSpace(chapter.Title) ? _title : chapter.Title, Subtitle = chapter.Subtitle, PhotoIds = new List<string> { pick }, Number = number });
                }

                var heroes = new HashSet<string>(StringComparer.Ordinal);
                if (ids.Count >= 5)
                {
                    var wanted = Math.Max(1, (int)Math.Round(ids.Count * 0.11 * (1.5 - density)));
                    foreach (var id in ids.OrderByDescending(i => Photos[i].Importance).ThenBy(i => i, StringComparer.Ordinal))
                    {
                        if (heroes.Count >= wanted)
                        {
                            break;
                        }

                        if (HeroFit(Photos[id]))
                        {
                            heroes.Add(id);
                        }
                    }
                }

                var segment = new List<string>();
                foreach (var id in ids)
                {
                    if (heroes.Contains(id))
                    {
                        Flush(segment, ppp, groups);
                        groups.Add(new BookGroup { Kind = PageKinds.Photos, PhotoIds = new List<string> { id }, Template = "hero" });
                    }
                    else
                    {
                        segment.Add(id);
                    }
                }

                Flush(segment, ppp, groups);
            }

            return groups;
        }

        private void Flush(List<string> segment, double ppp, List<BookGroup> groups)
        {
            if (segment.Count == 0)
            {
                return;
            }

            var first = groups.Count;

            var pages = Math.Max(1, (int)Math.Round(segment.Count / ppp));
            pages = Math.Max(pages, (int)Math.Ceiling(segment.Count / 4.0));
            pages = Math.Min(pages, segment.Count);
            var taken = 0;
            for (var i = 0; i < pages; i++)
            {
                var upTo = (int)Math.Round((i + 1) * (double)segment.Count / pages);
                var size = upTo - taken;
                groups.Add(new BookGroup { Kind = PageKinds.Photos, PhotoIds = segment.GetRange(taken, size) });
                taken = upTo;
            }

            JoinLonePortraits(groups, first);
            segment.Clear();
        }

        /// <summary>
        /// A single upright picture on a landscape or square page ends up small and alone: it joins the page before or after it (of the same run) when the two fit on one.
        /// </summary>
        private void JoinLonePortraits(List<BookGroup> groups, int first)
        {
            if (_format.Portrait)
            {
                return;
            }

            for (var i = first; i < groups.Count; i++)
            {
                var g = groups[i];
                if (g.Kind != PageKinds.Photos || g.Template == "hero" || g.PhotoIds.Count != 1 || Aspect(Photos[g.PhotoIds[0]]) >= 0.9)
                {
                    continue;
                }

                var next = i + 1 < groups.Count ? i + 1 : -1;
                var prev = i - 1 >= first ? i - 1 : -1;
                var target = -1;
                var best = int.MaxValue;
                foreach (var j in new[] { prev, next })
                {
                    if (j >= 0 && groups[j].Kind == PageKinds.Photos && groups[j].Template != "hero" && groups[j].PhotoIds.Count + 1 <= 4 && groups[j].PhotoIds.Count < best)
                    {
                        best = groups[j].PhotoIds.Count;
                        target = j;
                    }
                }

                if (target < 0)
                {
                    continue;
                }

                var ids = target < i ? groups[target].PhotoIds.Concat(g.PhotoIds) : g.PhotoIds.Concat(groups[target].PhotoIds);
                groups[target] = groups[target] with { PhotoIds = ids.ToList() };
                groups.RemoveAt(i);
                i = Math.Min(i, target) - 1;
                i = Math.Max(i, first - 1);
            }
        }

        private string? MapSubtitle()
        {
            var places = _input.Stops.Select(s => s.Label).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.Ordinal).ToList();
            return places.Count == 0 ? null : string.Join(" · ", places.Take(6));
        }

        // ---------------- booklet ----------------

        public (List<BookGroup> Groups, List<string> Dropped, List<BookWarning> Warnings) Booklet()
        {
            var warnings = new List<BookWarning>();
            var (_, max) = PageRange(_options, true);
            var (min, _) = PageRange(_options, true);
            var all = _chapters.SelectMany(c => c.PhotoIds).ToList();
            var cover = CoverPhoto(all);
            var coverGroup = new BookGroup { Kind = PageKinds.Cover, Title = _title, Subtitle = Subtitle(), PhotoIds = cover is null ? new List<string>() : new List<string> { cover } };
            // a song or two read on the back cover; a page of its own for them would be almost empty
            var shortTracks = _input.Music.Count + _input.MusicCredits.Count <= 4;
            var hasTracks = (_input.Music.Count > 0 || _input.MusicCredits.Count > 0) && !shortTracks;
            var fixedPages = 2 + (HasMap ? 1 : 0) + (hasTracks ? 1 : 0);
            var budget = Math.Max(1, max - fixedPages);

            // chapters that do not fit the pages are joined, neighbours first
            var chapters = _chapters.Select(c => c with { PhotoIds = c.PhotoIds.Where(id => id != cover || all.Count < 6).ToList() }).Where(c => c.PhotoIds.Count > 0).ToList();
            while (chapters.Count > budget)
            {
                var at = 0;
                var smallest = int.MaxValue;
                for (var i = 0; i + 1 < chapters.Count; i++)
                {
                    var s = chapters[i].PhotoIds.Count + chapters[i + 1].PhotoIds.Count;
                    if (s < smallest)
                    {
                        smallest = s;
                        at = i;
                    }
                }

                var a = chapters[at];
                var b = chapters[at + 1];
                chapters[at] = a with { Title = string.IsNullOrWhiteSpace(a.Title) ? b.Title : a.Title, Subtitle = a.Subtitle ?? b.Subtitle, PhotoIds = a.PhotoIds.Concat(b.PhotoIds).ToList() };
                chapters.RemoveAt(at + 1);
            }

            var inner = new List<BookGroup>();
            if (HasMap)
            {
                inner.Add(new BookGroup { Kind = PageKinds.Map, Title = Loc.T("photobook.map"), Subtitle = MapSubtitle() });
            }

            var spare = budget - chapters.Count;
            var d = Math.Clamp(_options.Density, 0, 1);
            var leftovers = new List<(BookGroup Journal, List<string> Ids)>();
            foreach (var chapter in chapters)
            {
                var ranked = chapter.PhotoIds.OrderByDescending(id => Photos[id].Importance).ThenBy(id => id, StringComparer.Ordinal).ToList();
                var wantTwo = ranked.Count >= 3 && (d >= 0.35 || spare > 0);
                var pick = ranked.Take(wantTwo ? 2 : 1).ToList();
                // keep the order of the film
                pick = chapter.PhotoIds.Where(pick.Contains).ToList();
                var caption = pick.Select(id => Photos[id].Caption).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
                var places = chapter.PhotoIds.Select(id => Photos[id].Place).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).Take(5).ToList();
                var days = chapter.PhotoIds.Where(id => Photos[id].TakenAt is not null).Select(id => Photos[id].TakenAt!.Value.DateTime.Date).ToList();
                var title = !string.IsNullOrWhiteSpace(chapter.Title) ? chapter.Title : (places.Count > 0 ? places[0]! : _title);
                var pageSubtitle = chapter.Subtitle ?? Muninn.Core.Directing.IntroText.Date(days);
                // «Places: Oviedo, León» only when it says something the line above does not
                var repeated = places.Count > 0 && pageSubtitle is not null && places.Any(p => pageSubtitle.Contains(p!, StringComparison.OrdinalIgnoreCase));
                var body = caption ?? (places.Count > 1 && !repeated ? Loc.T("photobook.booklet.journalFallback", ("places", string.Join(", ", places!))) : null);
                var journal = new BookGroup { Kind = PageKinds.Journal, Title = title, Subtitle = pageSubtitle, Body = body, PhotoIds = pick };
                inner.Add(journal);
                leftovers.Add((journal, ranked.Where(id => !pick.Contains(id)).ToList()));
            }

            // Pages that would only be padding (notes) take the chapters' other pictures first, two to a page, next to their chapter.
            var used = inner.Count + 2 + (hasTracks ? 1 : 0);
            var target = Math.Min(max, Math.Max(min, ((used + 3) / 4) * 4));
            var extra = target - used;
            while (extra > 0 && leftovers.Any(l => l.Ids.Count > 0))
            {
                var (journalGroup, ids) = leftovers.OrderByDescending(l => l.Ids.Count).First();
                var take = ids.Take(ids.Count >= 3 && extra == 1 ? 3 : 2).ToList();
                ids.RemoveAll(take.Contains);
                var chapterOrder = _chapters.SelectMany(c => c.PhotoIds).ToList();
                take = take.OrderBy(chapterOrder.IndexOf).ToList();
                var at = inner.IndexOf(journalGroup) + 1;
                while (at < inner.Count && inner[at].Kind == PageKinds.Photos)
                {
                    at++;
                }

                inner.Insert(at, new BookGroup { Kind = PageKinds.Photos, PhotoIds = take });
                extra--;
            }

            if (hasTracks)
            {
                inner.Add(new BookGroup { Kind = PageKinds.Tracks, Title = Loc.T("photobook.soundtrack"), Lines = _input.Music.ToList(), Lines2 = _input.MusicCredits.ToList() });
            }

            while (inner.Count + 2 < min || (inner.Count + 2) % 4 != 0)
            {
                inner.Add(new BookGroup { Kind = PageKinds.Notes });
            }

            var lines = hasTracks ? new List<string>(_input.CreditLines) : BackLines();
            if (lines.Count > 0)
            {
                lines.Add(string.Empty);
            }

            lines.Add(Loc.T("photobook.thanks"));
            var back = new BookGroup { Kind = PageKinds.Back, Title = _title, Subtitle = Subtitle(), Lines = lines };
            var result = new List<BookGroup> { coverGroup };
            result.AddRange(inner);
            result.Add(back);
            return (result, new List<string>(), warnings);
        }
    }

    /// <summary>
    /// The sheets of a saddle stitch: for a booklet of N pages (a multiple of 4) the first sheet carries pages N and 1 on its front and 2 and N-1 on its back,
    /// the next N-2 and 3, then 4 and N-3, and so on. Each pair is (left, right); pages are 1-based.
    /// </summary>
    public static List<(int Left, int Right)> Imposition(int pageCount)
    {
        if (pageCount % 4 != 0 || pageCount < 4)
        {
            throw new ArgumentException("A saddle-stitched booklet needs a number of pages that is a multiple of 4.");
        }

        var list = new List<(int, int)>();
        for (var k = 0; k < pageCount / 4; k++)
        {
            list.Add((pageCount - (2 * k), 1 + (2 * k)));
            list.Add((2 + (2 * k), pageCount - 1 - (2 * k)));
        }

        return list;
    }

    internal static string Invariant(double v)
    {
        return v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
