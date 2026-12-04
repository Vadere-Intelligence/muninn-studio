using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Core.Pipeline;

/// <summary>What a render of this size and kind needs, and whether this machine has it (the checks behind 8K and HDR10).</summary>
public sealed record RenderCheck(bool Ok, int Width, int Height, string Codec, string? Hardware, bool Hdr, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, double FreeRamGb, double? FreeGpuGb, double NeededRamGb, double NeededGpuGb);

/// <summary>
/// Limits of the export: H.264 stops at 4096 px, so 8K needs HEVC; every frame of an 8K picture is 132 MB of pixels that the renderer, the
/// read-back buffers and the encoder all hold at once, so the render first checks there is room for them, and (with a graphics card) that the encoder really
/// accepts that frame size, instead of failing half an hour in.
/// </summary>
public static class RenderLimits
{
    /// <summary>Widest picture H.264 level 5.2 can carry.</summary>
    public const int H264MaxWidth = 4096;

    public const int EightK = 7680;

    /// <summary>Containers that can carry HEVC with HDR10 signalling.</summary>
    public static bool HdrFormat(string? format)
    {
        return (format ?? "mp4").ToLowerInvariant() is "mp4" or "mkv" or "mov";
    }

    /// <summary>RAM and graphics memory (GB) a render of this size needs: a few frames in flight plus the textures of the transition.</summary>
    public static (double Ram, double Gpu) Needs(int width, int height, bool hdr)
    {
        var frameGb = (double)width * height * 4 / 1_073_741_824.0;
        // read-back ring (3) + frames waiting for ffmpeg (6) + decoded photos and the copies the renderer makes + the plane copies ffmpeg makes
        // (HDR works in 32-bit float planes) + the programs themselves
        var ram = (frameGb * 14) + (hdr ? (double)width * height * 12 / 1_073_741_824.0 * 2 : frameGb * 2) + 3;
        // output, two transition textures, blur and look buffers, the photo textures in use
        var gpu = (frameGb * 20) + 1;
        return (Math.Round(ram, 1), Math.Round(gpu, 1));
    }

    public static RenderCheck Check(int width, int height, string codec, string? hardware, bool hdr, string? format, double? freeRamGb = null, double? freeGpuGb = null, Func<string, string, int, int, bool>? encoderAccepts = null)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        var hevc = HardwareEncoders.IsHevc(codec);
        var big = Math.Max(width, height) > H264MaxWidth;
        if (big && !hevc)
        {
            problems.Add("El 8K necesita HEVC: H.264 no llega a tanta resolución.");
        }

        if (hdr && !hevc)
        {
            problems.Add("El HDR10 necesita HEVC.");
        }

        if (hdr && !HdrFormat(format))
        {
            problems.Add("El HDR10 se guarda en MP4, MKV o MOV.");
        }

        var needs = Needs(width, height, hdr);
        var ram = freeRamGb ?? FreeRamGb();
        if (big && ram < needs.Ram)
        {
            problems.Add(string.Format(CultureInfo.InvariantCulture, "Para este tamaño hacen falta unos {0:0.#} GB de memoria libres y ahora hay {1:0.#} GB. Cierra otros programas o baja el tamaño.", needs.Ram, ram));
        }

        double? gpu = freeGpuGb ?? FreeGpuGb();
        if (big && hardware is not null && gpu is { } g && g < needs.Gpu)
        {
            problems.Add(string.Format(CultureInfo.InvariantCulture, "La tarjeta gráfica necesita unos {0:0.#} GB libres para este tamaño y ahora tiene {1:0.#} GB.", needs.Gpu, g));
        }

        if (big && hardware is null && hevc)
        {
            warnings.Add("Sin tarjeta gráfica compatible el 8K se codifica con el procesador y tarda mucho.");
        }

        if (hdr && hardware is not null)
        {
            warnings.Add("Con la tarjeta gráfica el vídeo queda marcado como HDR10 (BT.2020 y PQ) pero sin los datos de brillo del máster; con el procesador los lleva.");
        }

        if (hdr)
        {
            warnings.Add("Las fotos y vídeos se han ajustado en SDR: el HDR10 los coloca bien en el brillo del televisor, pero no añade más luz que la que ya tenían.");
        }

        if (big && hardware is not null && encoderAccepts is not null && problems.Count == 0 && !encoderAccepts(hardware, codec, width, height))
        {
            warnings.Add("La tarjeta gráfica no admite este tamaño: se usará el procesador.");
            hardware = null;
        }

        return new RenderCheck(problems.Count == 0, width, height, hevc ? "hevc" : "h264", hardware, hdr, problems, warnings, Math.Round(ram, 1), gpu is { } v ? Math.Round(v, 1) : null, needs.Ram, needs.Gpu);
    }

    /// <summary>MemAvailable from /proc/meminfo, in GB (large when it cannot be read).</summary>
    public static double FreeRamGb()
    {
        if (!Muninn.Core.Platforms.Platform.IsLinux)
        {
            // GC knows the physical memory limit on every OS; the total minus what this process holds is a fair guess of what is free.
            var info = GC.GetGCMemoryInfo();
            return info.TotalAvailableMemoryBytes > 0 ? Math.Max(0.5, (info.TotalAvailableMemoryBytes - GC.GetTotalMemory(false)) / 1_073_741_824.0) : 64;
        }

        try
        {
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                {
                    var kb = double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture);
                    return kb / 1_048_576.0;
                }
            }
        }
        catch (IOException)
        {
        }

        return 64;
    }

    /// <summary>Free memory of the first NVIDIA card in GB (null without one).</summary>
    public static double? FreeGpuGb()
    {
        try
        {
            var result = ProcessRunner.RunAsync("nvidia-smi", new[] { "--query-gpu=memory.free", "--format=csv,noheader,nounits" }).GetAwaiter().GetResult();
            if (result.ExitCode == 0 && double.TryParse(result.StdOut.Split('\n')[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mib))
            {
                return mib / 1024.0;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            // no nvidia-smi on this machine (ProcessRunner reports a missing program as a FileNotFoundException)
        }

        return null;
    }
}
