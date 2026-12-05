using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Select;
using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <param name="Source">The photo.</param>
/// <param name="Kind"><c>subject</c> or <c>sky</c> (the background is the subject turned round by the mask itself).</param>
public sealed record MaskSelectParams(string Source, string Kind);

/// <summary>Methods of the AI selections of the local masks: «Sujeto», «Cielo» and «Fondo».</summary>
public sealed partial class AppMethods
{
    private static readonly SubjectSegmenter SubjectModel = new();

    private void RegisterMasks(RpcDispatcher rpc)
    {
        rpc.Register("masks.info", MasksInfo);
        rpc.Register("masks.select", MasksSelect);
    }

    /// <summary><c>{ subject, sky }</c>: the subject selection needs the ISNet model; the sky selection is a classical method and always works.</summary>
    private static Task<object?> MasksInfo(RpcContext ctx)
    {
        return Task.FromResult<object?>(new { subject = SubjectSegmenter.ModelInstalled, sky = true });
    }

    /// <summary>
    /// The baked selection of a photo: <c>{ width, height, data, coverage, seconds }</c>, where <c>data</c> is the <see cref="MaskRaster"/> text the project keeps.
    /// Cached by file version and kind, so asking again is instant.
    /// </summary>
    private async Task<object?> MasksSelect(RpcContext ctx)
    {
        var p = ctx.Get<MaskSelectParams>();
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        var kind = p.Kind switch
        {
            "sky" => "sky",
            "subject" or "background" => "subject",
            _ => throw new RpcException(-32602, $"Unknown selection: {p.Kind}"),
        };
        if (kind == "subject" && !SubjectSegmenter.ModelInstalled)
        {
            throw RpcException.Say(-32000, "server.masks.noSubjectModel");
        }

        var dir = Path.Combine(_cacheDir, "masks");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{FileKey(p.Source)}|{kind}|mk1"))).ToLowerInvariant()[..20];
        var file = Path.Combine(dir, key + ".json");
        if (File.Exists(file) && ProjectJson.Deserialize<MaskRaster>(File.ReadAllText(file)) is { } cached && cached.Decode() is { } plane)
        {
            return Reply(cached, plane, 0);
        }

        var watch = Stopwatch.StartNew();
        var (bytes, w, h) = await Task.Run(
            () =>
            {
                if (kind == "sky")
                {
                    var image = ImageLoader.Load(p.Source, MaskRaster.LongSide);
                    return (SkySegmenter.Segment(image), image.Width, image.Height);
                }

                return SubjectModel.Segment(p.Source, ctx.Cancellation);
            },
            ctx.Cancellation).ConfigureAwait(false);
        var raster = MaskRaster.Encode(bytes, w, h);
        var partial = file + ".part";
        File.WriteAllText(partial, ProjectJson.Serialize(raster));
        File.Move(partial, file, overwrite: true);
        return Reply(raster, bytes, watch.Elapsed.TotalSeconds);
    }

    private static object Reply(MaskRaster raster, byte[] plane, double seconds)
    {
        return new { width = raster.Width, height = raster.Height, data = raster.Data, coverage = Math.Round(MaskRaster.Coverage(plane), 4), seconds = Math.Round(seconds, 2) };
    }

    /// <summary>The optional model of the subject selection for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalMaskChecks()
    {
        var ready = SubjectSegmenter.ModelInstalled;
        yield return new CheckItem("mask-subject", Loc.T("check.subjectMask.label"), false, ready, ready ? Loc.T("check.ready") : Loc.T("check.subjectMask.none"), ready ? null : Loc.T("check.subjectMask.hint"));
    }
}
