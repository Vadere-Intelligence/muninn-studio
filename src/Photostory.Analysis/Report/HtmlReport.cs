using System.Globalization;
using System.Net;
using System.Text;
using Photostory.Analysis.Contract;
using Photostory.Analysis.Imaging;
using Photostory.Analysis.Video;

namespace Photostory.Analysis.Report;

/// <summary>Contact-sheet HTML for reviewing what the analysis decided. Thumbnails are written next to the HTML.</summary>
public static class HtmlReport
{
    private static string F(double v, string fmt = "0.00") => v.ToString(fmt, CultureInfo.InvariantCulture);

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

    public static void Write(AnalysisDocument doc, string htmlPath, Action<string>? log = null, string? musicDir = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(htmlPath))!;
        var thumbDir = Path.Combine(dir, "thumbs");
        Directory.CreateDirectory(thumbDir);

        // thumbnails
        var thumbs = new Dictionary<string, string>();
        Parallel.ForEach(doc.Photos, new ParallelOptions { MaxDegreeOfParallelism = 6 }, p =>
        {
            var rel = $"thumbs/{p.Id}.jpg";
            var abs = Path.Combine(dir, rel);
            try
            {
                if (!File.Exists(abs))
                {
                    var img = ImageLoader.Load(p.Path, 420);
                    File.WriteAllBytes(abs, ImageLoader.EncodeJpeg(img, 78));
                }

                lock (thumbs)
                {
                    thumbs[p.Id] = rel;
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"thumb failed {p.Path}: {ex.Message}");
            }
        });

        var photoById = doc.Photos.ToDictionary(p => p.Id);
        var faceThumbs = new Dictionary<string, string>();
        foreach (var person in doc.People)
        {
            if (person.SampleFaceRef is null || !photoById.TryGetValue(person.SampleFaceRef.MediaId, out var p))
            {
                continue;
            }

            try
            {
                var face = p.Faces[person.SampleFaceRef.FaceIndex].Box;
                var img = ImageLoader.Load(p.Path, 1200);
                var pad = 0.25;
                var x = (int)((face.X - face.W * pad) * img.Width);
                var y = (int)((face.Y - face.H * pad) * img.Height);
                var w = (int)(face.W * (1 + 2 * pad) * img.Width);
                var h = (int)(face.H * (1 + 2 * pad) * img.Height);
                var crop = img.Crop(Math.Max(0, x), Math.Max(0, y), w, h);
                var side = 110;
                var rel = $"thumbs/{person.Id}.jpg";
                File.WriteAllBytes(Path.Combine(dir, rel), ImageLoader.EncodeJpeg(crop.ResizeArea(side, (int)(side * (double)crop.Height / crop.Width)), 85));
                faceThumbs[person.Id] = rel;
            }
            catch (Exception ex)
            {
                log?.Invoke($"face thumb failed {person.Id}: {ex.Message}");
            }
        }

        var videoThumbs = new Dictionary<string, string>();
        foreach (var v in doc.Videos)
        {
            foreach (var (seg, i) in v.Segments.Select((s, i) => (s, i)))
            {
                var rel = $"thumbs/{v.Id}-seg{i}.jpg";
                var abs = Path.Combine(dir, rel);
                if (Ffmpeg.Thumbnail(v.Path, (seg.Start + seg.End) / 2, abs, 300))
                {
                    videoThumbs[$"{v.Id}:{i}"] = rel;
                }
            }
        }

