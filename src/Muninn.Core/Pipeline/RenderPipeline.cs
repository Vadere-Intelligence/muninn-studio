using System.Globalization;
using System.Text;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using Muninn.Core.Timeline;

namespace Muninn.Core.Pipeline;

public sealed record RenderOptions
{
    public required string OutputPath { get; init; }
    public string CacheDir { get; init; } = "cache";
    public string? WorkDir { get; init; }

    /// <summary>null (libx264), "vaapi" or "nvenc".</summary>
    public string? Hardware { get; init; }
    public int Crf { get; init; } = 18;

    /// <summary>"h264" (default) or "hevc".</summary>
    public string Codec { get; init; } = "h264";

    /// <summary>HDR10 (HEVC Main10, BT.2020, PQ): the SDR film is mapped to PQ with its white at 203 cd/m2 and signalled as HDR10. Needs <see cref="Codec"/> hevc.</summary>
    public bool Hdr { get; init; }

    /// <summary>Container of the file (see <see cref="OutputFormats"/>): mp4 (default), mkv, mov, prores, webm, webm-av1, mpeg2, avi, avi-mjpeg.</summary>
    public string Format { get; init; } = OutputFormats.Mp4;

    /// <summary>One-click export (WhatsApp, Telegram, TV): the final ffmpeg step encodes the picture to this plan instead of copying it. See <see cref="SharePresets"/>.</summary>
    public SharePlan? Share { get; init; }

    /// <summary>Loudness target of the final mix (two-pass). Default: <see cref="LoudnessSpec.File"/> (-16 LUFS).</summary>
    public LoudnessSpec? Loudness { get; init; }
    public string? FilmId { get; init; }

    /// <summary>When set, only dump this many PNG frames into <see cref="PreviewDir"/> instead of encoding the film.</summary>
    public int PreviewFrames { get; init; }
    public string? PreviewDir { get; init; }

    /// <summary>With <see cref="PreviewFrames"/> > 0: dump one frame per listed clip id (at <see cref="PreviewFraction"/> of the clip) instead of evenly spaced frames.</summary>
    public IReadOnlyList<string> PreviewClips { get; init; } = Array.Empty<string>();
    public double PreviewFraction { get; init; } = 0.5;
    public bool KeepWork { get; init; }

    /// <summary>Write <c>&lt;film&gt;.chapters.json</c> next to the video (the CLI and the disc step read it). False keeps it in the work folder.</summary>
    public bool ChaptersBesideVideo { get; init; } = true;

    /// <summary>AI upscaler for small photos (null or unavailable: photos are used as they are).</summary>
    public IPhotoEnhancer? PhotoEnhancer { get; init; } = PhotoEnhancers.Default;

    /// <summary>Dust / scratch cleaning and AI face restoration for clips whose look asks for it (null: photos are used as they are).</summary>
    public IPhotoRestorer? PhotoRestorer { get; init; } = PhotoRestorers.Default;

    /// <summary>AI colourising of black and white photos for clips whose look asks for it, the last step of the photo chain (null: photos are used as they are).</summary>
    public IPhotoColorizer? PhotoColorizer { get; init; } = PhotoColorizers.Default;
}

public sealed record RenderResult(string FilmId, string? VideoPath, double RenderFps, double RenderSeconds, IReadOnlyList<string> PreviewFiles)
{
    /// <summary>Silent video and full-mix audio of the film, kept when <see cref="RenderOptions.KeepWork"/> is set (used by the Blu-ray step).</summary>
    public string? WorkVideoPath { get; init; }
    public string? WorkAudioPath { get; init; }
    public RenderPlan? Plan { get; init; }

    /// <summary>Sentences for the person about what the film could not get (a scene left unstabilised, subtitles a format cannot carry...).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>Runs jobs together; when one fails the others are cancelled and the first real error surfaces.</summary>
public static class LinkedTasks
{
    public static Task RunTogetherAsync(Func<CancellationToken, Task> first, Func<CancellationToken, Task> second, CancellationToken cancellationToken)
    {
        return RunAllAsync(new[] { first, second }, cancellationToken);
    }

    /// <summary>Any number of jobs (a disc film's video and sound encodes): a failed one does not leave the others running for hours.</summary>
    public static async Task RunAllAsync(IEnumerable<Func<CancellationToken, Task>> jobs, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = jobs.Select(job => Task.Run(() => job(linked.Token), CancellationToken.None)).ToList();
        Exception? firstError = null;
        while (pending.Count > 0)
        {
            var done = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(done);
            if (done.IsCompletedSuccessfully)
            {
                continue;
            }

            var error = done.Exception?.InnerException ?? new OperationCanceledException();
            // A cancellation we caused ourselves in the sibling is not the story; the first other error is.
            if (firstError is null && !(error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                firstError = error;
            }

            linked.Cancel();
        }

        if (firstError is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstError).Throw();
        }
    }
}

public sealed record ChapterEntry(int Index, string Title, double Time, string Timecode);

/// <summary>Chapter list written next to the output, consumed by the Blu-ray authoring step.</summary>
public sealed record ChaptersFile(string FilmId, string FilmName, double Duration, Fps Fps, string Video, IReadOnlyList<ChapterEntry> Chapters);

/// <summary>Normalise inputs, write the render plan, run the GPU renderer, mix the audio and mux everything.</summary>
public static class RenderPipeline
{
    public static async Task<List<RenderResult>> RenderAsync(Project project, RenderOptions options, Action<string> log, CancellationToken cancellationToken = default)
    {
        var films = project.Films.Where(f => options.FilmId is null || f.Id == options.FilmId).ToList();
        if (films.Count == 0)
        {
            throw new InvalidOperationException("The project has no film to render.");
        }

        // Every file must be there before anything is drawn: finding a missing song at the end of a long render wastes the whole render.
        var missing = films.SelectMany(MediaGuard.Missing).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            throw new MissingMediaException(missing);
        }

