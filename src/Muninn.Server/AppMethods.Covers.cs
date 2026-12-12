using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Select;
using Muninn.Analysis.Video;
using Muninn.Core.Covers;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Server;

public sealed record CoversProjectParams(Project Project, string? Language = null, int? Seed = null, int? Count = null, string? MenuTemplate = null);

public sealed record CoversFormatsParams(double? BluraySpineMm = null, double? DiscInnerMm = null, double? LabelHoleMm = null, double? LabelOuterMm = null);

public sealed record CoversPreviewParams(CoverDesign Design, string Format, int? MaxSide = null, bool Guides = false, CoversFormatsParams? Options = null);

public sealed record CoversExportParams(CoverDesign Design, string OutDir, List<string>? Formats = null, bool Pdf = true, bool Png = true, bool Marks = true, string ThumbnailFormat = "jpg", string? Name = null, CoversFormatsParams? Options = null, bool Overwrite = true);

public sealed record CoversPathParams(string Path);

public sealed record CoversSaveParams(CoverDesign Design, string Path);

public sealed record CoversAnalyzeParams(List<string> Paths);

/// <summary>
/// «Carátulas» (<c>covers.*</c>): covers, disc labels and the YouTube thumbnail made from the film's own pictures, with automatic proposals. The drawing is
/// <c>Muninn.Core.Covers</c> (SkiaSharp, offline); this file gathers what the analysis knows (aesthetic score, YuNet faces, ISNet subject, the best still of each
/// video) and exposes the calls. Documented in docs/APP_API.md.
/// </summary>
public sealed partial class AppMethods
{
    private const int MaxCoverPhotos = 60;
    private const int MaxCoverVideos = 8;
    private const int SubjectMasks = 8;

    private void RegisterCovers(RpcDispatcher rpc)
    {
        rpc.Register("covers.formats", CoversFormatsCall);
        rpc.Register("covers.basics", CoversBasicsCall);
        rpc.Register("covers.propose", CoversProposeCall);
        rpc.Register("covers.analyze", CoversAnalyzeCall);
        rpc.Register("covers.palettes", CoversPalettesCall);
        rpc.Register("covers.preview", CoversPreviewCall);
        rpc.Register("covers.export", CoversExportCall);
        rpc.Register("covers.save", CoversSaveCall);
        rpc.Register("covers.load", CoversLoadCall);
    }

    private static CoverOptions CoverOptionsOf(CoversFormatsParams? p)
    {
        var d = new CoverOptions();
        return p is null ? d : d with
        {
            BluRaySpineMm = p.BluraySpineMm ?? d.BluRaySpineMm,
            DiscInnerMm = p.DiscInnerMm ?? d.DiscInnerMm,
            LabelHoleMm = p.LabelHoleMm ?? d.LabelHoleMm,
            LabelOuterMm = p.LabelOuterMm ?? d.LabelOuterMm,
        };
    }

    private static CoverFormat ParseCoverFormat(string id)
    {
        if (!CoverFormats.TryParse(id, out var f))
        {
            throw new RpcException(-32602, Loc.T("covers.unknownFormat", ("format", id)));
        }

        return f;
    }

    private Task<object?> CoversFormatsCall(RpcContext ctx)
    {
        var p = ctx.Params.ValueKind == JsonValueKind.Object ? ctx.Get<CoversFormatsParams>() : new CoversFormatsParams();
        var options = CoverOptionsOf(p);
        var geo = CoverGeo.Load(null);
        var formats = CoverFormats.All.Select(f =>
        {
            var s = CoverFormats.Get(f, options);
            return new
            {
                id = s.Id,
                name = Loc.T("covers.format." + s.Id),
                trimW = s.TrimW,
                trimH = s.TrimH,
                bleed = s.BleedMm,
                screen = s.IsScreen,
                panels = s.Panels.Select(pn => new { role = pn.Role.ToString().ToLowerInvariant(), x = pn.Rect.X, y = pn.Rect.Y, w = pn.Rect.W, h = pn.Rect.H }),
                folds = s.FoldsX,
                outerDiameter = s.OuterDiameter,
                innerDiameter = s.InnerDiameter,
            };
        });
        var styles = CoverStyles.All.Select(s => new { id = s.Id, name = Loc.T("covers.style." + s.Id), defaultFont = s.DefaultFont, needsRoute = s.Id == "map", mapAvailable = s.Id != "map" || geo is not null });
        var fonts = CoverFonts.All.Select(f => new { id = f.Id, name = f.Name });
        return Task.FromResult<object?>(new { formats, styles, fonts, maxThumbnailBytes = CoverFormats.YouTubeMaxBytes });
    }

