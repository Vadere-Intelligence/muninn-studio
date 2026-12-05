using Muninn.Core.Localization;
using Muninn.Core.Looks;

namespace Muninn.Server;

public sealed record StylePreviewParams(string Source, string Style, int Side = 256);

/// <summary>Methods of the "Estilo artístico" feature: which styles are installed and the small picture of a photo in a style for the picker.</summary>
public sealed partial class AppMethods
{
    private const int MinStylePreviewSide = 96;
    private const int MaxStylePreviewSide = 768;

    private void RegisterStyle(RpcDispatcher rpc)
    {
        rpc.Register("look.styleInfo", StyleInfo);
        rpc.Register("look.stylePreview", StylePreview);
    }

    /// <summary>The styles of the picker, in order, with their Spanish name and whether their model is installed.</summary>
    private static Task<object?> StyleInfo(RpcContext ctx)
    {
        var stylizer = PhotoStylizers.Default;
        var styles = ArtStyles.All.Select(s => new { id = s.Id, label = s.Label, hint = s.Hint, available = stylizer?.IsAvailable(s.Id) ?? false }).ToList();
        return Task.FromResult<object?>(new { available = styles.Any(s => s.available), styles });
    }

    /// <summary>
    /// A small JPEG (long side <c>side</c>, 256 by default) of the photo painted in a style at full strength. It comes from the same cached painting the editor
    /// preview and the export use, so choosing the style afterwards does not run the network again.
    /// </summary>
    private async Task<object?> StylePreview(RpcContext ctx)
    {
        var p = ctx.Get<StylePreviewParams>();
        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Source}");
        }

        if (ArtStyles.Find(p.Style) is null)
        {
            throw new RpcException(-32602, $"Unknown style '{p.Style}'.");
        }

        if (PhotoStylizers.Default is not { } stylizer || !stylizer.IsAvailable(p.Style))
        {
            throw RpcException.Say(-32000, "server.style.modelMissing");
        }

        var side = Math.Clamp(p.Side, MinStylePreviewSide, MaxStylePreviewSide);
        var path = await stylizer.PreviewAsync(p.Source, p.Style, side, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        return new { style = p.Style, path };
    }
}
