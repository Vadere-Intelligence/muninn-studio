using Muninn.Core.Localization;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Colorize;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record AutoLookParams(string Source);

public sealed record AutoLookAllParams(Project Project, List<string>? ClipIds = null);

/// <param name="ClipIds">The photos to even out (null: every photo of the film).</param>
/// <param name="Mode"><c>group</c> (all towards their average, the default for a selection) or <c>neighbours</c> (each towards the shots around it, the default for the whole film).</param>
public sealed record MatchLookParams(Project Project, List<string>? ClipIds = null, string? Mode = null, double Strength = 1);

public sealed record ImportLutParams(string Path);

public sealed record FacesParams(string Source);

/// <param name="Mode">"faces", "old" (see <see cref="RestorePolicy"/>) or "off" (only the colour, when <paramref name="Colorize"/> is set).</param>
/// <param name="Colorize">Add the colourising step after the restoration, as the export does.</param>
public sealed record RestorePreviewParams(string Source, string Mode = "faces", double Amount = 1, bool Colorize = false, double ColorizeAmount = ColorizePolicy.DefaultAmount);

public sealed record ColorInfoParams(string Source);

/// <summary>Methods of the "Aspecto" feature: one-click auto enhance, .cube import and the list of photos that are too small for the frame.</summary>
public sealed partial class AppMethods
{
    private void RegisterLooks(RpcDispatcher rpc)
    {
        rpc.Register("look.auto", AutoLook);
        rpc.Register("look.autoAll", AutoLookAll);
        rpc.Register("look.match", MatchLooks);
        rpc.Register("look.importLut", ImportLut);
        rpc.Register("look.upscaleInfo", UpscaleInfo);
        rpc.Register("look.faces", Faces);
        rpc.Register("look.restoreInfo", RestoreInfo);
        rpc.Register("look.restorePreview", RestorePreview);
        rpc.Register("look.colorInfo", ColorInfo);
    }

    private static readonly ConcurrentDictionary<string, object> ColorCache = new();

    /// <summary>
    /// Whether a photo is black and white or toned (sepia...): <c>kind</c> is <c>color</c>, <c>gray</c> or <c>tinted</c> and <c>suggest</c> is true for the last two,
    /// which is when the inspector offers "Colorear". Cached per file version.
    /// </summary>
    private Task<object?> ColorInfo(RpcContext ctx)
    {
        var p = ctx.Get<ColorInfoParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        var key = FileKey(p.Source);
        if (!ColorCache.TryGetValue(key, out var cached))
        {
            var analysis = ColorDetector.Analyze(ImageLoader.Load(p.Source, 320));
            cached = new
            {
                kind = analysis.Kind.ToString().ToLowerInvariant(),
                suggest = analysis.Suggest,
                meanChroma = Math.Round(analysis.MeanChroma, 2),
            };
            ColorCache[key] = cached;
        }

        var painter = PhotoColorizers.Default;
        return Task.FromResult<object?>(new { available = painter?.Available ?? false, info = cached });
    }

    private static readonly ConcurrentDictionary<string, object> FaceCache = new();

    private static FaceRestorer Restorer()
    {
        return PhotoRestorers.Default as FaceRestorer ?? throw RpcException.Say(-32000, "server.looks.restoreUnavailable");
    }

    private static string FileKey(string path)
    {
        var info = new FileInfo(path);
        return $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
    }

