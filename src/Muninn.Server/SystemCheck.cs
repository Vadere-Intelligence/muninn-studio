using Muninn.Analysis.Runtime;
using Muninn.Core.Pipeline;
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
    public static readonly string[] RequiredModels =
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
        items.Add(Command("ffmpeg", "Vídeo y sonido (ffmpeg)", true, "sudo pacman -S ffmpeg", ffmpeg.GetAwaiter().GetResult()));
        items.Add(Command("ffprobe", "Lectura de fotos y vídeos (ffprobe)", true, "sudo pacman -S ffmpeg", ffprobe.GetAwaiter().GetResult()));

        var rendererProblem = probe.RendererProblem();
        items.Add(new CheckItem("renderer", "Dibujo de la película", true, rendererProblem is null, rendererProblem ?? "Listo", rendererProblem is null ? null : "Reinstala Muninn: falta una parte de la aplicación."));

        var missing = RequiredModels.Where(m => !probe.HasModel(m)).ToList();
        items.Add(new CheckItem(
            "models",
            "Modelos de IA (fotos, caras, música)",
            true,
            missing.Count == 0,
            missing.Count == 0 ? probe.ModelsDirectory : $"Faltan {missing.Count} de {RequiredModels.Length} en {probe.ModelsDirectory}: {string.Join(", ", missing)}",
            missing.Count == 0 ? null : "Copia aquí la carpeta de modelos o indica su sitio con la variable MUNINN_MODELS. Cómo crearlos: tools/export-models/MODELS.md"));

        var hardware = encoder.GetAwaiter().GetResult();
        items.Add(new CheckItem("gpu-encode", "Tarjeta gráfica para exportar más rápido", false, hardware is not null, hardware is null ? "No hay; se usará el procesador, que tarda más." : hardware switch { "nvenc" => "NVIDIA (NVENC)", "qsv" => "Intel (Quick Sync)", "amf" => "AMD (AMF)", "videotoolbox" => "Apple (VideoToolbox)", _ => "Intel / AMD (VAAPI)" }, hardware is null ? "Opcional. Con una NVIDIA, instala los controladores propietarios." : null));
        var cuda = probe.CudaLibrariesFound();
        items.Add(new CheckItem("gpu-ai", "Tarjeta gráfica para la IA (CUDA)", false, cuda, cuda ? "Encontrada" : "No se han encontrado; el análisis irá por el procesador.", cuda ? null : "Opcional. Indica su carpeta con la variable MUNINN_CUDA_LIBS."));
        var geo = probe.GeoNamesFound();
        items.Add(new CheckItem("places", "Nombres de lugares sin conexión", false, geo, geo ? "Encontrados" : "Sin ellos la portada no pone el nombre del sitio.", geo ? null : "Opcional. Instálalos con tools/export-models/setup_models.sh o indica su carpeta con MUNINN_GEONAMES."));
        items.Add(Command("heif-convert", "Fotos HEIC del iPhone (libheif)", false, "sudo pacman -S libheif", heif.GetAwaiter().GetResult()));

        var disc = probe.DiscToolsProblem();
        items.Add(new CheckItem("disc-tools", "Crear discos Blu-ray", false, disc is null, disc ?? "Listo", disc is null ? null : "Opcional. Indica la carpeta de las herramientas con MUNINN_TOOLS (OpenBDAuth y tsMuxeR)."));
        var dvd = probe.DvdToolsFound();
        items.Add(new CheckItem("dvd-tools", "Crear DVD con menús (dvdauthor)", false, dvd, dvd ? "Listo" : "No está instalado.", dvd ? null : "Opcional. " + Muninn.Disc.DvdTools.InstallHint));
        var burn = probe.BurnTools();
        items.Add(new CheckItem("burn", "Grabar discos desde Muninn", false, burn.Preferred is not null, burn.Preferred is null ? "No hay programa de grabación." : burn.Preferred, burn.Preferred is null ? $"Opcional. Instala uno con: {BurnTools.InstallHint}" : null));
        return items;
    }

    public static bool AllRequiredOk(IEnumerable<CheckItem> items)
    {
        return items.Where(i => i.Required).All(i => i.Ok);
    }

    private static CheckItem Command(string command, string label, bool required, string install, bool ok)
    {
        return new CheckItem(command, label, required, ok, ok ? "Listo" : "No se encuentra", ok ? null : $"Instálalo con: {install}");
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
