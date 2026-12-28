using Muninn.Analysis.Pipeline;
using Muninn.Core.Library;
using Muninn.Core.Media;

namespace Muninn.Server;

/// <param name="Ids">The photos, or leave it out and give <paramref name="AlbumId"/> or a <paramref name="Filter"/>.</param>
public sealed record DevicesScope(List<long>? Ids = null, long? AlbumId = null, LibraryFilter? Filter = null);

public sealed record DevicesAlignParams(List<long>? Ids = null, long? AlbumId = null, LibraryFilter? Filter = null, string? Reference = null);

/// <param name="OffsetSeconds">Seconds added to the device's capture times.</param>
/// <param name="Origin"><c>auto</c> (estimated), <c>manual</c> (typed by the person) or <c>none</c> (no reliable match, left as it is).</param>
public sealed record DeviceClockInput(string Key, long OffsetSeconds, double DriftSecondsPerDay = 0, long AnchorUnix = 0, bool Reference = false, string Origin = "auto");

public sealed record DevicesClocksParams(List<long>? Ids = null, long? AlbumId = null, LibraryFilter? Filter = null, List<DeviceClockInput>? Clocks = null);

/// <param name="Keys">The devices whose clocks would go away; with them the rest is not looked at.</param>
public sealed record DevicesPreviewParams(List<long>? Ids = null, long? AlbumId = null, LibraryFilter? Filter = null, List<DeviceClockInput>? Clocks = null, List<string>? Keys = null);

public sealed record DevicesResetParams(List<string>? Keys = null);

/// <summary>
/// «Varios móviles» (<c>devices.*</c>): which devices took the photos of a selection, how far their clocks are from each other (worked out from the photos
/// that show the same scene), the correction stored in the library (the files are never changed) and the same-moment groups of two devices. Everything is
/// computed on this machine from what the library already knows. Documented in docs/APP_API.md.
/// </summary>
public sealed partial class AppMethods
{
    /// <summary>A device with fewer photos than this is not a device of the film (a handful of pictures sent over a chat).</summary>
    private const int MinDeviceItems = 3;

    /// <summary>Margin added to the stretch of time a stored clock covers.</summary>
    private static readonly TimeSpan ClockMargin = TimeSpan.FromHours(12);

    /// <summary>A gap longer than this between two photos of a device starts a new stretch: a stored clock covers one trip, not the months in between.</summary>
    private static readonly TimeSpan ClockRunGap = TimeSpan.FromDays(2);

    /// <summary>
    /// A selection that spans more than this (a «best of the year» memory) is not lined up on its own when it is staged: one estimate would be stored for
    /// months of photos nobody selected. The person can still do it in the review dialog.
    /// </summary>
    private static readonly TimeSpan MaxAutoAlignSpan = TimeSpan.FromDays(31);

    private void RegisterDevices(RpcDispatcher rpc)
    {
        rpc.Register("devices.list", DevicesList);
        rpc.Register("devices.align", DevicesAlign);
        rpc.Register("devices.groups", DevicesGroups);
        rpc.Register("devices.preview", DevicesPreview);
        rpc.Register("devices.apply", DevicesApply);
        rpc.Register("devices.reset", DevicesReset);
    }

    private List<long> ScopeIds(LibraryStore store, List<long>? ids, long? albumId, LibraryFilter? filter, CancellationToken ct)
    {
        if (ids is { Count: > 0 })
        {
            return ids.Distinct().ToList();
        }

        if (albumId is { } id && store.Album(id) is { } album)
        {
            return Searching.RunAlbum(store, album, new LibraryFilter { Sort = "date-asc" }, ct).Rows.Select(r => r.Id).ToList();
        }

        if (filter is not null)
        {
            return Searching.Run(store, filter with { Sort = "date-asc" }, ct).Rows.Select(r => r.Id).ToList();
        }

        throw RpcException.Say(-32602, "server.library.chooseSource");
    }

