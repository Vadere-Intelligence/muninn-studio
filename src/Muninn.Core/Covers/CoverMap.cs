using SkiaSharp;

namespace Muninn.Core.Covers;

/// <summary>A place name next to its dot: the box it takes (with a little air) and the dot it belongs to.</summary>
public sealed record MapLabel(string Text, SKRect Box, SKPoint Dot, bool Left);

/// <summary>Where the route of a trip goes on a panel: the projection, the dots and the names, laid out so that nothing collides or falls under a disc's hole.</summary>
public sealed record MapPlan(SKPoint Anchor, double Cx, double Cy, double K, float Scale, IReadOnlyList<SKPoint> Dots, IReadOnlyList<MapLabel> Labels, bool AllLabelsPlaced)
{
    public SKPoint Project(double lon, double lat) => new((float)(Anchor.X + ((lon - Cx) * K * Scale)), (float)(Anchor.Y - ((lat - Cy) * Scale)));
}

/// <summary>The map of the trip: frames the route's own box (not the whole coast), places the names without collisions and keeps clear of the hub.</summary>
public static class CoverMap
{
    /// <summary>The smallest stretch of land the map shows, in degrees (about 22 km): a trip inside one town still gets a readable map.</summary>
    public const double MinSpan = 0.2;

    public static MapPlan Plan(IReadOnlyList<CoverRoutePoint> pts, SKRect area, float fontSize, float dotRadius, Func<string, float> measure, SKPoint? keepCentre = null, float keepRadius = 0, float lineHalf = 0.4f, float discRadius = 0)
    {
        var minLon = pts.Min(p => p.Lon);
        var maxLon = pts.Max(p => p.Lon);
        var minLat = pts.Min(p => p.Lat);
        var maxLat = pts.Max(p => p.Lat);
        var k = Math.Max(0.2, Math.Cos((minLat + maxLat) / 2 * Math.PI / 180));
        var cx = (minLon + maxLon) / 2;
        var cy = (minLat + maxLat) / 2;
        var sx = Math.Max((maxLon - minLon) * k, MinSpan);
        var sy = Math.Max(maxLat - minLat, MinSpan);
        var inset = dotRadius + (0.6f * fontSize * 0.2f);
        var inner = new SKRect(area.Left + inset, area.Top + inset, area.Right - inset, area.Bottom - inset);
        var top = (float)Math.Min(inner.Width / sx, inner.Height / sy);
        var named = pts.Count(p => !string.IsNullOrWhiteSpace(p.Name));

        MapPlan? best = null;
        var bestPlaced = -1;
        var centre = new SKPoint(area.MidX, area.MidY);
        for (var scale = top; scale > top * 0.12f; scale *= 0.93f)
        {
            var w = (float)(sx * scale);
            var h = (float)(sy * scale);
            if (w > inner.Width + 0.01f || h > inner.Height + 0.01f)
            {
                continue;
            }

            // Where the middle of the route's box may go: anywhere that keeps the box inside the area, the nearest to the middle first.
            var minX = inner.Left + (w / 2);
            var maxX = inner.Right - (w / 2);
            var minY = inner.Top + (h / 2);
            var maxY = inner.Bottom - (h / 2);
            var anchors = new List<SKPoint>();
            const int steps = 9;
            for (var i = 0; i < steps; i++)
            {
                for (var j = 0; j < steps; j++)
                {
                    var ax = maxX <= minX ? (minX + maxX) / 2 : minX + ((maxX - minX) * i / (steps - 1));
                    var ay = maxY <= minY ? (minY + maxY) / 2 : minY + ((maxY - minY) * j / (steps - 1));
                    anchors.Add(new SKPoint(ax, ay));
                }
            }

            foreach (var anchor in anchors.OrderBy(a => ((a.X - centre.X) * (a.X - centre.X)) + ((a.Y - centre.Y) * (a.Y - centre.Y))))
            {
                var plan = Layout(pts, anchor, cx, cy, k, scale, area, fontSize, dotRadius, measure, keepCentre, keepRadius, lineHalf, discRadius);
                if (plan is null)
                {
                    continue;
                }

                var placed = plan.Labels.Count;
                if (placed >= named)
                {
                    return plan with { AllLabelsPlaced = true };
                }

                if (placed > bestPlaced)
                {
                    best = plan;
                    bestPlaced = placed;
                }
            }
        }

        if (best is not null)
        {
            return best;
        }

        // Nothing clears the hub at any size: the route is drawn as small as it goes, in the middle of the area, with no names.
        return new MapPlan(centre, cx, cy, k, (float)(Math.Min(inner.Width / sx, inner.Height / sy) * 0.3), Array.Empty<SKPoint>(), Array.Empty<MapLabel>(), false);
    }

