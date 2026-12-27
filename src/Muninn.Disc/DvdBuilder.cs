using System.Diagnostics;
using System.Globalization;
using System.Text;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using SkiaSharp;
using Muninn.Core.Localization;

namespace Muninn.Disc;

/// <summary>The programs that author a DVD-Video: dvdauthor and spumux (package <c>dvdauthor</c>) and one that writes the ISO.</summary>
public sealed record DvdTools(string DvdAuthor, string Spumux, string IsoTool, string IsoKind)
{
    public static string InstallHint => Loc.T("disc.dvd.installHint");

    /// <summary>PATH, then $MUNINN_DVDAUTHOR_DIR, then the unpacked package next to the other tools (<c>&lt;tools&gt;/dl/dvdauthor/usr/bin</c>).</summary>
    public static DvdTools? TryLocate()
    {
        var dirs = new List<string>();
        if (Environment.GetEnvironmentVariable("MUNINN_DVDAUTHOR_DIR") is { Length: > 0 } own)
        {
            dirs.Add(own);
        }

        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        var root = Muninn.Core.Platforms.PlatformPaths.ToolsRoot();
        dirs.Add(Path.Combine(root, "dl", "dvdauthor", "usr", "bin"));

        string? Find(string name)
        {
            return dirs.Select(d => Path.Combine(d, name + Muninn.Core.Platforms.Platform.ExeSuffix)).FirstOrDefault(File.Exists) ?? Muninn.Core.Platforms.ToolLocator.Find(name);
        }

        return Pick(Find);
    }

    /// <summary>
    /// The programs among those <paramref name="find"/> knows. xorriso does not count for the image: it has no <c>-dvd-video</c>, so the disc would be
    /// encoded whole to fail at its last step. Some distributions call it <c>mkisofs</c> (a link to xorriso), so the real file is what is looked at.
    /// </summary>
    public static DvdTools? Pick(Func<string, string?> find)
    {
        var author = find("dvdauthor");
        var spumux = find("spumux");
        if (author is null || spumux is null)
        {
            return null;
        }

        foreach (var (name, kind) in new[] { ("genisoimage", "genisoimage"), ("mkisofs", "genisoimage"), (Burning.MacIso.Tool, "hdiutil") })
        {
            if (find(name) is { } iso && !IsXorriso(iso))
            {
                return new DvdTools(author, spumux, iso, kind);
            }
        }

        return null;
    }