    /// <summary>
    /// Reads the device of the items that have none yet (libraries made before devices were recorded) and remembers it; then gives the videos of a camera
    /// the device of its photos (<see cref="VideoDevices"/>) and remembers that too, so the clock of the camera moves its videos as well.
    /// </summary>
    private static List<DeviceItem> WithDevices(LibraryStore store, IReadOnlyList<DeviceItem> items, CancellationToken ct)
    {
        var list = items.ToList();
        var missing = list.Where(i => i.Device is null && File.Exists(i.Path)).ToList();
        if (missing.Count > 0)
        {
            var read = new (long Id, string Key, string? Name)[missing.Count];
            Parallel.For(0, missing.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i =>
            {
                var d = MediaMetadata.ReadDevice(missing[i].Path);
                read[i] = (missing[i].Id, d.Key, d.Name);
            });
            store.SetDevices(read);
            var byId = read.ToDictionary(r => r.Id, r => r.Key);
            list = list.Select(i => i.Device is null && byId.TryGetValue(i.Id, out var key) ? i with { Device = key } : i).ToList();
        }

        var owners = VideoDevices.Owners(list);
        if (owners.Count > 0)
        {
            store.SetDevices(owners.Select(kv => (kv.Key, kv.Value, (string?)null)));
            list = list.Select(i => owners.TryGetValue(i.Id, out var key) ? i with { Device = key } : i).ToList();
        }

        return list;
    }

    /// <summary>A clock sent by the app, checked: an offset beyond <see cref="DeviceClock.MaxOffsetSeconds"/> (sixty years) or a drift beyond an hour a day is a damaged value, never a clock.</summary>
    private static DeviceClockInput Checked(DeviceClockInput c)
    {
        if (string.IsNullOrEmpty(c.Key) || Math.Abs(c.OffsetSeconds) > DeviceClock.MaxOffsetSeconds || !double.IsFinite(c.DriftSecondsPerDay) || Math.Abs(c.DriftSecondsPerDay) > DeviceClock.MaxDriftSecondsPerDay)
        {
            throw new RpcException(-32602, $"Clock out of range for device '{c.Key}'.");
        }

        return c;
    }