        foreach (var film in films)
        {
            await MediaGuard.EnsureSilentTracksAsync(film, cancellationToken).ConfigureAwait(false);
        }

        var results = new List<RenderResult>();
        foreach (var film in films)
        {
            var output = films.Count == 1 ? options.OutputPath : SuffixPath(options.OutputPath, OutputFiles.SafeName(film.Id));
            results.Add(await RenderFilmAsync(project, film, options with { OutputPath = output }, log, cancellationToken).ConfigureAwait(false));
        }

        // Every export adds normalised clips and photos to the cache: keep it within its bound (in the background, never failing the export).
        var cacheDir = System.IO.Path.GetFullPath(options.CacheDir);
        _ = Task.Run(() => CacheJanitor.PruneDerived(cacheDir, null, CacheJanitor.Recent), CancellationToken.None);
        return results;
    }

    /// <summary>
    /// Several sections (each one a project of a single film, see <see cref="ProjectSections.Views"/>) as one video, one after the other: every section is drawn
    /// and mixed as it would be on its own, the pictures are put together without encoding them again, and the last step runs once for the whole. So it is the same for every format, a
    /// share preset fits the whole video in its limit, and the chapters and subtitles keep their place.
    /// </summary>
    /// <param name="name">Title of the video.</param>
    /// <param name="logOf">Where the lines of section n go (their <c>frame a/b</c> are of that section alone).</param>
    public static async Task<RenderResult> RenderJoinedAsync(IReadOnlyList<Project> sections, string name, RenderOptions options, Func<int, Action<string>> logOf, CancellationToken cancellationToken = default)
    {
        var missing = sections.SelectMany(p => p.Films).SelectMany(MediaGuard.Missing).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            throw new MissingMediaException(missing);
        }

