using System.Diagnostics;
using System.Text.Json;
using Photostory.Analysis.Contract;
using Photostory.Analysis.Music;
using Photostory.Analysis.Pipeline;
using Photostory.Analysis.Report;
using Photostory.Analysis.Runtime;

return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
    {
        Console.WriteLine("""
            photostory-analysis <command>

              analyze <mediaDir> --out analysis.json [--gpu|--cpu] [--no-cache] [--cache-dir D] [--no-video] [--report report.html [--music-dir dir]] [--face-sim 0.45]
              music <file...> --out-dir <dir> [--gpu|--cpu]
              report analysis.json --html report.html [--music-dir dir]
              parity <reference.json> <audio...> [--cpu]    compare beats with the beat_this Python reference
              device                                        show whether CUDA can be used

            Models: $PHOTOSTORY_MODELS (default ~/.local/share/photostory/models). CUDA libs: $PHOTOSTORY_CUDA_LIBS.
            """);
        return 0;
    }

    var cmd = args[0];
    var rest = args.Skip(1).ToList();
    try
    {
        return cmd switch
        {
            "analyze" => Analyze(rest),
            "music" => Music(rest),
            "report" => Report(rest),
            "parity" => Parity(rest),
            "device" => Device(rest),
            "gputest" => GpuTest(rest),
            "faces" => Faces(rest),
            _ => Fail($"unknown command '{cmd}'"),
        };
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("error: " + ex.Message);
        return 1;
    }
}

static int Fail(string m)
{
    Console.Error.WriteLine(m);
    return 2;
}

static string? Opt(List<string> a, string name)
{
    var i = a.IndexOf(name);
    if (i < 0 || i + 1 >= a.Count)
    {
        return null;
    }

    var v = a[i + 1];
    a.RemoveRange(i, 2);
    return v;
}

static bool Flag(List<string> a, string name) => a.Remove(name);

static ComputeMode Mode(List<string> a)
{
    var gpu = Flag(a, "--gpu");
    var cpu = Flag(a, "--cpu");
    return gpu ? ComputeMode.Gpu : cpu ? ComputeMode.Cpu : ComputeMode.Auto;
}

static int Device(List<string> a)
{
    var f = new OnnxRuntimeFactory(Mode(a));
    Console.WriteLine($"device: {f.DeviceDescription}");
    if (f.CudaUnavailableReason != null)
    {
        Console.WriteLine($"cuda unavailable: {f.CudaUnavailableReason}");
    }

    return 0;
}

