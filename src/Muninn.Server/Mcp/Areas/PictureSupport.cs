using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What the arguments of the areas of pictures, video, texts, maps and layers share. A place in a picture is always 0 to 1 from its top left corner, as it is seen upright.</summary>
public record PointArg
{
    [Description("0 = left edge, 1 = right edge.")]
    [Range(0.0, 1.0)]
    public required double X { get; init; }

    [Description("0 = top edge, 1 = bottom edge.")]
    [Range(0.0, 1.0)]
    public required double Y { get; init; }
}

public sealed record BoxArg
{
    [Description("Left edge, 0 to 1 of the width.")]
    [Range(0.0, 1.0)]
    public required double X { get; init; }

    [Description("Top edge, 0 to 1 of the height.")]
    [Range(0.0, 1.0)]
    public required double Y { get; init; }

    [Description("Width, as a fraction of the width of the picture.")]
    [Range(0.001, 1.0)]
    public required double W { get; init; }

    [Description("Height, as a fraction of the height of the picture.")]
    [Range(0.001, 1.0)]
    public required double H { get; init; }
}

/// <summary>Looking at a section of a film.</summary>
public record FilmReadArgs
{
    [Description("The film: its handle, or the path of its .muninn file.")]
    [AgentPath(PathRole.Film)]
    public required CheckedPath Film { get; init; }

    [Description("Which section of the film, from 1. Needed only when the film has several.")]
    public int? Section { get; init; }
}

/// <summary>An edit that takes time (a model looks at the pictures first), so it runs as a job.</summary>
public record FilmJobArgs : LongJobArgs
{
    [Description("The film: its handle, or the path of its .muninn file.")]
    [AgentPath(PathRole.Film)]
    public required CheckedPath Film { get; init; }

    [Description("The revision of the film this edit was thought for (from film_view or the last edit). If the film changes while the job runs, the job fails and nothing changes.")]
    public required long Revision { get; init; }

    [Description("Which section of the film, from 1. Needed only when the film has several.")]
    public int? Section { get; init; }
}

/// <summary>What the actions of these areas do between the agent, the engine and the rules of the app.</summary>
internal static class PictureSupport
{
    /// <summary>An edit by a rule of the app, with the arguments of the action or others the engine worked out.</summary>
    /// <param name="more">What to tell that only the edited film knows, besides its summary.</param>
    /// <param name="told">What was known before the edit. Worked out by the caller, so that an answer that cannot be written stops the edit instead of following it.</param>
    public static async Task<AgentReply> EditAsync(AgentContext context, CheckedPath film, long revision, int? section, string rule, object args, CancellationToken ct, Func<OpenFilm, object?>? more = null, object? told = null)
    {
        var edit = await context.Films.EditAsync(film, revision, section, rule, JsonSerializer.SerializeToElement(args, args.GetType(), AgentJson.Rule), ct).ConfigureAwait(false);
        return new AgentReply(new { edit.Changed, result = more?.Invoke(edit.Film) ?? told, also = FilmViews.Also(edit), film = FilmViews.Summary(edit.Film) });
    }

    /// <summary>The film as it is, once it is sure that an edit thought for <paramref name="revision"/> can go in: before minutes of work, not after.</summary>
    public static async Task<OpenFilm> ForEditAsync(AgentContext context, CheckedPath film, long revision, CancellationToken ct)
    {
        var open = await context.OpenAsync(film, ct).ConfigureAwait(false);
        FilmSessions.RequireEditable(open, revision);
        return open;
    }

    /// <summary>A scene by its id; <c>&lt;id&gt;#pair</c> is the right photo of a diptych.</summary>
    public static Clip Scene(OpenFilm film, int? section, string id)
    {
        return film.Section(section).Tracks.Visual.SelectMany(c => c.Pair is null ? new[] { c } : new[] { c, PairLayout.CompanionAsClip(c) }).FirstOrDefault(c => c.Id == id)
            ?? throw AgentException.Say("no-scene", ("scene", Untrusted.Text(id)));
    }

