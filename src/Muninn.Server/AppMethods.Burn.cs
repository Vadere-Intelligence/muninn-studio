using Muninn.Core.Localization;
using Muninn.Core.Processing;
using Muninn.Disc.Burning;

namespace Muninn.Server;

/// <param name="Format">What the image is (<c>bluray</c>, <c>uhd</c>, <c>dvd</c>, <c>avchd</c>); without it a DVD-Video image is recognised by its VIDEO_TS folder and anything else is taken as a Blu-ray.</param>
public sealed record BurnStartParams(string Iso, string Device, int Speed = 0, bool Verify = true, bool DryRun = false, string? Format = null);

/// <summary>
/// Burning a disc from the app. Drives are read from the udev database (nothing is sent to the hardware). Setting <c>MUNINN_BURN_DRYRUN=1</c> makes
/// every burn a simulation whatever the client asks, <c>MUNINN_FAKE_DRIVE=1</c> lists a pretend blank BD-R and <c>empty</c> one with nothing in it (both imply the simulation) and <c>MUNINN_NO_BURN_TOOLS=1</c> pretends no burning program is installed: that is how the app is developed and reviewed.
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

    /// <summary>The burner of this OS (null in tests that inject their own parts).</summary>
    internal IDiscBurner? Platform { get; init; }

    public static BurnService FromEnvironment()
    {
        var pretend = Environment.GetEnvironmentVariable("MUNINN_FAKE_DRIVE");
        var fake = pretend is "1" or "empty";
        var drive = FakeDriveProbe.BlankBluRay();
        var dry = Environment.GetEnvironmentVariable("MUNINN_BURN_DRYRUN") == "1" || fake;
        var os = DiscPlatform.Create();
        return new BurnService(fake ? new FakeDriveProbe(pretend == "empty" ? drive with { Media = null } : drive) : os.Drives, () => Environment.GetEnvironmentVariable("MUNINN_NO_BURN_TOOLS") == "1" ? new BurnTools(false, false, false) : os.DetectTools(), dry, null, fake ? null : os.OpenForVerify, fake ? null : os.ReadMediaInfo, fake ? null : os.EjectAsync) { Platform = os };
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
            installHint = tools.Preferred is null ? (Platform?.InstallHint ?? BurnTools.InstallHint) : null,
            unavailable = !_forceDryRun && Platform is { Available: false },
            dryRun = _forceDryRun,
            drives,
        };
    }

    /// <summary>Why this image cannot go on the disc in this drive right now (plain Spanish), or null.</summary>
    public string? Check(string device, string iso, string? format = null)
    {
        var drive = _probe.List().FirstOrDefault(d => d.Path == device);
        if (drive is null)
        {
            return Loc.T("server.burn.noDrive");
        }

        drive = Refine(drive);

        if (!File.Exists(iso))
        {
            return Loc.T("server.burn.noImage");
        }

        return DiscBurner.CheckMedia(drive, new FileInfo(iso).Length, DiscImage.Resolve(iso, format));
    }

    public async Task<BurnResult> BurnAsync(BurnStartParams p, Action<string, double> progress, CancellationToken ct)
    {
        var found = _probe.List().FirstOrDefault(d => d.Path == p.Device) ?? throw RpcException.Say(-32602, "server.burn.noDrive");
        var dry = _forceDryRun || p.DryRun;
        if (!dry && Platform is { Available: false })
        {
            throw ErrorCatalog.Error(ErrorCatalog.DiscBurningUnavailable);
        }

        var tools = _tools();
        if (!dry && tools.Preferred is null)
        {
            throw RpcException.Say(-32000, "server.burn.noProgram", ("install", Platform?.InstallHint ?? BurnTools.InstallHint));
        }

        var drive = dry ? found : Refine(found);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_lock)
        {
            if (_current is not null)
            {
                throw RpcException.Say(-32000, "server.burn.busy");
            }

            _current = cts;
        }

        try
        {
            IBurnRunner runner = dry ? (_dryRunner?.Invoke() ?? new DryRunBurnRunner()) : (Platform?.CreateRunner() ?? new ProcessBurnRunner());
            // Verifying a simulation reads the image itself: no device is ever opened.
            var verify = dry ? ((_, _) => (Stream)File.OpenRead(p.Iso)) : _verifyStream;
            var burner = new DiscBurner(runner, tools, verify, dry ? null : _eject);
            var result = await burner.BurnAsync(new BurnRequest(p.Iso, drive, p.Speed, p.Verify, DiscImage.Resolve(p.Iso, p.Format)), progress, cts.Token).ConfigureAwait(false);
            // the image was compared with itself: that says nothing of a disc
            return dry ? result with { Verified = false } : result;
        }
        catch (DiscBurningUnavailableException ex)
        {
            throw ErrorCatalog.Error(ErrorCatalog.DiscBurningUnavailable, detail: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new RpcException(-32000, ex.Message);
        }
        catch (IOException ex)
        {
            // Typically the drive refusing to be read (tray open, medium not ready) after a good burn: never an «internal error».
            throw RpcException.SayWith(-32000, "server.burn.unreadable", new ErrorData(ErrorCatalog.Failed, ex.Message, null, null) { Localized = true });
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
