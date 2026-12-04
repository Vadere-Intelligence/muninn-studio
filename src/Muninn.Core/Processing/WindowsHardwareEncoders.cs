namespace Muninn.Core.Processing;

/// <summary>Windows hardware encoders. STUB for the Windows port: NVENC works with the same arguments; add Intel QSV (<c>h264_qsv</c>) and AMD AMF (<c>h264_amf</c>) here.</summary>
public sealed class WindowsHardwareEncoders : HardwareEncoderPlatform
{
    public override IReadOnlyList<string> AutoCandidates { get; } = new[] { HardwareEncoders.Nvenc };

    public override void Prepare(string hardware, List<string> args)
    {
    }
}
