using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Muninn.Core.Platforms;
using Muninn.Core.Processing;
using Muninn.Core.Localization;

namespace Muninn.Disc.Burning;

/// <summary>A command line that writes an image to a disc.</summary>
public sealed record BurnCommand(string Tool, string FileName, IReadOnlyList<string> Arguments);

/// <summary>Which burning programs are installed and how to get the missing ones.</summary>
public sealed record BurnTools(bool Growisofs, bool Xorriso, bool Cdrecord, bool Imapi = false, bool Drutil = false)
{
    public static string InstallHint => InstallCommand.For("dvd+rw-tools", "growisofs", "dvd+rw-tools");

    public string? Preferred => Drutil ? "drutil" : Growisofs ? "growisofs" : Xorriso ? "xorriso" : Cdrecord ? "cdrecord" : Imapi ? "imapi" : null;

    /// <summary>Looks for the programs in PATH (no program is run).</summary>
    public static BurnTools Detect(IEnumerable<string>? pathDirs = null)
    {
        var dirs = pathDirs?.Where(d => d.Length > 0).ToList();
        bool Has(string tool)
        {
            // Injected folders (tests) are searched as they are; otherwise the central locator decides.
            return dirs is null ? ToolLocator.Find(tool) is not null : dirs.Any(d => File.Exists(System.IO.Path.Combine(d, tool)));
        }

        return new BurnTools(Has("growisofs"), Has("xorriso"), Has("cdrecord"), Drutil: Has("drutil"));
    }
}

public static class BurnCommands
{
    /// <summary>
    /// growisofs: <c>-Z device=image</c> starts a new disc (blank BD-R or a rewritable disc that is overwritten); <c>-dvd-compat</c> closes it so any player reads it.
    /// xorriso and cdrecord are the fallbacks. Speed 0 = let the drive choose.
    /// </summary>
    public static BurnCommand Build(string tool, string device, string iso, int speed)
    {
        var s = speed.ToString(CultureInfo.InvariantCulture);
        return tool switch
        {
            // macOS: `drutil -drive <n> burn` writes a ready-made image (ISO/UDF); Muninn does the read-back itself, so drutil's own verify is off.
            // drutil ejects after burning unless told to mount the disc: -mount keeps it in the drive for the read-back (Muninn ejects afterwards).
            "drutil" => new BurnCommand(tool, "drutil", new[] { "-drive", device, "burn", "-noverify", "-mount" }.Concat(speed > 0 ? new[] { "-speed", s } : Array.Empty<string>()).Concat(new[] { iso }).ToList()),
            "growisofs" => new BurnCommand(tool, "growisofs", new[] { "-dvd-compat" }.Concat(speed > 0 ? new[] { "-speed=" + s } : Array.Empty<string>()).Concat(new[] { "-Z", device + "=" + iso }).ToList()),
            "xorriso" => new BurnCommand(tool, "xorriso", new[] { "-as", "cdrecord", "-v", "dev=" + device }.Concat(speed > 0 ? new[] { "speed=" + s } : Array.Empty<string>()).Concat(new[] { iso }).ToList()),
            "cdrecord" => new BurnCommand(tool, "cdrecord", new[] { "-v", "dev=" + device }.Concat(speed > 0 ? new[] { "speed=" + s } : Array.Empty<string>()).Concat(new[] { iso }).ToList()),
            // Windows: the built-in IMAPI2 burns inside the process (ImapiBurnRunner); the "command" only carries its parameters.
            "imapi" => new BurnCommand(tool, "imapi2", new[] { "--device", device, "--speed", s, "--image", iso }),
            _ => throw new ArgumentException($"Unknown burning tool '{tool}'.", nameof(tool)),
        };
    }

    private static readonly Regex GrowPercent = new(@"\((\d+(?:\.\d+)?)%\)", RegexOptions.Compiled);
    // drutil burn: "Burning Track 1: [=====     ] 45%" (a bar redrawn with carriage returns; each redraw arrives as a line).
    private static readonly Regex DrutilPercent = new(@"^\s*(?:Burning|Writing|Finishing)[^%]*?\b(\d{1,3})%", RegexOptions.Compiled);
    private static readonly Regex CdrecordTrack = new(@"(\d+) of (\d+) MB written", RegexOptions.Compiled);

    /// <summary>Progress (0..1) from a line of growisofs ("1234/5678 (21.7%) @4.0x") or xorriso / cdrecord ("120 of 4000 MB written"); null for other lines.</summary>
    public static double? ParseProgress(string line)
    {
        var d = DrutilPercent.Match(line);
        if (d.Success && double.TryParse(d.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var drutil))
        {
            return Math.Clamp(drutil / 100.0, 0, 1);
        }

        var g = GrowPercent.Match(line);
        if (g.Success && double.TryParse(g.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
        {
            return Math.Clamp(percent / 100.0, 0, 1);
        }

        var c = CdrecordTrack.Match(line);
        if (c.Success && double.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture) > 0)
        {
            return Math.Clamp(double.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture) / double.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture), 0, 1);
        }

        return null;
    }
}

