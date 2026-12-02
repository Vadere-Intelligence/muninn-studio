using Muninn.Core.Processing;
using Muninn.Disc.Burning;

namespace Muninn.Server;

public sealed record BurnStartParams(string Iso, string Device, int Speed = 0, bool Verify = true, bool DryRun = false);

/// <summary>
/// Burning a disc from the app. Drives are read from the udev database (nothing is sent to the hardware). Setting <c>MUNINN_BURN_DRYRUN=1</c> makes
/// every burn a simulation whatever the client asks, <c>MUNINN_FAKE_DRIVE=1</c> lists a pretend blank BD-R (and implies the simulation) and <c>MUNINN_NO_BURN_TOOLS=1</c> pretends no burning program is installed: that is how the app is developed and reviewed.
/// </summary>
public sealed class BurnService
{
    private readonly IDriveProbe _probe;
    private readonly Func<BurnTools> _tools;
    private readonly bool _forceDryRun;
    private readonly Func<IBurnRunner>? _dryRunner;
    private readonly Func<OpticalDrive, long, Stream>? _verifyStream;
    private readonly Func<OpticalDrive, string?>? _mediaInfo;
    private readonly Func<OpticalDrive, CancellationToken, Task>? _eject;
    private readonly object _lock = new();
    private CancellationTokenSource? _current;

    public BurnService(IDriveProbe probe, Func<BurnTools> tools, bool forceDryRun, Func<IBurnRunner>? dryRunner = null, Func<OpticalDrive, long, Stream>? verifyStream = null, Func<OpticalDrive, string?>? mediaInfo = null, Func<OpticalDrive, CancellationToken, Task>? eject = null)
    {
        _mediaInfo = mediaInfo;
        _eject = eject;
        _probe = probe;
        _tools = tools;
        _forceDryRun = forceDryRun;
        _dryRunner = dryRunner;
        _verifyStream = verifyStream;
    }

    public static BurnService FromEnvironment()
    {
        var fake = Environment.GetEnvironmentVariable("MUNINN_FAKE_DRIVE") == "1";
        var dry = Environment.GetEnvironmentVariable("MUNINN_BURN_DRYRUN") == "1" || fake;
        return new BurnService(fake ? new FakeDriveProbe(FakeDriveProbe.BlankBluRay()) : new UdevDriveProbe(), () => Environment.GetEnvironmentVariable("MUNINN_NO_BURN_TOOLS") == "1" ? new BurnTools(false, false, false) : BurnTools.Detect(), dry, null, null, fake ? null : ReadMediaInfo, fake ? null : EjectAsync);
    }

