using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;
using Muninn.Core.Platforms;
using Muninn.Core.Processing;
using Muninn.Disc;
using Muninn.Disc.Burning;

namespace Muninn.Server;

/// <summary>One line of the first-run check: what Muninn needs, whether it is there and how to fix it when it is not.</summary>
public sealed record CheckItem(string Id, string Label, bool Required, bool Ok, string? Detail, string? Hint);

/// <summary>What the machine offers. The real one asks the system; tests give a made-up one.</summary>
public interface ISystemProbe
{
    bool CommandWorks(string command);

    string ModelsDirectory { get; }

    bool HasModel(string file);

    bool CudaLibrariesFound();

    bool GeoNamesFound();

    /// <summary>Null when the exporter can start, otherwise what is missing.</summary>
    string? RendererProblem();

    /// <summary>Null when OpenBDAuth, its Python and tsMuxeR are all there, otherwise what is missing.</summary>
    string? DiscToolsProblem();

    /// <summary>The hardware video encoder that works ("nvenc", "vaapi") or null.</summary>
    string? HardwareEncoder();

    BurnTools BurnTools();

    /// <summary>True when dvdauthor and friends are installed (optional everywhere; on Windows there is no build, so DVDs with menus are Linux and macOS only).</summary>
    bool DvdToolsFound()
    {
        return Muninn.Disc.DvdTools.TryLocate() is not null;
    }
}

public static class SystemCheck
{
    /// <summary>The eight models of the core analysis. None is required: see <see cref="Run"/>.</summary>
    public static readonly string[] CoreModels =
    {
        "clip_vit_l14_image.onnx", "aesthetic_l14.onnx", "clip_tags.json", "yunet.onnx", "sface.onnx", "silero_vad.onnx", "beat_this.onnx", "beat_this_melfb_513x128.f32",
    };

    public static IReadOnlyList<CheckItem> Run(ISystemProbe probe)
    {
        // The checks that start a program (ffmpeg, ffprobe, heif-convert, a test encode on the graphics card) take a few hundred milliseconds each:
        // they run side by side so the first screen does not wait for the sum.
        var ffmpeg = Task.Run(() => probe.CommandWorks("ffmpeg"));
        var ffprobe = Task.Run(() => probe.CommandWorks("ffprobe"));
        var heif = Task.Run(() => probe.CommandWorks("heif-convert"));
        var encoder = Task.Run(() => probe.HardwareEncoder());

        var items = new List<CheckItem>();
        items.Add(Command("ffmpeg", T("ffmpeg.label"), true, InstallCommand.For("ffmpeg", "ffmpeg", "ffmpeg"), ffmpeg.GetAwaiter().GetResult()));
        items.Add(Command("ffprobe", T("ffprobe.label"), true, InstallCommand.For("ffmpeg", "ffmpeg", "ffmpeg"), ffprobe.GetAwaiter().GetResult()));

        var rendererProblem = probe.RendererProblem();
        items.Add(new CheckItem("renderer", T("renderer.label"), true, rendererProblem is null, rendererProblem ?? T("renderer.ready"), rendererProblem is null ? null : T("renderer.hint")));

        // The AI models are optional: without one the film is made without that help. Each line says what is lost; the app downloads what it can.
        items.Add(ModelItem("models-photos", "modelsPhotos", new[] { "clip_vit_l14_image.onnx", "aesthetic_l14.onnx", "clip_tags.json" }, probe));
        items.Add(ModelItem("models-faces", "modelsFaces", new[] { "yunet.onnx", "sface.onnx" }, probe));
        items.Add(ModelItem("models-speech", "modelsSpeech", new[] { "silero_vad.onnx" }, probe));
        items.Add(ModelItem("models-beats", "modelsBeats", new[] { "beat_this.onnx", "beat_this_melfb_513x128.f32" }, probe));

        var hardware = encoder.GetAwaiter().GetResult();
        items.Add(new CheckItem("gpu-encode", T("gpuEncode.label"), false, hardware is not null, hardware is null ? T("gpuEncode.none") : hardware switch { "nvenc" => "NVIDIA (NVENC)", "qsv" => "Intel (Quick Sync)", "amf" => "AMD (AMF)", "videotoolbox" => "Apple (VideoToolbox)", _ => "Intel / AMD (VAAPI)" }, hardware is null ? T("gpuEncode.hint") : null));
        var cuda = probe.CudaLibrariesFound();
        items.Add(new CheckItem("gpu-ai", T("gpuAi.label"), false, cuda, cuda ? T("gpuAi.found") : T("gpuAi.none"), cuda ? null : T("gpuAi.hint")));
        var geo = probe.GeoNamesFound();
        items.Add(new CheckItem("places", T("places.label"), false, geo, geo ? T("places.found") : T("places.none"), geo ? null : T("places.hint")));
        items.Add(Command("heif-convert", T("heif.label"), false, InstallCommand.For("libheif", "libheif-examples", "libheif-tools"), heif.GetAwaiter().GetResult()));

        var disc = probe.DiscToolsProblem();
        items.Add(new CheckItem("disc-tools", T("disc.label"), false, disc is null, disc ?? T("ready"), disc is null ? null : T("disc.hint")));
        var dvd = probe.DvdToolsFound();
        items.Add(new CheckItem("dvd-tools", T("dvd.label"), false, dvd, dvd ? T("ready") : T("dvd.none"), dvd ? null : T("dvd.hint", ("hint", Muninn.Disc.DvdTools.InstallHint))));
        var burn = probe.BurnTools();
        items.Add(new CheckItem("burn", T("burn.label"), false, burn.Preferred is not null, burn.Preferred is null ? T("burn.none") : burn.Preferred, burn.Preferred is null ? T("burn.hint", ("install", BurnTools.InstallHint)) : null));
        return items;
    }

