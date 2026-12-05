using Muninn.Core.Localization;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record ThemeApplyParams(Project Project, string? ThemeId, bool UseAi = true);

/// <summary>Film themes: one choice sets the pace, the transitions, the texts, the colour filter, the opening slide and the map style.</summary>
public sealed partial class AppMethods
{
    private void RegisterThemes(RpcDispatcher rpc)
    {
        rpc.Register("theme.list", ThemeList);
        rpc.Register("theme.apply", ThemeApply);
    }

    /// <summary><c>theme.list</c>: the themes (id, Spanish name, one-line description, colours and font of the thumbnail, what each sets).</summary>
    private static Task<object?> ThemeList(RpcContext ctx)
    {
        _ = ctx;
        var themes = FilmThemes.All.Select(t => new
        {
            id = t.Id,
            name = t.Name,
            blurb = t.Blurb,
            style = t.Style,
            swatch = t.Swatch,
            font = t.Font,
            introStyle = t.IntroStyle,
            look = t.LookPreset,
            lookIntensity = t.LookIntensity,
            mapStyle = t.MapStyle,
            captionTemplate = t.CaptionTemplate,
            creditsTemplate = t.CreditsTemplate,
            chapterCaptions = t.ChapterCaptions,
            menuTemplate = t.MenuTemplate,
        });
        return Task.FromResult<object?>(new { themes });
    }

    /// <summary>
    /// <c>theme.apply</c> <c>{ project, themeId, useAi? }</c>: applies the theme (a null or unknown id takes the current one off), picks the transitions of its families again,
    /// fits the film to the music and brings the captions, credits and map up to date. Result: <c>{ project, plan }</c>.
    /// </summary>
    private async Task<object?> ThemeApply(RpcContext ctx)
    {
        var p = ctx.Get<ThemeApplyParams>();
        var project = p.Project;
        var theme = FilmThemes.Find(p.ThemeId);
        if (p.ThemeId is not null && theme is null)
        {
            throw RpcException.Say(-32602, "server.theme.unknown", ("name", p.ThemeId));
        }

        project = theme is null ? FilmThemes.Clear(project) : FilmThemes.Apply(project, theme);
        project = await NormalizeAndRetime(project, null, ThemeShuffle(theme, project), null, p.UseAi, ctx.Cancellation).ConfigureAwait(false);
        return Reply(project);
    }

    /// <summary>Seed that makes the transitions be picked again for a theme (the same theme always gives the same picks).</summary>
    private static long ThemeShuffle(FilmTheme? theme, Project project)
    {
        return theme is null ? project.Seed + 1 : 7919L + (theme.Id.Aggregate(17L, (h, c) => (h * 31) + c) % 100000);
    }
}
