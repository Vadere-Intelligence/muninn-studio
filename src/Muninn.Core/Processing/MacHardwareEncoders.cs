namespace Muninn.Core.Processing;

/// <summary>macOS hardware encoders. STUB for the macOS port: add VideoToolbox (<c>h264_videotoolbox</c>, <c>hevc_videotoolbox</c>) here; until then the software encoders are used.</summary>
public sealed class MacHardwareEncoders : HardwareEncoderPlatform
{
    public override IReadOnlyList<string> AutoCandidates { get; } = Array.Empty<string>();

    public override void Prepare(string hardware, List<string> args)
    {
    }
}