    public static Clip Photo(AgentContext context, OpenFilm film, int? section, string id)
    {
        var clip = Scene(film, section, id);
        return clip.Kind == ClipKind.Photo ? RequireFile(context, clip) : throw AgentException.Say("photo-only", ("scene", Untrusted.Text(clip.Id)));
    }

    public static Clip Video(AgentContext context, OpenFilm film, int? section, string id)
    {
        var clip = Scene(film, section, id);
        return clip.Kind == ClipKind.Video ? RequireFile(context, clip) : throw AgentException.Say("video-only", ("scene", Untrusted.Text(clip.Id)));
    }

    private static Clip RequireFile(AgentContext context, Clip clip)
    {
        return context.Files.Exists(clip.Source) ? clip : throw AgentException.Say("file-missing", ("path", Untrusted.Text(clip.Source, 300)));
    }

    /// <summary>When each scene begins, in seconds of the film: the times the editor has from the plan of its preview.</summary>
    public static IReadOnlyList<object> Starts(OpenFilm film, int? section)
    {
        var plan = PreviewBuilder.SourcePlan(film.Section(section), film.Project.Output);
        var rate = plan.TotalFrames > 0 ? plan.Duration / plan.TotalFrames : 0;
        return plan.Clips.Select(c => (object)new { scene = c.Id, seconds = c.StartFrame * rate }).ToList();
    }

    /// <summary>How long the film is, as the editor knows it.</summary>
    public static double FilmSeconds(OpenFilm film, int? section)
    {
        return PreviewBuilder.SourcePlan(film.Section(section), film.Project.Output).Duration;
    }

    /// <summary>Stops before starting when the models of a feature are not there, and says which download brings them.</summary>
    public static void RequireModels(params string[] features)
    {
        var missing = features.Where(f => !ModelFeatures.Get(f).Available).Distinct().ToList();
        if (missing.Count > 0)
        {
            throw new AgentException("model-missing", Loc.T("mcp.error.model-missing", ("extras", string.Join(", ", missing.Select(f => "«" + Loc.T("mcp.extra." + f) + "»"))))) { Details = new { extras = missing } };
        }
    }

    /// <summary>That the names of chapters or of a map were left out of an answer, also those the agent wrote. Null when nothing was.</summary>
    public static SentenceText? NamesHidden(AgentContext context, bool there)
    {
        return there && !context.Settings.Allows(AgentSetting.PlaceNames) ? Out.Say(Loc.T("mcp.view.namesHidden", ("argument", McpSettings.PlaceNamesArg))) : null;
    }

    public static bool Has(string feature)
    {
        return ModelFeatures.Get(feature).Available;
    }

    /// <summary>Calls the engine and passes its progress on.</summary>
    public static Task<JsonElement> CallAsync(AgentContext context, string method, object parameters, CancellationToken ct)
    {
        return context.Engine.CallAsync(method, parameters, AreaTools.Follow(context), ct);
    }

    /// <summary>What a rule of the app reads of a film (or, without one, what it knows), as the agent may know it.</summary>
    public static async Task<T> ReadAsync<T>(AgentContext context, string name, OpenFilm? film, int? section, object args, CancellationToken ct)
    {
        return ReadViews.To<T>(await context.Films.ReadAsync(name, film, section, args, ct).ConfigureAwait(false));
    }

    public static IReadOnlyList<ExtraView> Extras(params string[] features)
    {
        return features.Select(f => new ExtraView(f, Loc.T("mcp.extra." + f), Has(f))).ToList();
    }

    /// <summary>A long edit whose plan is this: what can be told at once is checked at once, and the job repeats it.</summary>
    public static AgentPlan Plan(OpenFilm film, Func<CancellationToken, Task<AgentReply>> work)
    {
        return new AgentPlan(work, Binding: $"{film.Handle} {film.Revision}");
    }
}
