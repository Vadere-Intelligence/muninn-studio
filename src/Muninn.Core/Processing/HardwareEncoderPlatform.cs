using Muninn.Core.Platforms;

namespace Muninn.Core.Processing;

/// <summary>
/// The per-OS part of hardware video encoding: which back ends "auto" tries and how a test encode is set up for each. One implementation per OS in its
/// own file (<c>LinuxHardwareEncoders</c>, <c>WindowsHardwareEncoders</c>, <c>MacHardwareEncoders</c>); the Windows and macOS ports extend theirs.
/// </summary>
public abstract class HardwareEncoderPlatform
{
    public static HardwareEncoderPlatform Current { get; } = For(Platform.Current);

    public static HardwareEncoderPlatform For(OsKind os)
    {
        return os switch
        {
            OsKind.Windows => new WindowsHardwareEncoders(),
            OsKind.MacOS => new MacHardwareEncoders(),
            _ => new LinuxHardwareEncoders(),
        };
    }

    /// <summary>Back ends "auto" tries, best first.</summary>
    public abstract IReadOnlyList<string> AutoCandidates { get; }

    public virtual bool Supports(string hardware)
    {
        return AutoCandidates.Contains(hardware);
    }

    /// <summary>Adds the ffmpeg input/filter arguments a back end needs to the test encode (<paramref name="args"/> holds the lavfi input).</summary>
    public abstract void Prepare(string hardware, List<string> args);
}

/// <summary>Linux: NVENC and VAAPI (the render node can be set with <c>MUNINN_VAAPI_DEVICE</c>).</summary>
public sealed class LinuxHardwareEncoders : HardwareEncoderPlatform
{
    public override IReadOnlyList<string> AutoCandidates { get; } = new[] { HardwareEncoders.Nvenc, HardwareEncoders.Vaapi };

    public override void Prepare(string hardware, List<string> args)
    {
        if (hardware == HardwareEncoders.Vaapi)
        {
            args.InsertRange(0, new[] { "-vaapi_device", Environment.GetEnvironmentVariable("MUNINN_VAAPI_DEVICE") ?? "/dev/dri/renderD128" });
            args.AddRange(new[] { "-vf", "format=nv12,hwupload" });
        }
    }
}
