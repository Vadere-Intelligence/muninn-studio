using Muninn.Core.Localization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Search;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Muninn.Core.Processing;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <param name="Aspect"><c>16:9</c>, <c>9:16</c>, <c>1:1</c>, <c>4:5</c>, <c>4:3</c> or <c>21:9</c>.</param>
/// <param name="Reframe"><c>smart</c>, <c>centre</c> or <c>bands</c>: how media of another shape than the new canvas are fitted (null = the project's own choice).</param>
public sealed record CanvasParams(Project Project, string Aspect, bool IncludePlan = false, string? Reframe = null);

public sealed record MediaDatesParams(Project Project, List<string> Files);

/// <param name="Scope"><c>all</c> (film and left-out photos, default), <c>film</c> or <c>excluded</c>.</param>
/// <param name="Places">Without it, the places of the photos are not looked at: the name of one is a word like any other.</param>
public sealed record SearchParams(Project Project, string Query, string Scope = "all", bool Places = true);

public sealed record PanoDetectParams(Project Project);

/// <param name="ClipIds">Scenes of the first film; the right photo of a diptych is <c>&lt;id&gt;#pair</c>.</param>
public sealed record PhotoAutoCameraParams(Project Project, List<string> ClipIds);

/// <param name="Fit"><c>cover</c> or <c>contain-blur</c>; the faces come back in the layout space of the film frame (where the camera windows live).</param>
public sealed record PhotoFacesParams(string Path, int SourceWidth, int SourceHeight, int OutputWidth, int OutputHeight, string Fit = "cover");

/// <param name="ClipIds">The photos to join, in the order they were taken.</param>
public sealed record PanoStitchParams(Project Project, List<string> ClipIds, bool UseAi = true);

/// <param name="Resolution">As in <c>render.start</c> (<c>1080p</c>, <c>4k</c>, <c>8k</c>, <c>WxH</c>); the named sizes keep the canvas shape of the project.</param>
public sealed record RenderLimitsParams(Project Project, string Resolution = "1080p", string Codec = "h264", string? Hw = null, bool Hdr = false, string Format = "mp4");

/// <summary>Lot 6f: canvas shape, RAW, smart search, panoramas, HDR and 8K.</summary>
public sealed partial class AppMethods
{
    private void RegisterLot6f(RpcDispatcher rpc)
    {
        rpc.Register("canvas.set", SetCanvas);
        rpc.Register("render.limits", RenderLimitsCheck);
        rpc.Register("media.search", SearchMedia);
        rpc.Register("media.people", MediaPeople);
        rpc.Register("media.dates", MediaDates);
        rpc.Register("media.prepareSearch", PrepareSearch);
        rpc.Register("photo.faces", PhotoFaces);
        rpc.Register("photo.autoCamera", PhotoAutoCamera);
        rpc.Register("pano.detect", PanoDetect);
        rpc.Register("pano.stitch", PanoStitch);
        rpc.Register("canvas.list", _ => Task.FromResult<object?>(new { aspects = CanvasAspects.All.Select(a => new { id = a.Name, width = a.W, height = a.H }).ToList() }));
    }

    /// <summary>
    /// <c>photo.faces</c>: the faces of a photo (analysis cache first) as camera windows in layout space, with room for hair and chin, biggest faces first
    /// (faces under a third of the biggest one are left out, as the automatic framing does). Empty when the photo has no faces or the models are missing.
    /// </summary>
    private async Task<object?> PhotoFaces(RpcContext ctx)
    {
        var p = ctx.Get<PhotoFacesParams>();
        RequireFile(p.Path);
        var insights = await Task.Run(() => PhotoFocusService.Analyze(new[] { p.Path }, _aiCache, null, ctx.Cancellation, framingOnly: true), ctx.Cancellation).ConfigureAwait(false);
        var fit = p.Fit == "contain-blur" ? FitMode.ContainBlur : FitMode.Cover;
        var imageRect = FocusKenBurns.ImageRect(fit, p.SourceWidth, p.SourceHeight, p.OutputWidth, p.OutputHeight);
        var faces = new List<Rect>();
        if (insights.TryGetValue(p.Path, out var insight) && insight.FaceBoxes is { Count: > 0 } boxes)
        {
            var biggest = boxes.Max(f => f.W * f.H);
            foreach (var f in boxes.Where(f => f.W * f.H >= biggest / 3).OrderByDescending(f => f.W * f.H))
            {
                var padded = new FocusBox(f.X - (0.3 * f.W), f.Y - (0.45 * f.H), 1.6 * f.W, 1.75 * f.H, FocusBox.SourceFaces);
                if (FocusKenBurns.FocusInLayout(padded, imageRect) is { } rect)
                {
                    faces.Add(rect);
                }
            }
        }

        return new { faces };
    }

