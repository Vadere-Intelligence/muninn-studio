using System.Diagnostics;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;

namespace Muninn.Server;

/// <param name="Source">The photo.</param>
/// <param name="Rotate">The look's quarter turns in degrees (0, 90, 180, 270): the sliders act on the turned picture, so the lines are searched there.</param>
public sealed record PerspectiveDetectParams(string Source, int Rotate = 0);

/// <summary>The «Automático» button of the perspective sliders: straight lines found in a small copy of the photo level the converging verticals and the horizon.</summary>
public sealed partial class AppMethods
{
    /// <summary>Long side of the grey copy the lines are searched in.</summary>
    private const int PerspectiveSide = 640;

    private void RegisterPerspective(RpcDispatcher rpc)
    {
        rpc.Register("perspective.detect", PerspectiveDetect);
    }

    /// <summary>
    /// <c>{ applicable, vertical, straighten, confidence, verticalLines, horizonLines, horizonFound, reason, seconds }</c>: the values for the vertical keystone slider
    /// (-1..1) and the straighten angle (degrees) that make the verticals parallel and the clear horizon level; <c>reason</c> says why nothing is proposed
    /// (<c>noLines</c>, <c>alreadyStraight</c> or <c>unsure</c>).
    /// </summary>
    private async Task<object?> PerspectiveDetect(RpcContext ctx)
    {
        var p = ctx.Get<PerspectiveDetectParams>();
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        var watch = Stopwatch.StartNew();
        var estimate = await Task.Run(
            () =>
            {
                var image = ImageLoader.Load(p.Source, PerspectiveSide);
                return PerspectiveDetector.Analyze(image.ToGray(), image.Width, image.Height, p.Rotate);
            },
            ctx.Cancellation).ConfigureAwait(false);
        return new
        {
            applicable = estimate.Applicable,
            vertical = estimate.Vertical,
            straighten = estimate.Straighten,
            confidence = estimate.Confidence,
            verticalLines = estimate.VerticalLines,
            horizonLines = estimate.HorizonLines,
            horizonFound = estimate.HorizonFound,
            reason = estimate.Reason,
            seconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
        };
    }
}