    /// <summary>Asks <c>dvd+rw-mediainfo</c> for the real free space of a Blu-ray in the drive (a read-only query); null when the program is missing or fails.</summary>
    private static string? ReadMediaInfo(OpticalDrive drive)
    {
        try
        {
            var result = ProcessRunner.RunAsync("dvd+rw-mediainfo", new[] { drive.Path }, cancellationToken: new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token).GetAwaiter().GetResult();
            return result.ExitCode == 0 ? result.StdOut : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
    }

    private static async Task EjectAsync(OpticalDrive drive, CancellationToken ct)
    {
        await ProcessRunner.RunAsync("eject", new[] { drive.Path }, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>A Blu-ray in the drive gets its real capacity when the tool can tell (BD-25, 50, 66 and 100 look the same to udev); otherwise it keeps the nominal one.</summary>
    private OpticalDrive Refine(OpticalDrive drive)
    {
        if (_mediaInfo is null || drive.Media is not { IsBluRay: true, CapacityIsNominal: true } media || media.Kind == "BD-ROM")
        {
            return drive;
        }

        return drive with { Media = UdevParser.WithRealCapacity(media, _mediaInfo(drive)) };
    }

    public object Devices()
    {
        var tools = _tools();
        var drives = _probe.List().Select(Refine).Select(d => new
        {
            path = d.Path,
            name = d.Name,
            writesBluRay = d.WritesBluRay,
            media = d.Media is null ? null : new
            {
                kind = d.Media.Kind,
                state = d.Media.State,
                capacityBytes = d.Media.CapacityBytes,
                capacityIsNominal = d.Media.CapacityIsNominal,
                blank = d.Media.IsBlank,
                rewritable = d.Media.IsRewritable,
            },
        }).ToList();
        return new
        {
            tool = tools.Preferred,
            tools = new { growisofs = tools.Growisofs, xorriso = tools.Xorriso, cdrecord = tools.Cdrecord },
            installHint = tools.Preferred is null ? BurnTools.InstallHint : null,
            dryRun = _forceDryRun,
            drives,
        };
    }

    /// <summary>Why this image cannot go on the disc in this drive right now (plain Spanish), or null.</summary>
    public string? Check(string device, string iso)
    {
        var drive = _probe.List().FirstOrDefault(d => d.Path == device);
        if (drive is null)
        {
            return "No encuentro esa grabadora.";
        }

        drive = Refine(drive);

        if (!File.Exists(iso))
        {
            return "No encuentro la imagen del disco.";
        }

        return DiscBurner.CheckMedia(drive, new FileInfo(iso).Length);
    }

    public async Task<BurnResult> BurnAsync(BurnStartParams p, Action<string, double> progress, CancellationToken ct)
    {
        var found = _probe.List().FirstOrDefault(d => d.Path == p.Device) ?? throw new RpcException(-32602, "No encuentro esa grabadora.");
        var dry = _forceDryRun || p.DryRun;
        var tools = _tools();
        if (!dry && tools.Preferred is null)
        {
            throw new RpcException(-32000, $"No hay ningún programa para grabar. Instala uno con: {BurnTools.InstallHint}");
        }

        var drive = dry ? found : Refine(found);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_lock)
        {
            if (_current is not null)
            {
                throw new RpcException(-32000, "Ya se está grabando un disco.");
            }

            _current = cts;
        }

        try
        {
            IBurnRunner runner = dry ? (_dryRunner?.Invoke() ?? new DryRunBurnRunner()) : new ProcessBurnRunner();
            // Verifying a simulation reads the image itself: no device is ever opened.
            var verify = dry ? ((_, _) => (Stream)File.OpenRead(p.Iso)) : _verifyStream;
            var burner = new DiscBurner(runner, tools, verify, dry ? null : _eject);
            return await burner.BurnAsync(new BurnRequest(p.Iso, drive, p.Speed, p.Verify), progress, cts.Token).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new RpcException(-32000, ex.Message);
        }
        catch (IOException ex)
        {
            // Typically the drive refusing to be read (tray open, medium not ready) after a good burn: never an «internal error».
            throw new RpcException(-32000, "La grabadora no ha dejado leer el disco. Si la bandeja está abierta, ciérrala y comprueba que el disco está dentro; después vuelve a intentarlo.", new ErrorData(ErrorCatalog.Failed, ex.Message, null, null));
        }
        finally
        {
            lock (_lock)
            {
                _current = null;
            }
        }
    }

    public bool Cancel()
    {
        lock (_lock)
        {
            _current?.Cancel();
            return _current is not null;
        }
    }
}

public sealed partial class AppMethods
{
    private readonly BurnService _burn = BurnService.FromEnvironment();

    private void RegisterBurn(RpcDispatcher rpc)
    {
        rpc.Register("burn.devices", _ => Task.FromResult<object?>(_burn.Devices()));
        rpc.Register("burn.start", BurnStart);
        rpc.Register("burn.cancel", _ => Task.FromResult<object?>(new { cancelled = _burn.Cancel() }));
    }

    private async Task<object?> BurnStart(RpcContext ctx)
    {
        var p = ctx.Get<BurnStartParams>();
        var result = await _burn.BurnAsync(p, (stage, fraction) => ctx.Notify("progress", new { requestId = ctx.Id, task = "burn", stage, done = (int)Math.Round(fraction * 1000), total = 1000 }), ctx.Cancellation).ConfigureAwait(false);
        return new { dryRun = result.DryRun, verified = result.Verified, seconds = result.Seconds, tool = result.Tool, warnings = result.Warnings ?? Array.Empty<string>() };
    }
}
