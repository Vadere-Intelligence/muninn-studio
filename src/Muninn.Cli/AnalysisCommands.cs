using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Music;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Report;
using Muninn.Analysis.Runtime;

namespace Muninn.Cli;

/// <summary>The analysis commands that used to live in the separate muninn-analysis tool.</summary>
public static class AnalysisCommands
{
    public static IEnumerable<Command> Build()
    {
        yield return BuildAnalyze();
        yield return BuildMusic();
        yield return BuildReport();
        yield return BuildParity();
        yield return BuildDevice();
    }

    private static ComputeMode ModeOf(bool gpu, bool cpu)
    {
        return gpu ? ComputeMode.Gpu : cpu ? ComputeMode.Cpu : ComputeMode.Auto;
    }

    private static Command BuildAnalyze()
    {
        var dir = new Argument<string>("mediaDir") { Description = "Folder with photos and videos." };
        var output = new Option<string>("--out") { Description = "analysis.json to write.", DefaultValueFactory = _ => "analysis.json" };
        var gpu = new Option<bool>("--gpu") { Description = "Require CUDA." };
        var cpu = new Option<bool>("--cpu") { Description = "Force the CPU." };
        var noCache = new Option<bool>("--no-cache") { Description = "Recompute everything." };
        var cacheDir = new Option<string?>("--cache-dir") { Description = "Cache folder (default ~/.cache/photostory/analysis)." };
        var noVideo = new Option<bool>("--no-video") { Description = "Skip the videos." };
        var report = new Option<string?>("--report") { Description = "Also write an HTML report." };
        var musicDir = new Option<string?>("--music-dir") { Description = "Folder with .beats.json files to show in the report." };
        var faceSim = new Option<double?>("--face-sim") { Description = "Face clustering similarity (default 0.45)." };

        var cmd = new Command("analyze", "Analyse a media folder with the local AI (quality, duplicates, people, video segments, chapters).");
        cmd.Arguments.Add(dir);
        foreach (Option o in new Option[] { output, gpu, cpu, noCache, cacheDir, noVideo, report, musicDir, faceSim })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(parse =>
        {
            var options = new AnalysisOptions
            {
                Mode = ModeOf(parse.GetValue(gpu), parse.GetValue(cpu)),
                UseCache = !parse.GetValue(noCache),
                SkipVideos = parse.GetValue(noVideo),
                CacheDirectory = parse.GetValue(cacheDir),
            };
            if (parse.GetValue(faceSim) is { } sim)
            {
                options.FaceClusterSimilarity = sim;
            }

            using var analyzer = new LibraryAnalyzer(options) { Log = m => Console.Error.WriteLine(m) };
            var sw = Stopwatch.StartNew();
            var doc = analyzer.Analyze(parse.GetValue(dir)!);
            var outPath = parse.GetValue(output)!;
            File.WriteAllText(outPath, JsonSerializer.Serialize(doc, AnalysisJson.Options));
            Console.WriteLine($"device={doc.Stats.Device}");
            Console.WriteLine($"photos={doc.Stats.Photos} included={doc.Stats.PhotosIncluded} videos={doc.Stats.Videos} groups={doc.Groups.Count} people={doc.People.Count} chapters={doc.SuggestedChapters.Count}");
            Console.WriteLine("stages " + string.Join(" ", doc.Stats.StageSeconds.Select(kv => kv.Key + "=" + kv.Value.ToString("0.0", CultureInfo.InvariantCulture))));
            Console.WriteLine($"elapsed={sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s newPhotosPerSecond={doc.Stats.PhotosPerSecond.ToString("0.0", CultureInfo.InvariantCulture)} errors={doc.Stats.Failed}");
            foreach (var e in doc.Stats.Errors)
            {
                Console.WriteLine("  ! " + e);
            }

            Console.WriteLine($"written {outPath}");
            if (parse.GetValue(report) is { } reportPath)
            {
                HtmlReport.Write(doc, reportPath, m => Console.Error.WriteLine(m), parse.GetValue(musicDir));
                Console.WriteLine($"report {reportPath}");
            }

            return 0;
        });
        return cmd;
    }

