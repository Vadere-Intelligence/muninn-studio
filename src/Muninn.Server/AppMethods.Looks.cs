using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record AutoLookParams(string Source);

public sealed record AutoLookAllParams(Project Project, List<string>? ClipIds = null);

public sealed record ImportLutParams(string Path);

/// <summary>Methods of the "Aspecto" feature: one-click auto enhance, .cube import and the list of photos that are too small for the frame.</summary>
public sealed partial class AppMethods
{
    private void RegisterLooks(RpcDispatcher rpc)
    {
        rpc.Register("look.auto", AutoLook);
        rpc.Register("look.autoAll", AutoLookAll);
        rpc.Register("look.importLut", ImportLut);
        rpc.Register("look.upscaleInfo", UpscaleInfo);
    }

    private static Look SuggestFor(string source)
    {
        if (!File.Exists(source))
        {
            throw new RpcException(-32602, $"The file does not exist: {source}");
        }

        var image = ImageLoader.Load(source, 320);
        return AutoEnhance.Suggest(image.Data, image.Width, image.Height);
    }

    private Task<object?> AutoLook(RpcContext ctx)
    {
        var p = ctx.Get<AutoLookParams>();
        return Task.FromResult<object?>(new { look = SuggestFor(p.Source) });
    }

    /// <summary>Auto for every photo (or the listed clips): fills in the adjustments Auto owns and keeps the rest of each look.</summary>
    private Task<object?> AutoLookAll(RpcContext ctx)
    {
        var p = ctx.Get<AutoLookAllParams>();
        var film = FirstFilm(p.Project);
        var wanted = p.ClipIds is null ? null : new HashSet<string>(p.ClipIds, StringComparer.Ordinal);
        var clips = film.Tracks.Visual.Select(c =>
        {
            if (c.Kind != ClipKind.Photo || (wanted is not null && !wanted.Contains(c.Id)) || !File.Exists(c.Source))
            {
                return c;
            }

            ctx.Cancellation.ThrowIfCancellationRequested();
            return c with { Look = AutoEnhance.Apply(c.Look, SuggestFor(c.Source)) };
        }).ToList();
        var project = p.Project with { Films = new List<Film> { film with { Tracks = film.Tracks with { Visual = clips } } }.Concat(p.Project.Films.Skip(1)).ToList() };
        return Task.FromResult<object?>(Reply(project));
    }

    private Task<object?> ImportLut(RpcContext ctx)
    {
        var p = ctx.Get<ImportLutParams>();
        if (!File.Exists(p.Path))
        {
            throw new RpcException(-32602, $"The file does not exist: {p.Path}");
        }

        try
        {
            var lut = CubeLut.Parse(File.ReadAllText(p.Path));
            var name = string.IsNullOrWhiteSpace(lut.Title) ? Path.GetFileNameWithoutExtension(p.Path) : lut.Title;
            return Task.FromResult<object?>(new { path = Path.GetFullPath(p.Path), name, size = lut.Size });
        }
        catch (FormatException ex)
        {
            throw new RpcException(-32602, "Este fichero no es un LUT .cube válido: " + ex.Message);
        }
    }

    /// <summary>Photos whose pixels are fewer than the output frame needs (candidates for "Ampliar con IA").</summary>
    private Task<object?> UpscaleInfo(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        var film = FirstFilm(p.Project);
        var items = film.Tracks.Visual
            .Where(c => c.Kind == ClipKind.Photo && c.SourceWidth > 0)
            .Select(c => new { clipId = c.Id, width = c.SourceWidth, height = c.SourceHeight, scale = Math.Round(UpscalePolicy.NeededScale(c, p.Project.Output, c.SourceWidth, c.SourceHeight), 2) })
            .Where(i => i.scale >= 1.2)
            .ToList();
        return Task.FromResult<object?>(new { available = new RealEsrganUpscaler().Available, items });
    }
}