    private static bool IsXorriso(string path)
    {
        try
        {
            var real = File.ResolveLinkTarget(path, returnFinalTarget: true)?.Name ?? Path.GetFileName(path);
            return real.StartsWith("xorriso", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static DvdTools Locate()
    {
        return TryLocate() ?? throw new FileNotFoundException(InstallHint);
    }

    /// <summary>ISO command line for a DVD-Video folder (VIDEO_TS) and its arguments.</summary>
    public List<string> IsoArgs(string folder, string iso, string label)
    {
        var volume = new string(label.ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_').Take(32).ToArray());
        if (volume.Length == 0)
        {
            volume = "MUNINN";
        }

        if (IsoKind == "hdiutil")
        {
            return Burning.MacIso.Args(folder, iso, volume, "1.02");
        }

        return new List<string> { "-dvd-video", "-V", volume, "-o", iso, folder };
    }
}

/// <summary>ffmpeg arguments of the DVD streams (MPEG-2 video, AC-3 audio) and the subpicture images of the menus.</summary>
public static class DvdEncoding
{
    public const int VideoKbps = 5500;
    public const int MaxKbps = 8000;
    public const string AudioBitrate = "192k";

    public static string VideoFilter(DvdSystem system)
    {
        // Anamorphic: the picture is first fitted (and padded) into a square-pixel 16:9 frame so a film that is not 16:9 keeps its shape,
        // then squeezed into 720 columns; the player stretches it back with the 16:9 flag.
        // DVD-Video is BT.601 and players decode it as such whatever the stream says, so the BT.709 picture of the renderer is converted.
        var wide = system.Height * 16 / 9 / 2 * 2;
        return $"scale={wide}:{system.Height}:force_original_aspect_ratio=decrease:flags=lanczos,pad={wide}:{system.Height}:(ow-iw)/2:(oh-ih)/2,"
            + $"scale={system.Width}:{system.Height}:flags=lanczos:in_color_matrix=bt709:out_color_matrix=bt601:out_range=tv,"
            + $"fps={system.FrameRate},setsar={(system.Name == "pal" ? "64/45" : "32/27")},format=yuv420p";
    }

    /// <summary>The colour tags of a DVD stream: BT.601 with the primaries of the television system.</summary>
    public static string[] ColourTags(DvdSystem system)
    {
        return system.Name == "pal"
            ? new[] { "-colorspace", "bt470bg", "-color_primaries", "bt470bg", "-color_trc", "gamma28", "-color_range", "tv" }
            : new[] { "-colorspace", "smpte170m", "-color_primaries", "smpte170m", "-color_trc", "smpte170m", "-color_range", "tv" };
    }

    private static List<string> VideoCodec(DvdSystem system, int kbps, int maxKbps = MaxKbps)
    {
        return new List<string>
        {
            "-c:v", "mpeg2video", "-b:v", kbps + "k", "-maxrate", maxKbps + "k", "-minrate", "0", "-bufsize", "1835k", "-g", system.Gop.ToString(CultureInfo.InvariantCulture), "-bf", "2",
            "-aspect", "16:9", "-mpv_flags", "+strict_gop",
        }.Concat(ColourTags(system)).ToList();
    }

    /// <summary>One program stream with the film and its AC-3 tracks (<paramref name="audioInputs"/> in disc order).</summary>
    public static List<string> FilmArgs(string video, IReadOnlyList<string> audioInputs, string output, DvdSystem system, int capKbps = MaxKbps)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", video };
        foreach (var a in audioInputs)
        {
            args.AddRange(new[] { "-i", a });
        }

        args.AddRange(new[] { "-map", "0:v:0" });
        for (var i = 0; i < audioInputs.Count; i++)
        {
            args.AddRange(new[] { "-map", $"{i + 1}:a:0" });
        }

        args.AddRange(new[] { "-vf", VideoFilter(system) });
        args.AddRange(VideoCodec(system, Math.Min(VideoKbps, capKbps), Math.Min(MaxKbps, capKbps)));
        args.AddRange(new[] { "-c:a", "ac3", "-b:a", AudioBitrate, "-ar", "48000", "-ac", "2", "-f", "dvd", output });
        return args;
    }

    /// <summary>A still menu: the page picture held for a few seconds with silent AC-3 sound (some players drop a menu without an audio stream).</summary>
    public static List<string> MenuArgs(string png, string output, DvdSystem system, int seconds = 6)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-loop", "1", "-framerate", system.FrameRate, "-i", png, "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo", "-t", seconds.ToString(CultureInfo.InvariantCulture) };
        args.AddRange(new[] { "-vf", VideoFilter(system) });
        args.AddRange(VideoCodec(system, 3000));
        args.AddRange(new[] { "-c:a", "ac3", "-b:a", AudioBitrate, "-ar", "48000", "-ac", "2", "-f", "dvd", output });
        return args;
    }

    /// <summary>
    /// The three subpicture images of a page (normal, highlighted, selected) at SD size. They use at most three flat colours and no anti-aliasing,
    /// because a DVD subpicture has four colours in all. Triangles for text entries, bars for underlines.
    /// </summary>
    public static void PaintSubpictures(MenuPageDef page, DvdSystem system, string normalPng, string highlightPng, string selectPng)
    {
        var accent = SKColor.Parse(page.Theme?.Highlight ?? ObdaProject.Accent);
        Save(normalPng, system, page, SKColors.Transparent);
        Save(highlightPng, system, page, accent);
        Save(selectPng, system, page, new SKColor(255, 255, 255));
    }

    private static void Save(string path, DvdSystem system, MenuPageDef page, SKColor colour)
    {
        using var bitmap = new SKBitmap(system.Width, system.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            if (colour.Alpha > 0)
            {
                using var paint = new SKPaint { Color = colour, IsAntialias = false, Style = SKPaintStyle.Fill };
                foreach (var b in page.Buttons)
                {
                    var r = DvdAuthoring.SdRect(b.Rect, page.Shape, system);
                    if (page.Shape == MenuButtonShape.Line)
                    {
                        canvas.DrawRect(new SKRect(r.X0, r.Y0, r.X1, r.Y1), paint);
                    }
                    else
                    {
                        using var triangle = new SKPath();
                        triangle.MoveTo(r.X0, r.Y0);
                        triangle.LineTo(r.X0, r.Y1);
                        triangle.LineTo(r.X1, (r.Y0 + r.Y1) / 2f);
                        triangle.Close();
                        canvas.DrawPath(triangle, paint);
                    }
                }
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}

/// <summary>Films -> a DVD-Video ISO: render, MPEG-2 encode, menu pictures with highlights (spumux), dvdauthor, ISO.</summary>
public static class DvdBuilder
{
    public static async Task<DiscResult> BuildAsync(IReadOnlyList<DiscBuilder.FilmSource> sources, DiscOptions options, Action<string> log, CancellationToken ct)
    {
        var tools = DvdTools.Locate();
        var total = Stopwatch.StartNew();
        var system = DvdSystem.Parse(options.DvdSystem, sources[0].Project.Output.Fps);
        var isoPath = Path.GetFullPath(options.OutputIso);
        var work = Path.GetFullPath(options.WorkDirectory ?? Path.Combine(Path.GetDirectoryName(isoPath)!, "disc-work"));
        Directory.CreateDirectory(work);
        var title = options.Title ?? sources[0].Project.Name;
        log($"[dvd] {system.Name.ToUpperInvariant()} {system.Width}x{system.Height}, 16:9 anamorphic, {sources.Count} film(s)");

        var plan = DiscBuilder.PlanFor(sources, options with { Format = DiscFormat.Dvd });
        log($"[disc] {plan.Media.Name}: video budget {plan.BudgetKbps / 1000.0:F1} Mbit/s, cap {plan.CapKbps / 1000.0:F1} Mbit/s");
        if (!plan.Fits)
        {
            throw new DiscDoesNotFitException(plan.Bytes, plan.Media);
        }

        options = options with { VideoCapKbps = plan.CapKbps };
        DiscBuilder.EnsureSpace(sources, options with { Format = DiscFormat.Dvd }, plan, work, isoPath);
        double renderSeconds = 0;
        double encodeSeconds = 0;
        var films = new List<DiscFilm>();
        for (var i = 0; i < sources.Count; i++)
        {
            var (film, render, encode) = await PrepareFilmAsync(sources[i], $"film{i + 1}", work, system, options, log, ct).ConfigureAwait(false);
            films.Add(film);
            renderSeconds += render;
            encodeSeconds += encode;
        }

        // ---- menus ----
        var watch = Stopwatch.StartNew();
        var spec = new DiscSpec(title, films);
        var theme = MenuThemes.FindOrDefault(options.Menu?.Template);
        var custom = await DiscBuilder.ResolveCustomizationAsync(options.Menu ?? new MenuCustomization(), theme, options.CacheDir, ct).ConfigureAwait(false);
        var warnings = new List<string>();
        if (custom.Animated)
        {
            warnings.Add(Loc.T("disc.dvd.staticMenu"));
        }

        var menus = MenuLayout.Build(spec, films.ToDictionary(f => f.Id, f => f.Id), films.Count > 1 ? films[0].Id + "_all" : null, theme, custom);
        var menuDir = Path.Combine(work, "dvd-menus");
        if (Directory.Exists(menuDir))
        {
            Directory.Delete(menuDir, true);
        }

        Directory.CreateDirectory(menuDir);
        var env = new Dictionary<string, string> { ["VIDEO_FORMAT"] = system.VideoFormat };
        var menuMpgs = new Dictionary<string, string>();
        var painted = new List<MenuPageDef>();
        using (var painter = new MenuPainter(options.Font))
        {
            foreach (var page in menus.All())
            {
                var png = painter.Paint(page, Path.Combine(menuDir, page.Id + ".png"));
                painted.Add(page with { BackgroundPng = png });
                var plain = Path.Combine(menuDir, page.Id + ".mpg");
                await ProcessRunner.RunCheckedAsync("ffmpeg", DvdEncoding.MenuArgs(png, plain, system), cancellationToken: ct).ConfigureAwait(false);
                var normal = Path.Combine(menuDir, page.Id + "_n.png");
                var highlight = Path.Combine(menuDir, page.Id + "_h.png");
                var select = Path.Combine(menuDir, page.Id + "_s.png");
                DvdEncoding.PaintSubpictures(page, system, normal, highlight, select);
                var xml = Path.Combine(menuDir, page.Id + "_spu.xml");
                File.WriteAllText(xml, DvdAuthoring.SpumuxXml(page, system, highlight, select, normal), new UTF8Encoding(false));
                var withButtons = Path.Combine(menuDir, page.Id + "_btn.mpg");
                await RunSpumuxAsync(tools, xml, plain, withButtons, env, ct).ConfigureAwait(false);
                menuMpgs[page.Id] = withButtons;
            }
        }

        var menuSeconds = watch.Elapsed.TotalSeconds;
        log($"[menus] {painted.Count} pages rendered in {menuSeconds:F1} s");

        // ---- authoring ----
        watch.Restart();
        var estimate = DiscSizing.EstimateDiscBytes(films.Select(f => new FileInfo(f.VideoStream).Length).ToList(), DiscFormat.Dvd);
        var explicitMedia = options.DiscSize is not null;
        var media = plan.Media;
        DiscBudget.EnsureFits(DiscFormat.Dvd, films.Select(f => new FileInfo(f.VideoStream).Length).ToList(), media);
        if (plan.Warning is not null)
        {
            warnings.Add(plan.Warning);
        }

        warnings.AddRange(DiscSizing.Warnings(DiscFormat.Dvd, estimate, media, explicitMedia));
        warnings.AddRange(DiscBuilder.FilmWarnings(sources));
        log($"[disc] streams about {estimate / 1_000_000.0:F0} MB -> {media.Name}");
        var folder = Path.Combine(work, "dvd");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        var painters = new MenuSet(painted[0], painted.Where(p => p.Id.StartsWith("menu_chapters", StringComparison.Ordinal)).ToList(), painted.FirstOrDefault(p => p.Id == MenuLayout.AudioId));
        var xmlPath = Path.Combine(work, "dvd.xml");
        File.WriteAllText(xmlPath, DvdAuthoring.Build(spec, painters, system, menuMpgs, films.ToDictionary(f => f.Id, f => f.VideoStream), folder), new UTF8Encoding(false));
        var authored = await ProcessRunner.RunAsync(tools.DvdAuthor, new[] { "-x", xmlPath }, l => log("  [dvdauthor] " + l.Trim()), null, env, cancellationToken: ct).ConfigureAwait(false);
        if (authored.ExitCode != 0 || !Directory.Exists(Path.Combine(folder, "VIDEO_TS")))
        {
            throw new InvalidOperationException($"dvdauthor failed with code {authored.ExitCode}:\n{authored.StdErr}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(isoPath)!);

        // AUDIO_TS must exist for the volume to be a DVD-Video; dvdauthor writes it.
        // The image is written beside the target and renamed at the end: a cancel or a tool failure never leaves a truncated x.iso, nor
        // deletes the earlier good one.
        var partIso = OutputFiles.PartPath(isoPath);
        try
        {
            await ProcessRunner.RunCheckedAsync(tools.IsoTool, tools.IsoArgs(folder, partIso, title), cancellationToken: ct).ConfigureAwait(false);
            Burning.MacIso.Finish(partIso);
            OutputFiles.Publish(partIso, isoPath);
        }
        catch (Exception ex) when (ex is not OutputKeptException)
        {
            OutputFiles.TryDelete(partIso);
            OutputFiles.TryDelete(partIso + ".iso");
            throw;
        }

        var authoringSeconds = watch.Elapsed.TotalSeconds;
        log($"[disc] {isoPath} ({new FileInfo(isoPath).Length / 1_000_000.0:F0} MB) in {authoringSeconds:F1} s");

        // ---- verification: a software player (libdvdnav) walks the menus ----
        watch.Restart();
        var problems = new List<string>();
        var menusWalked = false;
        if (options.Verify)
        {
            var walked = await DvdVerifier.RunAsync(isoPath, spec, painters, log, ct).ConfigureAwait(false);
            problems.AddRange(walked.Problems);
            menusWalked = walked.NotRun is null;
            if (!menusWalked && DvdVerifier.NotWalkedWarning(Muninn.Core.Platforms.Platform.Current) is { } warning)
            {
                // the disc is made; only walking its menus was not possible
                warnings.Add(warning);
            }
        }

        var verifySeconds = watch.Elapsed.TotalSeconds;
        DiscBuilder.CleanUp(options.CleanWork ? new[] { work } : new[] { folder, menuDir }, log);

        return new DiscResult(isoPath, new FileInfo(isoPath).Length, films, painters, null, new List<ClickResult>(), problems, new DiscTimings(renderSeconds, encodeSeconds, menuSeconds, authoringSeconds, verifySeconds, total.Elapsed.TotalSeconds), DiscFormat.Dvd, media, warnings, menusWalked);
    }

    private static async Task RunSpumuxAsync(DvdTools tools, string xml, string input, string output, Dictionary<string, string> env, CancellationToken ct)
    {
        var info = new ProcessStartInfo(tools.Spumux) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("-m");
        info.ArgumentList.Add("dvd");
        info.ArgumentList.Add("-s");
        info.ArgumentList.Add("0");
        info.ArgumentList.Add(xml);
        foreach (var (k, v) in env)
        {
            info.Environment[k] = v;
        }

        using var process = Muninn.Core.Processing.ChildProcesses.Start(info) ?? throw new InvalidOperationException("Cannot start spumux.");
        var stderr = process.StandardError.ReadToEndAsync(ct);
        var copyOut = Task.Run(async () =>
        {
            await using var file = File.Create(output);
            await process.StandardOutput.BaseStream.CopyToAsync(file, ct).ConfigureAwait(false);
        }, ct);
        await using (var source = File.OpenRead(input))
        {
            await source.CopyToAsync(process.StandardInput.BaseStream, ct).ConfigureAwait(false);
        }

        process.StandardInput.Close();
        await copyOut.ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        var text = await stderr.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"spumux failed with code {process.ExitCode}:\n{text}");
        }
    }

    private static async Task<(DiscFilm Film, double RenderSeconds, double EncodeSeconds)> PrepareFilmAsync(DiscBuilder.FilmSource source, string id, string work, DvdSystem system, DiscOptions options, Action<string> log, CancellationToken ct)
    {
        var (project, film) = source;
        var key = DiscBuilder.StreamKey(project, film, options with { Format = DiscFormat.Dvd });
        var (dir, _) = DiscBuilder.StreamDir(options, work, id, key);
        var metaPath = Path.Combine(dir, "meta.txt");
        var chapters = DiscBuilder.DiscChapters(film, PreviewBuilder.SourcePlan(film, project.Output).Duration);
        var mpg = Path.Combine(dir, id + ".mpg");
        double renderSeconds = 0;
        double encodeSeconds = 0;
        double duration;
        bool hasOriginal;
        if (!options.Rebuild && File.Exists(metaPath))
        {
            log($"[{id}] reusing the encode of '{film.Name}' ({Path.GetFileName(dir)})");
            var parts = File.ReadAllText(metaPath).Split('|');
            duration = double.Parse(parts[0], CultureInfo.InvariantCulture);
            hasOriginal = parts[1] == "1";
            DiscBuilder.Touch(dir);
        }
        else
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }

            Directory.CreateDirectory(dir);
            var renderDir = Path.Combine(dir, "render");
            var watch = Stopwatch.StartNew();
            log($"[{id}] rendering '{film.Name}' ({project.Output.Width}x{project.Output.Height} @ {project.Output.Fps}) -> DVD {system.Name.ToUpperInvariant()}");
            var results = await RenderPipeline.RenderAsync(
                project,
                new RenderOptions
                {
                    OutputPath = Path.Combine(dir, "film.mp4"),
                    CacheDir = options.CacheDir,
                    WorkDir = renderDir,
                    Hardware = options.Hardware,
                    Crf = options.Crf,
                    FilmId = film.Id,
                    KeepWork = true,
                    Loudness = LoudnessSpec.Disc,
                },
                m => log("  " + m),
                ct).ConfigureAwait(false);
            var render = results[0];
            var plan = render.Plan ?? throw new InvalidOperationException("The renderer returned no plan.");
            renderSeconds = watch.Elapsed.TotalSeconds;

            watch.Restart();
            hasOriginal = AudioMixer.HasOriginalSound(film);
            var inputs = new List<string> { render.WorkAudioPath! };
            if (hasOriginal)
            {
                var original = Path.Combine(renderDir, "original.wav");
                await AudioMixer.MixTwoPassAsync(film, plan, original, LoudnessSpec.Disc, ct, AudioMix.OriginalOnly, m => log("  " + m)).ConfigureAwait(false);
                inputs.Add(original);
            }

            await ProcessRunner.RunCheckedAsync("ffmpeg", DvdEncoding.FilmArgs(render.WorkVideoPath!, inputs, mpg, system, options.VideoCapKbps ?? DvdEncoding.MaxKbps), cancellationToken: ct).ConfigureAwait(false);
            await DiscBuilder.Still(Path.Combine(dir, "film.mp4"), DiscBuilder.StillTime(plan, plan.Duration * 0.35), 1920, 1080, Path.Combine(dir, "background.jpg"), ct).ConfigureAwait(false);
            for (var c = 0; c < chapters.Count; c++)
            {
                await DiscBuilder.Still(Path.Combine(dir, "film.mp4"), DiscBuilder.StillTime(plan, chapters[c]), 480, 270, Path.Combine(dir, $"chapter{c + 1}.jpg"), ct).ConfigureAwait(false);
            }

            duration = plan.Duration;
            encodeSeconds = watch.Elapsed.TotalSeconds;
            // written last and atomically: it says the encode is complete
            var metaPart = CacheFile.TempPath(metaPath);
            File.WriteAllText(metaPart, string.Create(CultureInfo.InvariantCulture, $"{duration}|{(hasOriginal ? 1 : 0)}"));
            File.Move(metaPart, metaPath, overwrite: true);
            DiscBuilder.CleanUp(new[] { renderDir }, log);
            OutputFiles.TryDelete(Path.Combine(dir, "film.mp4"));
            log($"[{id}] encoded in {encodeSeconds:F1} s (render {renderSeconds:F1} s)");
        }

        var audio = new List<DiscAudioTrack> { new($"{id}_a1", mpg, DiscAudioTrack.DefaultLanguage, hasOriginal ? Loc.T("disc.audio.withMusic") : Loc.T("disc.audio.music")) };
        if (hasOriginal)
        {
            audio.Add(new DiscAudioTrack($"{id}_a2", mpg, DiscAudioTrack.DefaultLanguage, Loc.T("disc.audio.original")));
        }

        var discFilm = new DiscFilm
        {
            Id = id,
            Title = film.Name,
            Duration = duration,
            Format = BluRayEncoding.ChooseFormat(project.Output.Fps),
            VideoStream = mpg,
            Audio = audio,
            Chapters = chapters,
            BackgroundFrame = Path.Combine(dir, "background.jpg"),
            ChapterThumbnails = chapters.Select((_, c) => Path.Combine(dir, $"chapter{c + 1}.jpg")).ToList(),
        };
        return (discFilm, renderSeconds, encodeSeconds);
    }
}