    private static MapPlan? Layout(IReadOnlyList<CoverRoutePoint> pts, SKPoint anchor, double cx, double cy, double k, float scale, SKRect area, float fontSize, float dotRadius, Func<string, float> measure, SKPoint? keep, float keepRadius, float lineHalf, float discRadius)
    {
        var plan = new MapPlan(anchor, cx, cy, k, scale, Array.Empty<SKPoint>(), Array.Empty<MapLabel>(), false);
        var dots = pts.Select(p => plan.Project(p.Lon, p.Lat)).ToList();
        if (keep is { } c)
        {
            var clear = keepRadius + dotRadius + lineHalf;
            foreach (var dot in dots)
            {
                if (Distance(dot, c) < clear)
                {
                    return null;
                }
            }

            for (var i = 1; i < dots.Count; i++)
            {
                if (SegmentDistance(c, dots[i - 1], dots[i]) < keepRadius + lineHalf)
                {
                    return null;
                }
            }
        }

        // On a disc the middle of the area is the middle of the disc, and nothing may run off its rim.
        var rim = keep ?? new SKPoint(area.MidX, area.MidY);
        if (discRadius > 0 && dots.Any(p => Distance(p, rim) > discRadius - dotRadius))
        {
            return null;
        }

        var labels = new List<MapLabel>();
        var h = fontSize * 1.2f;
        var pad = fontSize * 0.18f;
        var gap = dotRadius + (fontSize * 0.25f);
        var room = new SKRect(area.Left + 0.3f, area.Top + 0.3f, area.Right - 0.3f, area.Bottom - 0.3f);
        for (var i = 0; i < pts.Count; i++)
        {
            var name = pts[i].Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var tw = measure(name!) + (2 * pad);
            var dot = dots[i];
            var options = new (SKRect Box, bool Left)[]
            {
                (new SKRect(dot.X + gap, dot.Y - (h / 2), dot.X + gap + tw, dot.Y + (h / 2)), true),
                (new SKRect(dot.X - gap - tw, dot.Y - (h / 2), dot.X - gap, dot.Y + (h / 2)), false),
                (new SKRect(dot.X - (tw / 2), dot.Y - gap - h, dot.X + (tw / 2), dot.Y - gap), true),
                (new SKRect(dot.X - (tw / 2), dot.Y + gap, dot.X + (tw / 2), dot.Y + gap + h), true),
                (new SKRect(dot.X + (gap * 0.6f), dot.Y - gap - h, dot.X + (gap * 0.6f) + tw, dot.Y - gap), true),
                (new SKRect(dot.X + (gap * 0.6f), dot.Y + gap, dot.X + (gap * 0.6f) + tw, dot.Y + gap + h), true),
                (new SKRect(dot.X - (gap * 0.6f) - tw, dot.Y - gap - h, dot.X - (gap * 0.6f), dot.Y - gap), false),
                (new SKRect(dot.X - (gap * 0.6f) - tw, dot.Y + gap, dot.X - (gap * 0.6f), dot.Y + gap + h), false),
            };
            MapLabel? chosen = null;
            MapLabel? crossing = null;
            foreach (var (box, left) in options)
            {
                if (box.Left < room.Left || box.Right > room.Right || box.Top < room.Top || box.Bottom > room.Bottom)
                {
                    continue;
                }

                if (discRadius > 0 && (Distance(new SKPoint(box.Left, box.Top), rim) > discRadius || Distance(new SKPoint(box.Right, box.Top), rim) > discRadius || Distance(new SKPoint(box.Left, box.Bottom), rim) > discRadius || Distance(new SKPoint(box.Right, box.Bottom), rim) > discRadius))
                {
                    continue;
                }

                if (keep is { } kc && RectDistance(box, kc) < keepRadius)
                {
                    continue;
                }

                if (labels.Any(l => l.Box.IntersectsWith(Grow(box, fontSize * 0.1f))))
                {
                    continue;
                }

                var hitsDot = false;
                for (var j = 0; j < dots.Count; j++)
                {
                    if (j != i && RectDistance(box, dots[j]) < dotRadius + (fontSize * 0.1f))
                    {
                        hitsDot = true;
                        break;
                    }
                }

                if (hitsDot)
                {
                    continue;
                }

                var candidate = new MapLabel(name!, box, dot, left);
                var crosses = false;
                for (var j = 1; j < dots.Count; j++)
                {
                    if (SegmentHitsRect(dots[j - 1], dots[j], box))
                    {
                        crosses = true;
                        break;
                    }
                }

                if (!crosses)
                {
                    chosen = candidate;
                    break;
                }

                crossing ??= candidate;
            }

            chosen ??= crossing;
            if (chosen is not null)
            {
                labels.Add(chosen);
            }
        }

        return plan with { Dots = dots, Labels = labels };
    }