        var sb = new StringBuilder();
        sb.Append("""
<!doctype html><html lang="en"><head><meta charset="utf-8"><title>Photostory analysis report</title>
<meta name="viewport" content="width=device-width,initial-scale=1">
<style>
:root{--bg:#14161a;--fg:#e8eaed;--mut:#9aa0a6;--card:#1e2126;--ok:#3ecf6e;--bad:#ef5350;--warn:#f5a623;--acc:#4da3ff}
@media (prefers-color-scheme:light){:root{--bg:#f4f5f7;--fg:#1c1e21;--mut:#5f6368;--card:#fff}}
*{box-sizing:border-box}body{margin:0;font:14px/1.45 system-ui,sans-serif;background:var(--bg);color:var(--fg);padding:16px}
h1{margin:0 0 4px}h2{margin:32px 0 8px;border-bottom:1px solid #8884;padding-bottom:4px}
.sub{color:var(--mut)}.stats span{display:inline-block;background:var(--card);border-radius:6px;padding:4px 10px;margin:2px 4px 2px 0}
.grid{display:flex;flex-wrap:wrap;gap:10px}
.card{background:var(--card);border-radius:8px;padding:6px;width:228px;border:3px solid transparent}
.card.best{border-color:var(--ok)}.card.rej{border-color:var(--bad)}.card.warn{border-color:var(--warn)}
.img{position:relative;line-height:0}.img img{width:100%;height:auto;border-radius:4px;display:block}
.box{position:absolute;border:2px solid #4da3ff;pointer-events:none}.box.closed{border-color:#ef5350}.box.cut{border-style:dashed}
.focus{position:absolute;border:2px dashed #ffd400;pointer-events:none}
.meta{font-size:12px;color:var(--mut);margin-top:4px;word-break:break-word}.name{font-weight:600;color:var(--fg);font-size:12px}
.tag{display:inline-block;background:#8883;border-radius:10px;padding:0 7px;margin:1px 2px 1px 0;font-size:11px}
.reason{color:var(--bad);font-size:12px}.good{color:var(--ok)}.badge{font-size:11px;padding:1px 6px;border-radius:4px;color:#fff}
.b-ok{background:#2e8b57}.b-bad{background:#c0392b}
.group{background:var(--card);border-radius:10px;padding:10px;margin:12px 0}.group .grid{margin-top:8px}.expl{font-size:13px}
.person{display:flex;gap:10px;align-items:center;background:var(--card);border-radius:8px;padding:8px;width:260px}.person img{border-radius:6px}
.legend{font-size:12px;color:var(--mut)}.seg{width:300px}
table{border-collapse:collapse}td,th{padding:3px 8px;border-bottom:1px solid #8883;text-align:left;font-size:13px}
</style></head><body>
""");
        sb.Append($"<h1>Photostory analysis report</h1><div class=\"sub\">{E(doc.MediaRoot)} · generated {doc.GeneratedAt:dd/MM/yyyy HH:mm} · {E(doc.Stats.Device)}</div>");
        sb.Append("<div class=\"stats\">");
        sb.Append($"<span>{doc.Stats.Photos} photos</span><span>{doc.Stats.PhotosIncluded} included</span><span>{doc.Photos.Count(p => !p.Include)} rejected</span>");
        sb.Append($"<span>{doc.Groups.Count} duplicate/burst groups</span><span>{doc.People.Count} people clusters</span><span>{doc.Videos.Count} videos</span><span>{doc.SuggestedChapters.Count} chapters</span>");
        sb.Append($"<span>{F(doc.Stats.ElapsedSeconds, "0.0")} s total</span>");
        if (doc.Stats.PhotosPerSecond > 0)
        {
            sb.Append($"<span>{F(doc.Stats.PhotosPerSecond, "0.0")} photos/s (new)</span>");
        }

        sb.Append("</div><p class=\"legend\">Blue boxes: faces (red = eyes closed, dashed = cut off). Yellow dashed: focus region for Ken Burns. Green border: kept/best. Red border: rejected.</p>");

        // groups
        sb.Append("<h2>Duplicate and burst groups</h2>");
        if (doc.Groups.Count == 0)
        {
            sb.Append("<p class=\"sub\">No groups found.</p>");
        }

        foreach (var g in doc.Groups)
        {
            sb.Append($"<div class=\"group\"><b>{E(g.Id)}</b> <span class=\"tag\">{E(g.Kind)}</span> <span class=\"expl\">{E(g.Explanation)}</span><div class=\"grid\">");
            foreach (var id in g.MediaIds)
            {
                var p = photoById[id];
                sb.Append(Card(p, thumbs, id == g.BestId ? "best" : "rej"));
            }

            sb.Append("</div></div>");
        }

        // rejected
        var rejected = doc.Photos.Where(p => !p.Include && p.DuplicateGroupId == null).ToList();
        sb.Append($"<h2>Rejected photos (not duplicates): {rejected.Count}</h2><div class=\"grid\">");
        foreach (var p in rejected)
        {
            sb.Append(Card(p, thumbs, "rej"));
        }

        sb.Append("</div>");