        var outputFull = System.IO.Path.GetFullPath(options.OutputPath);
        var cacheDir = System.IO.Path.GetFullPath(options.CacheDir);
        var workDir = System.IO.Path.GetFullPath(options.WorkDir ?? System.IO.Path.Combine(cacheDir, "work", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputFull)!);
        Directory.CreateDirectory(workDir);
        try
        {
            // the room for all of it, before the first one is drawn: the pictures are there twice while they are put together
            var seconds = sections.Sum(p => TimelineResolver.TotalDuration(p.Films[0]));
            EnsureSpace(seconds, sections[0].Output, options, workDir, outputFull, pictures: 2);

            var drawn = new List<Drawn>();
            for (var i = 0; i < sections.Count; i++)
            {
                var film = sections[i].Films[0];
                await MediaGuard.EnsureSilentTracksAsync(film, cancellationToken).ConfigureAwait(false);
                var folder = System.IO.Path.Combine(workDir, $"section-{i + 1}");
                Directory.CreateDirectory(folder);
                drawn.Add(await DrawFilmAsync(sections[i], film, options, logOf(i), cancellationToken, cacheDir, folder).ConfigureAwait(false));
            }

            var log = logOf(sections.Count - 1);
            var whole = JoinedFilm(name, drawn.Select(d => (d.Film, d.Plan.Duration)).ToList());
            var total = drawn.Sum(d => d.Plan.Duration);
            var (video, audio) = await JoinAsync(drawn, workDir, cancellationToken).ConfigureAwait(false);
            await MuxAsync(whole, total, video, audio, options, workDir, outputFull, log, cancellationToken).ConfigureAwait(false);
            log($"[{whole.Id}] wrote {outputFull} ({sections.Count} sections, {total:F1} s)");
            var renderSeconds = drawn.Sum(d => d.Stats.Seconds);
            return new RenderResult(whole.Id, outputFull, renderSeconds > 0 ? drawn.Sum(d => d.Plan.TotalFrames) / renderSeconds : 0, renderSeconds, Array.Empty<string>())
            {
                Warnings = drawn.SelectMany(d => d.Warnings).Distinct(StringComparer.Ordinal).ToList(),
            };
        }
        finally
        {
            if (options.WorkDir is null)
            {
                TryDeleteDirectory(workDir);
            }

            _ = Task.Run(() => CacheJanitor.PruneDerived(cacheDir, null, CacheJanitor.Recent), CancellationToken.None);
        }
    }

    /// <summary>
    /// What several sections one after the other are for the last step: their chapters and subtitles at the time they come to have. The start of every section is a
    /// chapter with its name, together with the name of the chapter it opens with, if it has one.
    /// </summary>
    public static Film JoinedFilm(string name, IReadOnlyList<(Film Film, double Duration)> sections)
    {
        var chapters = new List<Chapter>();
        var cues = new List<SubtitleCue>();
        SubtitleTrack? track = null;
        double at = 0;
        foreach (var (film, duration) in sections)
        {
            var own = ChaptersWithin(film, duration);
            var opening = own.FirstOrDefault(c => c.Time < 1);
            chapters.Add(new Chapter(opening is null || string.IsNullOrWhiteSpace(opening.Title) || opening.Title == film.Name ? film.Name : $"{film.Name} · {opening.Title}", at));
            chapters.AddRange(own.Where(c => c != opening && c.Time >= 1).Select(c => c with { Time = c.Time + at }));

            // a section with its words painted on the picture has them already: the track is for the others
            if (film.Subtitles is { Enabled: true, Burn: false, Cues.Count: > 0 } subtitles)
            {
                track ??= subtitles;
                var offset = at;
                cues.AddRange(SubtitleOutput.WithinFilm(subtitles.Cues, duration).Select(c => c with { Start = c.Start + offset, End = c.End + offset, Words = c.Words.Select(w => w with { Start = w.Start + offset, End = w.End + offset }).ToList() }));
            }

            at += duration;
        }

        return new Film { Id = "sections", Name = name, Chapters = chapters, Subtitles = track is null ? null : track with { Cues = cues } };
    }

    /// <summary>The pictures one after the other as they were encoded, and the sounds cut or filled to the exact length of their picture, so nothing drifts from one section to the next.</summary>
    private static async Task<(string Video, string Audio)> JoinAsync(List<Drawn> drawn, string workDir, CancellationToken ct)
    {
        var video = System.IO.Path.Combine(workDir, "sections.video.mp4");
        var audio = System.IO.Path.Combine(workDir, "sections.audio.wav");
        var list = System.IO.Path.Combine(workDir, "sections.txt");
        // the lengths are written: the container's own one is rounded, and the next section would start a frame early or late
        File.WriteAllLines(list, drawn.SelectMany(d => new[] { $"file '{d.Video.Replace("'", "'\\''")}'", $"duration {d.Plan.Duration.ToString("0.######", CultureInfo.InvariantCulture)}" }), new UTF8Encoding(false));
        var pictures = new List<string> { "-v", "error", "-y", "-f", "concat", "-safe", "0", "-i", list, "-map", "0:v:0", "-c", "copy", "-f", "mp4", video };

        var sounds = new List<string> { "-v", "error", "-y" };
        foreach (var d in drawn)
        {
            sounds.AddRange(new[] { "-i", d.Audio });
        }

        var filters = drawn.Select((d, i) =>
        {
            var samples = ((long)Math.Round(d.Plan.Duration * 48000)).ToString(CultureInfo.InvariantCulture);
            return $"[{i}:a]aresample=48000,apad=whole_len={samples},atrim=end_sample={samples},asetpts=N/SR/TB[a{i}]";
        });
        sounds.AddRange(new[] { "-filter_complex", string.Join(";", filters) + ";" + string.Concat(drawn.Select((_, i) => $"[a{i}]")) + $"concat=n={drawn.Count}:v=0:a=1[out]", "-map", "[out]", "-c:a", "pcm_s16le", "-rf64", "auto", audio });

        await LinkedTasks.RunTogetherAsync(
            token => ProcessRunner.RunCheckedAsync("ffmpeg", pictures, cancellationToken: token),
            token => ProcessRunner.RunCheckedAsync("ffmpeg", sounds, cancellationToken: token),
            ct).ConfigureAwait(false);
        foreach (var d in drawn)
        {
            OutputFiles.TryDelete(d.Video);
            OutputFiles.TryDelete(d.Audio);
        }

        return (video, audio);
    }

    /// <summary>
    /// Long side of the whole photo for the scenes that bend it (planet, 3D, image effects): room for a 1.6x zoom at the output size, never more than 4K.
    /// The other scenes get what their own framing needs (<see cref="PhotoScenes"/>).
    /// (A 1080p film does not need 3840 px intermediates: at 1600 photos they were 24 GB of PNGs.)
    /// </summary>
    public static int ExportPhotoSide(OutputSettings output, string source)
    {
        var longSide = Math.Max(output.Width, output.Height);
        // 8K frames get the full 8K photo (a 4K one would be enlarged); anything smaller never needs more than 4K
        return Math.Clamp((int)Math.Ceiling(longSide * 1.6 / 64) * 64, 1920, longSide > 4096 ? 7680 : 3840);
    }

    private static string SuffixPath(string path, string suffix)
    {
        var dir = System.IO.Path.GetDirectoryName(path) ?? "";
        return System.IO.Path.Combine(dir, $"{System.IO.Path.GetFileNameWithoutExtension(path)}-{suffix}{System.IO.Path.GetExtension(path)}");
    }

    private static async Task<RenderResult> RenderFilmAsync(Project project, Film film, RenderOptions options, Action<string> log, CancellationToken ct)
    {
        var outputFull = System.IO.Path.GetFullPath(options.OutputPath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputFull)!);
        var cacheDir = System.IO.Path.GetFullPath(options.CacheDir);

        // The work folder lives under the cache (never next to the export) and is removed at the end, whatever happens.
        // A folder handed in by the caller (or kept on request) is the caller's to clean.
        var ownedWork = options.WorkDir is null;
        var workDir = System.IO.Path.GetFullPath(options.WorkDir ?? System.IO.Path.Combine(cacheDir, "work", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(workDir);
        try
        {
            return await RenderFilmCoreAsync(project, film, options, log, ct, outputFull, cacheDir, workDir).ConfigureAwait(false);
        }
        finally
        {
            if (ownedWork && !options.KeepWork)
            {
                TryDeleteDirectory(workDir);
            }
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort: the folder is under the cache, so a leftover is harmless
        }
    }

    /// <summary>Unique temporary name next to the export, keeping the extension (<c>film.1a2b3c4d.part.mp4</c>).</summary>
    public static string PartPath(string outputFull)
    {
        return OutputFiles.PartPath(outputFull);
    }

    /// <summary>A film drawn and mixed, before the last step: its silent picture and its sound in the work folder.</summary>
    /// <param name="Film">The film as it was drawn (its motion measured).</param>
    /// <param name="PreviewFiles">The frames written instead, when only those were asked for (<see cref="RenderOptions.PreviewFrames"/>).</param>
    private sealed record Drawn(Film Film, RenderPlan Plan, string Video, string Audio, RendererStats Stats, List<string> Warnings, IReadOnlyList<string>? PreviewFiles = null);

    private static async Task<RenderResult> RenderFilmCoreAsync(Project project, Film film, RenderOptions options, Action<string> log, CancellationToken ct, string outputFull, string cacheDir, string workDir)
    {
        var previewDir = System.IO.Path.GetFullPath(options.PreviewDir ?? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(outputFull)!, "review"));
        var drawn = await DrawFilmAsync(project, film, options, log, ct, cacheDir, workDir, previewDir, seconds => EnsureSpace(seconds, project.Output, options, workDir, outputFull)).ConfigureAwait(false);
        if (drawn.PreviewFiles is { } files)
        {
            return new RenderResult(film.Id, null, 0, 0, files) { Warnings = drawn.Warnings };
        }

        film = drawn.Film;
        var (plan, videoPath, audioPath) = (drawn.Plan, drawn.Video, drawn.Audio);

        // 3. mux with chapters.
        await MuxAsync(film, plan.Duration, videoPath, audioPath, options, workDir, outputFull, log, ct).ConfigureAwait(false);

        // 4. chapters.json for the Blu-ray step (next to the video, or in the work folder when only the film should land in the person's folder).
        var chaptersPath = options.ChaptersBesideVideo ? System.IO.Path.ChangeExtension(outputFull, ".chapters.json") : System.IO.Path.Combine(workDir, $"{OutputFiles.SafeName(film.Id)}.chapters.json");
        File.WriteAllText(chaptersPath, ProjectJson.Serialize(BuildChaptersFile(film, plan, outputFull)));
        log($"[{film.Id}] wrote {outputFull} and {chaptersPath}");

        if (!options.KeepWork)
        {
            foreach (var path in new[] { videoPath, audioPath })
            {
                File.Delete(path);
            }
        }

        return new RenderResult(film.Id, outputFull, drawn.Stats.Fps, drawn.Stats.Seconds, Array.Empty<string>())
        {
            WorkVideoPath = options.KeepWork ? videoPath : null,
            WorkAudioPath = options.KeepWork ? audioPath : null,
            Plan = plan,
            Warnings = drawn.Warnings,
        };
    }

    /// <summary>The picture (GPU) and the sound of a film, or only some frames of it. <paramref name="ensureRoom"/> gets its length before anything is drawn.</summary>
    private static async Task<Drawn> DrawFilmAsync(Project project, Film film, RenderOptions options, Action<string> log, CancellationToken ct, string cacheDir, string workDir, string? previewDir = null, Action<double>? ensureRoom = null)
    {
        var output = project.Output;
        film = await MotionAnalysis.PrepareAsync(film, cacheDir, ct).ConfigureAwait(false);

        // 1. frame-accurate layout, then normalise every clip to exactly the frames it needs.
        var draft = TimelineResolver.Resolve(film, output, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
        if (options.PreviewFrames <= 0)
        {
            ensureRoom?.Invoke(draft.Duration);
        }

        log($"[{film.Id}] {draft.TotalFrames} frames, {draft.Duration:F1} s, {output.Width}x{output.Height}@{output.Fps}, {film.Tracks.Visual.Count} clips");

        var assets = new Dictionary<string, NormalizedAsset>();
        var details = new Dictionary<string, PhotoDetail?>();
        var sync = new object();
        var introClip = TimelineResolver.IntroClip(film);
        var clipPairs = film.Tracks.Visual.Zip(draft.Clips.Skip(introClip is null ? 0 : 1)).Where(pair => pair.First.Kind is not (ClipKind.Map or ClipKind.Collage)).ToList();
        // The companion photo of a diptych is normalised like a scene of its own, under the key "<clip>#pair".
        clipPairs.AddRange(clipPairs.Where(pair => pair.First.Pair is not null).Select(pair => (PairLayout.CompanionAsClip(pair.First), pair.Second)).ToList());

        var done = 0;
        await Parallel.ForEachAsync(
            clipPairs,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 3, 3, 8), CancellationToken = ct },
            async (pair, token) =>
            {
                var (clip, planned) = pair;
                var (asset, detail) = clip.Kind == ClipKind.Photo
                    ? await PhotoScenes.PrepareAsync(clip, output, planned.Frames, output.Fps.Value, options, film.Id, cacheDir, log, token).ConfigureAwait(false)
                    : new PhotoScenes.Pictures(await VideoNormalizer.NormalizeAsync(clip, output, planned.Frames, cacheDir, token).ConfigureAwait(false), null);

                lock (sync)
                {
                    assets[clip.Id] = asset;
                    details[clip.Id] = detail;
                    done++;
                    if (done % 10 == 0 || done == clipPairs.Count)
                    {
                        log($"[{film.Id}] normalised {done}/{clipPairs.Count} inputs");
                    }
                }
            }).ConfigureAwait(false);

        var warnings = Warnings(film);
        foreach (var warning in warnings)
        {
            log($"[{film.Id}] {warning}");
        }

        if (introClip is { Source.Length: > 0 })
        {
            // The backdrop of the opening slide is the normalised photo of the clip that shows it: no extra work.
            assets[introClip.Id] = assets[film.Tracks.Visual.First(c => c.Kind == ClipKind.Photo && c.Source == introClip.Source).Id];
        }

        var overlayAssets = OverlayAssets.Lookup(await OverlayAssets.NormalizeAsync(film, draft, output, cacheDir, false, ct).ConfigureAwait(false));
        var depth3d = await Depth3dPolicy.BakeAsync(film, cacheDir, log, ct).ConfigureAwait(false);
        ResolvedAsset? extra(string key) => depth3d.TryGetValue(key, out var layer) ? new ResolvedAsset(layer.Path, layer.Width, layer.Height) : key.EndsWith("#pair", StringComparison.Ordinal) && assets.TryGetValue(key, out var companion) ? new ResolvedAsset(companion.Path, companion.Width, companion.Height) { Detail = details.GetValueOrDefault(key) } : overlayAssets(key);
        var plan = LutLibrary.Attach(TimelineResolver.Resolve(film, output, c => new ResolvedAsset(assets[c.Id].Path, assets[c.Id].Width, assets[c.Id].Height) { Detail = details.GetValueOrDefault(c.Id) }, extra), film);
        var planPath = System.IO.Path.Combine(workDir, $"{OutputFiles.SafeName(film.Id)}.plan.json");
        File.WriteAllText(planPath, ProjectJson.Serialize(plan));

        var renderer = RendererLocator.Find();
        if (options.PreviewFrames > 0)
        {
            Directory.CreateDirectory(previewDir!);
            var picks = options.PreviewClips.Count > 0 ? PreviewPicker.PickClips(plan, options.PreviewClips, options.PreviewFraction) : PreviewPicker.Pick(plan, options.PreviewFrames);
            var args = renderer.BaseArgs.Concat(new[] { "--plan", planPath, "--frames", string.Join(',', picks.Select(p => p.Frame)), "--frames-dir", workDir }).ToList();
            await RunRendererAsync(renderer, args, log, ct).ConfigureAwait(false);
            var files = new List<string>();
            for (var i = 0; i < picks.Count; i++)
            {
                var from = System.IO.Path.Combine(workDir, $"f{picks[i].Frame:D6}.png");
                var to = System.IO.Path.Combine(previewDir!, $"{i + 1:D2}_f{picks[i].Frame:D5}_{picks[i].Label}.png");
                File.Move(from, to, overwrite: true);
                files.Add(to);
            }

            return new Drawn(film, plan, string.Empty, string.Empty, new RendererStats(), warnings, files);
        }

        // 2. GPU render (video only) and audio mix in parallel.
        var videoPath = System.IO.Path.Combine(workDir, $"{OutputFiles.SafeName(film.Id)}.video.mp4");
        var audioPath = System.IO.Path.Combine(workDir, $"{OutputFiles.SafeName(film.Id)}.audio.wav");
        // "auto" (or a back end this machine cannot use) is resolved here, so the renderer only ever gets one that works.
        var hardware = options.Hardware is null ? null : HardwareEncoders.Resolve(options.Hardware, options.Codec);
        if (options.Hardware is not null and not "auto" && hardware is null)
        {
            log($"[{film.Id}] {options.Hardware} cannot encode {options.Codec} here; using the CPU");
        }

        List<string> RendererArgs(string? hw)
        {
            var list = renderer.BaseArgs.Concat(new[] { "--plan", planPath, "--out", videoPath, "--crf", options.Crf.ToString(CultureInfo.InvariantCulture), "--codec", options.Codec }).ToList();
            if (!string.IsNullOrEmpty(hw))
            {
                list.AddRange(new[] { "--hw", hw });
            }

            if (options.Hdr)
            {
                list.AddRange(new[] { "--hdr", "1" });
            }

            return list;
        }

        // «Separar sonido»: the scenes that ask for it get their stems made now (cached ones cost nothing); without the model they keep their sound as filmed.
        SoundStems.CacheRoot = cacheDir;
        await SoundStems.EnsureAsync(film.Tracks.Visual, cacheDir, SoundSeparators.Default, log, null, ct).ConfigureAwait(false);

        var stats = new RendererStats();
        await LinkedTasks.RunTogetherAsync(
            token => AudioMixer.MixTwoPassAsync(film, plan, audioPath, options.Loudness ?? LoudnessSpec.File, token, AudioMix.Full, log),
            token => RenderWithFallbackAsync(renderer, RendererArgs, hardware, log, token, stats),
            ct).ConfigureAwait(false);

        return new Drawn(film, plan, videoPath, audioPath, stats, warnings);
    }

    /// <summary>
    /// The last step of an export: the drawn picture and its sound into one file, with the chapters and the subtitles of <paramref name="film"/>, written beside
    /// the target and renamed over it when it is whole.
    /// </summary>
    private static async Task MuxAsync(Film film, double duration, string videoPath, string audioPath, RenderOptions options, string workDir, string outputFull, Action<string> log, CancellationToken ct)
    {
        var metaPath = System.IO.Path.Combine(workDir, $"{OutputFiles.SafeName(film.Id)}.ffmetadata");
        File.WriteAllText(metaPath, BuildFfMetadata(film, duration), new UTF8Encoding(false));
        var subtitles = await SubtitleOutput.PrepareAsync(film, duration, workDir, videoPath, outputFull, options.Codec, ct, log).ConfigureAwait(false);

        // Mux beside the target under a unique name and rename at the end: a failure never destroys an earlier export with the same name.
        var partPath = PartPath(outputFull);
        try
        {
            var passLog = System.IO.Path.Combine(workDir, $"{OutputFiles.SafeName(film.Id)}.pass");
            if (options.Share is { TwoPass: true } twoPass)
            {
                // Pass 1 of 2: only the statistics, nothing is written. Pass 2 is the mux below.
                var first = new List<string> { "-v", "error", "-y", "-i", subtitles.Video, "-an" };
                first.AddRange(twoPass.VideoArgs(1, passLog));
                first.AddRange(new[] { "-f", "null", "-" });
                await ProcessRunner.RunCheckedAsync("ffmpeg", first, cancellationToken: ct).ConfigureAwait(false);
            }

            var muxArgs = BuildMuxArgs(subtitles, audioPath, metaPath, partPath, options.Format, options.Share, passLog);
            await ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                muxArgs,
                cancellationToken: ct).ConfigureAwait(false);
            OutputFiles.Publish(partPath, outputFull);
            subtitles.PublishSidecar(outputFull);
        }
        catch (Exception ex) when (ex is not OutputKeptException)
        {
            // a failed or cancelled mux leaves nothing behind; a finished film that could not take its name is kept (OutputKeptException)
            OutputFiles.TryDelete(partPath);
            throw;
        }

        subtitles.Cleanup();
    }

    /// <summary>
    /// Refuses a render that would not fit, before anything is drawn: the renderer's video and the sound mix in the work folder, the film at its
    /// target (the high end of <see cref="ExportSizeEstimator"/>). The normalised scenes are not counted (most are usually cached already).
    /// </summary>
    /// <param name="pictures">How many times the drawn picture is in the work folder at once.</param>
    public static void EnsureSpace(double seconds, OutputSettings output, RenderOptions options, string workDir, string outputFull, int pictures = 1)
    {
        var fps = output.Fps.Value;
        var intermediate = ExportSizeEstimator.Estimate(seconds, output.Width, output.Height, fps, OutputFormats.Mp4, options.Codec, options.Crf).High;
        var mix = (long)Math.Ceiling(seconds * 48000 * 2 * 4);
        var film = ExportSizeEstimator.Estimate(seconds, output.Width, output.Height, fps, options.Format, options.Codec, options.Crf).High;
        DiskSpace.Ensure(new[] { (workDir, pictures * (intermediate + mix)), (outputFull, film) });
    }

    /// <summary>What the film asks for and this machine cannot do, as sentences for the person (empty when everything can be done).</summary>
    public static List<string> Warnings(Film film)
    {
        var warnings = new List<string>();
        if (VideoFx.UnstabilisedClips(film.Tracks.Visual).Count > 0)
        {
            warnings.Add(Localization.Loc.T("core.stabilize.unavailable"));
        }

        return warnings;
    }

    /// <summary>The ffmpeg arguments of the final mux: picture, soundtrack, chapters and (when the film has them and they are not burnt in) a subtitle track.</summary>
    public static List<string> BuildMuxArgs(SubtitleOutput subtitles, string audioPath, string metaPath, string outputFull, string format = OutputFormats.Mp4, SharePlan? share = null, string? passLog = null)
    {
        var target = OutputFormats.Find(share is null ? format : OutputFormats.Mp4);

        // The players these presets are for ignore a selectable subtitle track (and some choke on it): the sidecar .srt stays beside the file.
        var soft = share is null && subtitles.SoftSrt is not null && OutputFormats.HasSoftSubtitles(target);
        var args = new List<string> { "-v", "error", "-y", "-i", subtitles.Video, "-i", audioPath, "-i", metaPath };
        if (soft)
        {
            args.AddRange(new[] { "-i", subtitles.SoftSrt! });
        }

        args.AddRange(new[] { "-map", "0:v:0", "-map", "1:a:0" });
        if (soft)
        {
            args.AddRange(new[] { "-map", "3:s:0", "-c:s", OutputFormats.SubtitleCodec(target), "-metadata:s:s:0", $"language={subtitles.Language}", "-disposition:s:0", "default" });
        }

        args.AddRange(new[] { "-map_metadata", "2" });
        args.AddRange(OutputFormats.HasChapters(target) ? new[] { "-map_chapters", "2" } : new[] { "-map_chapters", "-1" });
        if (share is null)
        {
            args.AddRange(OutputFormats.CodecArgs(target));
        }
        else
        {
            args.AddRange(share.VideoArgs(share.TwoPass ? 2 : 0, share.TwoPass ? passLog : null));
            args.AddRange(share.AudioArgs());
            args.AddRange(new[] { "-movflags", "+faststart" });
        }

        args.AddRange(new[] { "-f", target.Muxer, outputFull });
        return args;
    }

    public static string BuildFfMetadata(Film film, double duration)
    {
        var sb = new StringBuilder();
        sb.Append(";FFMETADATA1\n");
        sb.Append("title=").Append(Escape(film.Name)).Append('\n');
        sb.Append("encoder=Muninn\n");
        var chapters = ChaptersWithin(film, duration);
        for (var i = 0; i < chapters.Count; i++)
        {
            var start = (long)Math.Round(chapters[i].Time * 1000);
            var end = (long)Math.Round((i + 1 < chapters.Count ? chapters[i + 1].Time : duration) * 1000);
            sb.Append("[CHAPTER]\nTIMEBASE=1/1000\n");
            sb.Append("START=").Append(start.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("END=").Append(Math.Max(end, start + 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("title=").Append(Escape(chapters[i].Title)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>The chapters of a film in order, without the ones at or after its end (a chapter past the end makes a dead mark on a disc and a longer file).</summary>
    public static List<Chapter> ChaptersWithin(Film film, double duration)
    {
        return FilmChapters.Of(film).Where(c => c.Time < duration - 0.5 || c.Time <= 0.001).ToList();
    }

    private static string Escape(string text)
    {
        return text.Replace("\\", "\\\\").Replace("=", "\\=").Replace(";", "\\;").Replace("#", "\\#").Replace("\n", "\\\n");
    }

    public static ChaptersFile BuildChaptersFile(Film film, RenderPlan plan, string videoPath)
    {
        var entries = ChaptersWithin(film, plan.Duration)
            .Select((c, i) => new ChapterEntry(i + 1, c.Title, c.Time, Timecode(c.Time)))
            .ToList();
        return new ChaptersFile(film.Id, film.Name, plan.Duration, plan.Fps, System.IO.Path.GetFileName(videoPath), entries);
    }

    private static string Timecode(double seconds)
    {
        var t = TimeSpan.FromMilliseconds(Math.Round(seconds * 1000));
        return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}.{t.Milliseconds:D3}";
    }

    /// <summary>Runs the renderer on the hardware encoder and, if that fails half way (driver, memory), once more on the CPU.</summary>
    private static async Task RenderWithFallbackAsync(RendererLocator.Renderer renderer, Func<string?, List<string>> args, string? hardware, Action<string> log, CancellationToken ct, RendererStats stats)
    {
        try
        {
            await RunRendererAsync(renderer, args(hardware), log, ct, stats).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (hardware is not null && !ct.IsCancellationRequested)
        {
            log($"the {hardware} encoder failed; trying again on the CPU");
            await RunRendererAsync(renderer, args(null), log, ct, stats).ConfigureAwait(false);
        }
    }

    private sealed class RendererStats
    {
        public double Fps { get; set; }
        public double Seconds { get; set; }
    }

    private static async Task RunRendererAsync(RendererLocator.Renderer renderer, List<string> args, Action<string> log, CancellationToken ct, RendererStats? stats = null)
    {
        string? reason = null;
        void Handle(string line)
        {
            if (line.StartsWith("ERROR ", StringComparison.Ordinal) || line.StartsWith("renderer process gone", StringComparison.Ordinal))
            {
                reason ??= line;
            }

            if (line.StartsWith("RENDER_STATS ", StringComparison.Ordinal) && stats is not null)
            {
                var doc = System.Text.Json.JsonDocument.Parse(line["RENDER_STATS ".Length..]);
                stats.Fps = doc.RootElement.GetProperty("fps").GetDouble();
                stats.Seconds = doc.RootElement.GetProperty("seconds").GetDouble();
            }

            log("  [renderer] " + line);
        }

        var result = await ProcessRunner.RunAsync(renderer.Executable, args, Handle, Handle, renderer.Environment, cancellationToken: ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"The renderer exited with code {result.ExitCode}{(reason is null ? string.Empty : $": {reason}")}.");
        }
    }
}

/// <summary>Picks the frames for <c>--preview-frames</c>: half evenly spaced, half in the middle of transitions.</summary>
public static class PreviewPicker
{
    public sealed record PreviewFrame(int Frame, string Label);

    /// <summary>One frame per requested clip, <paramref name="fraction"/> of the way through the clip's own (non-overlapped) time.</summary>
    public static List<PreviewFrame> PickClips(RenderPlan plan, IReadOnlyList<string> clipIds, double fraction)
    {
        var picks = new List<PreviewFrame>();
        foreach (var id in clipIds)
        {
            var clip = plan.Clips.FirstOrDefault(c => c.Id == id) ?? throw new ArgumentException($"The plan has no clip '{id}'.");
            var frame = clip.StartFrame + (int)Math.Round((clip.Frames - 1) * Math.Clamp(fraction, 0, 1));
            picks.Add(new PreviewFrame(Math.Min(frame, plan.TotalFrames - 1), $"{id}-{clip.Kind.ToString().ToLowerInvariant()}"));
        }

        return picks.OrderBy(p => p.Frame).ToList();
    }

    public static List<PreviewFrame> Pick(RenderPlan plan, int count)
    {
        var picks = new List<PreviewFrame>();
        var transitionCount = Math.Min(plan.Transitions.Count, count / 2);
        for (var i = 0; i < transitionCount; i++)
        {
            var index = (int)(((i + 0.5) * plan.Transitions.Count) / transitionCount);
            var t = plan.Transitions[Math.Min(index, plan.Transitions.Count - 1)];
            picks.Add(new PreviewFrame(t.StartFrame + (t.Frames / 2), "transition-" + t.Name));
        }

        var rest = count - picks.Count;
        for (var i = 0; i < rest; i++)
        {
            var frame = (int)(((i + 0.5) * plan.TotalFrames) / rest);
            var clip = plan.Clips.LastOrDefault(c => frame >= c.StartFrame && frame < c.StartFrame + c.Frames) ?? plan.Clips[^1];
            picks.Add(new PreviewFrame(Math.Min(frame, plan.TotalFrames - 1), $"{clip.Kind.ToString().ToLowerInvariant()}-{(clip.Fit == FitMode.ContainBlur ? "blur" : "cover")}"));
        }

        // Unique frames, in time order.
        return picks.GroupBy(p => p.Frame).Select(g => g.First()).OrderBy(p => p.Frame).ToList();
    }
}

public static class RendererLocator
{
    public sealed record Renderer(string Executable, List<string> BaseArgs, Dictionary<string, string> Environment);

    public static Renderer Find()
    {
        var root = FindRepoRoot();
        var electron = (Environment.GetEnvironmentVariable("MUNINN_ELECTRON") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_ELECTRON"))
            ?? System.IO.Path.Combine(root, "node_modules", "electron", "dist", "electron");
        var main = (Environment.GetEnvironmentVariable("MUNINN_RENDERER_MAIN") ?? Environment.GetEnvironmentVariable("PHOTOSTORY_RENDERER_MAIN"))
            ?? System.IO.Path.Combine(root, "renderer", "dist", "main.cjs");
        if (!File.Exists(electron))
        {
            throw new FileNotFoundException($"Electron not found at {electron}. Run 'npm install' in the repository root (see README).");
        }

        if (!File.Exists(main))
        {
            throw new FileNotFoundException($"Renderer bundle not found at {main}. Run 'npm run build -w renderer'.");
        }

        // --no-sandbox: the Chromium sandbox helper is not setuid in a user-space npm install.
        return new Renderer(electron, new List<string> { "--no-sandbox", main }, new Dictionary<string, string>());
    }

    public static string FindRepoRoot()
    {
        // The packaged app has no solution file: MUNINN_ROOT points at the folder that carries bluray/ and renderer/.
        var fromEnv = Environment.GetEnvironmentVariable("MUNINN_ROOT");
        if (!string.IsNullOrWhiteSpace(fromEnv) && Directory.Exists(fromEnv))
        {
            return System.IO.Path.GetFullPath(fromEnv);
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(System.IO.Path.Combine(dir.FullName, "Muninn.sln")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }
        }

        throw new DirectoryNotFoundException("Cannot locate the Muninn repository root (Muninn.sln).");
    }
}