    private Task<object?> CoversBasicsCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversProjectParams>();
        return Task.FromResult<object?>(new { basics = CoverContent.From(p.Project, p.Language) });
    }

    private async Task<object?> CoversProposeCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversProjectParams>();
        var film = FirstFilm(p.Project);
        var basics = CoverContent.From(p.Project, p.Language);
        // The look of the disc menu (the template the person chose, or the one the film's theme starts with), so the covers match what the disc shows.
        var menuId = !string.IsNullOrWhiteSpace(p.MenuTemplate) ? p.MenuTemplate : Muninn.Core.Directing.FilmThemes.Find(film.Theme)?.MenuTemplate;
        if (menuId is not null)
        {
            var menuTheme = Muninn.Disc.MenuThemes.FindOrDefault(menuId);
            basics = basics with { ThemePalette = CoverContent.PaletteOfSwatch(new[] { menuTheme.Top, menuTheme.Bottom, menuTheme.Accent }) };
        }

        if (p.Seed is { } seed)
        {
            basics = basics with { Seed = seed };
        }

        var candidates = await Task.Run(() => CoverCandidates(p.Project, ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            throw new RpcException(-32000, Loc.T("covers.noHero")) { Localized = true };
        }

        var geo = CoverGeo.Load(null);
        var proposals = await Task.Run(() => CoverProposals.Build(basics, candidates, geo), ctx.Cancellation).ConfigureAwait(false);
        var limit = Math.Clamp(p.Count ?? 6, 1, 6);
        return new
        {
            basics,
            proposals = proposals.Take(limit).Select(x => new { id = x.Id, design = x.Design }),
            candidates = candidates.OrderByDescending(CoverProposals.Score).Take(24),
            mapAvailable = geo is not null,
        };
    }

    private async Task<object?> CoversAnalyzeCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversAnalyzeParams>();
        var images = await Task.Run(() => AnalyzeCoverPictures(p.Paths.Where(File.Exists).Distinct(StringComparer.Ordinal).Take(40).ToList(), ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
        return new { images };
    }

    /// <summary>Five palettes drawn from a picture (and the Muninn carmine one), for the swatches of the editor.</summary>
    private Task<object?> CoversPalettesCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversPathParams>();
        using var bitmap = CoverImageCache.Decode(p.Path, 200);
        return Task.FromResult<object?>(new { palettes = bitmap is null ? new List<CoverPalette> { new() } : CoverAnalysis.PaletteVariants(bitmap) });
    }

    /// <summary>Bounds of the preview and still caches (each folder): typing a title letter by letter writes a preview per keystroke and format.</summary>
    private const long PreviewCacheBytes = 256L * 1024 * 1024;

    private const int PreviewCacheEntries = 600;

    private const long StillCacheBytes = 512L * 1024 * 1024;

    private const int StillCacheEntries = 2000;

    private Task<object?> CoversPreviewCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversPreviewParams>();
        var format = ParseCoverFormat(p.Format);
        var options = CoverOptionsOf(p.Options);
        if (p.Design.Hero is null)
        {
            throw new RpcException(-32602, Loc.T("covers.noHero")) { Localized = true };
        }

        if (!CoverStyles.Exists(p.Design.Style))
        {
            throw new RpcException(-32602, Loc.T("covers.unknownStyle", ("style", p.Design.Style)));
        }

        var maxSide = Math.Clamp(p.MaxSide ?? 900, 200, 2400);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(p, RpcJson.Options) + CoversFilesStamp(p.Design)))).ToLowerInvariant()[..24];
        var dir = Path.Combine(_cacheDir, "covers", "preview");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{p.Format}-{key}.png");
        var warningsFile = file + ".warnings.json";
        string[]? warnings = null;
        if (File.Exists(file) && File.Exists(warningsFile))
        {
            try
            {
                warnings = JsonSerializer.Deserialize<string[]>(File.ReadAllText(warningsFile)) ?? Array.Empty<string>();
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                warnings = null;
            }
        }

        if (warnings is null)
        {
            var (png, w) = CoverExporter.Preview(p.Design, format, options, maxSide, CoverGeo.Load(null), p.Guides);
            warnings = w.ToArray();
            // both files are written under a temporary name and moved: a second identical request never reads a half-written one
            var partPng = CacheFile.TempPath(file);
            var partWarnings = CacheFile.TempPath(warningsFile);
            File.WriteAllBytes(partPng, png);
            File.WriteAllText(partWarnings, JsonSerializer.Serialize(warnings));
            CacheFile.Commit(partWarnings, warningsFile);
            CacheFile.Commit(partPng, file);
            CacheFile.Prune(dir, PreviewCacheBytes, PreviewCacheEntries);
        }

        var spec = CoverFormats.Get(format, options);
        return Task.FromResult<object?>(new { png = file, width = spec.TrimW, height = spec.TrimH, warnings });
    }

    /// <summary>Changes in a picture on disk must show in the preview: the stamp holds the size and time of every file the design uses.</summary>
    private static string CoversFilesStamp(CoverDesign d)
    {
        var sb = new StringBuilder();
        foreach (var path in new[] { d.Hero?.Path, d.ThumbHero?.Path }.Concat(d.Images.Select(i => i.Path)).Where(x => x is not null))
        {
            if (File.Exists(path))
            {
                var info = new FileInfo(path!);
                sb.Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append('|');
            }
        }

        return sb.ToString() + Loc.Current;
    }

    private async Task<object?> CoversExportCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversExportParams>();
        if (string.IsNullOrWhiteSpace(p.OutDir) || !Path.IsPathFullyQualified(p.OutDir))
        {
            // a relative folder would land in the engine's working folder
            throw new RpcException(-32602, "The export folder must be a full path.");
        }

        if (p.Design.Hero is null)
        {
            throw new RpcException(-32602, Loc.T("covers.noHero")) { Localized = true };
        }

        if (!CoverStyles.Exists(p.Design.Style))
        {
            throw new RpcException(-32602, Loc.T("covers.unknownStyle", ("style", p.Design.Style)));
        }

        var formats = (p.Formats is { Count: > 0 } ? p.Formats : CoverFormats.All.Select(CoverFormats.IdOf).ToList()).Select(ParseCoverFormat).Distinct().ToList();
        var options = CoverOptionsOf(p.Options);
        var name = ObdaSafe(string.IsNullOrWhiteSpace(p.Name) ? p.Design.Title : p.Name!);
        if (!p.Overwrite)
        {
            var existing = CoversExportTargets(p, formats, name).Where(File.Exists).ToList();
            if (existing.Count > 0)
            {
                return new { files = new List<object>(), warnings = new List<string>(), existing };
            }
        }

        Directory.CreateDirectory(p.OutDir);
        var geo = CoverGeo.Load(null);
        var files = new List<object>();
        var warnings = new List<string>();
        await Task.Run(() =>
        {
            foreach (var format in formats)
            {
                ctx.Cancellation.ThrowIfCancellationRequested();
                var id = CoverFormats.IdOf(format);
                if (format == CoverFormat.YouTube)
                {
                    var jpeg = !string.Equals(p.ThumbnailFormat, "png", StringComparison.OrdinalIgnoreCase);
                    var path = Path.Combine(p.OutDir, $"{name}-{id}.{(jpeg ? "jpg" : "png")}");
                    var r = CoverExporter.Thumbnail(p.Design, path, jpeg, geo);
                    files.Add(new { format = id, kind = jpeg ? "jpg" : "png", path = r.Path, bytes = r.Bytes });
                    warnings.AddRange(r.Warnings);
                    continue;
                }

                if (p.Pdf)
                {
                    var r = CoverExporter.Pdf(p.Design, format, options, Path.Combine(p.OutDir, $"{name}-{id}.pdf"), p.Marks, geo);
                    files.Add(new { format = id, kind = "pdf", path = r.Path, bytes = r.Bytes });
                    warnings.AddRange(r.Warnings);
                }

                if (p.Png)
                {
                    var r = CoverExporter.Png(p.Design, format, options, Path.Combine(p.OutDir, $"{name}-{id}.png"), 300, bleed: true, guides: false, geo: geo);
                    files.Add(new { format = id, kind = "png", path = r.Path, bytes = r.Bytes });
                    warnings.AddRange(r.Warnings);
                }
            }
        }, ctx.Cancellation).ConfigureAwait(false);
        return new { files, warnings = warnings.Distinct().ToList() };
    }

    /// <summary>The files an export would write, so the caller can ask before overwriting any of them.</summary>
    private static IEnumerable<string> CoversExportTargets(CoversExportParams p, IEnumerable<CoverFormat> formats, string name)
    {
        foreach (var format in formats)
        {
            var id = CoverFormats.IdOf(format);
            if (format == CoverFormat.YouTube)
            {
                var jpeg = !string.Equals(p.ThumbnailFormat, "png", StringComparison.OrdinalIgnoreCase);
                yield return Path.Combine(p.OutDir, $"{name}-{id}.{(jpeg ? "jpg" : "png")}");
                continue;
            }

            if (p.Pdf)
            {
                yield return Path.Combine(p.OutDir, $"{name}-{id}.pdf");
            }

            if (p.Png)
            {
                yield return Path.Combine(p.OutDir, $"{name}-{id}.png");
            }
        }
    }

    private static string ObdaSafe(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var cleaned = new string(title.Select(c => bad.Contains(c) ? '-' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "cover" : cleaned.Length > 80 ? cleaned[..80] : cleaned;
    }

    private Task<object?> CoversSaveCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversSaveParams>();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p.Path))!);
        var tmp = p.Path + ".tmp";
        File.WriteAllText(tmp, ProjectJson.Serialize(p.Design));
        File.Move(tmp, p.Path, overwrite: true);
        return Task.FromResult<object?>(new { path = p.Path, identity = p.Design.Identity() });
    }

    private Task<object?> CoversLoadCall(RpcContext ctx)
    {
        var p = ctx.Get<CoversPathParams>();
        if (!File.Exists(p.Path))
        {
            return Task.FromResult<object?>(new { design = (CoverDesign?)null });
        }

        try
        {
            var design = ProjectJson.Deserialize<CoverDesign>(File.ReadAllText(p.Path));
            design = CheckDesignPictures(design, Path.Combine(_cacheDir, "covers", "frames"), ctx.Cancellation, out var missing, out var heroMissing);
            return Task.FromResult<object?>(new { design, identity = design.Identity(), missing, heroMissing });
        }
        catch (JsonException)
        {
            return Task.FromResult<object?>(new { design = (CoverDesign?)null });
        }
    }

    /// <summary>
    /// Makes sure the pictures of a saved design are there. A video still whose cache file is gone is taken from the video again; a picture that cannot be found is
    /// reported in <paramref name="missing"/> and, unless it is the hero, dropped from the design so nothing is drawn as a grey box.
    /// A still is only drawn again inside <paramref name="framesDir"/>: the path comes from the design file, which may have been
    /// sent by someone else, so it never chooses where a folder or a file is written.
    /// </summary>
    internal static CoverDesign CheckDesignPictures(CoverDesign design, string framesDir, CancellationToken ct, out List<string> missing, out bool heroMissing)
    {
        var lost = new List<string>();
        bool Available(CoverImage? image)
        {
            if (image is null)
            {
                return true;
            }

            if (File.Exists(image.Path))
            {
                return true;
            }

            if (image.VideoSource is { Length: > 0 } source && image.VideoAt is { } at && File.Exists(source) && IsInsideFolder(image.Path, framesDir))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(image.Path))!);
                    if (Ffmpeg.Thumbnail(source, at, image.Path, 1920, ct) && File.Exists(image.Path))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    // Reported as missing below.
                }
            }

            if (!lost.Contains(image.Path))
            {
                lost.Add(image.Path);
            }

            return false;
        }

        var heroOk = Available(design.Hero);
        var thumbOk = Available(design.ThumbHero);
        var images = design.Images.Where(Available).ToList();
        missing = lost;
        heroMissing = !heroOk;
        return design with { ThumbHero = thumbOk ? design.ThumbHero : null, Images = images };
    }

    /// <summary>
    /// True when <paramref name="path"/> names a file strictly inside <paramref name="folder"/> (or below it), after both are made
    /// full paths: «..» cannot climb out, and on Windows case and separators do not matter.
    /// </summary>
    internal static bool IsInsideFolder(string? path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }

        string full;
        string root;
        try
        {
            full = Path.GetFullPath(path);
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return full.Length > root.Length && full.StartsWith(root, comparison);
    }

    // ---------------- candidates ----------------

    /// <summary>The pictures of the film a cover can be made of: photos, and the best still of each video (the sharpest of a few, found here: it does not need any other helper).</summary>
    private List<CoverImage> CoverCandidates(Project project, CancellationToken ct)
    {
        CacheFile.Prune(Path.Combine(_cacheDir, "covers", "frames"), StillCacheBytes, StillCacheEntries);
        var film = FirstFilm(project);
        var clips = film.Tracks.Visual.Where(c => c.Kind is ClipKind.Photo or ClipKind.Video && !string.IsNullOrEmpty(c.Source) && File.Exists(c.Source)).ToList();
        var photos = clips.Where(c => c.Kind == ClipKind.Photo).SelectMany(c => c.Pair is { } pair && File.Exists(pair.Source) ? new[] { c.Source, pair.Source } : new[] { c.Source }).Distinct(StringComparer.Ordinal).ToList();
        if (photos.Count > MaxCoverPhotos)
        {
            photos = Enumerable.Range(0, MaxCoverPhotos).Select(i => photos[i * photos.Count / MaxCoverPhotos]).ToList();
        }

        var paths = new List<string>(photos);
        var videoStills = new Dictionary<string, (string Source, double At)>(StringComparer.Ordinal);
        foreach (var clip in clips.Where(c => c.Kind == ClipKind.Video).DistinctBy(c => c.Source).Take(MaxCoverVideos))
        {
            ct.ThrowIfCancellationRequested();
            if (BestStill(clip, ct) is { } still)
            {
                paths.Add(still.Path);
                videoStills[still.Path] = (clip.Source, still.At);
            }
        }

        var images = AnalyzeCoverPictures(paths, ct);
        return images.Select(i => videoStills.TryGetValue(i.Path, out var v) ? i with { VideoAt = v.At, VideoSource = v.Source } : i).ToList();
    }

    /// <summary>
    /// The best still of the part of a video the film uses, as seconds into the source: the best measured moment inside that part when the highlights
    /// measures are already cached, otherwise null (the callers then sample a few frames, which is quick). No video is analysed here.
    /// </summary>
    private double? BestMomentOf(Clip clip, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            return Muninn.Analysis.Video.Highlights.VideoHighlights.CachedBestFrame(clip.Source, _aiCache, clip.In, clip.In + clip.Duration);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>A still of the video written under a name of its own and moved into place when complete (a cancel leaves no damaged still behind).</summary>
    private static bool ThumbnailInto(string source, double at, string file, CancellationToken ct)
    {
        var made = false;
        WriteCacheFile(file, partial =>
        {
            made = Ffmpeg.Thumbnail(source, at, partial, 1920, ct);
            if (!made)
            {
                Muninn.Core.Processing.CacheFile.DeleteQuietly(partial);
            }
        });
        return made;
    }

    /// <summary>The best still of the part of the video that is used: the highlights analysis' choice, else the sharpest, best exposed of five stills across it.</summary>
    private (string Path, double At)? BestStill(Clip clip, CancellationToken ct)
    {
        var dir = Path.Combine(_cacheDir, "covers", "frames");
        Directory.CreateDirectory(dir);
        var stamp = new FileInfo(clip.Source);
        var baseKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{clip.Source}|{stamp.Length}|{stamp.LastWriteTimeUtc.Ticks}|{clip.In}|{clip.Duration}"))).ToLowerInvariant()[..20];
        if (BestMomentOf(clip, ct) is { } moment)
        {
            var bestFile = Path.Combine(dir, $"{baseKey}-best.jpg");
            try
            {
                if (File.Exists(bestFile) || ThumbnailInto(clip.Source, moment, bestFile, ct))
                {
                    return (bestFile, moment);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                // Fall through to the sampled frames below.
            }
        }

        (string Path, double At, double Score)? best = null;
        const int samples = 5;
        for (var i = 0; i < samples; i++)
        {
            ct.ThrowIfCancellationRequested();
            var at = clip.In + (clip.Duration * (i + 1) / (samples + 1));
            var file = Path.Combine(dir, $"{baseKey}-{i}.jpg");
            if (!File.Exists(file))
            {
                try
                {
                    if (!ThumbnailInto(clip.Source, at, file, ct))
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException)
                {
                    return null;
                }
            }

            using var bitmap = CoverImageCache.Decode(file, 480);
            if (bitmap is null)
            {
                continue;
            }

            var score = CoverAnalysis.QualityScore(bitmap);
            if (best is null || score > best.Value.Score)
            {
                best = (file, at, score);
            }
        }

        return best is null ? null : (best.Value.Path, best.Value.At);
    }

    /// <summary>Faces (YuNet), the aesthetic score and sharpness (from the analysis cache) and, for the best few, the subject (ISNet). Whatever is missing falls back to a simple local measure.</summary>
    private List<CoverImage> AnalyzeCoverPictures(IReadOnlyList<string> paths, CancellationToken ct)
    {
        var photos = paths.Where(File.Exists).ToList();
        IReadOnlyDictionary<string, Muninn.Core.Directing.PhotoInsight> insights;
        try
        {
            insights = PhotoFocusService.Analyze(photos, _aiCache, null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            insights = new Dictionary<string, Muninn.Core.Directing.PhotoInsight>();
        }

        var cache = new AnalysisCache(_aiCache);
        var index = PhotoFocusService.HashIndex(_aiCache);
        var list = new List<CoverImage>();
        foreach (var path in photos)
        {
            ct.ThrowIfCancellationRequested();
            var size = CoverImageCache.SizeOf(path);
            if (size is null)
            {
                continue;
            }

            PhotoRaw? raw = null;
            try
            {
                raw = cache.TryGetPhoto(index?.GetOrCompute(path, AnalysisCache.HashFile) ?? AnalysisCache.HashFile(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                raw = null;
            }

            var aesthetic = raw?.Aesthetic ?? 0;
            var sharp = raw?.Sharpness ?? 0;
            if (raw is null || aesthetic <= 0)
            {
                using var bitmap = CoverImageCache.Decode(path, 480);
                if (bitmap is not null)
                {
                    aesthetic = 3.5 + (CoverAnalysis.QualityScore(bitmap) * 3.5);
                    sharp = sharp > 0 ? sharp : CoverAnalysis.Sharpness(bitmap);
                }
            }

            var faces = new List<NRect>();
            NRect? subject = null;
            if (insights.TryGetValue(path, out var insight))
            {
                if (insight.FaceBoxes is { Count: > 0 } boxes)
                {
                    faces.AddRange(boxes.Select(b => new NRect(b.X, b.Y, b.W, b.H)));
                }

                if (insight.Focus is { Source: Muninn.Core.Directing.FocusBox.SourceSaliency } focus)
                {
                    subject = new NRect(focus.X, focus.Y, focus.W, focus.H);
                }
            }

            list.Add(new CoverImage { Path = path, Width = size.Value.Width, Height = size.Value.Height, Aesthetic = aesthetic, Sharpness = sharp, Faces = faces, Subject = subject });
        }

        PhotoFocusService.SaveQuietly(index);

        // The subject mask (ISNet) only for the most promising few: it is the slow step.
        if (SubjectSegmenter.ModelInstalled)
        {
            try
            {
                using var segmenter = new SubjectSegmenter();
                foreach (var top in list.OrderByDescending(CoverProposals.Score).Take(SubjectMasks).ToList())
                {
                    ct.ThrowIfCancellationRequested();
                    var (plane, w, h) = segmenter.Segment(top.Path, ct);
                    var (mask, box) = CoarseMask(plane, w, h);
                    var at = list.FindIndex(x => x.Path == top.Path);
                    list[at] = top with { SubjectMask = mask, Subject = box ?? top.Subject };
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Optional: without the segmentation the focus region is used.
            }
        }

        return list;
    }

    /// <summary>A 24 x 24 mask (rows of digits 0..9) and the box that holds most of the subject.</summary>
    internal static (List<string>? Mask, NRect? Box) CoarseMask(byte[] plane, int w, int h)
    {
        const int n = 24;
        var rows = new List<string>();
        double x0 = 1, y0 = 1, x1 = 0, y1 = 0;
        var any = false;
        for (var gy = 0; gy < n; gy++)
        {
            var sb = new StringBuilder();
            for (var gx = 0; gx < n; gx++)
            {
                long sum = 0;
                var px0 = gx * w / n;
                var px1 = Math.Max(px0 + 1, (gx + 1) * w / n);
                var py0 = gy * h / n;
                var py1 = Math.Max(py0 + 1, (gy + 1) * h / n);
                var count = 0;
                for (var y = py0; y < py1; y += 2)
                {
                    for (var x = px0; x < px1; x += 2)
                    {
                        sum += plane[(y * w) + x];
                        count++;
                    }
                }

                var level = count == 0 ? 0 : (int)Math.Round(sum / (double)count / 255.0 * 9);
                sb.Append((char)('0' + Math.Clamp(level, 0, 9)));
                if (level >= 5)
                {
                    any = true;
                    x0 = Math.Min(x0, gx / (double)n);
                    x1 = Math.Max(x1, (gx + 1) / (double)n);
                    y0 = Math.Min(y0, gy / (double)n);
                    y1 = Math.Max(y1, (gy + 1) / (double)n);
                }
            }

            rows.Add(sb.ToString());
        }

        return (rows, any ? new NRect(x0, y0, x1 - x0, y1 - y0) : null);
    }
}
