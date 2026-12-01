using System.Globalization;
using Muninn.Core.Model;
using Muninn.Core.Processing;

namespace Muninn.Disc;

/// <summary>Which kind of disc is authored.</summary>
public enum DiscFormat
{
    /// <summary>Blu-ray (BD-ROM version 2): 1080, H.264, AC-3.</summary>
    Bd,

    /// <summary>Ultra HD Blu-ray (BD-ROM version 3): 2160p HEVC Main 10, AC-3. Menus are HDMV as on a Blu-ray.</summary>
    Uhd,

    /// <summary>DVD-Video: MPEG-2 720x576 (PAL) or 720x480 (NTSC), anamorphic 16:9, AC-3, authored with dvdauthor and spumux.</summary>
    Dvd,

    /// <summary>AVCHD: the 1080 Blu-ray streams in an AVCHD folder (no menus, the player offers its own title list) for DVD, SD card or BD-R.</summary>
    Avchd,
}

/// <summary>
/// Ultra HD Blu-ray compliant elementary streams (see <c>bluray/UHD.md</c>): HEVC Main 10, level 5.1 high tier, 3840x2160 progressive, SDR with
/// BT.709 signalling, x265 <c>--uhd-bd</c>, closed GOP of one second, VBV capped below the read rate of the disc, AC-3 as on a Blu-ray.
/// </summary>
public static class UhdEncoding
{
    public const int Width = 3840;
    public const int Height = 2160;

    /// <summary>Video peak (and VBV buffer) in kbit/s. 60 Mbit/s plus audio and transport overhead stays under the 64 Mbit/s of the inner zone of a 50 GB disc.</summary>
    public const int DefaultMaxRateKbps = 60000;

    /// <summary>x265 constant rate factor: transparent for slides and Ken Burns at 2160p, and the cap above keeps peaks legal.</summary>
    public const int DefaultCrf = 17;

    /// <summary>
    /// A UHD disc carries 2160p at 23.976, 24, 25, 29.97, 50 and 59.94 pictures a second, all progressive (no fake interlacing and no halving as on
    /// a 1080 Blu-ray). The project rate snaps to the nearest one: up to 24.5 -> 23.976 (24 stays 24), up to 27 -> 25, up to 40 -> 29.97, up to 55 -> 50, else 59.94.
    /// </summary>
    public static BdVideoFormat ChooseFormat(Fps fps)
    {
        var v = fps.Value;
        if (v <= 24.5)
        {
            return Math.Abs(v - 24.0) < 0.01 ? new BdVideoFormat("24/1", false, 24, "2160p24") : new BdVideoFormat("24000/1001", false, 24, "2160p23.976");
        }

        if (v <= 27)
        {
            return new BdVideoFormat("25/1", false, 25, "2160p25");
        }

        if (v <= 40)
        {
            return new BdVideoFormat("30000/1001", false, 30, "2160p29.97");
        }

        return v <= 55 ? new BdVideoFormat("50/1", false, 50, "2160p50") : new BdVideoFormat("60000/1001", false, 60, "2160p59.94");
    }

    /// <summary>The frame rates a UHD disc has, as ffmpeg rationals.</summary>
    public static readonly IReadOnlyList<string> AllowedRates = new[] { "24000/1001", "24/1", "25/1", "30000/1001", "50/1", "60000/1001" };

    /// <summary>x265 parameters: <c>uhd-bd</c> sets Main 10 5.1 high tier rules; the rest is explicit so the stream does not depend on x265 defaults.</summary>
    public static string X265Params(BdVideoFormat format, int maxRateKbps = DefaultMaxRateKbps)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"uhd-bd=1:level-idc=5.1:high-tier=1:vbv-maxrate={maxRateKbps}:vbv-bufsize={maxRateKbps}:keyint={format.Gop}:min-keyint=1:open-gop=0:aud=1:repeat-headers=1:hrd=1:colorprim=bt709:transfer=bt709:colormatrix=bt709:range=limited:info=0:log-level=error");
    }

    public static List<string> VideoArgs(string input, string output, BdVideoFormat format, string preset = "medium", int crf = DefaultCrf, int maxRateKbps = DefaultMaxRateKbps)
    {
        // scale+pad keeps the picture undistorted when the project is not 16:9; fps converts only when the rates differ; 10-bit 4:2:0 is the only pixel format of the profile.
        var filter = $"scale={Width}:{Height}:force_original_aspect_ratio=decrease:flags=lanczos,pad={Width}:{Height}:(ow-iw)/2:(oh-ih)/2,fps={format.FrameRate},format=yuv420p10le,setsar=1";
        return new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostats", "-y", "-i", input, "-map", "0:v:0", "-an",
            "-vf", filter,
            "-c:v", "libx265", "-preset", preset, "-profile:v", "main10", "-crf", crf.ToString(CultureInfo.InvariantCulture),
            "-x265-params", X265Params(format, maxRateKbps),
            "-f", "hevc", output,
        };
    }

    public static async Task EncodeVideoAsync(string input, string output, BdVideoFormat format, string preset, int crf, int maxRateKbps, CancellationToken ct)
    {
        await ProcessRunner.RunCheckedAsync("ffmpeg", VideoArgs(input, output, format, preset, crf, maxRateKbps), cancellationToken: ct).ConfigureAwait(false);
    }
}
