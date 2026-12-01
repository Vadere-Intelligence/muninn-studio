using System.CommandLine;
using System.Diagnostics;
using Photostory.Core.Beats;
using Photostory.Core.Directing;
using Photostory.Core.Media;
using Photostory.Core.Model;
using Photostory.Core.Pipeline;

namespace Photostory.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var root = new RootCommand("Photostory: turn photos, videos and music into a film.");
        root.Subcommands.Add(BuildAuto());
        root.Subcommands.Add(BuildRender());
        root.Subcommands.Add(BuildTransitions());
        var parse = root.Parse(args);
        return await parse.InvokeAsync().ConfigureAwait(false);
    }

    private static Command BuildAuto()
    {
        var media = new Option<string>("--media") { Description = "Folder with photos and videos (searched recursively).", Required = true };
        var music = new Option<string[]>("--music") { Description = "One or more songs, played in this order.", Required = true, AllowMultipleArgumentsPerToken = true };
        var beats = new Option<string[]>("--beats") { Description = "Beat analysis JSON per song (same order as --music).", AllowMultipleArgumentsPerToken = true };
        var seed = new Option<long>("--seed") { Description = "Random seed (same seed = same project).", DefaultValueFactory = _ => 1 };
        var style = new Option<string>("--style") { Description = "soft | travel | energetic", DefaultValueFactory = _ => "soft" };
        var fps = new Option<string>("--fps") { Description = "25, 24, 30, 23.976 or a fraction such as 24000/1001.", DefaultValueFactory = _ => "25" };
        var width = new Option<int>("--width") { DefaultValueFactory = _ => 1920 };
        var height = new Option<int>("--height") { DefaultValueFactory = _ => 1080 };
        var project = new Option<string>("--project") { Description = "Where to write the project JSON.", DefaultValueFactory = _ => "out/project.json" };
        var target = new Option<double?>("--target-duration") { Description = "Wanted film length in seconds (songs are trimmed on a downbeat). Default: full songs." };
        var render = new Option<string?>("--render") { Description = "Also render the film to this MP4." };
        var hw = new Option<string?>("--hw") { Description = "Hardware encoder: vaapi | nvenc (default: libx264)." };
        var cache = new Option<string>("--cache") { Description = "Cache folder for normalised inputs.", DefaultValueFactory = _ => "cache" };
        var previewFrames = new Option<int>("--preview-frames") { Description = "Dump N PNG frames to review/ instead of rendering the film.", DefaultValueFactory = _ => 0 };
        var cards = new Option<bool>("--chapter-titles") { Description = "Show a title card at the start of every song." };
        var lockFrom = new Option<string?>("--lock-from") { Description = "Previous project JSON: its locked clips and transitions are kept." };
        var name = new Option<string>("--name") { Description = "Project and film name.", DefaultValueFactory = _ => "Photostory" };

        var cmd = new Command("auto", "Create a project automatically (director) and optionally render it.");
        foreach (Option o in new Option[] { media, music, beats, seed, style, fps, width, height, project, target, render, hw, cache, previewFrames, cards, lockFrom, name })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var cacheDir = parse.GetValue(cache)!;
            var mediaDir = parse.GetValue(media)!;
            var songFiles = parse.GetValue(music)!;
            var beatFiles = parse.GetValue(beats) ?? Array.Empty<string>();

            Console.WriteLine($"Probing media in {mediaDir} ...");
            var files = MediaProbe.FindMedia(mediaDir).ToList();
            if (files.Count == 0)
            {
                Console.Error.WriteLine("No photos or videos found.");
                return 2;
            }

            var probed = new ProbedMedia[files.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, async (i, token) =>
            {
                probed[i] = await MediaProbe.ProbeAsync(files[i], cacheDir, token).ConfigureAwait(false);
            }).ConfigureAwait(false);
            var items = probed.Select(MediaProbe.ToMediaItem).ToList();
            Console.WriteLine($"  {items.Count(i => i.Kind == ClipKind.Photo)} photos, {items.Count(i => i.Kind == ClipKind.Video)} videos");

            var songs = new List<SongInput>();
            for (var i = 0; i < songFiles.Length; i++)
            {
                var file = Path.GetFullPath(songFiles[i]);
                var duration = await MediaProbe.ProbeAudioDurationAsync(file, ct).ConfigureAwait(false);
                BeatAnalysis? analysis = i < beatFiles.Length ? BeatAnalysis.Load(beatFiles[i]) : null;
                if (analysis is null)
                {
                    Console.WriteLine($"  no beat analysis for {Path.GetFileName(file)}: using the 100 BPM 4/4 fallback grid");
                }

                songs.Add(new SongInput(file, duration, analysis));
            }

            var output = new OutputSettings { Width = parse.GetValue(width), Height = parse.GetValue(height), Fps = Fps.Parse(parse.GetValue(fps)!) };
            var options = new DirectorOptions
            {
                Seed = parse.GetValue(seed),
                Style = parse.GetValue(style)!,
                Output = output,
                TargetDuration = parse.GetValue(target),
                ChapterCards = parse.GetValue(cards),
                ProjectName = parse.GetValue(name)!,
                FilmName = parse.GetValue(name)!,
            };
            var previousPath = parse.GetValue(lockFrom);
            var previous = previousPath is null ? null : Project.Load(previousPath);
            var result = Director.Generate(items, songs, options, previous);
            var projectPath = parse.GetValue(project)!;
            result.Save(projectPath);
            var film = result.Films[0];
            Console.WriteLine($"Project written to {projectPath}: {film.Tracks.Visual.Count} clips, {film.Chapters.Count} chapters, {Photostory.Core.Timeline.TimelineResolver.TotalDuration(film):F1} s");

            var outPath = parse.GetValue(render);
            var previews = parse.GetValue(previewFrames);
            if (outPath is not null || previews > 0)
            {
                return await RenderAsync(result, outPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, "film.mp4"), parse.GetValue(hw), cacheDir, null, previews, null, 18, false, ct).ConfigureAwait(false);
            }

            return 0;
        });
        return cmd;
    }

    private static Command BuildRender()
    {
        var projectArg = new Argument<string>("project") { Description = "Project JSON written by 'auto'." };
        var output = new Option<string>("--out") { Description = "Output MP4.", DefaultValueFactory = _ => "out/film.mp4" };
        var hw = new Option<string?>("--hw") { Description = "Hardware encoder: vaapi | nvenc (default: libx264)." };
        var cache = new Option<string>("--cache") { Description = "Cache folder for normalised inputs.", DefaultValueFactory = _ => "cache" };
        var film = new Option<string?>("--film") { Description = "Render only this film id." };
        var previewFrames = new Option<int>("--preview-frames") { Description = "Dump N PNG frames instead of rendering the film.", DefaultValueFactory = _ => 0 };
        var previewDir = new Option<string?>("--preview-dir") { Description = "Folder for the PNG frames (default: <out folder>/review)." };
        var crf = new Option<int>("--crf") { DefaultValueFactory = _ => 18 };
        var keep = new Option<bool>("--keep-work") { Description = "Keep the intermediate video/audio files." };

        var cmd = new Command("render", "Render a project to MP4 (+ chapters.json).");
        cmd.Arguments.Add(projectArg);
        foreach (Option o in new Option[] { output, hw, cache, film, previewFrames, previewDir, crf, keep })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var project = Project.Load(parse.GetValue(projectArg)!);
            return await RenderAsync(project, parse.GetValue(output)!, parse.GetValue(hw), parse.GetValue(cache)!, parse.GetValue(film), parse.GetValue(previewFrames), parse.GetValue(previewDir), parse.GetValue(crf), parse.GetValue(keep), ct).ConfigureAwait(false);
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

    private static async Task<int> RenderAsync(Project project, string outPath, string? hw, string cacheDir, string? filmId, int previewFrames, string? previewDir, int crf, bool keepWork, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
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