/// <summary>Runs a burn command. The real one starts the program; the dry run only pretends.</summary>
public interface IBurnRunner
{
    Task RunAsync(BurnCommand command, Action<double> progress, CancellationToken ct);
}

public sealed class ProcessBurnRunner : IBurnRunner
{
    public async Task RunAsync(BurnCommand command, Action<double> progress, CancellationToken ct)
    {
        void Line(string line)
        {
            if (BurnCommands.ParseProgress(line) is { } p)
            {
                progress(p);
            }
        }

        var result = await ProcessRunner.RunAsync(command.FileName, command.Arguments, Line, Line, cancellationToken: ct).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }

        if (result.ExitCode != 0)
        {
            var tail = string.Join('\n', result.StdErr.Split('\n').Where(l => l.Trim().Length > 0).TakeLast(4));
            throw new InvalidOperationException(Loc.T("disc.burn.toolFailed", ("tool", command.Tool), ("code", result.ExitCode), ("tail", tail)));
        }
    }
}

/// <summary>Never starts a program and never opens a device. Records what it would have run, for tests and the app's review.</summary>
public sealed class DryRunBurnRunner : IBurnRunner
{
    public List<BurnCommand> Commands { get; } = new();

    /// <summary>Pause between the simulated progress steps.</summary>
    public TimeSpan Step { get; init; } = TimeSpan.FromMilliseconds(120);

    public async Task RunAsync(BurnCommand command, Action<double> progress, CancellationToken ct)
    {
        Commands.Add(command);
        for (var i = 1; i <= 20; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (Step > TimeSpan.Zero)
            {
                await Task.Delay(Step, ct).ConfigureAwait(false);
            }

            progress(i / 20.0);
        }
    }
}

/// <param name="Kind">What the image is (it decides the media it can go on); null reads it from the image.</param>
public sealed record BurnRequest(string Iso, OpticalDrive Drive, int Speed = 0, bool Verify = true, DiscImageKind? Kind = null);

public sealed record BurnResult(bool DryRun, bool Verified, double Seconds, string Tool, IReadOnlyList<string>? Warnings = null);

/// <summary>Checks the media, burns the image and reads it back to compare.</summary>
public sealed class DiscBurner
{
    private readonly IBurnRunner _runner;
    private readonly BurnTools _tools;
    private readonly Func<OpticalDrive, long, Stream> _openForVerify;
    private readonly Func<OpticalDrive, CancellationToken, Task>? _eject;

