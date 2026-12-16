using System.Globalization;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Media.Full;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

/// <summary>What a scene shows of its photo: how many of the photo's pixels its frames can hold, and which part of the photo they show.</summary>
/// <param name="Scale">Output pixels for each pixel of the photo at the tightest moment: under 1 the photo has more than the frame can show, over 1 it is enlarged.</param>
/// <param name="Region">The part of the whole upright photo that is seen at any moment, 0..1.</param>
public sealed record PhotoFraming(double Scale, Rect Region)
{
    private const int EdgeSamples = 12;
    private const int Moments = 48;

    /// <summary>Same maths as the renderer (cover or contain, camera window, crop, turn, straighten, perspective), for a photo of <paramref name="width"/> x <paramref name="height"/>; between two frames of the scene (both included), or all of it.</summary>
    public static PhotoFraming Of(Clip clip, OutputSettings output, int width, int height, int frames, double fps, int from = 0, int? to = null)
    {
        if (clip.Pair is not null || clip.Id.EndsWith("#pair", StringComparison.Ordinal))
        {
            output = PairLayout.HalfOutput(output);
        }

        // the still that follows the clip of a motion photo always moves a little (TimelineResolver)
        var camera = clip.KenBurns ?? (clip.Motion is null ? null : MotionScenes.GentleKenBurns);
        var look = clip.Look;
        var turns = (((look?.Rotate ?? 0) / 90 % 4) + 4) % 4;
        double w = turns % 2 == 1 ? height : width;
        double h = turns % 2 == 1 ? width : height;
        var crop = look?.Crop is { } c ? new Rect(Math.Clamp(c.X, 0, 1), Math.Clamp(c.Y, 0, 1), Math.Clamp(c.W, 0.02, 1), Math.Clamp(c.H, 0.02, 1)) : new Rect(0, 0, 1, 1);
        var angle = look?.Straighten ?? 0;
        var geometry = PerspectiveMath.Resolve(look?.Perspective);
        var fit = PerspectiveMath.Fit(angle, geometry, w, h);
        var (cos, sin) = (Math.Cos(angle * Math.PI / 180), Math.Sin(angle * Math.PI / 180));

        double x0 = 1, y0 = 1, x1 = 0, y1 = 0;
        void See(double ex, double ey)
        {
            ex = Math.Clamp(ex, 0, 1);
            ey = Math.Clamp(ey, 0, 1);
            var px = (crop.X + (ex * crop.W) - 0.5) * w;
            var py = (crop.Y + (ey * crop.H) - 0.5) * h;
            var rx = ((cos * px) + (sin * py)) / fit.Zoom / w;
            var ry = ((-sin * px) + (cos * py)) / fit.Zoom / h;
            (double X, double Y) s = geometry.IsNeutral ? (rx, ry) : PerspectiveMath.ToSource(rx + fit.Tx, ry + fit.Ty, geometry, w / h) ?? (rx, ry);
            var (u, v) = (s.X + 0.5, s.Y + 0.5);
            (u, v) = turns switch { 1 => (v, 1 - u), 2 => (1 - u, 1 - v), 3 => (1 - v, u), _ => (u, v) };
            (x0, y0, x1, y1) = (Math.Min(x0, u), Math.Min(y0, v), Math.Max(x1, u), Math.Max(y1, v));
        }

        var source = crop.W * w / (crop.H * h);
        var frame = (double)output.Width / output.Height;
        // a subject that is followed moves the crop along the side that does not fit: all of it can be seen
        var loose = clip.Reframe is { Keys.Count: > 0 };
        var tightest = 1.0;
        for (var m = 0; m <= Moments; m++)
        {
            var last = Math.Min(to ?? int.MaxValue, Math.Max(0, frames - 1));
            var at = from + (int)Math.Round((double)m / Moments * Math.Max(0, last - from));
            var q = camera is { } kb ? TimelineResolver.KenBurnsAt(kb, at, frames, fps) : new Rect(0, 0, 1, 1);
            tightest = Math.Min(tightest, Math.Min(q.W, q.H));
            for (var i = 0; i <= EdgeSamples; i++)
            {
                var t = (double)i / EdgeSamples;
                foreach (var (px, py) in new[] { (t, 0.0), (t, 1.0), (0.0, t), (1.0, t) })
                {
                    var (qx, qy) = (q.X + (px * q.W), q.Y + (py * q.H));
                    if (clip.Fit == FitMode.Cover)
                    {
                        var (kx, ky) = source > frame ? (frame / source, 1.0) : (1.0, source / frame);
                        See(loose && kx < 1 ? px : 0.5 + ((qx - 0.5) * kx), loose && ky < 1 ? py : 0.5 + ((qy - 0.5) * ky));
                    }
                    else
                    {
                        var (kx, ky) = source > frame ? (1.0, frame / source) : (source / frame, 1.0);
                        See((qx - ((1 - kx) / 2)) / kx, (qy - ((1 - ky) / 2)) / ky);
                    }
                }
            }

            if (camera is null)
            {
                break;
            }
        }

        var across = output.Width / (crop.W * w);
        var down = output.Height / (crop.H * h);
        var covered = clip.Fit == FitMode.Cover ? Math.Max(across, down) : Math.Min(across, down);
        // the corrected picture is enlarged to fill the frame; a perspective also stretches one of its sides
        var stretch = fit.Zoom * (1 + Math.Max(Math.Abs(geometry.Kv), Math.Abs(geometry.Kh)));
        x0 = Math.Clamp(x0, 0, 1);
        y0 = Math.Clamp(y0, 0, 1);
        return new PhotoFraming(covered * stretch / Math.Max(0.02, tightest), new Rect(x0, y0, Math.Max(0, Math.Min(1, x1) - x0), Math.Max(0, Math.Min(1, y1) - y0)));
    }
}

