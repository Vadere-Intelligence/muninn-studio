namespace Muninn.Core.Processing;

/// <summary>
/// Windows: NVENC (NVIDIA), QSV (Intel Quick Sync) and AMF (AMD). A back end counts only when this ffmpeg build lists its encoder
/// (<c>ffmpeg -encoders</c>); <see cref="HardwareEncoders"/> then proves it with a tiny test encode, so a listed encoder without the matching card is never picked.
/// </summary>
public sealed class WindowsHardwareEncoders : HardwareEncoderPlatform
{
    private static readonly Lazy<string> EncoderList = new(ReadEncoderList);

    public override IReadOnlyList<string> AutoCandidates { get; } = new[] { HardwareEncoders.Nvenc, HardwareEncoders.Qsv, HardwareEncoders.Amf };

    public override bool Supports(string hardware)
    {
        return AutoCandidates.Contains(hardware) && HardwareEncoders.IsListed(EncoderList.Value, HardwareEncoders.EncoderName("h264", hardware));
    }

    public override void Prepare(string hardware, List<string> args)
    {
        // QSV and AMF take system-memory NV12 frames; NVENC accepts the default format.
        if (hardware is HardwareEncoders.Qsv or HardwareEncoders.Amf)
        {
            args.AddRange(new[] { "-vf", "format=nv12" });
        }
    }

    private static string ReadEncoderList()
    {
        try
        {
            var result = ProcessRunner.RunAsync("ffmpeg", new[] { "-hide_banner", "-encoders" }).GetAwaiter().GetResult();
            return result.ExitCode == 0 ? result.StdOut : string.Empty;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return string.Empty;
        }
    }
}