    public static bool AllRequiredOk(IEnumerable<CheckItem> items)
    {
        return items.Where(i => i.Required).All(i => i.Ok);
    }

    private static CheckItem ModelItem(string id, string key, string[] files, ISystemProbe probe)
    {
        var missing = files.Where(m => !probe.HasModel(m)).ToList();
        return new CheckItem(
            id,
            T(key + ".label"),
            false,
            missing.Count == 0,
            missing.Count == 0 ? T("ready") : T(key + ".none"),
            missing.Count == 0 ? null : T(key + ".hint", ("dir", probe.ModelsDirectory), ("names", string.Join(", ", missing))));
    }

    private static string T(string key, params (string Name, object? Value)[] args)
    {
        return Loc.T("check." + key, args);
    }

    private static CheckItem Command(string command, string label, bool required, string install, bool ok)
    {
        return new CheckItem(command, label, required, ok, ok ? T("ready") : T("notFound"), ok ? null : T("installWith", ("install", install)));
    }
}

/// <summary>Asks the real machine. Nothing is changed and no device is opened.</summary>
public sealed class RealSystemProbe : ISystemProbe
{
    public bool CommandWorks(string command)
    {
        try
        {
            var args = command is "ffmpeg" or "ffprobe" ? new[] { "-version" } : new[] { "--version" };
            // heif-convert answers --version with 0; for anything else a missing program throws before it runs.
            return ProcessRunner.RunAsync(command, args).GetAwaiter().GetResult().ExitCode == 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    public string ModelsDirectory => ModelLocator.ModelsDirectory();

    public bool HasModel(string file)
    {
        return ModelLocator.HasModel(file);
    }

    public bool CudaLibrariesFound()
    {
        // the libraries alone are not a GPU: a hidden card (CUDA_VISIBLE_DEVICES empty or -1) or no NVIDIA driver means the CPU does the work
        var visible = Environment.GetEnvironmentVariable("CUDA_VISIBLE_DEVICES");
        if (visible is not null && (visible.Trim().Length == 0 || visible.Trim() is "-1" or "none" or "NoDevFiles"))
        {
            return false;
        }

        return File.Exists("/dev/nvidiactl") && ModelLocator.CudaLibraryDirectories().Any(d => File.Exists(Path.Combine(d, "libcudart.so.13")));
    }

    public bool GeoNamesFound()
    {
        return File.Exists(Path.Combine(Muninn.Analysis.Places.ReverseGeocoder.DataDirectory(), "cities1000.txt"));
    }

    public string? RendererProblem()
    {
        try
        {
            RendererLocator.Find();
            return null;
        }
        catch (FileNotFoundException ex)
        {
            return ex.Message;
        }
    }

    public string? DiscToolsProblem()
    {
        try
        {
            OpenBdAuthTools.Locate();
            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return ex.Message;
        }
    }

    public string? HardwareEncoder()
    {
        return Environment.GetEnvironmentVariable("MUNINN_HW") == "none" ? null : HardwareEncoders.Resolve("auto", "h264");
    }

    public BurnTools BurnTools()
    {
        return Disc.Burning.BurnTools.Detect();
    }
}