    private static Command BuildMusic()
    {
        var files = new Argument<string[]>("files") { Description = "Audio files.", Arity = ArgumentArity.OneOrMore };
        var outDir = new Option<string>("--out-dir") { Description = "Where to write <name>.beats.json.", DefaultValueFactory = _ => "." };
        var gpu = new Option<bool>("--gpu");
        var cpu = new Option<bool>("--cpu");
        var cmd = new Command("music", "Beat, downbeat and energy analysis of songs (beat_this, ONNX).");
        cmd.Arguments.Add(files);
        cmd.Options.Add(outDir);
        cmd.Options.Add(gpu);
        cmd.Options.Add(cpu);
        cmd.SetAction(parse =>
        {
            var target = parse.GetValue(outDir)!;
            Directory.CreateDirectory(target);
            using var music = new MusicAnalyzer(new OnnxRuntimeFactory(ModeOf(parse.GetValue(gpu), parse.GetValue(cpu))));
            foreach (var file in parse.GetValue(files)!)
            {
                var sw = Stopwatch.StartNew();
                var res = music.Analyze(file);
                var path = Path.Combine(target, Path.GetFileNameWithoutExtension(file) + ".beats.json");
                File.WriteAllText(path, JsonSerializer.Serialize(res, AnalysisJson.Compact));
                Console.WriteLine($"{Path.GetFileName(file)}: {res.Duration:0.0}s bpm={res.Bpm:0.0} beats={res.Beats.Count} downbeats={res.Downbeats.Count} ({sw.Elapsed.TotalSeconds:0.0}s) -> {path}");
            }

            return 0;
        });
        return cmd;
    }

    private static Command BuildReport()
    {
        var file = new Argument<string>("analysis") { Description = "analysis.json." };
        var html = new Option<string>("--html") { Description = "Report to write.", DefaultValueFactory = _ => "report.html" };
        var musicDir = new Option<string?>("--music-dir") { Description = "Folder with .beats.json files to show." };
        var cmd = new Command("report", "HTML report of an analysis.json (what was kept, left out and why).");
        cmd.Arguments.Add(file);
        cmd.Options.Add(html);
        cmd.Options.Add(musicDir);
        cmd.SetAction(parse =>
        {
            var doc = JsonSerializer.Deserialize<AnalysisDocument>(File.ReadAllText(parse.GetValue(file)!), AnalysisJson.Options)!;
            var path = parse.GetValue(html)!;
            HtmlReport.Write(doc, path, m => Console.Error.WriteLine(m), parse.GetValue(musicDir));
            Console.WriteLine($"report {path}");
            return 0;
        });
        return cmd;
    }

    private static Command BuildParity()
    {
        var reference = new Argument<string>("reference") { Description = "beat_this reference JSON (Python)." };
        var files = new Argument<string[]>("files") { Description = "Audio files.", Arity = ArgumentArity.OneOrMore };
        var cpu = new Option<bool>("--cpu");
        var cmd = new Command("parity", "Compare the C# beat analysis with the beat_this Python reference.");
        cmd.Arguments.Add(reference);
        cmd.Arguments.Add(files);
        cmd.Options.Add(cpu);
        cmd.SetAction(parse =>
        {
            var refs = JsonDocument.Parse(File.ReadAllText(parse.GetValue(reference)!)).RootElement;
            using var music = new MusicAnalyzer(new OnnxRuntimeFactory(ModeOf(false, parse.GetValue(cpu))));
            foreach (var file in parse.GetValue(files)!)
            {
                var name = Path.GetFileName(file);
                if (!refs.TryGetProperty(name, out var r))
                {
                    Console.WriteLine($"{name}: no reference");
                    continue;
                }

                var refBeats = r.GetProperty("beats").EnumerateArray().Select(x => x.GetDouble()).ToArray();
                var refDown = r.GetProperty("downbeats").EnumerateArray().Select(x => x.GetDouble()).ToArray();
                var res = music.Analyze(file);
                double Recall(double[] expected, List<double> mine)
                {
                    return expected.Length == 0 ? 1 : (double)expected.Count(b => mine.Any(m => Math.Abs(m - b) <= 0.03)) / expected.Length;
                }

                var precision = res.Beats.Count == 0 ? 0 : res.Beats.Count(m => refBeats.Any(b => Math.Abs(m - b) <= 0.03)) / (double)res.Beats.Count;
                Console.WriteLine($"{name}: ref beats={refBeats.Length} mine={res.Beats.Count} recall@30ms={Recall(refBeats, res.Beats):P1} precision@30ms={precision:P1} downbeat recall={Recall(refDown, res.Downbeats):P1} bpm={res.Bpm:0.0}");
            }

            return 0;
        });
        return cmd;
    }

    private static Command BuildDevice()
    {
        var cmd = new Command("device", "Show whether CUDA can be used for the AI models.");
        cmd.SetAction(_ =>
        {
            var f = new OnnxRuntimeFactory(ComputeMode.Auto);
            Console.WriteLine($"device: {f.DeviceDescription}");
            if (f.CudaUnavailableReason is not null)
            {
                Console.WriteLine($"cuda unavailable: {f.CudaUnavailableReason}");
            }

            return 0;
        });
        return cmd;
    }
}
