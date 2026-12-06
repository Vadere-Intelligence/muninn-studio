using System.Text.Json;
using SkiaSharp;

namespace Muninn.Core.Photobook;

/// <summary>
/// The trip map of the book, drawn from the offline Natural Earth data that the film's map also uses (renderer/geo, public domain). No tile, no request:
/// the stops are placed on land, lakes and borders and joined by the GPS track or by straight legs.
/// </summary>
public static class BookMap
{
    private sealed record Poly(double MinX, double MinY, double MaxX, double MaxY, bool Closed, float[] Pts);

    private sealed record Layer(Poly[] Coarse, Poly[] Fine);

    private static readonly object Gate = new();
    private static Dictionary<string, Layer>? _geo;

    private static Layer Load(string name)
    {
        lock (Gate)
        {
            _geo ??= new Dictionary<string, Layer>();
            if (_geo.TryGetValue(name, out var cached))
            {
                return cached;
            }

            using var stream = typeof(BookMap).Assembly.GetManifestResourceStream($"photobook/geo/{name}.json") ?? throw new InvalidOperationException($"Map data {name} is missing.");
            using var doc = JsonDocument.Parse(stream);
            var q = doc.RootElement.GetProperty("q");
            var lods = doc.RootElement.GetProperty("lods");
            var layer = new Layer(Decode(lods[0], q[0].GetDouble()), Decode(lods[1], q[1].GetDouble()));
            _geo[name] = layer;
            return layer;
        }
    }

    private static Poly[] Decode(JsonElement lod, double step)
    {
        var list = new List<Poly>();
        foreach (var raw in lod.EnumerateArray())
        {
            var values = raw.EnumerateArray().Select(v => v.GetDouble()).ToArray();
            var n = (values.Length - 5) / 2;
            if (n < 2)
            {
                continue;
            }

            var pts = new float[n * 2];
            var x = values[5];
            var y = values[6];
            pts[0] = (float)(x * step);
            pts[1] = (float)(y * step);
            for (var i = 1; i < n; i++)
            {
                x += values[5 + (i * 2)];
                y += values[6 + (i * 2)];
                pts[i * 2] = (float)(x * step);
                pts[(i * 2) + 1] = (float)(y * step);
            }

            list.Add(new Poly(values[1] * step, values[2] * step, values[3] * step, values[4] * step, values[0] == 1, pts));
        }

        return list.ToArray();
    }

