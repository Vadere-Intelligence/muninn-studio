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

    /// <summary>Same maths as the renderer (cover or contain, camera window, crop, turn, straighten, perspective), for a photo of <paramref name="width"/> x <paramref name="height"/>.</summary>
    public static PhotoFraming Of(Clip clip, OutputSettings output, int width, int height, int frames, double fps)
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
            var at = (int)Math.Round((double)m / Moments * Math.Max(0, frames - 1));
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

        return new Pictures(asset, await PartAsync(clip, output, framing.Region, w, h, Math.Min(1, (double)wanted / full), have, filmId, cacheDir, log, ct).ConfigureAwait(false));
    }

    private static async Task<PhotoDetail?> PartAsync(Clip clip, OutputSettings output, Rect seen, int w, int h, double scale, int have, string filmId, string cacheDir, Action<string> log, CancellationToken ct)
    {
        // a little more than what is seen: the filters of the shader look around each pixel
        var margin = (int)Math.Ceiling(24 / scale);
        var area = FullPhoto.AreaOf(seen, w, h).Grow(margin, w, h);
        scale = Math.Min(scale, Math.Min((double)MaxPartSide / Math.Max(area.W, area.H), Math.Sqrt((double)MaxPartPixels / ((long)area.W * area.H))));
        if (scale * Math.Max(w, h) <= have * 1.05)
        {
            return null;
        }

        var (pw, ph) = (Math.Max(1, (int)Math.Round(area.W * scale)), Math.Max(1, (int)Math.Round(area.H * scale)));
        var region = new Rect((double)area.X / w, (double)area.Y / h, (double)area.W / w, (double)area.H / h);
        var key = PhotoNormalizer.CacheKey(clip.Source, string.Create(CultureInfo.InvariantCulture, $"{Version}|{area.X},{area.Y},{area.W},{area.H}|{pw}x{ph}|{(PhotoPipeline.Changes(clip) ? Path.GetFileName(PhotoPipeline.PreviewMarkerPath(clip, output, cacheDir)) : "plain")}"));
        var file = Path.Combine(cacheDir, "photos-detail", key + ".png");
        if (File.Exists(file))
        {
            Processing.CacheFile.Touch(file);
        }
        else
        {
            log($"[{filmId}] {Path.GetFileName(clip.Source)}: {area.W}x{area.H} of its {w}x{h} pixels, for the part the camera enlarges");
            var part = await FullPhoto.RegionAsync(clip, output, region, pw, ph, cacheDir, log, ct).ConfigureAwait(false);
            await Task.Run(() => PhotoStream.SavePng(part.Pixels, file), ct).ConfigureAwait(false);
        }

        return new PhotoDetail { Asset = file, Width = pw, Height = ph, Region = region, PhotoWidth = w, PhotoHeight = h };
    }
}
