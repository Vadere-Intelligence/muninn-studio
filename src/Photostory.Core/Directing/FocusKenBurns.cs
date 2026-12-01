using Photostory.Core.Model;

namespace Photostory.Core.Directing;

/// <summary>
/// Ken Burns moves aimed at a focus region (faces or the salient subject).
/// All maths happen in layout space, the same space the renderer uses for <see cref="KenBurns"/> windows:
/// the output frame normalised to 0..1. The invariant: both end windows contain the whole focus region,
/// so every interpolated window contains it too and the faces never leave the frame during the move.
/// </summary>
public static class FocusKenBurns
{
    /// <summary>How much more than the style's normal zoom range a move toward faces may use (zooming to a face is the point).</summary>
    public const double FaceZoomFactor = 2.5;

    /// <summary>Margin around the focus region the window keeps (fraction of the focus size).</summary>
    public const double Margin = 0.12;

    /// <summary>Where the picture sits in layout space for a fit mode. Can exceed [0,1] for <see cref="FitMode.Cover"/> (the overflow is cropped).</summary>
    public static Rect ImageRect(FitMode fit, int imageWidth, int imageHeight, int outputWidth, int outputHeight)
    {
        var image = (double)imageWidth / Math.Max(1, imageHeight);
        var output = (double)outputWidth / Math.Max(1, outputHeight);
        var wide = image > output;
        double w;
        double h;
        if (fit == FitMode.Cover)
        {
            w = wide ? image / output : 1.0;
            h = wide ? 1.0 : output / image;
        }
        else
        {
            w = wide ? 1.0 : image / output;
            h = wide ? output / image : 1.0;
        }

        return new Rect((1 - w) / 2, (1 - h) / 2, w, h);
    }

    /// <summary>The focus box of an image mapped to layout space and clipped to the visible frame. Null when it falls outside the frame.</summary>
    public static Rect? FocusInLayout(FocusBox focus, Rect imageRect)
    {
        var x0 = Math.Max(0, imageRect.X + (focus.X * imageRect.W));
        var y0 = Math.Max(0, imageRect.Y + (focus.Y * imageRect.H));
        var x1 = Math.Min(1, imageRect.X + ((focus.X + focus.W) * imageRect.W));
        var y1 = Math.Min(1, imageRect.Y + ((focus.Y + focus.H) * imageRect.H));
        if (x1 - x0 < 0.005 || y1 - y0 < 0.005)
        {
            return null;
        }

        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    public static bool Contains(Rect window, Rect inner, double tolerance = 0.0005)
    {
        return window.X <= inner.X + tolerance
            && window.Y <= inner.Y + tolerance
            && window.X + window.W >= inner.X + inner.W - tolerance
            && window.Y + window.H >= inner.Y + inner.H - tolerance;
    }

    /// <summary>Window of size <paramref name="size"/> centred as near as possible on (cx, cy), inside the frame and containing <paramref name="focus"/>.</summary>
    public static Rect Place(double size, double cx, double cy, Rect focus)
    {
        double Axis(double centre, double focusStart, double focusLength)
        {
            var lo = Math.Max(0, focusStart + focusLength - size);
            var hi = Math.Min(1 - size, focusStart);
            var start = centre - (size / 2);
            return Math.Round(Math.Clamp(start, lo, Math.Max(lo, hi)), 4);
        }

        return new Rect(Axis(cx, focus.X, focus.W), Axis(cy, focus.Y, focus.H), Math.Round(size, 4), Math.Round(size, 4));
    }

    /// <summary>
    /// A move aimed at (<paramref name="aimX"/>, <paramref name="aimY"/>) that never lets <paramref name="mustKeep"/> (layout space) leave the frame,
    /// or null when that region fills nearly the whole frame (nothing to zoom into).
    /// </summary>
    public static KenBurns? Make(Prng rng, StyleProfile style, Rect mustKeep, double aimX, double aimY)
    {
        var needed = Math.Max(mustKeep.W, mustKeep.H) * (1 + Margin);
        var tightest = Math.Max(needed, 1.0 / (1.0 + (style.ZoomMax * FaceZoomFactor)));
        if (tightest > 0.97)
        {
            return null;
        }

        var end = tightest + (rng.NextDouble() * 0.35 * (1 - tightest));
        var roll = rng.NextDouble();
        var full = new Rect(0, 0, 1, 1);

        if (roll < 0.5)
        {
            return new KenBurns { From = full, To = Place(end, aimX, aimY, mustKeep), Easing = Easing.EaseInOut };
        }

        if (roll < 0.8)
        {
            return new KenBurns { From = Place(end, aimX, aimY, mustKeep), To = full, Easing = Easing.EaseInOut };
        }

        // Slow pan at constant zoom: starts away from the aim point and glides onto it.
        var size = Math.Max(tightest, 1.0 / (1.0 + (style.ZoomMax * 1.2)));
        var dx = (rng.NextDouble() < 0.5 ? -1.0 : 1.0) * size * 0.35;
        var dy = rng.NextDouble(-0.1, 0.1) * size;
        return new KenBurns { From = Place(size, aimX + dx, aimY + dy, mustKeep), To = Place(size, aimX, aimY, mustKeep), Easing = Easing.EaseInOut };
    }

    /// <summary>Convenience: aim at the centre of the region that must stay in frame.</summary>
    public static KenBurns? Make(Prng rng, StyleProfile style, Rect focus)
    {
        return Make(rng, style, focus, focus.X + (focus.W / 2), focus.Y + (focus.H / 2));
    }

    /// <summary>
    /// The region of a photo that must stay in frame during the move, in layout space: the union of the main faces
    /// (area at least a third of the biggest face) with room for hair and chin; for a salient subject (no faces) 60 % of the region around its centre.
    /// Also returns the aim point (centre of the analysis focus region, which includes hair and shoulders).
    /// </summary>
    public static (Rect MustKeep, double AimX, double AimY)? Target(PhotoInsight insight, Rect imageRect)
    {
        if (insight.Focus is not { } focus || focus.Source == FocusBox.SourceCenter)
        {
            return null;
        }

        var focusLayout = FocusInLayout(focus, imageRect);
        if (focusLayout is null)
        {
            return null;
        }

        var aimX = focusLayout.X + (focusLayout.W / 2);
        var aimY = focusLayout.Y + (focusLayout.H / 2);
        if (focus.Source == FocusBox.SourceFaces && insight.FaceBoxes is { Count: > 0 } faces)
        {
            var biggest = faces.Max(f => f.W * f.H);
            var main = faces.Where(f => f.W * f.H >= biggest / 3).Select(f => new FocusBox(
                f.X - (0.3 * f.W), f.Y - (0.45 * f.H), 1.6 * f.W, 1.75 * f.H, FocusBox.SourceFaces)).ToList();
            var x0 = main.Min(f => f.X);
            var y0 = main.Min(f => f.Y);
            var x1 = main.Max(f => f.X + f.W);
            var y1 = main.Max(f => f.Y + f.H);
            var union = FocusInLayout(new FocusBox(x0, y0, x1 - x0, y1 - y0, FocusBox.SourceFaces), imageRect);
            if (union is not null)
            {
                return (union, aimX, aimY);
            }
        }

        if (focus.Source == FocusBox.SourceFaces)
        {
            return (focusLayout, aimX, aimY);
        }

        var w = focusLayout.W * 0.6;
        var h = focusLayout.H * 0.6;
        return (new Rect(aimX - (w / 2), aimY - (h / 2), w, h), aimX, aimY);
    }
}