/// <summary>
/// The pictures the export draws a photo scene from. They come from the original, finished (removals, spots, colour...), reduced once with a good filter to the pixels the frames can
/// show and not more. A scene that enlarges a part beyond what the whole photo at the usual size holds gets that part apart, sharper (<see cref="PhotoDetail"/>).
/// </summary>
public static class PhotoScenes
{
    private const string Version = "ph1";

    /// <summary>Photo pixels for each output pixel at the tightest moment.</summary>
    internal static double Density { get; set; } = 1;

    /// <summary>Largest side of a sharp part: every graphics card takes it.</summary>
    internal const int MaxPartSide = 8192;

    /// <summary>Most pixels of a sharp part: about 260 MB on the graphics card.</summary>
    internal const long MaxPartPixels = 48_000_000;

    /// <summary>Most pixels of parts in memory while they are made.</summary>
    private const long PartsAtOnce = 60_000_000;

    /// <summary>A stretch of the scene whose part would have more than this many times the pixels of a frame is cut in two, each with a part of its own.</summary>
    private const double MaxFrames = 2.5;

    private const int ShortestStretch = 10;

    /// <summary>The parts of one photo at a time, however many scenes are being prepared: two very big photos do not add up in memory.</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public sealed record Pictures(NormalizedAsset Asset, PhotoDetail? Detail);

    /// <summary>Scenes that bend or repeat the photo in ways the framing cannot tell keep the whole of it at the usual size.</summary>
    private static bool Plain(Clip clip) => clip.Panorama is not ("planet" or "unfold") && clip.Depth3d is null && string.IsNullOrEmpty(clip.Look?.Fx);

    public static async Task<Pictures> PrepareAsync(Clip clip, OutputSettings output, int frames, double fps, RenderOptions options, string filmId, string cacheDir, Action<string> log, CancellationToken ct)
    {
        var most = RenderPipeline.ExportPhotoSide(output, clip.Source);
        var largest = Math.Max(output.Width, output.Height) > 4096 ? 7680 : PhotoPipeline.WorkSide;
        var path = await PhotoStream.ReadableAsync(clip.Source, cacheDir, ct).ConfigureAwait(false);
        var (w, h) = PhotoStream.UprightSize(path);
        var framing = PhotoFraming.Of(clip, output, w, h, frames, fps);
        var full = Math.Max(w, h);
        // in pixels of the photo, so it can be more than it has: an enlarged small photo is then kept at the size it was brought to
        var wanted = (int)Math.Ceiling(Math.Min(full * framing.Scale * Density, 1 << 20));
        var side = Plain(clip) ? Math.Min(largest, Math.Max(640, (wanted + 63) / 64 * 64)) : most;

        NormalizedAsset asset;
        if (PhotoPipeline.Changes(clip) || UpscalePolicy.ShouldUpscale(clip, output, w, h))
        {
            var work = await PhotoPipeline.WorkPhotoAsync(clip.Source, cacheDir, ct).ConfigureAwait(false);
            asset = await PhotoPipeline.EnhanceAsync(clip, work, output, options.PhotoEnhancer, options.PhotoRestorer, options.PhotoColorizer, filmId, cacheDir, log, ct).ConfigureAwait(false);
            if (asset == work)
            {
                asset = await PhotoNormalizer.NormalizeAsync(clip.Source, side, cacheDir, ct).ConfigureAwait(false);
            }
            else if (Math.Max(asset.Width, asset.Height) > side)
            {
                asset = await PhotoNormalizer.NormalizeAsync(asset.Path, side, cacheDir, ct).ConfigureAwait(false);
            }
        }
        else
        {
            asset = await PhotoNormalizer.NormalizeAsync(clip.Source, side, cacheDir, ct).ConfigureAwait(false);
        }

        var have = Math.Max(asset.Width, asset.Height);
        if (!Plain(clip) || full <= have || wanted <= have * 1.05)
        {
            return new Pictures(asset, null);
        }

        return new Pictures(asset, await PartsAsync(clip, output, w, h, have, frames, fps, filmId, cacheDir, log, ct).ConfigureAwait(false));
    }

