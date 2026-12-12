using System.CommandLine;
using System.Diagnostics;
using System.Text.Json;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Runtime;
using CoreBeats = Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Cli;

/// <summary><c>muninn auto</c>: library + songs -> project (director, with local AI) -> optional render.</summary>
public static class AutoCommand
{
    public static Command Build()
    {
        var media = new Option<string>("--media") { Description = "Folder with photos and videos (searched recursively; work/ and hidden folders are skipped).", Required = true };
        var music = new Option<string[]>("--music") { Description = "One or more songs, played in this order.", Required = true, AllowMultipleArgumentsPerToken = true };
        var beats = new Option<string[]>("--beats") { Description = "Beat analysis JSON per song (same order as --music). Default: ONNX beat analysis (beat_this), cached.", AllowMultipleArgumentsPerToken = true };
        var seed = new Option<long>("--seed") { Description = "Random seed (same seed = same project).", DefaultValueFactory = _ => 1 };
        var style = new Option<string>("--style") { Description = "soft | travel | energetic", DefaultValueFactory = _ => "soft" };
        var fps = new Option<string>("--fps") { Description = "25, 24, 30, 23.976 or a fraction such as 24000/1001.", DefaultValueFactory = _ => "25" };
        var width = new Option<int>("--width") { DefaultValueFactory = _ => 1920 };
        var height = new Option<int>("--height") { DefaultValueFactory = _ => 1080 };
        var resolution = new Option<string?>("--resolution") { Description = "720p | 1080p | 2160p (4k) | WIDTHxHEIGHT; replaces --width/--height." };
        var project = new Option<string>("--project") { Description = "Where to write the project JSON.", DefaultValueFactory = _ => "out/project.json" };
        var target = new Option<double?>("--target-duration") { Description = "Wanted film length in seconds (songs are trimmed on a downbeat). Default: full songs." };
        var render = new Option<string?>("--render") { Description = "Also render the film to this MP4." };
        var hw = new Option<string?>("--hw") { Description = "Hardware encoder: auto | nvenc | vaapi | qsv | amf | videotoolbox | none (default: software, libx264)." };
        hw.AcceptOnlyFromAmong("auto", "none", "software", "nvenc", "vaapi", "qsv", "amf", "videotoolbox");
        var cache = new Option<string>("--cache") { Description = "Cache folder for normalised inputs.", DefaultValueFactory = _ => "cache" };
        var previewFrames = new Option<int>("--preview-frames") { Description = "Dump N PNG frames to review/ instead of rendering the film.", DefaultValueFactory = _ => 0 };
        var cards = new Option<bool>("--chapter-titles") { Description = "Show a title card at the start of every chapter." };
        var lockFrom = new Option<string?>("--lock-from") { Description = "Previous project JSON: its locked clips and transitions are kept." };
        var name = new Option<string>("--name") { Description = "Project and film name.", DefaultValueFactory = _ => "Muninn" };
        var noAi = new Option<bool>("--no-ai") { Description = "Skip the local AI analysis: every photo is used, Ken Burns is random, beats use --beats or a fixed grid." };
        var analysis = new Option<string?>("--analysis") { Description = "Reuse an analysis.json (from 'muninn analyze') instead of analysing the folder." };
        var analysisOut = new Option<string?>("--analysis-out") { Description = "Where to write the analysis (default: analysis.json next to the project)." };
        var aiCache = new Option<string?>("--ai-cache") { Description = "Analysis cache folder (default ~/.cache/photostory/analysis)." };
        var cpu = new Option<bool>("--cpu") { Description = "Run the AI models on the CPU." };
        var maxPhotos = new Option<int?>("--max-photos") { Description = "Use at most this many photos (best first, people first)." };
        var minPhotoSeconds = new Option<double>("--min-photo-seconds") { Description = "Density in auto photo time: shortest average time per photo; the lowest-scoring photos are dropped beyond it (a fixed --photo-seconds replaces it).", DefaultValueFactory = _ => 2.0 };
        var photoSeconds = new Option<string?>("--photo-seconds") { Description = "auto (default: fit to the music) | seconds per photo, e.g. 4. Videos keep their own length. A fixed time sets the film length (music trimmed or repeated) unless --target-duration is given." };
        var transitionSeconds = new Option<string?>("--transition-seconds") { Description = "auto (default: style and tempo) | seconds per transition, e.g. 1.2; 0 = hard cut. Never more than half of the shorter neighbour." };
        var noSnap = new Option<bool>("--no-snap-to-beat") { Description = "With a fixed --photo-seconds, do not nudge the cuts to the nearest beat." };
        var intro = new Option<string>("--intro") { Description = "Opening slide with the town and the date: auto (default; from GPS and real capture dates) | off.", DefaultValueFactory = _ => "auto" };
        intro.AcceptOnlyFromAmong("auto", "off");
        var introPlace = new Option<string?>("--intro-place") { Description = "Text of the opening slide's first line (replaces the town found from GPS)." };
        var introDate = new Option<string?>("--intro-date") { Description = "Text of the opening slide's second line (replaces the date from the photos)." };
        var chapterCaptions = new Option<bool>("--chapter-captions") { Description = "A \"place · date\" lower third at the start of every chapter (town from GPS, real capture dates)." };
        var credits = new Option<bool>("--credits") { Description = "End credits: \"The End\" (\"Fin\" with --lang es) and the music credits from the song tags." };
        var map = new Option<string>("--map") { Description = "Animated travel map at the start when the photos come from places more than 30 km apart: auto | off (default). Drawn offline; photo coordinates never leave the machine.", DefaultValueFactory = _ => "off" };
        map.AcceptOnlyFromAmong("auto", "off");
        var motionPhotos = new Option<string>("--motion-photos") { Description = "What to do with motion photos (Samsung, Google, iPhone Live Photos): still (default: the photo, as always) | motion (the short clip plays) | motion-still (the clip, then the photo). Only clips that really move get the mode; the rest stay photos.", DefaultValueFactory = _ => MotionModes.Still };
        motionPhotos.AcceptOnlyFromAmong(MotionModes.All);
        var auto3d = new Option<bool>("--auto-3d") { Description = "Show the photos with a clear foreground as 3D photos (parallax); needs the depth model. Off by default." };
        var followStructure = new Option<bool>("--follow-song-structure") { Description = "Follow the song's structure: shorter shots in the loud sections (choruses), longer in the calm ones, cuts on the section changes, the best photos in the choruses. Needs the beat analysis (not --no-ai)." };
        var noPair = new Option<bool>("--no-pair-portraits") { Description = "Do not put two portrait photos that belong together in one scene (on by default for landscape canvases)." };
        var noSpeech = new Option<bool>("--no-prefer-speech") { Description = "Do not prefer video segments with speech." };

        var cmd = new Command("auto", "Create a project automatically (director with local AI) and optionally render it.");
        foreach (Option o in new Option[] { media, music, beats, seed, style, fps, width, height, resolution, project, target, render, hw, cache, previewFrames, cards, lockFrom, name, noAi, analysis, analysisOut, aiCache, cpu, maxPhotos, minPhotoSeconds, photoSeconds, transitionSeconds, noSnap, noSpeech, intro, introPlace, introDate, chapterCaptions, credits, map, motionPhotos, noPair, followStructure, auto3d })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var total = Stopwatch.StartNew();
            var cacheDir = parse.GetValue(cache)!;
            var mediaDir = Path.GetFullPath(parse.GetValue(media)!);
            var songFiles = parse.GetValue(music)!;
            var beatFiles = parse.GetValue(beats) ?? Array.Empty<string>();
            var projectPath = parse.GetValue(project)!;
            var useAi = !parse.GetValue(noAi);

            Console.WriteLine($"Probing media in {mediaDir} ...");
            var files = MediaProbe.FindMedia(mediaDir).ToList();
            if (files.Count == 0)
            {
                Console.Error.WriteLine("No photos or videos found.");
                return 2;
            }

            var probed = new ProbedMedia?[files.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, async (i, token) =>
            {
                try
                {
                    probed[i] = await MediaProbe.ProbeAsync(files[i], cacheDir, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // one bad file never stops the film
                    var skipped = SkippedMedia.From(files[i], ex);
                    Console.WriteLine($"  skipped {files[i]} ({skipped.Reason}): {ex.Message.Split('\n')[0]}");
                }
            }).ConfigureAwait(false);
            var items = CaptureClock.Harmonise(probed.OfType<ProbedMedia>().ToList()).Select(MediaProbe.ToMediaItem).ToList();
            if (items.Count == 0)
            {
                Console.Error.WriteLine("None of the photos and videos can be read.");
                return 2;
            }

            // an iPhone Live Photo is one memory: the photo is used, its short video is not a second scene
            var liveVideos = LivePhotos.CompanionVideos(items);
            items = items.Where(i => !liveVideos.Contains(i.Path)).ToList();
            var motionMode = MotionModes.Normalize(parse.GetValue(motionPhotos));
            var motionCount = items.Count(i => i.Motion is not null);
            if (motionMode != MotionModes.Still && motionCount > 0)
            {
                items = await MotionAnalysis.AnalyseItemsAsync(items, cacheDir, ct).ConfigureAwait(false);
                Console.WriteLine($"  {motionCount} motion photos, {items.Count(i => i.Motion?.Moving == true)} with a clip that really moves");
            }

            Console.WriteLine($"  {items.Count(i => i.Kind == ClipKind.Photo)} photos, {items.Count(i => i.Kind == ClipKind.Video)} videos");

            // ---- local AI ----
            DirectorInsights? insights = null;
            var analysisSeconds = 0.0;
            var factory = new OnnxRuntimeFactory(parse.GetValue(cpu) ? ComputeMode.Cpu : ComputeMode.Auto);
            var songs = new List<SongInput>();
            {
                var watch = Stopwatch.StartNew();
                if (useAi)
                {
                    var analysisPath = parse.GetValue(analysis);
                    AnalysisDocument doc;
                    if (analysisPath is not null)
                    {
                        Console.WriteLine($"Reusing analysis {analysisPath}");
                        doc = JsonSerializer.Deserialize<AnalysisDocument>(File.ReadAllText(analysisPath), AnalysisJson.Options) ?? throw new InvalidDataException("Empty analysis file.");
                    }
                    else
                    {
                        Console.WriteLine($"Analysing the library with the local AI ({factory.DeviceDescription}) ...");
                        using var analyzer = new LibraryAnalyzer(new AnalysisOptions { Mode = factory.Mode, CacheDirectory = parse.GetValue(aiCache) }) { Log = m => Console.WriteLine("  " + m) };
                        doc = analyzer.Analyze(mediaDir);
                        var outPath = parse.GetValue(analysisOut) ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, "analysis.json");
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
                        File.WriteAllText(outPath, JsonSerializer.Serialize(doc, AnalysisJson.Options));
                        Console.WriteLine($"  analysis written to {outPath}");
                    }

                    insights = DirectorBridge.ToInsights(doc);
                    var unmatched = items.Count(i => i.Kind == ClipKind.Photo && insights.Photo(i.Path) is null);
                    if (unmatched > 0)
                    {
                        Console.WriteLine($"  warning: {unmatched} photos are not in the analysis (they are used as they are)");
                    }
                }

                for (var i = 0; i < songFiles.Length; i++)
                {
                    var file = Path.GetFullPath(songFiles[i]);
                    var duration = await MediaProbe.ProbeAudioDurationAsync(file, ct).ConfigureAwait(false);
                    CoreBeats.BeatAnalysis? beatAnalysis = null;
                    if (i < beatFiles.Length)
                    {
                        beatAnalysis = CoreBeats.BeatAnalysis.Load(beatFiles[i]);
                    }
                    else if (useAi)
                    {
                        // no beat (silence, a tone, speech), no model or a full GPU: the fixed grid, never a failed film
                        beatAnalysis = await AutoMontage.AnalyzeBeatsAsync(file, factory, parse.GetValue(aiCache), m => Console.WriteLine("  " + m), ct).ConfigureAwait(false);
                        if (beatAnalysis is not null)
                        {
                            Console.WriteLine($"  {Path.GetFileName(file)}: {beatAnalysis.Bpm:0.0} BPM, {beatAnalysis.Beats.Length} beats, {beatAnalysis.Downbeats.Length} downbeats");
                        }
                    }

                    if (beatAnalysis is null)
                    {
                        Console.WriteLine($"  no beat analysis for {Path.GetFileName(file)}: using the 100 BPM 4/4 fallback grid");
                    }

                    CoreBeats.SongStructure? sections = null;
                    if (parse.GetValue(followStructure) && beatAnalysis is not null)
                    {
                        sections = Muninn.Analysis.Music.CachedSongStructure.Get(file, beatAnalysis, parse.GetValue(aiCache), m => Console.WriteLine("  " + m), ct);
                        if (sections is not null)
                        {
                            Console.WriteLine($"  {Path.GetFileName(file)}: {sections.Sections.Count} sections ({string.Join(", ", sections.Sections.Select(x => x.Label))})");
                        }
                    }

                    songs.Add(new SongInput(file, duration, beatAnalysis, null, null, sections));
                }

                analysisSeconds = watch.Elapsed.TotalSeconds;
            }

            var output = new OutputSettings { Width = parse.GetValue(width), Height = parse.GetValue(height), Fps = Fps.Parse(parse.GetValue(fps)!) };
            if (parse.GetValue(resolution) is { Length: > 0 } size)
            {
                output = output.WithResolution(size);
            }

            var previousPath = parse.GetValue(lockFrom);
            var previous = previousPath is null ? null : Project.Load(previousPath);
            var inherited = previous?.Films.FirstOrDefault()?.Timing ?? new Timing();
            var timing = new Timing
            {
                PhotoSeconds = parse.GetValue(photoSeconds) is { } ps ? TimeSetting.Parse(ps) : inherited.PhotoSeconds,
                TransitionSeconds = parse.GetValue(transitionSeconds) is { } ts ? TimeSetting.Parse(ts) : inherited.TransitionSeconds,
                SnapToBeat = parse.GetValue(noSnap) ? false : inherited.SnapToBeat,
            };
            var options = new DirectorOptions
            {
                Timing = timing,
                Seed = parse.GetValue(seed),
                Style = parse.GetValue(style)!,
                Output = output,
                TargetDuration = parse.GetValue(target),
                ChapterCards = parse.GetValue(cards),
                ProjectName = parse.GetValue(name)!,
                FilmName = parse.GetValue(name)!,
                Insights = insights,
                MaxPhotos = parse.GetValue(maxPhotos),
                MinPhotoSeconds = parse.GetValue(minPhotoSeconds),
                PreferSpeech = !parse.GetValue(noSpeech),
                Intro = parse.GetValue(intro) != "off",
                IntroPlace = parse.GetValue(introPlace),
                IntroDate = parse.GetValue(introDate),
                MotionPhotos = motionMode == MotionModes.Still ? null : motionMode,
                PairPortraits = parse.GetValue(noPair) ? false : null,
                FollowSongStructure = parse.GetValue(followStructure),
            };
            var result2 = Director.Generate(items, songs, options, previous);
            if (parse.GetValue(auto3d))
            {
                result2 = await Depth3dDirector.ApplyAsync(result2, true, cacheDir, null, ct).ConfigureAwait(false);
                Console.WriteLine($"  3D photos: {result2.Films[0].Tracks.Visual.Count(c => c.Depth3d is not null)}");
            }

            result2 = ApplyAutoText(result2, songs, parse.GetValue(chapterCaptions), parse.GetValue(credits), parse.GetValue(map));
            result2.Save(projectPath);
            var film = result2.Films[0];
            Console.WriteLine($"Project written to {projectPath}: {film.Tracks.Visual.Count} clips, {film.Chapters.Count} chapters, {Muninn.Core.Timeline.TimelineResolver.TotalDuration(film):F1} s");
            if (film.Intro is { Active: true } openingSlide)
            {
                Console.WriteLine($"  opening slide: \"{openingSlide.Place}\" / \"{openingSlide.Date}\" ({openingSlide.Duration:F1} s)");
            }

            if (insights is not null)
            {
                Console.WriteLine($"  {film.Excluded.Count} media left out (reasons in the project JSON, 'excluded'); each clip has 'why'");
            }

            Console.WriteLine($"[timing] AI analysis (library + music): {analysisSeconds:F1} s");

            var outPathRender = parse.GetValue(render);
            var previews = parse.GetValue(previewFrames);
            if (outPathRender is not null || previews > 0)
            {
                var code = await Program.RenderAsync(result2, outPathRender ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, "film.mp4"), parse.GetValue(hw), cacheDir, null, previews, null, 18, false, ct).ConfigureAwait(false);
                Console.WriteLine($"[timing] auto total {total.Elapsed.TotalSeconds:F1} s");
                return code;
            }

            return 0;
        });
        return cmd;
    }

    /// <summary>The automatic extras: the travel map (a new scene, so the film is fitted to the music again), the chapter captions and the credits.</summary>
    internal static Project ApplyAutoText(Project project, IReadOnlyList<SongInput> songs, bool chapterCaptions, bool credits, string mapMode)
    {
        project = project with
        {
            Films = project.Films.Select(f => f with
            {
                AutoText = f.AutoText with { ChapterCaptions = chapterCaptions, Credits = f.AutoText.Credits with { Enabled = credits } },
                Map = f.Map with { Mode = mapMode },
            }).ToList(),
        };
        var withMap = MapPlanner.Refresh(project);
        if (withMap.Films[0].Tracks.Visual.Count != project.Films[0].Tracks.Visual.Count)
        {
            withMap = ProjectEditor.Normalize(withMap, null, null, null);
            withMap = Retimer.Retime(withMap, file => songs.First(s => string.Equals(s.File, file, StringComparison.Ordinal)));
        }

        return AutoText.Refresh(withMap);
    }
}
