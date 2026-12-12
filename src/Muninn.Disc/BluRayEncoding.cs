using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Disc;

/// <summary>A Blu-ray video format the project frame rate is mapped to.</summary>
/// <param name="FrameRate">ffmpeg frame rate (rational) of the encoded stream.</param>
/// <param name="FakeInterlaced">Progressive pictures flagged as interlaced: how 25p / 29.97p content is stored as 1080i50 / 1080i59.94.</param>
/// <param name="Label">Human readable, e.g. "1080p23.976".</param>
public sealed record BdVideoFormat(string FrameRate, bool FakeInterlaced, int Gop, string Label)
{
    /// <summary>Frame rate as a number, the value tsMuxer (and OpenBDAuth) call <c>fps</c>.</summary>
    public double FpsValue => RateOf(FrameRate);

    private static double RateOf(string rate)
    {
        var parts = rate.Split('/');
        return parts.Length == 2
            ? double.Parse(parts[0], CultureInfo.InvariantCulture) / double.Parse(parts[1], CultureInfo.InvariantCulture)
            : double.Parse(rate, CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Blu-ray compliant elementary streams: H.264 High@4.1 1080 and AC-3. The settings are those of <c>bluray/encode_bd.sh</c>
/// (x264 <c>bluray-compat</c>, closed GOP of one second, VBV 30 Mbit at 25 Mbps max, AUD, NAL-HRD VBR).
/// </summary>
public static class BluRayEncoding
{
    public const int Width = 1920;
    public const int Height = 1080;
    public const string AudioBitrate = "384k";

    /// <summary>
    /// 1080 Blu-ray allows 24p (23.976 or 24), 1080i50 and 1080i59.94. Mapping of the project frame rate:
    /// 23.976 -> 1080p23.976; 24 -> 1080p24; 25 -> 1080i50 (25 progressive frames flagged as 50 fields); 29.97 and 30 -> 1080i59.94;
    /// above 33 the rate is halved until it is a disc rate (48 -> 24, 50 -> 25, 60 -> 30, 100 -> 25, 120 -> 30) because 1080p48/50/60 does not exist
    /// on the disc. Anything between 24.5 and 27 counts as 25, below 23 as 23.976.
    /// </summary>
    public static BdVideoFormat ChooseFormat(Fps fps)
    {
        var v = fps.Value;
        while (v > 33)
        {
            v /= 2;
        }

        if (v <= 24.5)
        {
            return Math.Abs(v - 24.0) < 0.01
                ? new BdVideoFormat("24/1", false, 24, "1080p24")
                : new BdVideoFormat("24000/1001", false, 24, "1080p23.976");
        }

        if (v <= 27)
        {
            return new BdVideoFormat("25/1", true, 25, "1080i50 (25 progressive frames)");
        }

        return new BdVideoFormat("30000/1001", true, 30, "1080i59.94 (29.97 progressive frames)");
    }

    public static string X264Params(BdVideoFormat format, int maxRateKbps = 25000, int bufferKbps = 30000)
    {
        var p = $"bluray-compat=1:level=4.1:vbv-maxrate={maxRateKbps}:vbv-bufsize={bufferKbps}:keyint={format.Gop}:min-keyint=1:open-gop=0:bframes=3:ref=4:slices=4:nal-hrd=vbr:aud=1:colorprim=bt709:transfer=bt709:colormatrix=bt709:fullrange=off";
        return format.FakeInterlaced ? p + ":tff=1:fake-interlaced=1" : p;
    }

    public static List<string> VideoArgs(string input, string output, BdVideoFormat format, string preset = "medium", int maxRateKbps = 25000, int bufferKbps = 30000, int avgKbps = 15000)
    {
        // scale+pad keeps the picture undistorted if the project is not 16:9; fps converts only when the rates differ.
        var filter = $"scale={Width}:{Height}:force_original_aspect_ratio=decrease:flags=lanczos,pad={Width}:{Height}:(ow-iw)/2:(oh-ih)/2,fps={format.FrameRate},format=yuv420p,setsar=1";
        return new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y", "-i", input, "-map", "0:v:0", "-an",
            "-vf", filter,
            "-c:v", "libx264", "-preset", preset, "-profile:v", "high", "-level:v", "4.1", "-b:v", avgKbps.ToString(CultureInfo.InvariantCulture) + "k",
            "-x264-params", X264Params(format, maxRateKbps, bufferKbps),
            "-f", "h264", output,
        };
    }

    public static List<string> AudioArgs(string input, string output)
    {
        return new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y", "-i", input, "-vn",
            "-c:a", "ac3", "-b:a", AudioBitrate, "-ar", "48000", "-ac", "2", "-f", "ac3", output,
        };
    }

    public static async Task EncodeVideoAsync(string input, string output, BdVideoFormat format, string preset, CancellationToken ct, int maxRateKbps = 25000, int bufferKbps = 30000, int avgKbps = 15000)
    {
        await ProcessRunner.RunCheckedAsync("ffmpeg", VideoArgs(input, output, format, preset, maxRateKbps, bufferKbps, avgKbps), cancellationToken: ct).ConfigureAwait(false);
    }

    public static async Task EncodeAudioAsync(string input, string output, CancellationToken ct)
    {
        await ProcessRunner.RunCheckedAsync("ffmpeg", AudioArgs(input, output), cancellationToken: ct).ConfigureAwait(false);
    }
}