    /// <summary>
    /// Faces of a photo and its eyes: <c>eyes</c> lists every eye (centre and spot radius, <c>red</c> when the pupil looks red) in the upright picture,
    /// <c>spots</c> only the red ones (what "Quitar ojos rojos" applies).
    /// </summary>
    private Task<object?> Faces(RpcContext ctx)
    {
        var p = ctx.Get<FacesParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        var key = FileKey(p.Source);
        if (FaceCache.TryGetValue(key, out var cached))
        {
            return Task.FromResult<object?>(cached);
        }

        var restorer = PhotoRestorers.Default as FaceRestorer;
        if (restorer is null || !restorer.Available)
        {
            return Task.FromResult<object?>(new { available = false, faces = 0, eyes = Array.Empty<object>(), spots = Array.Empty<object>() });
        }

        var image = ImageLoader.Load(p.Source, 2048);
        var faces = restorer.DetectFaces(image);
        var eyes = RedEyeDetector.Analyze(image, faces);
        var reply = new
        {
            available = true,
            faces = faces.Count,
            eyes = eyes.Select(e => new { x = e.X, y = e.Y, r = e.R, red = e.Red }).ToList(),
            spots = eyes.Where(e => e.Red).Select(e => new { x = e.X, y = e.Y, r = e.R }).ToList(),
        };
        FaceCache[key] = reply;
        return Task.FromResult<object?>(reply);
    }

    private Task<object?> RestoreInfo(RpcContext ctx)
    {
        var restorer = PhotoRestorers.Default as FaceRestorer;
        return Task.FromResult<object?>(new { faces = restorer?.Available ?? false, upscale = new RealEsrganUpscaler().Available, colorize = PhotoColorizers.Default?.Available ?? false });
    }

