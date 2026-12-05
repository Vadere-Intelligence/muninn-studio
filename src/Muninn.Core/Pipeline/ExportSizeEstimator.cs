using System.Globalization;

namespace Muninn.Core.Pipeline;

/// <summary>A size range for a file export: <see cref="Low"/> to <see cref="High"/> around the likely <see cref="Bytes"/>.</summary>
public sealed record ExportSizeEstimate(long Bytes, long Low, long High);

/// <summary>
/// Size of an exported file before it is rendered: bits per pixel per frame of the codec and CRF, scaled by resolution, frame rate and duration, plus the sound.
/// <para>
/// Calibration (2026-12-02): one 9.2 s photo slideshow export (1920x1080, 25 fps, 12.0 Mbit/s; a second one of 27.5 s was at 7.9 Mbit/s,
/// so real films land between 0.7x and 1.1x of the first) re-encoded with ffmpeg at 1080p25 with the settings of <see cref="OutputFormats"/>, measured:
/// libx264 medium crf 18 = 11.1 Mbit/s (0.214 bit/pixel/frame), crf 24 = 4.25 (0.082: one CRF step is about 2^(1/4.4)); libx265 medium crf 18 = 10.0 (0.90 of x264),
/// crf 24 = 4.0; VP9 crf 30 = 5.64 (0.109); SVT-AV1 crf 34 = 3.32 (0.064); ffmpeg MPEG-4 q3 = 18.6 (0.358); ProRes 422 HQ = 160.7 (3.10); MJPEG q3 yuvj422p = 40.8 (0.787).
/// MPEG-2 (12 Mbit/s, peak 15) and WMV (8 Mbit/s) have a fixed rate. The range is 0.5x to 1.15x of the likely figure for the codecs that follow the picture,
/// and 0.85x to 1.2x for the fixed ones. Hardware encoders (NVENC, VAAPI) make files 10-30 % bigger at the same CRF; that is inside the upper end of the range.
/// </para>
/// </summary>
public static class ExportSizeEstimator
{
    private const double RefPixels = 1920.0 * 1080.0;
    private const double RefFps = 25.0;

    /// <summary>Bits per pixel per frame at 1080p25 of the formats that follow the picture (constant quality).</summary>
    private static double BitsPerPixel(string format, string codec, int crf)
    {
        switch (format)
        {
            case "webm":
                return 0.109;
            case "webm-av1":
                return 0.064;
            case "avi":
                return 0.358;
            case "prores":
                return 3.10;
            case "avi-mjpeg":
                return 0.787;
            default:
                var x264 = 0.214 * Math.Pow(2, -(Math.Clamp(crf, 0, 51) - 18) / 4.4);
                return codec == "hevc" ? x264 * 0.90 : x264;
        }
    }

    /// <summary>Audio rate in kbit/s of the format's sound track.</summary>
    private static double AudioKbps(string format)
    {
        return format switch
        {
            "prores" or "avi-mjpeg" => 1536,
            "webm" or "webm-av1" => 160,
            "mpeg2" => 256,
            _ => 192,
        };
    }

    public static ExportSizeEstimate Estimate(double seconds, int width, int height, double fps, string format, string codec, int crf)
    {
        if (seconds <= 0 || width <= 0 || height <= 0)
        {
            return new ExportSizeEstimate(0, 0, 0);
        }

        double videoBitsPerSecond;
        double low;
        double high;
        switch (format)
        {
            case "mpeg2":
                videoBitsPerSecond = 12_000_000;
                (low, high) = (0.85, 1.25);
                break;
            case "wmv":
                videoBitsPerSecond = 8_000_000;
                (low, high) = (0.85, 1.2);
                break;
            case "prores":
                videoBitsPerSecond = Rate(format, codec, crf, width, height, fps);
                (low, high) = (0.85, 1.2);
                break;
            default:
                videoBitsPerSecond = Rate(format, codec, crf, width, height, fps);
                (low, high) = (0.5, 1.15);
                break;
        }

        var audio = AudioKbps(format) * 1000.0;
        long Bytes(double videoFactor)
        {
            return (long)(seconds * ((videoBitsPerSecond * videoFactor) + audio) / 8.0 * 1.01);
        }

        return new ExportSizeEstimate(Bytes(1), Bytes(low), Bytes(high));
    }

    private static double Rate(string format, string codec, int crf, int width, int height, double fps)
    {
        var pixels = (double)width * height;
        var perFrame = BitsPerPixel(format, codec, crf) * pixels * Math.Pow(pixels / RefPixels, -0.1);
        return perFrame * RefFps * Math.Pow(Math.Max(fps, 1) / RefFps, 0.8);
    }

    /// <summary>Size for people in the current language, e.g. «1,2 GB» or «340 MB» (decimal units, as the disc sizes).</summary>
    public static string Format(long bytes)
    {
        var es = Muninn.Core.Localization.Loc.Culture;
        return bytes >= 1_000_000_000 ? (bytes / 1e9).ToString("0.0", es) + " GB" : (bytes / 1e6).ToString("0", es) + " MB";
    }
}