        // people
        sb.Append($"<h2>People ({doc.People.Count} clusters)</h2><div class=\"grid\">");
        foreach (var person in doc.People)
        {
            sb.Append("<div class=\"person\">");
            if (faceThumbs.TryGetValue(person.Id, out var ft))
            {
                sb.Append($"<img src=\"{ft}\" alt=\"{E(person.Id)}\">");
            }

            sb.Append($"<div><b>{E(person.Id)}</b><br>{person.FaceCount} faces in {person.PhotoCount} photos</div></div>");
        }

        sb.Append("</div>");

        // included
        var included = doc.Photos.Where(p => p.Include).OrderByDescending(p => p.Quality).ToList();
        sb.Append($"<h2>Included photos ({included.Count}) by quality</h2><div class=\"grid\">");
        foreach (var p in included)
        {
            sb.Append(Card(p, thumbs, p.Reasons.Any(r => r.StartsWith("warning")) ? "warn" : "ok"));
        }

        sb.Append("</div>");

        // videos
        sb.Append($"<h2>Videos ({doc.Videos.Count})</h2>");
        foreach (var v in doc.Videos)
        {
            sb.Append($"<div class=\"group\"><b>{E(Path.GetFileName(v.Path))}</b> <span class=\"sub\">{F(v.Duration, "0.0")} s · {v.Width}x{v.Height} · {F(v.Fps, "0.0")} fps · {v.Shots.Count} shots · mean aesthetic {F(v.MeanAesthetic)} · {v.FacesSeen} faces seen</span>");
            sb.Append($"<div class=\"meta\">Shots: {string.Join(", ", v.Shots.Select(s => $"{F(s.Start, "0.0")}-{F(s.End, "0.0")}"))}</div>");
            sb.Append($"<div class=\"meta\">Speech: {(v.HasSpeech.Count == 0 ? "none" : string.Join(", ", v.HasSpeech.Select(s => $"{F(s.Start, "0.0")}-{F(s.End, "0.0")}")))}</div>");
            sb.Append("<div class=\"grid\">");
            for (var i = 0; i < v.Segments.Count; i++)
            {
                var s = v.Segments[i];
                sb.Append("<div class=\"card seg ").Append(i == 0 ? "best" : string.Empty).Append("\">");
                if (videoThumbs.TryGetValue($"{v.Id}:{i}", out var vt))
                {
                    sb.Append($"<div class=\"img\"><img src=\"{vt}\" loading=\"lazy\"></div>");
                }

                sb.Append($"<div class=\"meta\"><span class=\"name\">#{i + 1} {F(s.Start, "0.0")}s - {F(s.End, "0.0")}s</span> score {F(s.Score)}<br>{string.Join(" ", s.Reasons.Select(r => $"<span class=\"tag\">{E(r)}</span>"))}</div></div>");
            }

            sb.Append("</div></div>");
        }

        // music
        if (musicDir != null && Directory.Exists(musicDir))
        {
            sb.Append("<h2>Music</h2>");
            foreach (var f in Directory.GetFiles(musicDir, "*.beats.json").OrderBy(x => x))
            {
                var m = System.Text.Json.JsonSerializer.Deserialize<BeatAnalysis>(File.ReadAllText(f), AnalysisJson.Options);
                if (m != null)
                {
                    sb.Append(MusicBlock(m));
                }
            }
        }

        // chapters
        sb.Append($"<h2>Suggested chapters ({doc.SuggestedChapters.Count})</h2><table><tr><th>Title</th><th>From</th><th>To</th><th>Items</th><th>Tags</th></tr>");
        foreach (var c in doc.SuggestedChapters)
        {
            sb.Append($"<tr><td>{E(c.Title)}</td><td>{c.Start:dd/MM/yyyy HH:mm}</td><td>{c.End:dd/MM/yyyy HH:mm}</td><td>{c.MediaIds.Count}</td><td>{E(string.Join(", ", c.TopTags))}</td></tr>");
        }

        sb.Append("</table>");
        if (doc.Stats.Errors.Count > 0)
        {
            sb.Append("<h2>Errors</h2><ul>" + string.Join(string.Empty, doc.Stats.Errors.Select(e => $"<li>{E(e)}</li>")) + "</ul>");
        }

        sb.Append("</body></html>");
        File.WriteAllText(htmlPath, sb.ToString());
    }

    private static string MusicBlock(BeatAnalysis m)
    {
        const int w = 900;
        const int h = 90;
        var sb = new StringBuilder();
        sb.Append($"<div class=\"group\"><div><b>{E(Path.GetFileName(m.File))}</b> <span class=\"sub\">{F(m.Duration, "0.0")} s · {F(m.Bpm, "0.0")} BPM · {m.Beats.Count} beats · {m.Downbeats.Count} downbeats</span></div>");
        sb.Append($"<svg viewBox=\"0 0 {w} {h}\" width=\"100%\" style=\"display:block;margin-top:6px;max-width:{w}px;background:#8881;border-radius:6px\">");
        var dur = Math.Max(m.Duration, 1);
        foreach (var d in m.Downbeats)
        {
            var x = d / dur * w;
            sb.Append($"<line x1=\"{F(x, "0.0")}\" x2=\"{F(x, "0.0")}\" y1=\"0\" y2=\"{h}\" stroke=\"#f5a623\" stroke-width=\"1.2\"/>");
        }

        foreach (var b in m.Beats)
        {
            var x = b / dur * w;
            sb.Append($"<line x1=\"{F(x, "0.0")}\" x2=\"{F(x, "0.0")}\" y1=\"{h - 10}\" y2=\"{h}\" stroke=\"#4da3ff\" stroke-width=\"1\"/>");
        }

        var pts = string.Join(" ", m.Energy.Select(e => $"{F(e.T / dur * w, "0.0")},{F((h - 12) * (1 - e.V) + 2, "0.0")}"));
        sb.Append($"<polyline fill=\"none\" stroke=\"#3ecf6e\" stroke-width=\"1.6\" points=\"{pts}\"/></svg>");
        sb.Append("<div class=\"legend\">Green: energy (RMS per 0.5 s). Orange: downbeats. Blue ticks: beats.</div></div>");
        return sb.ToString();
    }

    private static string Card(PhotoEntry p, Dictionary<string, string> thumbs, string css)
    {
        var sb = new StringBuilder();
        sb.Append($"<div class=\"card {css}\"><div class=\"img\">");
        if (thumbs.TryGetValue(p.Id, out var t))
        {
            sb.Append($"<img src=\"{t}\" loading=\"lazy\" alt=\"\">");
        }

        foreach (var f in p.Faces)
        {
            sb.Append($"<div class=\"box{(f.EyesClosed ? " closed" : string.Empty)}{(f.CutOff ? " cut" : string.Empty)}\" style=\"left:{F(f.Box.X * 100, "0.0")}%;top:{F(f.Box.Y * 100, "0.0")}%;width:{F(f.Box.W * 100, "0.0")}%;height:{F(f.Box.H * 100, "0.0")}%\" title=\"{E(f.PersonId)} eyes {F(f.EyeOpenness)}\"></div>");
        }

        if (p.FocusRegion is { } fr)
        {
            sb.Append($"<div class=\"focus\" style=\"left:{F(fr.X * 100, "0.0")}%;top:{F(fr.Y * 100, "0.0")}%;width:{F(fr.W * 100, "0.0")}%;height:{F(fr.H * 100, "0.0")}%\" title=\"focus ({E(fr.Source)})\"></div>");
        }

        sb.Append("</div>");
        sb.Append($"<div class=\"meta\"><span class=\"name\">{E(Path.GetFileName(p.Path))}</span> <span class=\"badge {(p.Include ? "b-ok" : "b-bad")}\">{(p.Include ? "include" : "exclude")}</span><br>");
        sb.Append($"quality {F(p.Quality)} · sharp {F(p.Sharpness)} · exp {F(p.Exposure.Score)} · noise {F(p.Noise)} · aes {F(p.Aesthetic, "0.0")}<br>");
        if (p.Faces.Count > 0)
        {
            sb.Append($"faces {p.Faces.Count}{(p.Faces.Any(f => f.EyesClosed) ? " · <span class=\"reason\">eyes closed</span>" : string.Empty)}{(p.Faces.Any(f => f.CutOff) ? " · <span class=\"reason\">cut off</span>" : string.Empty)}<br>");
        }

        sb.Append(string.Join(" ", p.Tags.Take(3).Select(tg => $"<span class=\"tag\">{E(tg.LabelEs ?? tg.Label)} {F(tg.Score)}</span>")));
        foreach (var r in p.Reasons)
        {
            sb.Append($"<br><span class=\"{(r.StartsWith("excluded") ? "reason" : r.StartsWith("warning") ? "reason" : "good")}\">{E(r)}</span>");
        }

        sb.Append("</div></div>");
        return sb.ToString();
    }
}
