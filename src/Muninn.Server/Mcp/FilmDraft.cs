using System.Text.Json;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp;

/// <summary>
/// A film while an edit of several steps is being made (<see cref="FilmSessions.EditAsync(CheckedPath, long, Func{FilmDraft, Task}, CancellationToken)"/>). It is
/// changed by the rules of the app and by the methods of the engine that give a project back changed, never by the code of an area.
/// </summary>
public sealed class FilmDraft
{
    private readonly RulesHost _rules;
    private readonly Engine _engine;
    private Project? _project;

    internal FilmDraft(OpenFilm film, RulesHost rules, Engine engine)
    {
        (Film, Json, _project) = (film, film.Json, film.Project);
        (_rules, _engine) = (rules, engine);
    }

    /// <summary>The film as it was.</summary>
    public OpenFilm Film { get; }

    /// <summary>The project as it is now.</summary>
    internal JsonElement Json { get; private set; }

    public Project Project => _project ??= Json.Deserialize<Project>(RpcJson.Options)!;

    /// <summary>Leaves the film as it was: what was done came to nothing, and working out the lengths again is no change that anybody asked for.</summary>
    public void Discard()
    {
        (Json, _project) = (Film.Json, Film.Project);
    }

    /// <summary>A section as it is now. Its number is that of the film as it was.</summary>
    public Film Section(int? number)
    {
        return Of(Film.Section(number).Id);
    }

    /// <summary>An edit of a section by a rule of the app, fitted by the engine. Gives back what the rule left before the engine fitted it.</summary>
    public async Task<RuleEdit> RuleAsync(int? section, string rule, object args, CancellationToken ct)
    {
        var id = Film.Section(section).Id;
        var edit = await _rules.EditAsync(Json, id, rule, Of(args), ct).ConfigureAwait(false);
        if (edit.Changed)
        {
            await PutBackAsync(id, await FilmSessions.FitAsync(_engine, edit, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        }

        return edit;
    }

    /// <summary>Something the rules of the app know about a section as it is now.</summary>
    public Task<JsonElement> ReadAsync(int? section, string name, object args, CancellationToken ct)
    {
        return _rules.ReadAsync(name, Json, Film.Section(section).Id, Of(args), ct);
    }

    /// <summary>A method of the engine that gives a section back changed. <paramref name="parameters"/> gets the section as a project of its own.</summary>
    public async Task<JsonElement> EngineAsync(int? section, string method, Func<Project, object> parameters, Action<string, JsonElement>? notify, CancellationToken ct)
    {
        var id = Film.Section(section).Id;
        var reply = await _engine.CallAsync(method, parameters(ProjectSections.View(Project, Of(id))), notify, ct).ConfigureAwait(false);
        await PutBackAsync(id, reply.GetProperty("project"), ct).ConfigureAwait(false);
        return reply;
    }

    /// <summary>The same with a method that works on the whole film.</summary>
    public async Task<JsonElement> EngineAsync(string method, Func<Project, object> parameters, Action<string, JsonElement>? notify, CancellationToken ct)
    {
        var reply = await _engine.CallAsync(method, parameters(Project), notify, ct).ConfigureAwait(false);
        Set(reply.GetProperty("project"));
        return reply;
    }

    /// <summary>An edit of the sections themselves by a rule of the app. The engine fits the ones whose scenes changed.</summary>
    public async Task ArrangeAsync(string rule, object args, CancellationToken ct)
    {
        if (await _rules.ArrangeAsync(Json, rule, Of(args), ct).ConfigureAwait(false) is not { } arranged)
        {
            return;
        }

        Set(arranged.Document);
        foreach (var id in arranged.Fit)
        {
            var reply = await _engine.CallAsync("project.update", new { project = ProjectSections.View(Project, Of(id)), includePlan = false }, null, ct).ConfigureAwait(false);
            await PutBackAsync(id, reply.GetProperty("project"), ct).ConfigureAwait(false);
        }
    }

    private async Task PutBackAsync(string section, JsonElement view, CancellationToken ct)
    {
        Set((await _rules.PutBackAsync(Json, section, view, ct).ConfigureAwait(false)).Document);
    }

    private void Set(JsonElement project)
    {
        (Json, _project) = (project, null);
    }

    private Film Of(string id)
    {
        return Project.Films.First(f => f.Id == id);
    }

    private static JsonElement Of(object args)
    {
        return JsonSerializer.SerializeToElement(args, args.GetType(), AgentJson.Rule);
    }
}
