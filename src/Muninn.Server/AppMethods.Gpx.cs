using Muninn.Core.Localization;
using Muninn.Analysis.Places;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record GpxImportParams(Project Project, string Path);

public sealed record MiniMapParams(Project Project, List<string>? ClipIds = null, string? Corner = null);

/// <summary>GPX tracks: the maps follow the real route, photos without GPS are placed on it and clips can show a corner inset with their position.</summary>
public sealed partial class AppMethods
{
    private void RegisterGpx(RpcDispatcher rpc)
    {
        rpc.Register("gpx.import", GpxImport);
        rpc.Register("gpx.clear", GpxClear);
        rpc.Register("miniMap.set", MiniMapSet);
    }

    /// <summary><c>gpx.import</c> <c>{ project, path }</c>: reads the GPX, simplifies it (Douglas-Peucker, at most 400 points), places photos by time and refreshes the map. Result: <c>{ project, plan, summary }</c>.</summary>
    private async Task<object?> GpxImport(RpcContext ctx)
    {
        var p = ctx.Get<GpxImportParams>();
        if (!File.Exists(p.Path))
        {
            throw RpcException.Say(-32602, "server.file.notFound", ("path", p.Path));
        }

        GpxTrack track;
        try
        {
            track = Gpx.Parse(await File.ReadAllTextAsync(p.Path, ctx.Cancellation).ConfigureAwait(false));
        }
        catch (InvalidDataException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        var geocoder = ReverseGeocoder.TryLoad();
        var result = await Task.Run(
            () => GpxMap.Apply(p.Project, track, (lat, lon) => geocoder?.Find(lat, lon) is { } near ? new ClipPlace(near.Name, near.Region, near.CountryCode) : null),
            ctx.Cancellation).ConfigureAwait(false);
        var fitted = await NormalizeAndRetime(result.Project, null, null, null, true, ctx.Cancellation).ConfigureAwait(false);
        var reply = Reply(fitted);
        return new { project = reply.Project, plan = reply.Plan, summary = new { name = track.Name, points = result.Points, km = result.Km, hasTimes = result.HasTimes, placed = result.Placed, timed = result.Timed } };
    }

    private static Task<object?> GpxClear(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        return Task.FromResult<object?>(Reply(GpxMap.Clear(p.Project)));
    }

    /// <summary><c>miniMap.set</c> <c>{ project, clipIds?, corner? }</c>: puts the corner inset (<c>tl tr bl br</c>) on the clips, or takes it off when <c>corner</c> is null.</summary>
    private static Task<object?> MiniMapSet(RpcContext ctx)
    {
        var p = ctx.Get<MiniMapParams>();
        return Task.FromResult<object?>(Reply(GpxMap.SetMiniMap(p.Project, p.ClipIds, p.Corner)));
    }
}