    /// <summary>Draws the map inside <paramref name="rect"/> (millimetres; the canvas is already in millimetres).</summary>
    public static void Draw(SKCanvas canvas, BookMapSpec spec, double ts, SKTypeface labelFont)
    {
        var rect = new SKRect((float)spec.X, (float)spec.Y, (float)(spec.X + spec.W), (float)(spec.Y + spec.H));
        var sea = SKColor.Parse(spec.Dark ? "#23262b" : "#e8eef0");
        var land = SKColor.Parse(spec.Dark ? "#34383f" : "#f8f5ee");
        var coast = SKColor.Parse(spec.Dark ? "#4a4f58" : "#c7c1b5");
        var borderColor = SKColor.Parse(spec.Dark ? "#444952" : "#d6d0c4");
        var route = SKColor.Parse("#b8452c");
        canvas.Save();
        canvas.ClipRect(rect);
        using (var fill = new SKPaint { Color = sea, IsAntialias = true })
        {
            canvas.DrawRect(rect, fill);
        }

        var pts = spec.Stops.Select(s => (s.Lat, s.Lon)).ToList();
        if (spec.Track is not null)
        {
            pts.AddRange(spec.Track.Where(t => t.Length >= 2).Select(t => (t[0], t[1])));
        }

        if (pts.Count == 0)
        {
            canvas.Restore();
            return;
        }

        var minLat = pts.Min(p => p.Lat);
        var maxLat = pts.Max(p => p.Lat);
        var minLon = pts.Min(p => p.Lon);
        var maxLon = pts.Max(p => p.Lon);
        var midLat = (minLat + maxLat) / 2;
        var kx = Math.Max(0.2, Math.Cos(midLat * Math.PI / 180));
        // the box around the stops, with room, in "degrees of latitude" on both axes
        var spanY = Math.Max(0.8, (maxLat - minLat) * 1.45);
        var spanX = Math.Max(0.8, (maxLon - minLon) * kx * 1.45);
        var aspect = rect.Width / rect.Height;
        if (spanX / spanY > aspect)
        {
            spanY = spanX / aspect;
        }
        else
        {
            spanX = spanY * aspect;
        }

        var cx = (minLon + maxLon) / 2;
        var cy = (minLat + maxLat) / 2;
        var scale = rect.Width / spanX;
        float PX(double lon)
        {
            return (float)(rect.MidX + ((lon - cx) * kx * scale));
        }

        float PY(double lat)
        {
            return (float)(rect.MidY - ((lat - cy) * scale));
        }

        var viewMinLon = cx - (spanX / kx / 2);
        var viewMaxLon = cx + (spanX / kx / 2);
        var viewMinLat = cy - (spanY / 2);
        var viewMaxLat = cy + (spanY / 2);
        var fine = Math.Max(spanX / kx, spanY) < 25;

        bool Visible(Poly p)
        {
            return p.MaxX >= viewMinLon && p.MinX <= viewMaxLon && p.MaxY >= viewMinLat && p.MinY <= viewMaxLat;
        }

        SKPath PathOf(Poly p)
        {
            var path = new SKPath();
            path.MoveTo(PX(p.Pts[0]), PY(p.Pts[1]));
            for (var i = 2; i < p.Pts.Length; i += 2)
            {
                path.LineTo(PX(p.Pts[i]), PY(p.Pts[i + 1]));
            }

            if (p.Closed)
            {
                path.Close();
            }

            return path;
        }

        var landLayer = Load("land");
        using (var landPaint = new SKPaint { Color = land, IsAntialias = true, Style = SKPaintStyle.Fill })
        using (var coastPaint = new SKPaint { Color = coast, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.18f, StrokeJoin = SKStrokeJoin.Round })
        {
            foreach (var p in fine ? landLayer.Fine : landLayer.Coarse)
            {
                if (!Visible(p))
                {
                    continue;
                }

                using var path = PathOf(p);
                canvas.DrawPath(path, landPaint);
                canvas.DrawPath(path, coastPaint);
            }
        }

        var lakes = Load("lakes");
        using (var lakePaint = new SKPaint { Color = sea, IsAntialias = true })
        {
            foreach (var p in fine ? lakes.Fine : lakes.Coarse)
            {
                if (!Visible(p))
                {
                    continue;
                }

                using var path = PathOf(p);
                canvas.DrawPath(path, lakePaint);
            }
        }

        var borders = Load("borders");
        using (var borderPaint = new SKPaint { Color = borderColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.14f, PathEffect = SKPathEffect.CreateDash(new[] { 0.9f, 0.6f }, 0) })
        {
            foreach (var p in fine ? borders.Fine : borders.Coarse)
            {
                if (!Visible(p))
                {
                    continue;
                }

                using var path = PathOf(p);
                canvas.DrawPath(path, borderPaint);
            }
        }

        // the route
        using var routePath = new SKPath();
        if (spec.Track is { Count: > 1 } track)
        {
            var started = false;
            foreach (var t in track.Where(t => t.Length >= 2))
            {
                if (!started)
                {
                    routePath.MoveTo(PX(t[1]), PY(t[0]));
                    started = true;
                }
                else
                {
                    routePath.LineTo(PX(t[1]), PY(t[0]));
                }
            }
        }
        else if (spec.Stops.Count > 1)
        {
            routePath.MoveTo(PX(spec.Stops[0].Lon), PY(spec.Stops[0].Lat));
            foreach (var s in spec.Stops.Skip(1))
            {
                routePath.LineTo(PX(s.Lon), PY(s.Lat));
            }
        }

        using (var halo = new SKPaint { Color = SKColors.White.WithAlpha(200), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1.5 * ts), StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
        using (var line = new SKPaint { Color = route, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(0.7 * ts), StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
        {
            canvas.DrawPath(routePath, halo);
            canvas.DrawPath(routePath, line);
        }

        // stops and their names
        using var font = new SKFont(labelFont, (float)(7.5 * ts * 25.4 / 72)) { Edging = SKFontEdging.SubpixelAntialias, Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
        using var numberFont = new SKFont(BookFonts.Get("Sans-Bold"), (float)(5.6 * ts * 25.4 / 72)) { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
        var taken = new List<SKRect>();
        var radius = (float)(2.1 * ts);
        for (var i = 0; i < spec.Stops.Count; i++)
        {
            var s = spec.Stops[i];
            var x = PX(s.Lon);
            var y = PY(s.Lat);
            using (var dot = new SKPaint { Color = SKColor.Parse("#26231f"), IsAntialias = true })
            {
                canvas.DrawCircle(x, y, radius, dot);
            }

            using (var num = new SKPaint { Color = SKColors.White, IsAntialias = true })
            {
                var label = (i + 1).ToString();
                var w = Muninn.Core.Text.FallbackText.Measure(label, numberFont);
                Muninn.Core.Text.FallbackText.Draw(canvas, label, x - (w / 2), y + (numberFont.Size * 0.36f), SKTextAlign.Left, numberFont, num);
            }

            if (string.IsNullOrWhiteSpace(s.Label))
            {
                continue;
            }

            var width = Muninn.Core.Text.FallbackText.Measure(s.Label, font);
            var height = font.Size;
            var options = new[]
            {
                new SKRect(x + radius + 1, y - (height * 0.5f), x + radius + 1 + width, y + (height * 0.5f)),
                new SKRect(x - radius - 1 - width, y - (height * 0.5f), x - radius - 1, y + (height * 0.5f)),
                new SKRect(x - (width / 2), y - radius - 1 - height, x + (width / 2), y - radius - 1),
                new SKRect(x - (width / 2), y + radius + 1, x + (width / 2), y + radius + 1 + height),
            };
            var spot = options.FirstOrDefault(o => o.Left >= rect.Left + 1 && o.Right <= rect.Right - 1 && o.Top >= rect.Top && o.Bottom <= rect.Bottom && !taken.Any(t => t.IntersectsWith(o)));
            if (spot.IsEmpty)
            {
                continue;
            }

            taken.Add(spot);
            using var outline = new SKPaint { Color = SKColors.White.WithAlpha(235), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.9f, StrokeJoin = SKStrokeJoin.Round };
            using var ink = new SKPaint { Color = SKColor.Parse("#26231f"), IsAntialias = true };
            Muninn.Core.Text.FallbackText.Draw(canvas, s.Label, spot.Left, spot.Bottom - (height * 0.25f), font, outline);
            Muninn.Core.Text.FallbackText.Draw(canvas, s.Label, spot.Left, spot.Bottom - (height * 0.25f), font, ink);
        }

        canvas.Restore();
        using var frame = new SKPaint { Color = coast, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.2f };
        canvas.DrawRect(rect, frame);
    }
}
