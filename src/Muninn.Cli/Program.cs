using System.CommandLine;
using System.Diagnostics;
using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Muninn.Core.Looks.PhotoEnhancers.Default = new Muninn.Analysis.Enhance.RealEsrganUpscaler();
        Muninn.Core.Looks.PhotoRestorers.Default = new Muninn.Analysis.Enhance.FaceRestorer();
        Muninn.Core.Looks.PhotoColorizers.Default = new Muninn.Analysis.Enhance.DdColorizer();
        Muninn.Core.Looks.PhotoStylizers.Default = new Muninn.Analysis.Style.OnnxStylizer();
        Muninn.Core.Looks.PhotoErasers.Default = new Muninn.Analysis.Erase.LamaEraser();
        Muninn.Core.Looks.PhotoDetailers.Default = new Muninn.Analysis.Erase.PhotoDetailer();
        Muninn.Core.Looks.PhotoDepth3ds.Default = new Muninn.Analysis.Depth.Depth3dBaker();
        Muninn.Core.Looks.PhotoRetouchers.Default = new Muninn.Analysis.Retouch.PhotoRetoucher();
        Muninn.Core.Media.MotionInterpolation.Current = new Muninn.Analysis.Video.RifeInterpolator();
        Muninn.Core.Media.SoundSeparators.Default = new Muninn.Analysis.Audio.DemucsSeparator();
        var root = new RootCommand("Muninn: turn photos, videos and music into a film.");
        var lang = new Option<string?>("--lang") { Description = "Language of the texts written into the film and the disc (en | es). Default: MUNINN_LANG, else the system language.", Recursive = true };
        lang.AcceptOnlyFromAmong("en", "es");
        root.Options.Add(lang);
        root.Subcommands.Add(AutoCommand.Build());
        foreach (var command in AnalysisCommands.Build())
        {
            root.Subcommands.Add(command);
        }

        root.Subcommands.Add(DiscCommand.Build());
        root.Subcommands.Add(ArtworkCommand.Build());
        root.Subcommands.Add(RetimeCommand.Build());
        root.Subcommands.Add(EraseCommand.Build());
        root.Subcommands.Add(Depth3dCommand.Build());
        root.Subcommands.Add(RetouchCommand.Build());
        root.Subcommands.Add(SelectCommand.Build());
        root.Subcommands.Add(PerspectiveCommand.Build());
        root.Subcommands.Add(VideoEraseCommand.Build());
        root.Subcommands.Add(HighlightsCommand.Build());
        foreach (var command in VideoCommand.Build())
        {
            root.Subcommands.Add(command);
        }

        foreach (var command in FaceCommands.Build())
        {
            root.Subcommands.Add(command);
        }

        root.Subcommands.Add(BuildRender());
        foreach (var command in AudioCommands.Build())
        {
            root.Subcommands.Add(command);
        }

        root.Subcommands.Add(SeparateCommand.Build());
        root.Subcommands.Add(BuildTransitions());
        var parse = root.Parse(args);
        // credits, chapter texts, disc menus and scan names follow the person's language, as in the app
        Muninn.Core.Localization.Loc.Current = Muninn.Core.Localization.Loc.FromEnvironment(parse.GetValue(lang), Environment.GetEnvironmentVariable, System.Globalization.CultureInfo.CurrentUICulture);
        try
        {
            return await parse.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("muninn: cancelled.");
            return 130;
        }
        catch (Exception ex)
        {
            // one readable line instead of a stack trace; MUNINN_DEBUG=1 shows the whole exception
            Console.Error.WriteLine($"muninn: {Describe(ex)}");
            if (Environment.GetEnvironmentVariable("MUNINN_DEBUG") == "1")
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }

    /// <summary>The first line of what went wrong, with the ffmpeg error output when a tool failed.</summary>
    internal static string Describe(Exception ex)
    {
        while (ex is AggregateException { InnerExceptions.Count: 1 } a)
        {
            ex = a.InnerExceptions[0];
        }

        return ex switch
        {
            Muninn.Core.Processing.ToolFailedException tool => $"{tool.Message}\n  {tool.Command}",
            FileNotFoundException f when f.FileName is not null => $"file not found: {f.FileName}",
            _ => ex.Message.Split('\n')[0],
        };
    }

    private static Command BuildRender()
    {
        var projectArg = new Argument<string>("project") { Description = "Project JSON written by 'auto'." };
        var output = new Option<string>("--out") { Description = "Output MP4.", DefaultValueFactory = _ => "out/film.mp4" };
        var hw = new Option<string?>("--hw") { Description = "Hardware encoder: auto | nvenc | vaapi | qsv | amf | videotoolbox | none (default: software, libx264)." };
        hw.AcceptOnlyFromAmong("auto", "none", "software", "nvenc", "vaapi", "qsv", "amf", "videotoolbox");
        var cache = new Option<string>("--cache") { Description = "Cache folder for normalised inputs.", DefaultValueFactory = _ => "cache" };
        var film = new Option<string?>("--film") { Description = "Render only this film id." };
        var previewFrames = new Option<int>("--preview-frames") { Description = "Dump N PNG frames instead of rendering the film.", DefaultValueFactory = _ => 0 };
        var previewDir = new Option<string?>("--preview-dir") { Description = "Folder for the PNG frames (default: <out folder>/review)." };
        var previewClips = new Option<string[]>("--preview-clips") { Description = "Clip ids (e.g. c006 c014): dump one frame of each instead of evenly spaced frames.", AllowMultipleArgumentsPerToken = true };
        var previewFraction = new Option<double>("--preview-fraction") { Description = "Where in the clip the --preview-clips frame is taken (0..1).", DefaultValueFactory = _ => 0.5 };
        var crf = new Option<int>("--crf") { DefaultValueFactory = _ => 18 };
        var resolution = new Option<string?>("--resolution") { Description = "Render at another size than the project's: 720p | 1080p | 2160p (4k) | WIDTHxHEIGHT." };
        var keep = new Option<bool>("--keep-work") { Description = "Keep the intermediate video/audio files." };

        var cmd = new Command("render", "Render a project to MP4 (+ chapters.json).");
        cmd.Arguments.Add(projectArg);
        foreach (Option o in new Option[] { output, hw, cache, film, previewFrames, previewDir, previewClips, previewFraction, crf, resolution, keep })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var project = Retimer.Settle(Project.Load(parse.GetValue(projectArg)!));
            project = await Muninn.Analysis.Faces.FaceBlurWorkflow.EnsureAsync(project, parse.GetValue(cache)!, ct).ConfigureAwait(false);
            if (parse.GetValue(resolution) is { Length: > 0 } size)
            {
                project = project with { Output = project.Output.WithResolution(size) };
            }

            var clipIds = parse.GetValue(previewClips) ?? Array.Empty<string>();
            var frames = clipIds.Length > 0 && parse.GetValue(previewFrames) == 0 ? clipIds.Length : parse.GetValue(previewFrames);
            return await RenderAsync(project, parse.GetValue(output)!, parse.GetValue(hw), parse.GetValue(cache)!, parse.GetValue(film), frames, parse.GetValue(previewDir), parse.GetValue(crf), parse.GetValue(keep), ct, clipIds, parse.GetValue(previewFraction)).ConfigureAwait(false);
        });
        return cmd;
    }

    private static Command BuildTransitions()
    {
        var excluded = new Option<bool>("--excluded") { Description = "Also list the excluded transitions and why." };
        var cmd = new Command("transitions", "List the available transitions.");
        cmd.Options.Add(excluded);
        cmd.SetAction(parse =>
        {
            var catalog = TransitionCatalog.Default;
            Console.WriteLine($"{catalog.All.Count} transitions ({catalog.Source}):");
            foreach (var t in catalog.All)
            {
                var ps = t.Params.Count == 0 ? "" : "  params: " + string.Join(", ", t.Params.Select(p => $"{p.Key}:{p.Value.Type}"));
                Console.WriteLine($"  {t.Name,-26} {t.License,-14} [{string.Join(',', t.Tags)}]{ps}");
            }

            if (parse.GetValue(excluded))
            {
                Console.WriteLine($"\n{catalog.Excluded.Count} excluded:");
                foreach (var e in catalog.Excluded)
                {
                    Console.WriteLine($"  {e.Name}: {e.Reason}");
                }
            }
        });
        return cmd;
    }

    internal static async Task<int> RenderAsync(Project project, string outPath, string? hw, string cacheDir, string? filmId, int previewFrames, string? previewDir, int crf, bool keepWork, CancellationToken ct, IReadOnlyList<string>? previewClips = null, double previewFraction = 0.5)
    {
        var watch = Stopwatch.StartNew();
        foreach (var f in project.Films.Where(f => filmId is null || f.Id == filmId))
        {
            var music = f.Tracks.Audio.FirstOrDefault(t => t.Kind == AudioTrackKind.Music && t.Songs.Count > 0);
            if (music is not null)
            {
                var musicLength = music.Songs.Sum(s => s.Duration) - ((music.Songs.Count - 1) * music.Crossfade);
                var filmLength = Muninn.Core.Timeline.TimelineResolver.TotalDuration(f);
                if (Math.Abs(musicLength - filmLength) > 1.0)
                {
                    Console.WriteLine($"warning: {f.Id} lasts {filmLength:F1} s but its music {musicLength:F1} s; run 'muninn retime' to fit them (clip lengths are rendered as written).");
                }
            }
        }

        var options = new RenderOptions
        {
            OutputPath = outPath,
            Hardware = hw,
            CacheDir = cacheDir,
            FilmId = filmId,
            PreviewFrames = previewFrames,
            PreviewDir = previewDir,
            Crf = crf,
            KeepWork = keepWork,
            PreviewClips = previewClips ?? Array.Empty<string>(),
            PreviewFraction = previewFraction,
        };
        var results = await RenderPipeline.RenderAsync(project, options, Console.WriteLine, ct).ConfigureAwait(false);
        foreach (var r in results)
        {
            if (r.PreviewFiles.Count > 0)
            {
                Console.WriteLine($"Preview frames of {r.FilmId}:");
                foreach (var f in r.PreviewFiles)
                {
                    Console.WriteLine("  " + f);
                }
            }
            else
            {
                Console.WriteLine($"Rendered {r.FilmId}: {r.VideoPath}  (GPU render {r.RenderFps:F1} fps, {r.RenderSeconds:F1} s)");
            }
        }

        Console.WriteLine($"Total time {watch.Elapsed.TotalSeconds:F1} s");
        return 0;
    }
}
