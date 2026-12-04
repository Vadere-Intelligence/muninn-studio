namespace Muninn.Core.Processing;

/// <summary>
/// macOS hardware encoders: VideoToolbox (<c>h264_videotoolbox</c>, <c>hevc_videotoolbox</c>), on Apple Silicon and on Intel Macs with a media engine.
/// It is only used for the intermediate render and plain exports. Disc encodes (Blu-ray, UHD Blu-ray, DVD) always go through x264 / x265 / mpeg2video,
/// whose VBV, level and HRD settings VideoToolbox cannot honour, so the "VT cannot do it" fallback is simply the software path those builders already use.
/// </summary>
public sealed class MacHardwareEncoders : HardwareEncoderPlatform
{
    public override IReadOnlyList<string> AutoCandidates { get; } = new[] { HardwareEncoders.Videotoolbox };

    /// <summary>VideoToolbox needs no device set-up; the test frame is already in a format it takes (yuv420p). <c>-allow_sw 0</c> makes a Mac without the hardware fail the probe instead of encoding slowly in software.</summary>
    public override void Prepare(string hardware, List<string> args)
    {
        args.AddRange(new[] { "-allow_sw", "0" });
    }
}
