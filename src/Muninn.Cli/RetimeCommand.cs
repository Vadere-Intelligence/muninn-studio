using System.CommandLine;
using Muninn.Analysis.Integration;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using CoreBeats = Muninn.Core.Beats;

namespace Muninn.Cli;

/// <summary><c>muninn retime</c>: apply the timing block of a project (or new timing options) without running the director again.</summary>
public static class RetimeCommand
{
    public static Command Build()
    {
        var projectArg = new Argument<string>("project") { Description = "Project JSON (its films[].timing block and the locked clips / transitions are applied)." };
        var output = new Option<string?>("--out") { Description = "Where to write the result (default: overwrite the project)." };
        var photoSeconds = new Option<string?>("--photo-seconds") { Description = "auto | seconds per photo (replaces films[].timing.photoSeconds)." };
        var transitionSeconds = new Option<string?>("--transition-seconds") { Description = "auto | seconds per transition, 0 = cut (replaces films[].timing.transitionSeconds)." };
        var noSnap = new Option<bool>("--no-snap-to-beat") { Description = "Do not nudge the cuts to the beat when the photo time is fixed." };
        var fitMusic = new Option<bool>("--fit-music") { Description = "Fit to the music: make the film exactly as long as its music by scaling photos and transitions proportionally (videos never change). Stays on in the project (films[].timing.fitToMusic) so later edits keep it fitted." };
        var noFitMusic = new Option<bool>("--no-fit-music") { Description = "Turn the fit to the music off (the times stay as they are)." };
        var fitScope = new Option<string?>("--fit-scope") { Description = "What the fit scales: both (default) | photos | transitions." };
        var target = new Option<double?>("--target-duration") { Description = "Wanted film length in seconds (rebuilds the music to it)." };
        var beats = new Option<string[]>("--beats") { Description = "Beat analysis JSON per distinct song (order of first appearance). Default: ONNX beat analysis (cached).", AllowMultipleArgumentsPerToken = true };
        var aiCache = new Option<string?>("--ai-cache") { Description = "Analysis cache folder (default ~/.cache/photostory/analysis)." };
        var cpu = new Option<bool>("--cpu") { Description = "Run the beat model on the CPU." };
        var noAi = new Option<bool>("--no-ai") { Description = "No beat model: use --beats or the fixed 100 BPM grid." };

        var cmd = new Command("retime", "Re-fit photo and transition times (films[].timing, locked clips and transitions) to the music, keeping everything else.");
        cmd.Arguments.Add(projectArg);
        foreach (Option o in new Option[] { output, photoSeconds, transitionSeconds, noSnap, fitMusic, noFitMusic, fitScope, target, beats, aiCache, cpu, noAi })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var path = parse.GetValue(projectArg)!;
            var project = Project.Load(path);
            var fitScopeValue = parse.GetValue(fitScope);
            if (fitScopeValue is not null && !new[] { FitScopes.Both, FitScopes.Photos, FitScopes.Transitions }.Contains(fitScopeValue.Trim().ToLowerInvariant()))
            {
                Console.Error.WriteLine($"--fit-scope must be {FitScopes.Both}, {FitScopes.Photos} or {FitScopes.Transitions}.");
                return 2;
            }

            if (parse.GetValue(fitMusic) && parse.GetValue(noFitMusic))
            {
                Console.Error.WriteLine("--fit-music and --no-fit-music cannot be used together.");
                return 2;
            }

            var overrides = parse.GetValue(photoSeconds) is not null || parse.GetValue(transitionSeconds) is not null || parse.GetValue(noSnap) || parse.GetValue(fitMusic) || parse.GetValue(noFitMusic) || fitScopeValue is not null;
            Timing? timing = null;
            if (overrides)
            {
                var current = project.Films.FirstOrDefault()?.Timing ?? new Timing();
                timing = current with
                {
                    PhotoSeconds = parse.GetValue(photoSeconds) is { } p ? TimeSetting.Parse(p) : current.PhotoSeconds,
                    TransitionSeconds = parse.GetValue(transitionSeconds) is { } t ? TimeSetting.Parse(t) : current.TransitionSeconds,
                    SnapToBeat = parse.GetValue(noSnap) ? false : current.SnapToBeat,
                    FitToMusic = parse.GetValue(fitMusic) ? true : parse.GetValue(noFitMusic) ? false : current.FitToMusic,
                    FitScope = fitScopeValue is not null ? FitScopes.Normalize(fitScopeValue) : current.FitScope,
                };
            }

            var files = project.Films
                .SelectMany(f => f.Tracks.Audio.Where(a => a.Kind == AudioTrackKind.Music).SelectMany(a => a.Songs.Select(s => s.File)))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var beatFiles = parse.GetValue(beats) ?? Array.Empty<string>();
            var factory = new OnnxRuntimeFactory(parse.GetValue(cpu) ? ComputeMode.Cpu : ComputeMode.Auto);
            var songs = new Dictionary<string, SongInput>(StringComparer.Ordinal);
            for (var i = 0; i < files.Count; i++)
            {
                var duration = await MediaProbe.ProbeAudioDurationAsync(files[i], ct).ConfigureAwait(false);
                CoreBeats.BeatAnalysis? analysis = null;
                if (i < beatFiles.Length)
                {
                    analysis = CoreBeats.BeatAnalysis.Load(beatFiles[i]);
                }
                else if (!parse.GetValue(noAi))
                {
                    try
                    {
                        using var music = new CachedMusicAnalysis(factory, parse.GetValue(aiCache)) { Log = m => Console.WriteLine("  " + m) };
                        analysis = DirectorBridge.ToCore(music.Analyze(files[i]));
                        analysis.Validate();
                    }
                    catch (FileNotFoundException ex)
                    {
                        Console.WriteLine($"  beat model not available ({ex.Message}); using the fixed grid");
                    }
                }

                songs[files[i]] = new SongInput(files[i], duration, analysis);
            }

            var result = Retimer.Retime(project, file => songs[file], timing, parse.GetValue(target));
            var outPath = parse.GetValue(output) ?? path;
            result.Save(outPath);
            foreach (var film in result.Films)
            {
                var visual = film.Tracks.Visual;
                var photos = visual.Where(c => c.Kind == ClipKind.Photo && !c.DurationLocked).ToList();
                var visible = ClipTimes.Visible(film);
                var photoTimes = visual.Select((c, i) => (c, i)).Where(x => x.c.Kind == ClipKind.Photo && !x.c.DurationLocked).Select(x => visible[x.i]).ToList();
                var average = photoTimes.Count > 0 ? photoTimes.Average() : 0;
                var transitions = visual.Where(c => c.Transition is not null).Select(c => c.Transition!.Duration).ToList();
                if (film.Timing.FitToMusic)
                {
                    var report = MusicFit.Report(film);
                    Console.WriteLine($"{film.Id}: fit to the music ({report.Scope}): film {report.FilmSeconds:F2} s, music {report.MusicSeconds:F2} s, difference {report.Miss:+0.00;-0.00;0.00} s{(report.Problem == MusicFit.Problem.None ? string.Empty : $" ({report.Problem})")}");
                }

                Console.WriteLine($"{film.Id}: {visual.Count} clips, {TimelineResolver.TotalDuration(film):F1} s; photos {photos.Count} (average {average:F2} s); transitions average {(transitions.Count > 0 ? transitions.Average() : 0):F2} s; timing photoSeconds={film.Timing.PhotoSeconds}, transitionSeconds={film.Timing.TransitionSeconds}, snapToBeat={film.Timing.SnapToBeat}");
            }

            Console.WriteLine($"Project written to {outPath}");
            return 0;
        });
        return cmd;
    }
}