    /// <summary>
    /// A before / after pair for the inspector: the restoration of one photo as the export would do it (cleaning for "old", AI enlargement of small photos,
    /// faces) followed by the colourising when asked, written as JPEGs in the cache. Cached by file, mode, amounts and colour settings.
    /// </summary>
    private async Task<object?> RestorePreview(RpcContext ctx)
    {
        var p = ctx.Get<RestorePreviewParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        var mode = p.Mode switch
        {
            RestorePolicy.Old => RestorePolicy.Old,
            "off" => "off",
            _ => RestorePolicy.Faces,
        };
        var amount = Math.Round(Math.Clamp(p.Amount, 0, 1) * 20) / 20;
        var colorAmount = Math.Round(Math.Clamp(p.ColorizeAmount, 0, 1) * 20) / 20;
        var restoring = mode != "off";
        var painter = PhotoColorizers.Default;
        if (restoring && !Restorer().Available)
        {
            throw RpcException.Say(-32000, "server.looks.faceModelMissing");
        }

        if (p.Colorize && painter is not { Available: true })
        {
            throw RpcException.Say(-32000, "server.looks.colourModelMissing");
        }

        if (!restoring && !p.Colorize)
        {
            throw RpcException.Say(-32602, "server.looks.nothingToPreview");
        }

        var dir = Path.Combine(_cacheDir, "restore-preview");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{FileKey(p.Source)}|{mode}|{amount}|{(p.Colorize ? colorAmount : -1)}|rp2"))).ToLowerInvariant()[..20];
        var before = Path.Combine(dir, key + ".before.jpg");
        var after = Path.Combine(dir, key + ".after.jpg");
        var meta = Path.Combine(dir, key + ".faces");
        if (File.Exists(before) && File.Exists(after) && File.Exists(meta))
        {
            return new { before, after, faces = int.Parse(File.ReadAllText(meta), System.Globalization.CultureInfo.InvariantCulture), seconds = 0.0 };
        }

        var watch = Stopwatch.StartNew();
        var asset = await PhotoNormalizer.NormalizeAsync(p.Source, 3840, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var original = await PhotoNormalizer.NormalizeAsync(p.Source, 1600, _cacheDir, ctx.Cancellation, jpeg: true).ConfigureAwait(false);
        WriteCacheFile(before, partial => File.Copy(original.Path, partial, overwrite: true));
        var faces = 0;
        if (restoring)
        {
            var restorer = Restorer();
            if (mode == RestorePolicy.Old)
            {
                asset = await restorer.CleanAsync(asset, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
            }

            // A small photo is enlarged for the preview too (the export does the same when the frame needs it), so the faces are restored at a useful size.
            var enhancer = PhotoEnhancers.Default;
            var longSide = Math.Max(asset.Width, asset.Height);
            if (enhancer is { Available: true } && longSide < 1600)
            {
                asset = await enhancer.UpscaleAsync(asset, 2048, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
            }

            // Count the faces on the picture the model actually sees (after cleaning and enlarging): a small, degraded scan only shows its faces then.
            faces = restorer.DetectFaces(ImageLoader.Load(asset.Path, 2048)).Count;
            asset = await restorer.RestoreFacesAsync(asset, amount, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        }

        if (p.Colorize)
        {
            asset = await painter!.ColorizeAsync(asset, colorAmount, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        }

        var result = ImageLoader.Load(asset.Path, 2400);
        WriteCacheFile(after, partial => FaceRestorer.SaveJpeg(result, partial, 92));
        WriteCacheFile(meta, partial => File.WriteAllText(partial, faces.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return new { before, after, faces, seconds = Math.Round(watch.Elapsed.TotalSeconds, 1) };
    }

    private static Look SuggestFor(string source)
    {
        if (!File.Exists(source))
        {
            throw MissingFileError(source);
        }

        var image = ImageLoader.Load(source, 320);
        return AutoEnhance.Suggest(image.Data, image.Width, image.Height);
    }

    private Task<object?> AutoLook(RpcContext ctx)
    {
        var p = ctx.Get<AutoLookParams>();
        return Task.FromResult<object?>(new { look = SuggestFor(p.Source) });
    }

    /// <summary>
    /// Looks at each photo once, a few at a time, and tells the client how many are done (a film of hundreds takes a while): the answer by file.
    /// The first photo that fails ends it with its own error.
    /// </summary>
    private static ConcurrentDictionary<string, T> LookAtPhotos<T>(RpcContext ctx, IEnumerable<string> sources, Func<string, T> look)
    {
        var files = sources.Distinct(StringComparer.Ordinal).ToList();
        var seen = new ConcurrentDictionary<string, T>(StringComparer.Ordinal);
        var done = 0;
        try
        {
            Parallel.ForEach(files, new ParallelOptions { CancellationToken = ctx.Cancellation, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, file =>
            {
                seen[file] = look(file);
                ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage = "photos", done = Interlocked.Increment(ref done), total = files.Count });
            });
        }
        catch (AggregateException ex)
        {
            ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
        }

        return seen;
    }

    /// <summary>Auto for every photo (or the listed clips): fills in the adjustments Auto owns and keeps the rest of each look.</summary>
    private Task<object?> AutoLookAll(RpcContext ctx)
    {
        var p = ctx.Get<AutoLookAllParams>();
        var film = FirstFilm(p.Project);
        var wanted = p.ClipIds is null ? null : new HashSet<string>(p.ClipIds, StringComparer.Ordinal);
        bool Own(Clip c) => c.Kind == ClipKind.Photo && (wanted is null || wanted.Contains(c.Id)) && File.Exists(c.Source);
        // the right photo of a diptych is a photo of its own (its id is the scene's plus «#pair»)
        bool Right(Clip c) => c.Kind == ClipKind.Photo && c.Pair is { } pair && (wanted is null || wanted.Contains(PairLayout.CompanionAsClip(c).Id)) && File.Exists(pair.Source);
        var suggested = LookAtPhotos(ctx, film.Tracks.Visual.SelectMany(c => new[] { Own(c) ? c.Source : null, Right(c) ? c.Pair!.Source : null }).OfType<string>(), SuggestFor);
        var clips = film.Tracks.Visual.Select(c =>
        {
            var result = Own(c) && suggested.TryGetValue(c.Source, out var own) ? c with { Look = AutoEnhance.Apply(c.Look, own) } : c;
            return Right(c) && suggested.TryGetValue(c.Pair!.Source, out var right) ? result with { Pair = c.Pair with { Look = AutoEnhance.Apply(c.Pair.Look, right) } } : result;
        }).ToList();
        var project = p.Project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = clips } } }.Concat(p.Project.Films.Skip(1)).ToList() };
        return Task.FromResult<object?>(Reply(project));
    }

    /// <summary>"Igualar tonos": Lab mean / spread transfer between neighbouring photos, written as look adjustments (see <see cref="ShotMatch"/>).</summary>
    private Task<object?> MatchLooks(RpcContext ctx)
    {
        var p = ctx.Get<MatchLookParams>();
        var film = FirstFilm(p.Project);
        var wanted = p.ClipIds is null ? null : new HashSet<string>(p.ClipIds, StringComparer.Ordinal);
        var photos = film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo && (wanted is null || wanted.Contains(c.Id)) && File.Exists(c.Source)).ToList();
        if (photos.Count < 2)
        {
            throw RpcException.Say(-32602, "server.looks.matchTwo");
        }

        var mode = p.Mode ?? (wanted is null ? ShotMatch.Neighbours : ShotMatch.Group);
        if (mode is not (ShotMatch.Group or ShotMatch.Neighbours))
        {
            throw new RpcException(-32602, $"Unknown mode '{mode}': use group or neighbours.");
        }

        var measured = LookAtPhotos(ctx, photos.Select(c => c.Source), source =>
        {
            var image = ImageLoader.Load(source, 256);
            return ShotMatch.Measure(image.Data, image.Width, image.Height);
        });
        var stats = photos.Select(c => measured[c.Source]).ToList();

        var targets = ShotMatch.Targets(stats, mode);
        var looks = photos.Select((c, i) => (c.Id, Look: ShotMatch.Apply(c.Look, ShotMatch.Adjustment(stats[i], targets[i], Math.Clamp(p.Strength, 0, 1))))).ToDictionary(x => x.Id, x => x.Look, StringComparer.Ordinal);
        var clips = film.Tracks.Visual.Select(c => looks.TryGetValue(c.Id, out var look) ? c with { Look = TidyLook(look) } : c).ToList();
        var project = p.Project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = clips } } }.Concat(p.Project.Films.Skip(1)).ToList() };
        return Task.FromResult<object?>(Reply(project, includePlan: false));
    }

    /// <summary>A look without a single field set is no look.</summary>
    private static Look? TidyLook(Look look)
    {
        return look == new Look() ? null : look;
    }

    private Task<object?> ImportLut(RpcContext ctx)
    {
        var p = ctx.Get<ImportLutParams>();
        if (!File.Exists(p.Path))
        {
            throw MissingFileError(p.Path);
        }

        try
        {
            var lut = CubeLut.Parse(File.ReadAllText(p.Path));
            var name = string.IsNullOrWhiteSpace(lut.Title) ? Path.GetFileNameWithoutExtension(p.Path) : lut.Title;
            return Task.FromResult<object?>(new { path = Path.GetFullPath(p.Path), name, size = lut.Size });
        }
        catch (FormatException ex)
        {
            throw RpcException.Say(-32602, "server.looks.badLut", ("detail", ex.Message));
        }
    }

    /// <summary>Photos whose pixels are fewer than the output frame needs (candidates for "Ampliar con IA").</summary>
    private Task<object?> UpscaleInfo(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        var film = FirstFilm(p.Project);
        var items = film.Tracks.Visual
            .Where(c => c.Kind == ClipKind.Photo && c.SourceWidth > 0)
            .Select(c => new { clipId = c.Id, width = c.SourceWidth, height = c.SourceHeight, scale = Math.Round(UpscalePolicy.NeededScale(c, p.Project.Output, c.SourceWidth, c.SourceHeight), 2) })
            .Where(i => i.scale >= 1.2)
            .ToList();
        return Task.FromResult<object?>(new { available = new RealEsrganUpscaler().Available, items });
    }
}
