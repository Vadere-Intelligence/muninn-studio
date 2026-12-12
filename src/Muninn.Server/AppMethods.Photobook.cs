using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Integration;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Photobook;
using Muninn.Core.Processing;
using SkiaSharp;

namespace Muninn.Server;

/// <param name="FilmId">The film to print (default: the first one).</param>
/// <param name="ProjectPath">The project file: a cover design is only read from beside it (<see cref="BookOptions.CoverPath"/>).</param>
public sealed record BookPlanParams(Project Project, BookOptions? Options = null, string? FilmId = null, string? ProjectPath = null);

/// <param name="Kind"><c>template</c> (another template on <c>page</c>; the next one when <c>templateId</c> is empty), <c>swap</c> (slot <c>slot</c> of <c>page</c> with slot <c>slot2</c> of <c>page2</c>) or <c>remove</c> (the picture <c>photoId</c>).</param>
public sealed record BookEditOp(string Kind, int Page = 0, string? TemplateId = null, int Slot = 0, int Page2 = 0, int Slot2 = 0, string? PhotoId = null);

public sealed record BookEditParams(BookLayout Layout, BookEditOp Op);

/// <param name="Pages">The pages of the spread to draw (one or two, 1-based).</param>
/// <param name="Width">Width of the picture in pixels.</param>
public sealed record BookPreviewParams(BookLayout Layout, int[] Pages, int Width = 1000);

public sealed record BookExportParams(BookLayout Layout, string Out);

/// <summary>
/// «Fotolibro» and «Libreto del viaje» (<c>photobook.*</c>): a print-ready PDF made from the film, laid out by <c>Muninn.Core.Photobook</c>. The layout is a plain value that the
/// app keeps: <c>plan</c> makes it from the project, <c>edit</c> returns it changed, <c>preview</c> draws a spread and <c>export</c> writes the PDF. Nothing is stored on the
/// server between the calls. Documented in docs/APP_API.md.
/// </summary>
public sealed partial class AppMethods
{
    private void RegisterPhotobook(RpcDispatcher rpc)
    {
        rpc.Register("photobook.formats", _ => Task.FromResult<object?>(new { formats = BookFormats.All.Select(FormatJson).ToList() }));
        rpc.Register("photobook.plan", BookPlan);
        rpc.Register("photobook.edit", BookEdit);
        rpc.Register("photobook.preview", BookPreview);
        rpc.Register("photobook.export", BookExport);
    }

    private static object FormatJson(BookFormat f)
    {
        return new { id = f.Id, family = f.Family == BookFamily.Booklet ? "booklet" : "photobook", widthMm = f.WidthMm, heightMm = f.HeightMm, name = Loc.T("photobook.format." + f.Id) };
    }

    private void BookProgress(RpcContext ctx, string stage, int done, int total)
    {
        ctx.Notify("progress", new { requestId = ctx.Id, task = "photobook", stage, done, total });
    }

