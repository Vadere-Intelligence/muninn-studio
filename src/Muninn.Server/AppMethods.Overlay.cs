using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record OverlayCreateParams(Project Project, string Source, string? Role = null, string? ClipId = null, double Start = 0);

public sealed record CollageCreateParams(Project Project, List<string> ClipIds, string TemplateId);

/// <summary>Overlays (picture in picture, stickers, logos) and collage scenes: catalogues and the code that builds them with sensible defaults.</summary>
public sealed partial class AppMethods
{
    private void RegisterOverlay(RpcDispatcher rpc)
    {
        rpc.Register("overlay.stickers", _ => Task.FromResult<object?>(new { stickers = OverlayFactory.Stickers, groups = OverlayFactory.Stickers.Select(s => s.Group).Distinct().ToList() }));
        rpc.Register("overlay.create", OverlayCreate);
        rpc.Register("collage.templates", _ => Task.FromResult<object?>(new { templates = OverlayFactory.CollageTemplates }));
        rpc.Register("collage.create", CollageCreate);
    }

    /// <summary><c>overlay.create</c>: an overlay for a photo, a video or a bundled sticker (<c>sticker:heart</c>), with the defaults of its role. The client adds it to <c>films[0].overlays</c>.</summary>
    private async Task<object?> OverlayCreate(RpcContext ctx)
    {
        var p = ctx.Get<OverlayCreateParams>();
        var film = FirstFilm(p.Project);
        var id = OverlayFactory.NextOverlayId(film.Overlays.Select(o => o.Id));
        OverlayItem item;
        if (p.Source.StartsWith("blur:", StringComparison.Ordinal))
        {
            item = OverlayFactory.Create(id, OverlayKind.Blur, OverlayFactory.BlurSource(p.Source["blur:".Length..]), 0, 0, "blur", p.Project.Output);
        }
        else if (p.Source.StartsWith("particles:", StringComparison.Ordinal))
        {
            var style = p.Source["particles:".Length..];
            if (!OverlayFactory.ParticleStyles.Contains(style))
            {
                throw new RpcException(-32602, $"Unknown particle style '{style}'.");
            }

            item = OverlayFactory.Create(id, OverlayKind.Particles, p.Source, 0, 0, "particles", p.Project.Output);
        }
        else if (p.Source.StartsWith(Muninn.Core.Pipeline.OverlayAssets.StickerPrefix, StringComparison.Ordinal))
        {
            var key = p.Source[Muninn.Core.Pipeline.OverlayAssets.StickerPrefix.Length..];
            if (OverlayFactory.Stickers.All(s => s.Id != key))
            {
                throw new RpcException(-32602, $"Unknown sticker '{key}'.");
            }

            item = OverlayFactory.Create(id, OverlayKind.Sticker, p.Source, 512, 512, p.Role, p.Project.Output);
        }
        else
        {
            RequireFile(p.Source);
            var probed = await MediaProbe.ProbeAsync(p.Source, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
            var kind = probed.Kind == ClipKind.Video ? OverlayKind.Video : OverlayKind.Photo;
            item = OverlayFactory.Create(id, kind, Path.GetFullPath(p.Source), probed.Width, probed.Height, p.Role, p.Project.Output, probed.Duration, probed.Hdr, probed.HasAudio);
        }

        var anchored = p.ClipId is { Length: > 0 } clipId && film.Tracks.Visual.Any(c => c.Id == clipId)
            ? item with { Anchor = TextAnchor.Clip, ClipId = clipId, Start = Math.Max(0, p.Start) }
            : item with { Anchor = TextAnchor.Time, ClipId = null, Start = Math.Max(0, p.Start) };
        return new { item = anchored };
    }

    /// <summary><c>collage.create</c>: replaces the given photo scenes (and, when too few, the ones next to them) with one collage scene.</summary>
    private async Task<object?> CollageCreate(RpcContext ctx)
    {
        var p = ctx.Get<CollageCreateParams>();
        var film = FirstFilm(p.Project);
        var id = ProjectEditor.NextClipId(film.Tracks.Visual.Select(c => c.Id));
        try
        {
            var project = OverlayFactory.MakeCollage(p.Project, p.ClipIds, p.TemplateId, id);
            project = ProjectEditor.Normalize(project, null, null, null);
            project = await AutoMontage.RetimeAsync(project, null, null, false, _aiCache, null, ctx.Cancellation).ConfigureAwait(false);
            var reply = Reply(project);
            return new { project = reply.Project, plan = reply.Plan, clipId = id };
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }
    }
}