static int Analyze(List<string> a)
{
    var outPath = Opt(a, "--out") ?? "analysis.json";
    var cacheDir = Opt(a, "--cache-dir");
    var report = Opt(a, "--report");
    var musicDirForReport = Opt(a, "--music-dir");
    var options = new AnalysisOptions
    {
        Mode = Mode(a),
        UseCache = !Flag(a, "--no-cache"),
        SkipVideos = Flag(a, "--no-video"),
        CacheDirectory = cacheDir,
    };
    if (double.TryParse(Opt(a, "--face-sim"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var faceSim))
    {
        options.FaceClusterSimilarity = faceSim;
    }

    var dir = a.FirstOrDefault() ?? throw new ArgumentException("media directory required");
    using var analyzer = new LibraryAnalyzer(options) { Log = m => Console.Error.WriteLine(m) };
    var sw = Stopwatch.StartNew();
    var doc = analyzer.Analyze(dir);
    File.WriteAllText(outPath, JsonSerializer.Serialize(doc, AnalysisJson.Options));
    Console.WriteLine($"device={doc.Stats.Device}");
    Console.WriteLine($"photos={doc.Stats.Photos} included={doc.Stats.PhotosIncluded} videos={doc.Stats.Videos} groups={doc.Groups.Count} people={doc.People.Count} chapters={doc.SuggestedChapters.Count}");
    Console.WriteLine($"elapsed={sw.Elapsed.TotalSeconds:0.0}s newPhotosPerSecond={doc.Stats.PhotosPerSecond:0.0} errors={doc.Stats.Failed}");
    foreach (var e in doc.Stats.Errors)
    {
        Console.WriteLine("  ! " + e);
    }

    Console.WriteLine($"written {outPath}");
    if (report != null)
    {
        HtmlReport.Write(doc, report, m => Console.Error.WriteLine(m), musicDirForReport);
        Console.WriteLine($"report {report}");
    }

    return 0;
}

static int Music(List<string> a)
{
    var outDir = Opt(a, "--out-dir") ?? ".";
    var mode = Mode(a);
    Directory.CreateDirectory(outDir);
    using var music = new MusicAnalyzer(new OnnxRuntimeFactory(mode));
    foreach (var file in a)
    {
        var sw = Stopwatch.StartNew();
        var res = music.Analyze(file);
        var target = Path.Combine(outDir, Path.GetFileNameWithoutExtension(file) + ".beats.json");
        File.WriteAllText(target, JsonSerializer.Serialize(res, AnalysisJson.Compact));
        Console.WriteLine($"{Path.GetFileName(file)}: {res.Duration:0.0}s bpm={res.Bpm:0.0} beats={res.Beats.Count} downbeats={res.Downbeats.Count} ({sw.Elapsed.TotalSeconds:0.0}s) -> {target}");
    }

    return 0;
}

static int Report(List<string> a)
{
    var html = Opt(a, "--html") ?? "report.html";
    var musicDir = Opt(a, "--music-dir");
    var path = a.FirstOrDefault() ?? throw new ArgumentException("analysis.json required");
    var doc = JsonSerializer.Deserialize<AnalysisDocument>(File.ReadAllText(path), AnalysisJson.Options)!;
    HtmlReport.Write(doc, html, m => Console.Error.WriteLine(m), musicDir);
    Console.WriteLine($"report {html}");
    return 0;
}

static int Parity(List<string> a)
{
    var mode = Mode(a);
    var reference = a.FirstOrDefault() ?? throw new ArgumentException("reference json required");
    var refs = JsonDocument.Parse(File.ReadAllText(reference)).RootElement;
    using var music = new MusicAnalyzer(new OnnxRuntimeFactory(mode));
    foreach (var file in a.Skip(1))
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
        double Match(double[] reference, List<double> mine)
        {
            var ok = 0;
            foreach (var b in reference)
            {
                if (mine.Any(m => Math.Abs(m - b) <= 0.03))
                {
                    ok++;
                }
            }

            return reference.Length == 0 ? 1 : (double)ok / reference.Length;
        }

        var beatRecall = Match(refBeats, res.Beats);
        var downRecall = Match(refDown, res.Downbeats);
        var precision = res.Beats.Count == 0 ? 0 : res.Beats.Count(m => refBeats.Any(b => Math.Abs(m - b) <= 0.03)) / (double)res.Beats.Count;
        Console.WriteLine($"{name}: ref beats={refBeats.Length} mine={res.Beats.Count} recall@30ms={beatRecall:P1} precision@30ms={precision:P1} downbeat recall={downRecall:P1} bpm={res.Bpm:0.0}");
    }

    return 0;
}

static int GpuTest(List<string> a)
{
    var f = new OnnxRuntimeFactory(Mode(a));
    Console.WriteLine("device " + f.DeviceDescription);
    using var clip = new ClipService(f);
    Console.WriteLine("clip session created");
    var n = int.Parse(a.FirstOrDefault() ?? "4");
    var sw = Stopwatch.StartNew();
    var (e, aes) = clip.Encode(new float[n * 3 * 224 * 224], n);
    Console.WriteLine($"encoded {n} in {sw.ElapsedMilliseconds} ms, aes {aes[0]}");
    sw.Restart();
    clip.Encode(new float[n * 3 * 224 * 224], n);
    Console.WriteLine($"again {sw.ElapsedMilliseconds} ms");
    return 0;
}

static int Faces(List<string> a)
{
    var outDir = Opt(a, "--out-dir") ?? ".";
    Directory.CreateDirectory(outDir);
    using var fs = new Photostory.Analysis.Faces.FaceService(new OnnxRuntimeFactory(ComputeMode.Cpu));
    foreach (var file in a)
    {
        var img = Photostory.Analysis.Imaging.ImageLoader.Load(file, 1024);
        var faces = fs.Detect(img);
        var i = 0;
        foreach (var f in faces)
        {
            var al = Photostory.Analysis.Faces.FaceService.Align(img, f.Landmarks);
            var eyes = Photostory.Analysis.Faces.FaceService.MeasureEyes(al);
            File.WriteAllBytes(Path.Combine(outDir, Path.GetFileNameWithoutExtension(file) + $"-f{i}.jpg"), Photostory.Analysis.Imaging.ImageLoader.EncodeJpeg(al.ResizeArea(112, 112), 90));
            Console.WriteLine($"{Path.GetFileName(file)} f{i} score={f.Score:0.00} " + string.Join(" | ", eyes.Select(e => $"med={e.Median:0} p8={e.P8:0} p92={e.P92:0} cheek={e.Cheek:0} dark={e.Darkness:0.00} contr={e.Contrast:0.00} run={e.DarkRun}")));
            i++;
        }
    }

    return 0;
}