    /// <summary>The devices of the selection that count: with enough photos, named, and with the clock stored for them when there is one.</summary>
    private static List<object> DeviceSummary(LibraryStore store, IReadOnlyList<DeviceItem> items, IReadOnlyDictionary<string, string> names)
    {
        var clocks = store.ClocksFor(items.Select(i => i.Id));
        return items.Where(i => i.Device is not null).GroupBy(i => i.Device!)
            .Where(g => g.Count() >= MinDeviceItems)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (object)new
            {
                key = g.Key,
                name = names.GetValueOrDefault(g.Key) ?? g.Key,
                items = g.Count(),
                photos = g.Count(i => i.Kind == "photo"),
                videos = g.Count(i => i.Kind == "video"),
                clock = clocks.FirstOrDefault(c => c.Device == g.Key) is { } c ? new { offsetSeconds = c.OffsetSeconds, driftSecondsPerDay = c.DriftSecondsPerDay, reference = c.Reference, origin = c.Origin } : null,
            }).ToList();
    }

    /// <summary><c>devices.list</c>: the devices of a selection, an album or a filter. <c>multi</c> says the notice of the library should show (two or more devices).</summary>
    private Task<object?> DevicesList(RpcContext ctx)
    {
        var p = ctx.Get<DevicesScope>();
        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        var items = WithDevices(store, store.DeviceItems(ScopeIds(store, p.Ids, p.AlbumId, p.Filter, ctx.Cancellation), embeddings: false), ctx.Cancellation);
        var devices = DeviceSummary(store, items, store.DeviceNames());
        return Task.FromResult<object?>(new { devices, multi = devices.Count >= 2, total = items.Count });
    }

    /// <summary><c>devices.align</c>: the estimate of every device's clock against the reference, with the pairs of photos that prove it and the same-moment groups it gives.</summary>
    private Task<object?> DevicesAlign(RpcContext ctx)
    {
        var p = ctx.Get<DevicesAlignParams>();
        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        var ids = ScopeIds(store, p.Ids, p.AlbumId, p.Filter, ctx.Cancellation);
        var items = WithDevices(store, store.DeviceItems(ids), ctx.Cancellation);
        var names = store.DeviceNames();
        var photos = items.Where(i => i.Kind == "photo" && i.Device is not null && i.Taken is not null).ToList();
        var align = AlignItems(items, names, p.Reference, ctx.Cancellation);
        var byId = items.ToDictionary(i => i.Id);
        // a handful of photos is not a device of the film (a few pictures sent over a chat): not shown, not corrected
        var judged = align.Devices.Where(d => d.Items >= MinDeviceItems).ToList();
        var clocks = judged.Where(d => d.Status == "aligned").Select(d => new DeviceClock(d.Key, d.Name, d.OffsetSeconds, d.DriftSecondsPerDay, d.AnchorUnix)).ToList();
        var groups = MomentGroups(items, new DeviceClockSet(clocks), names);
        var stored = store.ClocksFor(ids);
        return Task.FromResult<object?>(new
        {
            reference = align.Reference,
            embedded = photos.Count(i => i.Embedding is not null),
            devices = judged.Select(d => new
            {
                key = d.Key,
                name = d.Name,
                items = d.Items,
                status = d.Status,
                offsetSeconds = d.OffsetSeconds,
                driftSecondsPerDay = d.DriftSecondsPerDay,
                anchorUnix = d.AnchorUnix,
                confidence = d.Confidence,
                matches = d.Matches,
                snapped = d.Snapped,
                via = d.Via,
                viaName = d.Via is null ? null : judged.FirstOrDefault(x => x.Key == d.Via)?.Name ?? names.GetValueOrDefault(d.Via) ?? d.Via,
                stored = stored.Any(c => c.Device == d.Key),
                evidence = d.Evidence.Select(e => new
                {
                    referencePath = byId.GetValueOrDefault(e.ReferenceItem)?.Path,
                    otherPath = byId.GetValueOrDefault(e.OtherItem)?.Path,
                    referenceTaken = byId.GetValueOrDefault(e.ReferenceItem)?.Taken,
                    otherTaken = byId.GetValueOrDefault(e.OtherItem)?.Taken,
                    deltaSeconds = e.DeltaSeconds,
                    similarity = e.Similarity,
                    metres = e.Metres,
                }).ToList(),
            }).ToList(),
            groups,
        });
    }

    private static AlignmentResult AlignItems(IReadOnlyList<DeviceItem> items, IReadOnlyDictionary<string, string> names, string? reference, CancellationToken ct = default)
    {
        return ClockAlignment.Align(
            items.Where(i => i.Device is not null && i.Taken is not null)
                .Select(i => i.Kind == "photo" ? new AlignItem(i.Id, i.Device!, i.Taken!.Value, i.Lat, i.Lon, i.Embedding) : new AlignItem(i.Id, i.Device!, i.Taken!.Value)).ToList(),
            names,
            reference,
            null,
            ct);
    }

    /// <summary><c>devices.groups</c>: the same-moment groups for the clocks the person has set (editing an offset changes them).</summary>
    private Task<object?> DevicesGroups(RpcContext ctx)
    {
        var p = ctx.Get<DevicesClocksParams>();
        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        var items = WithDevices(store, store.DeviceItems(ScopeIds(store, p.Ids, p.AlbumId, p.Filter, ctx.Cancellation)), ctx.Cancellation);
        var names = store.DeviceNames();
        var set = new DeviceClockSet((p.Clocks ?? new List<DeviceClockInput>()).Select(Checked).Select(c => new DeviceClock(c.Key, names.GetValueOrDefault(c.Key) ?? c.Key, c.OffsetSeconds, c.DriftSecondsPerDay, c.AnchorUnix)));
        return Task.FromResult<object?>(new { groups = MomentGroups(items, set, names) });
    }

    private static List<object> MomentGroups(IReadOnlyList<DeviceItem> items, DeviceClockSet clocks, IReadOnlyDictionary<string, string> names)
    {
        var moment = items.Where(i => i.Kind == "photo" && i.Device is not null && i.Taken is not null && i.Embedding is not null)
            .Select(i => new MomentItem(i.Id, i.Device!, clocks.Correct(i.Device, DateTimeOffset.FromUnixTimeSeconds(i.Taken!.Value))!.Value.ToUnixTimeSeconds(), i.Embedding, Quality(i))).ToList();
        var byId = items.ToDictionary(i => i.Id);
        var time = moment.ToDictionary(m => m.Id, m => m.Taken);
        return SameMoment.Group(moment).Select(g => (object)new
        {
            kept = g.Kept,
            members = g.Members.Select(id => new
            {
                id,
                path = byId[id].Path,
                device = byId[id].Device,
                deviceName = names.GetValueOrDefault(byId[id].Device!) ?? byId[id].Device,
                taken = time[id],
                kept = id == g.Kept,
            }).ToList(),
        }).ToList();
    }

    /// <summary>Which photo of a same-moment group stays: the best looking (aesthetic score), then the one with more pixels (an original over a resize).</summary>
    private static double Quality(DeviceItem i)
    {
        return (i.Aesthetic ?? 0) + 0.03 * Math.Min(1.0, i.Width * (double)i.Height / 12_000_000.0);
    }

    /// <summary>
    /// <c>devices.apply</c>: stores the clocks for the stretch of time the selection covers. Capture times everywhere (order, chapters, the filters, «Recuerdos»)
    /// use the corrected time at once; the next film made from these photos carries the clocks too.
    /// </summary>
    private Task<object?> DevicesApply(RpcContext ctx)
    {
        var p = ctx.Get<DevicesClocksParams>();
        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        var items = WithDevices(store, store.DeviceItems(ScopeIds(store, p.Ids, p.AlbumId, p.Filter, ctx.Cancellation), embeddings: false), ctx.Cancellation);
        var names = store.DeviceNames();
        var rows = ClockRows(items, names, p.Clocks);
        store.SetDeviceClocks(rows);
        InvalidateMemories();
        return Task.FromResult<object?>(new { devices = DeviceSummary(store, items, names), stored = rows.Count(r => r.Origin != "none") });
    }

    /// <summary>
    /// <c>devices.preview</c>: what <c>devices.apply</c> would do to the dates with these clocks or, with <c>keys</c>, what <c>devices.reset</c> would. Nothing changes.
    /// </summary>
    private Task<object?> DevicesPreview(RpcContext ctx)
    {
        var p = ctx.Get<DevicesPreviewParams>();
        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        var changes = new List<(string Key, DeviceClockRow? Row)>();
        if (p.Keys is { Count: > 0 } keys)
        {
            changes.AddRange(keys.Distinct().Select(k => (k, (DeviceClockRow?)null)));
        }
        else
        {
            var items = WithDevices(store, store.DeviceItems(ScopeIds(store, p.Ids, p.AlbumId, p.Filter, ctx.Cancellation), embeddings: false), ctx.Cancellation);
            changes.AddRange(ClockRows(items, store.DeviceNames(), p.Clocks).Select(r => (r.Device, (DeviceClockRow?)r)));
        }

        return Task.FromResult<object?>(new { devices = changes.Select(c => new { key = c.Key, from = c.Row?.From, to = c.Row?.To, change = store.PreviewDeviceClock(c.Key, c.Row) }).ToList() });
    }

    /// <summary>The clocks given, for the stretch of time each device of the scope covers.</summary>
    private static List<DeviceClockRow> ClockRows(IReadOnlyList<DeviceItem> items, IReadOnlyDictionary<string, string> names, IEnumerable<DeviceClockInput>? clocks)
    {
        var rows = new List<DeviceClockRow>();
        foreach (var c in (clocks ?? new List<DeviceClockInput>()).Select(Checked).ToList())
        {
            var times = items.Where(i => i.Device == c.Key && i.Taken is not null).Select(i => i.Taken!.Value).ToList();
            if (times.Count == 0)
            {
                continue;
            }

            var margin = (long)ClockMargin.TotalSeconds;
            rows.Add(new DeviceClockRow(c.Key, names.GetValueOrDefault(c.Key) ?? c.Key, times.Min() - margin, times.Max() + margin, c.OffsetSeconds, c.DriftSecondsPerDay, c.AnchorUnix, c.Reference, c.Origin is "manual" or "none" ? c.Origin : "auto"));
        }

        return rows;
    }

    /// <summary><c>devices.reset</c>: every stored clock (or the ones of the given devices) goes away; the photos are dated by their files again.</summary>
    private Task<object?> DevicesReset(RpcContext ctx)
    {
        var p = ctx.Params.ValueKind is System.Text.Json.JsonValueKind.Object ? ctx.Get<DevicesResetParams>() : new DevicesResetParams();
        var store = LibraryIfAny ?? throw RpcException.Say(-32602, "server.library.empty");
        var keys = p.Keys is { Count: > 0 } ? p.Keys : store.DeviceClocks().Select(c => c.Device).Distinct().ToList();
        store.ClearDeviceClocks(keys);
        InvalidateMemories();
        return Task.FromResult<object?>(new { cleared = keys.Count });
    }

    /// <summary>
    /// A staged folder of photos from two or more devices carries the clocks of its devices (<see cref="DeviceClockSet.SidecarName"/>), so the film made from it dates
    /// every photo by the corrected clock of the phone that took it. When nobody has looked at those clocks yet they are worked out now (only what the photos prove:
    /// a device without a reliable match is left as it is), stored in the library for the stretches of time the selection covers (never over a clock the person
    /// typed) and shown in the notice of the library; a selection longer than a trip is not lined up on its own. The sidecar also names the device of every
    /// staged file, because a copy or a hard link (Windows without Developer Mode) has lost the folder the original came from. A folder from one device carries
    /// nothing. Returns how many devices the folder has and whether the hours were lined up just now.
    /// </summary>
    private (int Devices, bool Aligned) WriteDeviceClocks(LibraryStore store, string folder, IReadOnlyList<LibraryRow> rows, CancellationToken ct, bool align = true)
    {
        try
        {
            var ids = rows.Select(r => r.Id).ToList();
            var items = WithDevices(store, store.DeviceItems(ids), ct);
            var devices = items.Where(i => i.Device is not null).GroupBy(i => i.Device!).Where(g => g.Count() >= MinDeviceItems).Select(g => g.Key).ToList();
            if (devices.Count < 2)
            {
                return (devices.Count, false);
            }

            var names = store.DeviceNames();
            var aligned = false;
            var times = items.Where(i => i.Taken is not null).Select(i => i.Taken!.Value).ToList();
            var oneTrip = times.Count > 0 && times.Max() - times.Min() <= (long)MaxAutoAlignSpan.TotalSeconds;
            if (align && oneTrip && store.ClocksFor(ids).Count == 0)
            {
                var found = AlignItems(items, names, null, ct);
                var rowsToStore = ClockRows(items, found.Devices.Where(d => d.Items >= MinDeviceItems).ToList(), found.Reference);
                store.SetDeviceClocks(rowsToStore, keepManual: true);
                InvalidateMemories();
                aligned = rowsToStore.Any(r => r.Origin == "auto" && r.OffsetSeconds != 0);
            }

            var stored = store.ClocksFor(ids);
            var list = new List<DeviceClock>();
            foreach (var key in devices)
            {
                var mine = stored.Where(c => c.Device == key).ToList();
                if (mine.Count == 0)
                {
                    list.Add(new DeviceClock(key, names.GetValueOrDefault(key) ?? key, 0, 0, 0, false, "none"));
                    continue;
                }

                list.AddRange(mine.Select(c => new DeviceClock(key, c.Name, c.OffsetSeconds, c.DriftSecondsPerDay, c.Anchor, c.Reference, c.Origin, c.From, c.To)));
            }

            var keyById = items.Where(i => i.Device is not null).ToDictionary(i => i.Id, i => i.Device!);
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (id, name) in StagedNames(rows))
            {
                if (keyById.TryGetValue(id, out var key))
                {
                    files[name] = key;
                }
            }

            DeviceClockSet.Save(folder, list, files);
            return (devices.Count, aligned);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or AggregateException)
        {
            // the film is made without the clocks, as before: never a reason to fail
            ServerLog.Write("device clocks not written", ex.Message);
            return (0, false);
        }
    }

    /// <summary>
    /// The library rows for an estimate: each device's correction for the stretches of time its photos cover, one row per run of photos without a gap of
    /// more than <see cref="ClockRunGap"/> (a device nothing proved is stored as <c>none</c>).
    /// </summary>
    private static List<DeviceClockRow> ClockRows(IReadOnlyList<DeviceItem> items, IReadOnlyList<DeviceAlignment> devices, string? reference)
    {
        var rows = new List<DeviceClockRow>();
        foreach (var d in devices)
        {
            var found = d.Status == "aligned";
            foreach (var (from, to) in Runs(items.Where(i => i.Device == d.Key && i.Taken is not null).Select(i => i.Taken!.Value)))
            {
                rows.Add(new DeviceClockRow(d.Key, d.Name, from, to, found ? d.OffsetSeconds : 0, found ? d.DriftSecondsPerDay : 0, found ? d.AnchorUnix : 0, d.Key == reference, found || d.Status == "reference" ? "auto" : "none"));
            }
        }

        return rows;
    }

    /// <summary>The stretches a set of capture times falls in (runs split at gaps over <see cref="ClockRunGap"/>), each widened by <see cref="ClockMargin"/>.</summary>
    internal static List<(long From, long To)> Runs(IEnumerable<long> times)
    {
        var sorted = times.OrderBy(t => t).ToList();
        var runs = new List<(long From, long To)>();
        var margin = (long)ClockMargin.TotalSeconds;
        var gap = (long)ClockRunGap.TotalSeconds;
        for (var i = 0; i < sorted.Count; i++)
        {
            var start = sorted[i];
            while (i + 1 < sorted.Count && sorted[i + 1] - sorted[i] <= gap)
            {
                i++;
            }

            runs.Add((start - margin, sorted[i] + margin));
        }

        return runs;
    }
}