    /// <param name="openForVerify">Opens what was written (read-only): the device, or in tests any stream. Gets the drive and the number of bytes to compare.</param>
    /// <param name="eject">Opens the tray once everything is done; null = never (tests, simulations).</param>
    public DiscBurner(IBurnRunner runner, BurnTools tools, Func<OpticalDrive, long, Stream>? openForVerify = null, Func<OpticalDrive, CancellationToken, Task>? eject = null)
    {
        _runner = runner;
        _tools = tools;
        _openForVerify = openForVerify ?? ((drive, _) => new FileStream(drive.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        _eject = eject;
    }

    /// <summary>How many times to try to open the disc for verification (the drive needs a while to load the medium again) and the pause between tries.</summary>
    public int OpenAttempts { get; init; } = 30;
    public TimeSpan OpenRetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public bool DryRun => _runner is DryRunBurnRunner;

    /// <summary>
    /// Why this disc cannot take the image, in the person's language; null when it can. A Blu-ray image needs a BD-R or BD-RE, a DVD-Video image a
    /// recordable DVD (DVD players cannot read it from a Blu-ray disc) and an AVCHD image either.
    /// </summary>
    public static string? CheckMedia(OpticalDrive drive, long isoBytes, DiscImageKind kind = DiscImageKind.BluRay)
    {
        if (kind == DiscImageKind.BluRay && !drive.WritesBluRay)
        {
            return Loc.T("disc.burn.noBluRay");
        }

        var media = drive.Media;
        if (media is null)
        {
            return Loc.T("disc.burn.noDisc");
        }

        var kindName = media.Kind ?? Loc.T("disc.burn.unknownKind");
        var isDvd = media.Kind is not null && media.Kind.StartsWith("DVD", StringComparison.Ordinal);
        switch (kind)
        {
            case DiscImageKind.BluRay when !media.IsBluRay:
                return Loc.T("disc.burn.notBluRay", ("kind", kindName));
            case DiscImageKind.Dvd when media.IsBluRay:
                return Loc.T("disc.burn.dvdOnBluRay", ("kind", kindName));
            case DiscImageKind.Dvd when !isDvd:
                return Loc.T("disc.burn.notDvd", ("kind", kindName));
            case DiscImageKind.Avchd when media.IsBluRay && !drive.WritesBluRay:
                return Loc.T("disc.burn.noBluRay");
            case DiscImageKind.Avchd when !media.IsBluRay && !isDvd:
                return Loc.T("disc.burn.notDvdOrBluRay", ("kind", kindName));
        }

        if (media.Kind == "BD-ROM")
        {
            return Loc.T("disc.burn.bdRom");
        }

        if (media.Kind == "DVD-ROM")
        {
            return Loc.T("disc.burn.dvdRom");
        }

        if (!media.IsBlank && !media.IsRewritable)
        {
            return Loc.T(media.IsBluRay ? "disc.burn.hasData" : "disc.burn.hasDataDvd");
        }

        if (!media.CapacityIsNominal && media.CapacityBytes is { } capacity && isoBytes > capacity)
        {
            return Loc.T("disc.burn.tooBig", ("size", (isoBytes / 1_000_000_000.0).ToString("F1", CultureInfo.InvariantCulture)), ("capacity", (capacity / 1_000_000_000.0).ToString("F1", CultureInfo.InvariantCulture)));
        }

        return null;
    }

    /// <summary>A caution (plain Spanish) when only the nominal capacity of the disc is known and the image does not fit a single layer; null otherwise.</summary>
    public static string? CheckMediaWarning(OpticalDrive drive, long isoBytes)
    {
        if (drive.Media is { CapacityIsNominal: true, CapacityBytes: { } capacity } && isoBytes > capacity)
        {
            return Loc.T("disc.burn.capacityUnknown", ("size", (isoBytes / 1_000_000_000.0).ToString("F1", CultureInfo.InvariantCulture)), ("capacity", (capacity / 1_000_000_000.0).ToString("F1", CultureInfo.InvariantCulture)));
        }

        return null;
    }

    public async Task<BurnResult> BurnAsync(BurnRequest request, Action<string, double> progress, CancellationToken ct)
    {
        var iso = new FileInfo(request.Iso);
        if (!iso.Exists)
        {
            throw new FileNotFoundException(Loc.T("disc.burn.noImage"), request.Iso);
        }

        if (CheckMedia(request.Drive, iso.Length, request.Kind ?? DiscImage.Resolve(iso.FullName)) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        var warnings = new List<string>();
        if (CheckMediaWarning(request.Drive, iso.Length) is { } caution)
        {
            warnings.Add(caution);
        }

        var tool = _tools.Preferred ?? (DryRun ? "growisofs" : throw new InvalidOperationException(Loc.T("disc.burn.noTool", ("hint", BurnTools.InstallHint))));
        var command = BurnCommands.Build(tool, request.Drive.Path, iso.FullName, request.Speed);
        var watch = Stopwatch.StartNew();
        progress("burning", 0);
        await _runner.RunAsync(command, p => progress("burning", p), ct).ConfigureAwait(false);

        var verified = false;
        if (request.Verify)
        {
            progress("verifying", 0);
            verified = await VerifyAsync(request.Drive, iso, p => progress("verifying", p), ct).ConfigureAwait(false);
            if (!verified)
            {
                throw new InvalidOperationException(Loc.T("disc.burn.verifyFailed"));
            }
        }

        if (_eject is not null)
        {
            // The tray opens only now: the burn command no longer ejects, so the drive is still loaded for the read-back above.
            try
            {
                await _eject(request.Drive, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                warnings.Add(Loc.T("disc.burn.ejectFailed"));
            }
        }

        progress("done", 1);
        return new BurnResult(DryRun, verified, watch.Elapsed.TotalSeconds, tool, warnings);
    }

    /// <summary>Reads back as many bytes as the image has and compares SHA-256 with the image.</summary>
    private async Task<bool> VerifyAsync(OpticalDrive drive, FileInfo iso, Action<double> progress, CancellationToken ct)
    {
        await using var disc = await OpenWhenReadyAsync(drive, iso.Length, ct).ConfigureAwait(false);
        await using var image = iso.OpenRead();
        using var a = SHA256.Create();
        using var b = SHA256.Create();
        var bufferA = new byte[1 << 20];
        var bufferB = new byte[1 << 20];
        long done = 0;
        while (done < iso.Length)
        {
            ct.ThrowIfCancellationRequested();
            var want = (int)Math.Min(bufferA.Length, iso.Length - done);
            var readA = await ReadFullAsync(image, bufferA, want, ct).ConfigureAwait(false);
            var readB = await ReadFullAsync(disc, bufferB, want, ct).ConfigureAwait(false);
            if (readA != want || readB != want)
            {
                return false;
            }

            a.TransformBlock(bufferA, 0, readA, null, 0);
            b.TransformBlock(bufferB, 0, readB, null, 0);
            done += want;
            progress((double)done / iso.Length);
        }

        a.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        b.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return a.Hash!.AsSpan().SequenceEqual(b.Hash!);
    }

    /// <summary>The drive can need a few seconds to load the medium again after the burn: retry while it is not ready.</summary>
    private async Task<Stream> OpenWhenReadyAsync(OpticalDrive drive, long bytes, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return _openForVerify(drive, bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= Math.Max(1, OpenAttempts))
                {
                    throw new InvalidOperationException(Loc.T("disc.burn.notReadyToVerify"), ex);
                }

                await Task.Delay(OpenRetryDelay, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task<int> ReadFullAsync(Stream stream, byte[] buffer, int count, CancellationToken ct)
    {
        var total = 0;
        while (total < count)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total, count - total), ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            total += n;
        }

        return total;
    }
}