    private static SKRect Grow(SKRect r, float by) => new(r.Left - by, r.Top - by, r.Right + by, r.Bottom + by);

    private static float Distance(SKPoint a, SKPoint b) => (float)Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    /// <summary>The distance from a point to a rectangle (0 when inside).</summary>
    public static float RectDistance(SKRect r, SKPoint p)
    {
        var dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        var dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return (float)Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static float SegmentDistance(SKPoint p, SKPoint a, SKPoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = (dx * dx) + dy * dy;
        var t = len2 < 1e-9 ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2, 0, 1);
        return Distance(p, new SKPoint(a.X + (t * dx), a.Y + (t * dy)));
    }

    private static bool SegmentHitsRect(SKPoint a, SKPoint b, SKRect r)
    {
        for (var i = 0; i <= 12; i++)
        {
            var t = i / 12f;
            var x = a.X + ((b.X - a.X) * t);
            var y = a.Y + ((b.Y - a.Y) * t);
            if (x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Draws the map into <paramref name="clip"/>: a soft sea, the land of the offline outlines, the route (a dark casing, a solid line and dots) and the names with a halo.
    /// </summary>
    public static void Draw(SKCanvas canvas, CoverGeo geo, IReadOnlyList<CoverRoutePoint> pts, MapPlan plan, SKRect clip, SKColor bg, SKColor ink, SKColor accent, float lineWidth, float dotRadius, float fontSize, float ringWidth)
    {
        var k = plan.K;
        var scale = plan.Scale;
        var far = Math.Max(Math.Max(Math.Abs(clip.Left - plan.Anchor.X), Math.Abs(clip.Right - plan.Anchor.X)), Math.Max(Math.Abs(clip.Top - plan.Anchor.Y), Math.Abs(clip.Bottom - plan.Anchor.Y)));
        var halfLon = (far / (k * scale)) + 1;
        var halfLat = (far / scale) + 1;
        using var land = geo.Land(plan.Cx - halfLon, plan.Cy - halfLat, plan.Cx + halfLon, plan.Cy + halfLat);
        var matrix = SKMatrix.CreateScale((float)(k * scale), -scale);
        matrix = matrix.PostConcat(SKMatrix.CreateTranslation((float)(plan.Anchor.X - (plan.Cx * k * scale)), (float)(plan.Anchor.Y + (plan.Cy * scale))));
        land.Transform(matrix);
        canvas.Save();
        canvas.ClipRect(clip);
        using (var glow = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(clip.MidX, clip.MidY), Math.Max(clip.Width, clip.Height) * 0.75f, new[] { CoverAnalysis.Mix(bg, accent, 0.16), bg }, SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(clip, glow);
        }

        var visibleLon = clip.Width / (k * scale);
        var step = new[] { 0.1, 0.25, 0.5, 1, 2, 5, 10 }.First(st => st * 4 >= visibleLon || st == 10);
        using (var grid = new SKPaint { Color = ink.WithAlpha(24), StrokeWidth = Math.Max(0.12f, lineWidth * 0.25f), IsAntialias = true })
        {
            for (var lon = Math.Floor((plan.Cx - halfLon) / step) * step; lon <= plan.Cx + halfLon; lon += step)
            {
                var x = plan.Project(lon, plan.Cy).X;
                canvas.DrawLine(x, clip.Top, x, clip.Bottom, grid);
            }

            for (var lat = Math.Floor((plan.Cy - halfLat) / step) * step; lat <= plan.Cy + halfLat; lat += step)
            {
                var y = plan.Project(plan.Cx, lat).Y;
                canvas.DrawLine(clip.Left, y, clip.Right, y, grid);
            }
        }

        using (var fill = new SKPaint { Color = CoverAnalysis.Mix(bg, ink, 0.12), IsAntialias = true })
        {
            canvas.DrawPath(land, fill);
        }

        using (var coastGlow = new SKPaint { Color = accent.WithAlpha(34), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = lineWidth * 2.2f, StrokeJoin = SKStrokeJoin.Round })
        {
            canvas.DrawPath(land, coastGlow);
        }

        using (var stroke = new SKPaint { Color = CoverAnalysis.Mix(bg, ink, 0.55), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(0.2f, lineWidth * 0.4f) })
        {
            canvas.DrawPath(land, stroke);
        }

        if (plan.Dots.Count >= 2)
        {
            using var route = new SKPath();
            route.MoveTo(plan.Dots[0]);
            for (var i = 1; i < plan.Dots.Count; i++)
            {
                route.LineTo(plan.Dots[i]);
            }

            // A dark casing under the line keeps it readable over the land, the sea and the grid alike.
            using (var casing = new SKPaint { Color = bg.WithAlpha(235), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = lineWidth * 2.3f, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round })
            {
                canvas.DrawPath(route, casing);
            }

            using (var line = new SKPaint { Color = accent, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = lineWidth, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round })
            {
                canvas.DrawPath(route, line);
            }
        }

        using var dot = new SKPaint { Color = accent, IsAntialias = true };
        using var ring = new SKPaint { Color = ink, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = ringWidth };
        foreach (var d in plan.Dots)
        {
            canvas.DrawCircle(d, dotRadius, dot);
            canvas.DrawCircle(d, dotRadius, ring);
        }

        using var font = CoverText.Font(CoverFonts.Bold("jakarta"), fontSize);
        using var text = new SKPaint { Color = ink, IsAntialias = true };
        using var halo = new SKPaint { Color = bg.WithAlpha(235), IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = fontSize * 0.34f, StrokeJoin = SKStrokeJoin.Round };
        var pad = fontSize * 0.18f;
        foreach (var label in plan.Labels)
        {
            var baseline = label.Box.MidY + (fontSize * 0.34f);
            var x = label.Box.Left + pad;
            CoverText.DrawText(canvas, label.Text, x, baseline, SKTextAlign.Left, font, halo);
            CoverText.DrawText(canvas, label.Text, x, baseline, SKTextAlign.Left, font, text);
        }

        canvas.Restore();
    }
}
