using System.ComponentModel;
using Muninn.Core.Directing;
using Muninn.Core.Localization;
using Muninn.Disc;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What can be done on this computer with this configuration.</summary>
internal static class CheckArea
{
    public sealed record CheckArgs
    {
        [Description("Only this disc format: bd (Blu-ray, the usual one), dvd, uhd or avchd.")]
        [AgentText]
        public string? Format { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<CheckArgs>("muninn_check", "Start here. Which folders are allowed, which disc formats can be made on this computer, what is missing and how to install it, and the themes for films and menus.", AgentEffect.Reads, (context, args, _) => Task.FromResult(Check(context, args)), tool: true);
    }

    private static AgentReply Check(AgentContext context, CheckArgs args)
    {
        var settings = context.Settings;
        var formats = args.Format is null ? Preflight.Formats : new[] { args.Format };
        var missingForFilm = Preflight.Media();
        var rules = RulesHost.FindBundle() is not null;
        return new AgentReply(new
        {
            allowed_folders = settings.Allowed.Select(Out.Path),
            output_folder = Out.Path(settings.Output),
            how_to_allow = settings.Allowed.Count == 0 || settings.Output is null ? Out.Say(Loc.T("mcp.check.howToAllow", ("allow", McpSettings.AllowArg), ("output", McpSettings.OutputArg))) : null,
            pictures_for_the_agent = settings.Previews,
            place_names = settings.PlaceNames,
            confirm_in_chat = settings.ConfirmInChat ? true : (bool?)null,
            online_maps = settings.OnlineMaps,
            video_erase = settings.VideoErase,
            power_off = settings.Power,
            film = new { ready = missingForFilm.Count == 0, missing = missingForFilm.Select(Out.Say) },
            editing = new { ready = rules, missing = rules ? null : Out.Say(Loc.T("mcp.error.no-rules")) },
            discs = formats.Select(f =>
            {
                var format = Preflight.Format(f);
                var missing = Preflight.Disc(format);
                return new { format = f, name = Preflight.NameOf(format), ready = missing.Count == 0, missing = missing.Select(Out.Say), notes = Preflight.DiscNotes(format).Select(Out.Say) };
            }),
            ai = new { installed = SystemCheck.CoreModels.All(Muninn.Analysis.Runtime.ModelLocator.HasModel), needed = false },
            film_themes = FilmThemes.All.Select(t => new { t.Id, t.Name }),
            menu_themes = MenuThemes.All.Select(t => new { t.Id, t.Name }),
        });
    }
}