    /// <summary>
    /// <c>photo.autoCamera</c>: the camera move Muninn gives by itself to these photos (towards their faces or their subject, for the picture shape of the film), also to
    /// those whose move was chosen by hand or taken away. Any other scene stays as it is.
    /// </summary>
    private async Task<object?> PhotoAutoCamera(RpcContext ctx)
    {
        var p = ctx.Get<PhotoAutoCameraParams>();
        var wanted = p.ClipIds.ToHashSet(StringComparer.Ordinal);
        var photos = FirstFilm(p.Project).Tracks.Visual
            .Where(c => c.Kind == ClipKind.Photo)
            .SelectMany(c => c.Pair is null ? new[] { c } : new[] { c, PairLayout.CompanionAsClip(c) })
            .Where(c => wanted.Contains(c.Id) && File.Exists(c.Source))
            .Select(c => c.Source).Distinct(StringComparer.Ordinal).ToList();
        var insights = await Task.Run(() => PhotoFocusService.Analyze(photos, _aiCache, null, ctx.Cancellation, (done, total, current) => ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage = "photos", done, total, current }), framingOnly: true), ctx.Cancellation).ConfigureAwait(false);
        return Reply(OutputReframer.FrameAgain(p.Project, wanted, insights), false);
    }

    /// <summary>
    /// <c>canvas.set</c>: the project is made in another picture shape. The short side stays, every photo gets the fit and the face-aware Ken Burns
    /// of the new frame (the same code the vertical export uses), videos get their fit. Texts and layers are fractions of the frame, so they follow.
    /// </summary>
    private async Task<object?> SetCanvas(RpcContext ctx)
    {
        var p = ctx.Get<CanvasParams>();
        if (!CanvasAspects.TryParse(p.Aspect, out _, out _))
        {
            throw new RpcException(-32602, $"Unknown canvas '{p.Aspect}': use 16:9, 9:16, 1:1, 4:5, 4:3 or 21:9.");
        }

        var target = p.Project.Output.WithCanvas(p.Aspect);
        var modeChanged = p.Reframe is not null && ReframeModes.Normalize(p.Reframe) != ReframeModes.Normalize(p.Project.Reframe);

        // the shape is the project's: all its sections change with it
        var project = await ProjectSections.ChangeEachAsync(p.Project, async section => OutputReframer.NeedsReframe(section.Output, target) || modeChanged
            ? await FaceBlurWorkflow.ReframeAsync(section, target, p.Reframe, _aiCache, _cacheDir, ctx.Cancellation).ConfigureAwait(false)
            : section with { Output = target }).ConfigureAwait(false);

        return Reply(project, p.IncludePlan);
    }

    /// <summary>Longest wait, in seconds, between two shots of the same panorama.</summary>
    private const double PanoramaMaxGapSeconds = 90;

    private MediaSearch? _search;

    private MediaSearch Searcher()
    {
        return _search ??= new MediaSearch(_aiCache);
    }

    private static List<SearchCandidate> SearchCandidates(Project project, string scope)
    {
        var film = FirstFilm(project);
        var items = new List<SearchCandidate>();
        var usual = PlaceFormat.UsualCountry(film.Tracks.Visual.Select(c => c.Place?.Country));
        if (scope is "all" or "film")
        {
            foreach (var c in film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo && File.Exists(c.Source)))
            {
                var place = c.Place is null ? null : PlaceFormat.Display(c.Place.Name, c.Place.Region, c.Place.Country, usual);
                items.Add(new SearchCandidate(c.Source, c.Id, false, c.TakenAt, place));
            }
        }

        if (scope is "all" or "excluded")
        {
            items.AddRange(film.Excluded.Where(e => e.Kind == ClipKind.Photo && File.Exists(e.Source)).Select(e => new SearchCandidate(e.Source, null, true, null, null)));
        }

        return items;
    }

    /// <summary>
    /// <c>media.search</c>: photos of the film and the left-out ones by what they show («playa», «un perro al atardecer»), by date («agosto 2024»),
    /// by place («Lisboa») and by person («persona 2»), in Spanish. The content part runs the CLIP text encoder against the stored image embeddings.
    /// </summary>
    private async Task<object?> SearchMedia(RpcContext ctx)
    {
        var p = ctx.Get<SearchParams>();
        if (p.Scope is not ("all" or "film" or "excluded"))
        {
            throw new RpcException(-32602, $"Unknown scope '{p.Scope}': use all, film or excluded.");
        }

        var candidates = SearchCandidates(p.Project, p.Scope);
        // the film has the dates that the analysis read: without it, and of what was left out, they are in the files
        var undated = candidates.Where(c => c.TakenAt is null).Select(c => c.Source).Distinct(StringComparer.Ordinal).ToList();
        var dates = undated.Zip(await CapturedAsync(p.Project, undated, false, ctx.Cancellation).ConfigureAwait(false)).ToDictionary(d => d.First, d => d.Second, StringComparer.Ordinal);
        candidates = candidates.Select(c => c.TakenAt is null ? c with { TakenAt = dates[c.Source] } : c).ToList();
        var result = Searcher().Search(candidates, p.Query ?? string.Empty, ctx.Cancellation, PlaceFormat.UsualCountry(FirstFilm(p.Project).Tracks.Visual.Select(c => c.Place?.Country)), p.Places);
        return new
        {
            hits = result.Hits.Select(h => new { source = h.Source, clipId = h.ClipId, excluded = h.Excluded, score = h.Score, takenAt = h.TakenAt, place = h.Place, people = h.People }).ToList(),
            people = result.People.Select(x => new { number = x.Number, photos = x.Photos, sample = x.Sample }).ToList(),
            english = result.English,
            contentSearch = result.ContentSearch,
            textModel = result.TextModel,
            filters = result.Filters,
            searched = candidates.Count,
        };
    }

    /// <summary><c>media.dates</c>: when some files of the project were taken, in their order, as their metadata says it and by its clocks. Null for those that do not say it.</summary>
    private async Task<object?> MediaDates(RpcContext ctx)
    {
        var p = ctx.Get<MediaDatesParams>();
        return new { dates = await CapturedAsync(p.Project, p.Files, false, ctx.Cancellation).ConfigureAwait(false) };
    }

    /// <summary>
    /// <c>media.prepareSearch</c>: looks at what is in the photos that were added by hand (adding them only works out their framing), so
    /// <c>media.search</c> finds them by content. Runs while the person keeps working, on a quarter of the cores; every batch is cached, so a
    /// cancelled call goes on where it was. <c>pending</c> is how many photos still have no content (unreadable ones, or all without the models).
    /// </summary>
    private async Task<object?> PrepareSearch(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        var sources = SearchCandidates(p.Project, "all").Select(c => c.Source).Where(MediaProbe.IsPhoto).Distinct(StringComparer.Ordinal).ToList();
        return await Task.Run<object?>(() =>
        {
            var missing = Searcher().WithoutContent(sources, ctx.Cancellation);
            if (missing.Count == 0 || !ClipService.ModelsInstalled)
            {
                return new { prepared = 0, pending = missing.Count };
            }

            PhotoFocusService.Analyze(missing, _aiCache, null, ctx.Cancellation, (done, total, current) => ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage = "photos", done, total, current }), gentle: true);
            var pending = Searcher().WithoutContent(missing, ctx.Cancellation).Count;
            return new { prepared = missing.Count - pending, pending };
        }, ctx.Cancellation).ConfigureAwait(false);
    }

    /// <summary><c>media.people</c>: the faces that appear in at least two photos of the film and the left-out ones ("Persona 1"...), most frequent first.</summary>
    private Task<object?> MediaPeople(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        var sources = SearchCandidates(p.Project, "all").Select(c => c.Source).ToList();
        var people = Searcher().People(sources);
        return Task.FromResult<object?>(new { people = people.Select(x => new { number = x.Number, photos = x.Photos, sample = x.Sample }).ToList() });
    }

    /// <summary>
    /// <c>pano.detect</c>: runs of neighbouring photos of the film (in film order) that overlap like the frames of one panorama; a burst of the same
    /// scene is not one. <c>available</c> is false when OpenCV (<c>stitch-env</c>) is not installed.
    /// </summary>
    private async Task<object?> PanoDetect(RpcContext ctx)
    {
        var p = ctx.Get<PanoDetectParams>();
        var clips = FirstFilm(p.Project).Tracks.Visual;
        if (!PanoramaStitcher.Available)
        {
            return new { available = false, groups = Array.Empty<object>() };
        }

        // only runs of photos: a video or a map in between cuts the run
        var groups = new List<object>();
        var run = new List<Clip>();
        async Task Flush()
        {
            if (run.Count > 1)
            {
                var found = await PanoramaStitcher.DetectAsync(run.Select(c => c.Source).ToList(), ctx.Cancellation).ConfigureAwait(false);
                groups.AddRange(found.Select(g => new { clipIds = g.Indices.Select(i => run[i].Id).ToList() }));
            }

            run.Clear();
        }

        foreach (var clip in clips)
        {
            if (clip.Kind == ClipKind.Photo && File.Exists(clip.Source))
            {
                // the frames of one panorama are taken within seconds of each other: a long gap between two photos cuts the run (and saves the matching)
                if (run.Count > 0 && run[^1].TakenAt is { } before && clip.TakenAt is { } after && Math.Abs((after - before).TotalSeconds) > PanoramaMaxGapSeconds)
                {
                    await Flush().ConfigureAwait(false);
                }

                run.Add(clip);
            }
            else
            {
                await Flush().ConfigureAwait(false);
            }
        }

        await Flush().ConfigureAwait(false);
        return new { available = true, groups };
    }

    /// <summary>
    /// <c>pano.stitch</c>: joins the photos into one panorama (OpenCV), cached in <c>&lt;cache&gt;/panoramas</c>. The first scene becomes the panorama
    /// (its place and date stay) and pans across it; the others go to the "left out" list as «Unida en una panorámica».
    /// </summary>
    private async Task<object?> PanoStitch(RpcContext ctx)
    {
        var p = ctx.Get<PanoStitchParams>();
        var film = FirstFilm(p.Project);
        var chosen = film.Tracks.Visual.Where(c => p.ClipIds.Contains(c.Id) && c.Kind == ClipKind.Photo).ToList();
        if (chosen.Count < 2)
        {
            throw RpcException.Say(-32602, "server.panorama.twoPhotos");
        }

        if (!PanoramaStitcher.Available)
        {
            throw RpcException.Say(-32000, "server.panorama.noOpenCv");
        }

        var dir = Path.Combine(_cacheDir, "panoramas");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join('|', chosen.Select(c => $"{c.Source}|{new FileInfo(c.Source).Length}|{new FileInfo(c.Source).LastWriteTimeUtc.Ticks}"))))).ToLowerInvariant()[..20];
        var output = Path.Combine(dir, key + ".jpg");
        int width;
        int height;
        if (File.Exists(output))
        {
            (width, height) = RawDeveloper.Size(output);
        }
        else
        {
            var partial = Muninn.Core.Processing.CacheFile.TempPath(output);
            var result = await PanoramaStitcher.StitchAsync(chosen.Select(c => c.Source).ToList(), partial, ctx.Cancellation).ConfigureAwait(false);
            if (!result.Ok)
            {
                throw RpcException.Say(-32000, "server.panorama.failed", ("reason", result.Error ?? Loc.T("server.panorama.mismatch")));
            }

            File.Move(partial, output, overwrite: true);
            (width, height) = (result.Width, result.Height);
        }

        var first = chosen[0];
        var wide = (double)width / Math.Max(1, height) >= 1.7;
        var names = string.Join(", ", chosen.Select(c => Path.GetFileName(c.Source)));
        var pano = first with
        {
            Source = output,
            SourceWidth = width,
            SourceHeight = height,
            Panorama = wide ? PanoramaModes.Pan : null,
            Look = null,
            Locked = false,
            KenBurns = null,
            Why = new List<string> { Loc.T("server.panorama.why", ("count", chosen.Count), ("names", names)) },
        };
        var insights = await Task.Run(() => PhotoFocusService.Analyze(new[] { output }, _aiCache, null, ctx.Cancellation, framingOnly: true), ctx.Cancellation).ConfigureAwait(false);
        var framed = OutputReframer.ReframeClip(p.Project, pano, insights);
        var gone = chosen.Skip(1).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var visual = film.Tracks.Visual.Where(c => !gone.Contains(c.Id)).Select(c => c.Id == first.Id ? framed : c).ToList();
        // the texts and layers of the photos that are in the panorama now stay in the film, on it
        var starts = TimelineResolver.ClipStarts(film);
        double StartOf(Clip c) => starts[film.Tracks.Visual.FindIndex(v => v.Id == c.Id)];
        film = ProjectEditor.Reanchor(film, chosen.Skip(1).ToDictionary(c => c.Id, c => (first.Id, StartOf(c) - StartOf(first)), StringComparer.Ordinal), framed.Duration);
        var excluded = film.Excluded
            .Where(e => !chosen.Any(c => c.Source == e.Source))
            .Concat(chosen.Select(c => new ExcludedMedia(c.Source, c.Kind, new List<string> { ExcludedReasons.Stitched })))
            .ToList();
        var edited = p.Project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = visual }, Excluded = excluded } }.Concat(p.Project.Films.Skip(1)).ToList() };
        var project = await NormalizeAndRetime(edited, null, null, null, p.UseAi, ctx.Cancellation).ConfigureAwait(false);
        return Reply(project, false);
    }

    /// <summary>
    /// <c>render.limits</c>: can this machine make the export (size, codec, HDR10)? <c>ok</c> is false with the reasons in <c>problems</c> (plain Spanish);
    /// <c>warnings</c> are things worth telling. Also reports the free memory and the memory the export needs.
    /// </summary>
    private Task<object?> RenderLimitsCheck(RpcContext ctx)
    {
        var p = ctx.Get<RenderLimitsParams>();
        OutputSettings target;
        try
        {
            target = p.Project.Output.WithResolution(p.Resolution);
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        var hardware = p.Hw is null ? null : HardwareEncoders.Resolve(p.Hw, p.Codec);
        var check = RenderLimits.Check(target.Width, target.Height, p.Codec, hardware, p.Hdr, p.Format, encoderAccepts: HardwareEncoders.AcceptsSize);
        return Task.FromResult<object?>(new
        {
            ok = check.Ok,
            width = check.Width,
            height = check.Height,
            codec = check.Codec,
            hardware = check.Hardware,
            hdr = check.Hdr,
            problems = check.Problems,
            warnings = check.Warnings,
            memory = new { freeRamGb = check.FreeRamGb, freeGpuGb = check.FreeGpuGb, neededRamGb = check.NeededRamGb, neededGpuGb = check.NeededGpuGb },
        });
    }

    /// <summary>The optional parts of lot 6f: RAW photos, search by content, panoramas.</summary>
    internal static IEnumerable<CheckItem> OptionalPhotoChecks()
    {
        var raw = RawDeveloper.Tool();
        yield return new CheckItem("raw", Loc.T("check.raw.label"), false, raw is not null, raw is null ? Loc.T("check.raw.none") : raw, raw is null ? Loc.T("check.raw.hint") : null);
        var search = Muninn.Analysis.Search.ClipTextEncoder.Available;
        yield return new CheckItem("search-text", Loc.T("check.searchText.label"), false, search, search ? Loc.T("check.ready") : Loc.T("check.searchText.none"), search ? null : Loc.T("check.searchText.hint"));
        var pano = PanoramaStitcher.Available;
        yield return new CheckItem("panorama", Loc.T("check.panorama.label"), false, pano, pano ? Loc.T("check.ready") : Loc.T("check.notInstalled"), pano ? null : Loc.T("check.panorama.hint", ("dir", Path.Combine(Muninn.Core.Audio.AudioTools.Root(), "stitch-env"))));
    }
}
