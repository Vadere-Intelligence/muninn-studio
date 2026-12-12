using System.Text.Json;
using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record TextTemplateParams(string TemplateId, string? Text = null);

public sealed record AutoTextParams(Project Project, bool UseAi = true);

public sealed record MapStopsParams(Project Project, List<string>? ClipIds = null);

/// <summary>Text templates, automatic text (chapter captions, credits) and the travel map suggestion.</summary>
public sealed partial class AppMethods
{
    private readonly PlaceEnricher _places = PlaceEnricher.CreateDefault();

    private void RegisterText(RpcDispatcher rpc)
    {
        rpc.Register("text.templates", TextTemplateList);
        rpc.Register("text.create", TextCreate);
        rpc.Register("project.autoText", AutoTextRefresh);
        rpc.Register("map.suggest", MapSuggest);
        rpc.Register("map.stops", MapStops);
    }

    /// <summary><c>text.templates</c>: the catalogue (name, group, kind, sample text, duration and the full look).</summary>
    private static Task<object?> TextTemplateList(RpcContext ctx)
    {
        _ = ctx;
        var list = TextTemplates.Default.All.Select(t => new { id = t.Id, name = t.Name, group = t.Group, kind = t.Kind, text = t.Example, duration = t.Duration, item = t.Item });
        return Task.FromResult<object?>(new { templates = list, groups = TextTemplates.Default.All.Select(t => t.Group).Distinct().ToList() });
    }

    /// <summary><c>text.create</c>: a text item built from a template (same code path the automatic captions use), for clients that do not want to duplicate it.</summary>
    private static Task<object?> TextCreate(RpcContext ctx)
    {
        var p = ctx.Get<TextTemplateParams>();
        var item = TextTemplates.Default.Create(p.TemplateId, "new", p.Text, TextAnchor.Clip, null, 0, null);
        return Task.FromResult<object?>(new { item });
    }

    /// <summary><c>project.autoText</c>: fills in places for clips that lack them, then applies the map, chapter-caption and credits switches of the film.</summary>
    private async Task<object?> AutoTextRefresh(RpcContext ctx)
    {
        var p = ctx.Get<AutoTextParams>();
        var project = await EnrichAndApplyAutoText(p.Project, p.UseAi, ctx.Cancellation).ConfigureAwait(false);
        return Reply(project);
    }

    private async Task<Project> EnrichAndApplyAutoText(Project project, bool useAi, CancellationToken ct)
    {
        var film = FirstFilm(project);
        if (film.AutoText.ChapterCaptions || film.Map.Mode == "auto")
        {
            project = await Task.Run(() => _places.Enrich(project), ct).ConfigureAwait(false);
        }

        try
        {
            project = MapPlanner.Refresh(project);
            project = ProjectEditor.Normalize(project, null, null, null);
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        project = await AutoMontage.RetimeAsync(project, null, null, useAi, _aiCache, null, ct).ConfigureAwait(false);
        return AutoText.Refresh(project);
    }

    /// <summary><c>map.suggest</c>: the map Muninn would add (stops in travel order), or null when the film has no places far apart. Also tells how far apart the farthest stops are.</summary>
    private async Task<object?> MapSuggest(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        var project = await Task.Run(() => _places.Enrich(p.Project), ctx.Cancellation).ConfigureAwait(false);
        var film = FirstFilm(project);
        var stops = MapPlanner.Stops(film.Tracks.Visual);
        var spec = MapPlanner.Suggest(film);
        return new { suggestion = spec, stops, spreadKm = Math.Round(MapPlanner.Spread(stops), 1), project = spec is null ? null : project };
    }

    /// <summary><c>map.stops</c>: the places of the whole film (or of the given clips) as map stops, to pick from when editing a map.</summary>
    private async Task<object?> MapStops(RpcContext ctx)
    {
        var p = ctx.Get<MapStopsParams>();
        var project = await Task.Run(() => _places.Enrich(p.Project), ctx.Cancellation).ConfigureAwait(false);
        var film = FirstFilm(project);
        var clips = p.ClipIds is { Count: > 0 } ids ? film.Tracks.Visual.Where(c => ids.Contains(c.Id)) : film.Tracks.Visual;
        return new { stops = MapPlanner.Stops(clips), project };
    }
}