    private async Task<object?> BookPlan(RpcContext ctx)
    {
        var p = ctx.Get<BookPlanParams>();
        var options = p.Options ?? new BookOptions();
        options = options with { CoverPath = CoverBesideProject(options.CoverPath, p.ProjectPath) };
        if (BookFormats.TryFind(options.Format) is null)
        {
            throw new RpcException(-32602, $"Unknown book format '{options.Format}'.");
        }

        // Scenes that hide faces are searched again when the search no longer covers what they show, as for the MP4: the book prints the
        // pictures with those faces hidden (BookPhoto.Hide), and a page must not show a face the film hides. Cached stretches cost nothing.
        var project = await FaceBlurWorkflow.EnsureAsync(p.Project, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var film = (p.FilmId is null ? null : project.Films.FirstOrDefault(f => f.Id == p.FilmId)) ?? project.Films.FirstOrDefault() ?? throw RpcException.Say(-32602, "server.film.noScenes");
        var (input, skipped) = await Task.Run(() => ReadBookInput(ctx, project, film), ctx.Cancellation).ConfigureAwait(false);
        if (input.Photos.Count == 0)
        {
            throw RpcException.Say(-32000, "server.photobook.noPictures");
        }

        BookProgress(ctx, "layout", 0, 1);
        var layout = await Task.Run(() => BookLayoutEngine.Create(input, options), ctx.Cancellation).ConfigureAwait(false);
        BookProgress(ctx, "layout", 1, 1);
        return new { layout, spreads = BookPdf.Spreads(layout), skipped };
    }

    /// <summary>
    /// The cover design the book may read: a file named <c>*.cover.json</c> in the same folder as the project file, no bigger than
    /// <see cref="BookCover.MaxBytes"/>. Anything else is ignored (null): the book keeps its own look.
    /// </summary>
    internal static string? CoverBesideProject(string? coverPath, string? projectPath)
    {
        if (string.IsNullOrWhiteSpace(coverPath) || string.IsNullOrWhiteSpace(projectPath))
        {
            return null;
        }

        try
        {
            var cover = Path.GetFullPath(coverPath);
            var coverDir = Path.GetDirectoryName(cover);
            var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath));
            var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (coverDir is null || projectDir is null || !string.Equals(Path.TrimEndingDirectorySeparator(coverDir), Path.TrimEndingDirectorySeparator(projectDir), comparison)
                || !Path.GetFileName(cover).EndsWith(BookCover.Suffix, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(cover).Length <= BookCover.Suffix.Length)
            {
                return null;
            }

            var info = new FileInfo(cover);
            return info.Exists && info.Length <= BookCover.MaxBytes ? cover : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>The film as the layout reads it: the pictures that exist, the stills of the videos and what the analysis knows of each.</summary>
    private (BookInput Input, int Skipped) ReadBookInput(RpcContext ctx, Project project, Film film)
    {
        var skipped = 0;
        var clips = BookInputBuilder.Printable(film).ToList();
        var work = Path.Combine(_cacheDir, "photobook");
        var stills = new Dictionary<string, (string Path, double? At)>(StringComparer.Ordinal);
        var videos = clips.Where(c => c.Kind == ClipKind.Video).ToList();
        for (var i = 0; i < videos.Count; i++)
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            BookProgress(ctx, "stills", i, videos.Count);
            if (!File.Exists(videos[i].Source))
            {
                skipped++;
                continue;
            }

            if (VideoStillFor(videos[i], Path.Combine(work, "stills"), ctx.Cancellation) is { } still)
            {
                stills[videos[i].Id] = still;
            }
            else
            {
                skipped++;
            }
        }

        var paths = new List<string>();
        foreach (var clip in clips)
        {
            if (clip.Kind == ClipKind.Photo && File.Exists(clip.Source))
            {
                paths.Add(clip.Source);
            }
            else if (clip.Kind == ClipKind.Video && stills.TryGetValue(clip.Id, out var s))
            {
                paths.Add(s.Path);
            }
        }

        CacheFile.Prune(Path.Combine(work, "stills"), StillCacheBytes, StillCacheEntries / 2);
        var analysed = PhotoPrintFacts.Analyze(paths, _aiCache, Path.Combine(work, "subjects"), (stage, done, total) => BookProgress(ctx, stage, done, total), null, ctx.Cancellation);
        var facts = new Dictionary<string, PhotoFacts>(StringComparer.Ordinal);
        foreach (var clip in clips)
        {
            if (clip.Kind == ClipKind.Photo)
            {
                if (!File.Exists(clip.Source))
                {
                    skipped++;
                    continue;
                }

                facts[clip.Source] = analysed.GetValueOrDefault(clip.Source) ?? new PhotoFacts();
            }
            else if (stills.TryGetValue(clip.Id, out var still))
            {
                var f = analysed.GetValueOrDefault(still.Path) ?? new PhotoFacts();
                var size = SizeOf(still.Path);
                facts[BookInputBuilder.FactsKey(clip)] = f with { StillPath = still.Path, StillAt = still.At, Width = size.Width, Height = size.Height };
            }
        }

        var input = BookInputBuilder.Build(project, film, facts);
        // photos the clip lists but the disk lost are not printed (a grey box in a book is worse than a missing picture)
        var missing = input.Photos.Where(pair => !File.Exists(pair.Value.Path)).Select(pair => pair.Key).ToList();
        foreach (var id in missing)
        {
            input.Photos.Remove(id);
            skipped++;
        }

        return (input, skipped);
    }

    private static double? ReadMoment(string file)
    {
        try
        {
            return File.Exists(file) && double.TryParse(File.ReadAllText(file).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var at) ? at : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (int Width, int Height) SizeOf(string file)
    {
        using var codec = SKCodec.Create(file);
        return codec is null ? (0, 0) : (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>
    /// The sharpest of six frames spread over the part of the video the film uses, cached by source, position and length, with the second of the
    /// source it was taken at (kept beside it in <c>best.at</c>; null for a still cached before that, whose hidden faces then cover the whole stretch).
    /// </summary>
    private (string Path, double? At)? VideoStillFor(Clip clip, string dir, CancellationToken ct)
    {
        var info = new FileInfo(clip.Source);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{clip.Source}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{clip.In:F2}|{clip.Duration:F2}|{VideoFx.EditOf(clip).Rotate}")))[..16].ToLowerInvariant();
        var folder = Path.Combine(dir, key);
        var best = Path.Combine(folder, "best.jpg");
        var moment = Path.Combine(folder, "best.at");
        if (File.Exists(best))
        {
            CacheFile.Touch(best);
            if (File.Exists(moment))
            {
                CacheFile.Touch(moment);
            }

            return (best, ReadMoment(moment));
        }

        try
        {
            Directory.CreateDirectory(folder);
            if (BestMomentOf(clip, ct) is { } bestAt)
            {
                VideoStills.ExtractSourceAsync(clip, bestAt, best, ct).GetAwaiter().GetResult();
                if (File.Exists(best))
                {
                    File.WriteAllText(moment, bestAt.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                    return (best, bestAt);
                }
            }

            var span = Math.Max(0.5, clip.Duration);
            var files = new List<(string File, double At)>();
            foreach (var fraction in new[] { 0.12, 0.28, 0.44, 0.6, 0.76, 0.9 })
            {
                var file = Path.Combine(folder, $"c{files.Count}.jpg");
                var at = clip.In + (span * fraction);
                VideoStills.ExtractSourceAsync(clip, at, file, ct).GetAwaiter().GetResult();
                if (File.Exists(file))
                {
                    files.Add((file, at));
                }
            }

            var pick = StillPicker.Pick(files.Select(f => f.File).ToList());
            if (pick < 0)
            {
                return null;
            }

            File.Copy(files[pick].File, best, true);
            File.WriteAllText(moment, files[pick].At.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            foreach (var f in files)
            {
                File.Delete(f.File);
            }

            return (best, files[pick].At);
        }
        catch (Exception ex) when (ex is Muninn.Core.Processing.ToolFailedException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private Task<object?> BookEdit(RpcContext ctx)
    {
        var p = ctx.Get<BookEditParams>();
        BookLayout layout;
        try
        {
            layout = p.Op.Kind switch
            {
                "template" => BookLayoutEngine.ChangeTemplate(p.Layout, p.Op.Page, string.IsNullOrEmpty(p.Op.TemplateId) ? null : p.Op.TemplateId),
                "swap" => BookLayoutEngine.Swap(p.Layout, p.Op.Page, p.Op.Slot, p.Op.Page2 == 0 ? p.Op.Page : p.Op.Page2, p.Op.Slot2),
                "remove" => BookLayoutEngine.Remove(p.Layout, p.Op.PhotoId ?? throw new ArgumentException("Missing photoId.")),
                _ => throw new ArgumentException($"Unknown edit '{p.Op.Kind}'."),
            };
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        return Task.FromResult<object?>(new { layout, spreads = BookPdf.Spreads(layout) });
    }

    /// <summary>Photos Skia cannot read (HEIC, RAW...) go through the normaliser once and the converted copy is what the book prints.</summary>
    private async Task<Dictionary<string, string>> BookImagePaths(BookLayout layout, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var photo in layout.Photos.Values)
        {
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(photo.Path) || SkiaPhotoResizer.CanHandle(photo.Path))
            {
                continue;
            }

            try
            {
                var asset = await PhotoNormalizer.NormalizeAsync(photo.Path, 6000, _cacheDir, ct, true).ConfigureAwait(false);
                map[photo.Id] = asset.Path;
            }
            catch (Exception ex) when (ex is Muninn.Core.Processing.ToolFailedException or IOException or InvalidOperationException)
            {
                // the picture stays a grey box and the person sees it in the preview
            }
        }

        return map;
    }

    /// <summary>A layout from the app that cannot be drawn is a bad request (-32602), never an internal error halfway through the drawing.</summary>
    private static void CheckLayout(BookLayout? layout)
    {
        if (BookLayoutCheck.Problem(layout) is { } problem)
        {
            throw new RpcException(-32602, problem);
        }
    }

    private async Task<object?> BookPreview(RpcContext ctx)
    {
        var p = ctx.Get<BookPreviewParams>();
        CheckLayout(p.Layout);
        if (p.Pages.Length is < 1 or > 2 || p.Pages.Any(n => n < 1 || n > p.Layout.Pages.Count))
        {
            throw new RpcException(-32602, "Ask for one or two existing pages.");
        }

        var width = Math.Clamp(p.Width, 200, 3000);
        var pages = p.Pages.Select(n => p.Layout.Pages[n - 1]).ToList();
        var used = pages.SelectMany(pg => pg.Slots.Select(s => s.PhotoId)).Distinct().ToList();
        var seed = JsonSerializer.Serialize(new { f = p.Layout.Format, b = p.Layout.BleedMm, pages, photos = used.Where(p.Layout.Photos.ContainsKey).Select(id => p.Layout.Photos[id]), width }, RpcJson.Options);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(seed)))[..20].ToLowerInvariant();
        var dir = Path.Combine(_cacheDir, "photobook", "preview");
        var file = Path.Combine(dir, key + ".png");
        if (!File.Exists(file))
        {
            var paths = await BookImagePaths(p.Layout, ctx.Cancellation).ConfigureAwait(false);
            var bytes = await Task.Run(() => BookPdf.PreviewPng(p.Layout, new FileBookImages(paths), p.Pages, width / (p.Layout.WidthMm * p.Pages.Length)), ctx.Cancellation).ConfigureAwait(false);
            Directory.CreateDirectory(dir);
            var part = file + ".part";
            await File.WriteAllBytesAsync(part, bytes, ctx.Cancellation).ConfigureAwait(false);
            File.Move(part, file, true);
            CacheFile.Prune(dir, PreviewCacheBytes, PreviewCacheEntries);
        }

        return new { path = file };
    }

    private async Task<object?> BookExport(RpcContext ctx)
    {
        var p = ctx.Get<BookExportParams>();
        CheckLayout(p.Layout);
        if (p.Layout.Pages.Count == 0)
        {
            throw new RpcException(-32602, "The book has no pages.");
        }

        if (!p.Out.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            throw new RpcException(-32602, "The file must end in .pdf.");
        }

        if (!Path.IsPathFullyQualified(p.Out))
        {
            // a relative name would land in the engine's working folder
            throw new RpcException(-32602, "The file must be a full path.");
        }

        var paths = await BookImagePaths(p.Layout, ctx.Cancellation).ConfigureAwait(false);
        var folder = Path.GetDirectoryName(Path.GetFullPath(p.Out))!;
        Directory.CreateDirectory(folder);
        var part = p.Out + ".part";
        try
        {
            await Task.Run(() =>
            {
                using var stream = File.Create(part);
                BookPdf.Write(p.Layout, new FileBookImages(paths), stream, (done, total) => BookProgress(ctx, "pages", done, total), ctx.Cancellation);
            }, ctx.Cancellation).ConfigureAwait(false);
            File.Move(part, p.Out, true);
        }
        finally
        {
            try
            {
                File.Delete(part);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // left for the next export to overwrite
            }
        }

        var length = new FileInfo(p.Out).Length;
        return new { path = p.Out, bytes = length, pages = BookPdf.PdfPageCount(p.Layout) };
    }
}