    /// <summary>A stretch of the scene and the part of the photo it is drawn from; no part when the whole photo is enough.</summary>
    internal sealed record Stretch(int From, PixelRect Area, int Width, int Height, double Lost)
    {
        public bool Enough => Width == 0;
    }

    /// <summary>
    /// Cuts the scene where the camera has moved so much that one picture cannot be both sharp enough for the closest moment and small: a camera that goes from the whole
    /// photo to a corner gets a few parts, each with the pixels its own stretch shows.
    /// </summary>
    internal static List<Stretch> Stretches(Clip clip, OutputSettings output, int w, int h, int have, int frames, double fps)
    {
        var result = new List<Stretch>();
        Cut(0, Math.Max(0, frames - 1));
        // neighbours that need nothing are one
        return result.Where((s, i) => i == 0 || !(s.Enough && result[i - 1].Enough)).ToList();

        void Cut(int from, int to)
        {
            var framing = PhotoFraming.Of(clip, output, w, h, frames, fps, from, to);
            var wanted = Math.Min(1, framing.Scale * Density);
            if (wanted * Math.Max(w, h) <= have * 1.05)
            {
                result.Add(new Stretch(from, default, 0, 0, 1));
                return;
            }

            // a little more than what is seen: the filters of the shader look around each pixel
            var area = FullPhoto.AreaOf(framing.Region, w, h).Grow((int)Math.Ceiling(24 / wanted), w, h);
            var pixels = area.W * wanted * area.H * wanted;
            // the still of a motion photo counts its frames from where its clip ends: it keeps one part
            if (pixels > MaxFrames * output.Width * output.Height && to - from >= 2 * ShortestStretch && clip.KenBurns is not null && clip.Motion is null)
            {
                var middle = (from + to) / 2;
                Cut(from, middle);
                Cut(middle + 1, to);
                return;
            }

            var scale = Math.Min(wanted, Math.Min((double)MaxPartSide / Math.Max(area.W, area.H), Math.Sqrt((double)MaxPartPixels / ((long)area.W * area.H))));
            result.Add(scale * Math.Max(w, h) <= have * 1.05
                ? new Stretch(from, default, 0, 0, have / (wanted * Math.Max(w, h)))
                : new Stretch(from, area, Math.Max(1, (int)Math.Round(area.W * scale)), Math.Max(1, (int)Math.Round(area.H * scale)), scale / wanted));
        }
    }

    private static async Task<PhotoDetail?> PartsAsync(Clip clip, OutputSettings output, int w, int h, int have, int frames, double fps, string filmId, string cacheDir, Action<string> log, CancellationToken ct)
    {
        var stretches = Stretches(clip, output, w, h, have, frames, fps);
        if (stretches.All(s => s.Enough))
        {
            return null;
        }

        var look = PhotoPipeline.Changes(clip) ? Path.GetFileName(PhotoPipeline.PreviewMarkerPath(clip, output, cacheDir)) : "plain";
        var files = stretches.Select(s => s.Enough ? "" : Path.Combine(cacheDir, "photos-detail", PhotoNormalizer.CacheKey(clip.Source, string.Create(CultureInfo.InvariantCulture, $"{Version}|{s.Area.X},{s.Area.Y},{s.Area.W},{s.Area.H}|{s.Width}x{s.Height}|{look}")) + ".png")).ToList();
        foreach (var file in files.Where(File.Exists))
        {
            Processing.CacheFile.Touch(file);
        }

        var missing = Enumerable.Range(0, files.Count).Where(i => files[i].Length > 0 && !File.Exists(files[i])).ToList();
        if (missing.Count > 0)
        {
            log($"[{filmId}] {Path.GetFileName(clip.Source)} ({w}x{h}): {missing.Count} part(s) at up to its own size, for what the camera enlarges");
            await OneAtATime.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await FullPhoto.RegionsAsync(
                    clip,
                    output,
                    missing.Select(i => (stretches[i].Area, stretches[i].Width, stretches[i].Height)).ToList(),
                    PartsAtOnce,
                    cacheDir,
                    log,
                    (i, pixels) => PhotoStream.SavePng(pixels, files[missing[i]], packed: false),
                    ct).ConfigureAwait(false);
            }
            finally
            {
                OneAtATime.Release();
            }
        }

        PhotoDetail? next = null;
        for (var i = stretches.Count - 1; i >= 0; i--)
        {
            var s = stretches[i];
            next = new PhotoDetail
            {
                Asset = files[i],
                Width = s.Width,
                Height = s.Height,
                Region = s.Enough ? new Rect(0, 0, 1, 1) : new Rect((double)s.Area.X / w, (double)s.Area.Y / h, (double)s.Area.W / w, (double)s.Area.H / h),
                PhotoWidth = w,
                PhotoHeight = h,
                FromFrame = s.From,
                Next = next,
            };
        }

        return next;
    }
}
