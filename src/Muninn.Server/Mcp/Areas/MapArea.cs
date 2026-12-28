using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The maps of a film: the one Muninn makes with its places, how each looks, the route of a GPS file and the small map in a corner of a scene.</summary>
internal static class MapArea
{
    private const string MapHelp = "The map, by the id of its scene in map.view. Not needed when the film has only one.";

    public sealed record AutoArgs : FilmEditArgs
    {
        [Description("true: a map of the journey at the beginning, made and kept up to date by Muninn when the film has places far apart. false: none; the maps changed by hand stay.")]
        public required bool On { get; init; }
    }

    public sealed record StopArg
    {
        [Description("A place that is on the map, by its number (stop) in map.view.")]
        [Range(1, 200)]
        public int? Stop { get; init; }

        [Description("A place of the film that is not on the map, by its number (place) in map.view.")]
        [Range(1, 200)]
        public int? Place { get; init; }

        [Description("Another name to write beside it on the map.")]
        [AgentText]
        [MaxLength(80)]
        public string? Label { get; init; }
    }

    public sealed record LegArg
    {
        [Description("Which stretch, from 1: the one that leaves from that stop, as they are after stops.")]
        [Range(1, 200)]
        public required int Leg { get; init; }

        [Description("A vehicle of map.options, or as-the-map for that of the whole map.")]
        [AgentText]
        public required string Vehicle { get; init; }
    }

    public enum MapLook
    {
        Classic,
        Dark,
        Vintage,
    }

    public sealed record SetArgs : FilmEditArgs
    {
        [Description(MapHelp)]
        [AgentText]
        public string? Scene { get; init; }

        [Description("All the places the map is to have, in the order of the journey, 2 or more. Those left out go. Each has stop or place.")]
        [MinLength(2)]
        [MaxLength(200)]
        public IReadOnlyList<StopArg>? Stops { get; init; }

        [Description("Vehicles of single stretches.")]
        [MinLength(1)]
        public IReadOnlyList<LegArg>? Legs { get; init; }

        [Description("What travels along the whole map: a vehicle of map.options.")]
        [AgentText]
        public string? Vehicle { get; init; }

        [Description("Colour of the vehicle, #rrggbb, or none for that of the style.")]
        [AgentText]
        [RegularExpression("^(#[0-9a-fA-F]{6}|none)$")]
        public string? Color { get; init; }

        [Description("Title written on the map. Empty takes it away.")]
        [AgentText]
        [MaxLength(120)]
        public string? Title { get; init; }

        [Description("How the map looks.")]
        public MapLook? Style { get; init; }

        [Description("How long it is seen, in seconds. It stays so.")]
        [Range(4.0, 25.0)]
        public double? Seconds { get; init; }

        [Description("Gives the length back to Muninn.")]
        public bool AutomaticSeconds { get; init; }
    }

    public sealed record RouteArgs : FilmEditArgs
    {
        [Description("Full path of a .gpx file, with the route recorded by a phone, a watch or a camera, in an allowed folder.")]
        [AgentPath(PathRole.InputFile, ".gpx")]
        public required CheckedPath File { get; init; }
    }

    public enum Corner
    {
        None,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    public sealed record CornerArgs : FilmEditArgs
    {
        [Description("Photos and videos, by their id in scene.list. Without it, all of the film.")]
        [AgentText]
        [MinLength(1)]
        public IReadOnlyList<string>? Scenes { get; init; }

        [Description("Which corner the small map goes in; none takes it away.")]
        public required Corner Corner { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("map.options", "Lists the vehicles and their colours.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<FilmReadArgs>("map.view", "Lists the maps of the film with their numbered places, and the places of its photos that can be added. Places are told by number and by the scenes taken there, and by name if the person allowed it.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<AutoArgs>("map.auto", "Switches the map Muninn makes at the beginning of the film on or off.", AgentEffect.Edits, AutoAsync);
        yield return AgentAction.Create<SetArgs>("map.set", "Changes a map: its places and their order, vehicles, title, look and length. Only what is given changes. Muninn stops refreshing a map changed here.", AgentEffect.Edits, SetAsync);
        yield return AgentAction.Create<RouteArgs>("map.import_route", "Loads the route of a GPX file: the maps follow it, and the photos without a place get one from the time they were taken.", AgentEffect.Edits, ImportAsync);
        yield return AgentAction.Create<FilmEditArgs>("map.clear_route", "Takes the route of the GPX file out of the film. The photos keep their places.", AgentEffect.Edits, ClearAsync);
        yield return AgentAction.Edit<CornerArgs>("map.corner", "Puts a small map in a corner of photos and videos, with the point of the route they were taken at, or takes it away. It needs a route (map.import_route).");
        yield return AgentAction.Create<FilmEditArgs>("map.online", "Draws the maps with the detailed streets of an internet service, which learns which area is looked at.", AgentEffect.Edits, (c, a, ct) => PictureSupport.EditAsync(c, a.Film, a.Revision, a.Section, "map.online", a, ct), setting: AgentSetting.OnlineMaps);
        yield return AgentAction.Create<FilmEditArgs>("map.offline", "Draws the maps with what comes with Muninn, without the internet.", AgentEffect.Edits, (c, a, ct) => PictureSupport.EditAsync(c, a.Film, a.Revision, a.Section, "map.offline", a, ct));
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        var options = await PictureSupport.ReadAsync<MapOptions>(context, "map.options", null, null, args, ct).ConfigureAwait(false);
        return new AgentReply(new { options, online_maps = context.Settings.Allows(AgentSetting.OnlineMaps) });
    }

    /// <summary>The places of the photos in the order of the journey, as the panel asks for them.</summary>
    private static async Task<JsonElement> PlacesAsync(AgentContext context, OpenFilm film, int? section, CancellationToken ct)
    {
        return (await context.Engine.CallAsync("map.stops", new { project = film.View(section) }, null, ct).ConfigureAwait(false)).GetProperty("stops");
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, FilmReadArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var places = await PlacesAsync(context, film, args.Section, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            film = film.Handle,
            film.Revision,
            view = await PictureSupport.ReadAsync<MapsView>(context, "map.view", film, args.Section, new { places }, ct).ConfigureAwait(false),
            note = UnreadPlaces.Note(context.Files, film.Section(args.Section)),
            names_hidden = PictureSupport.NamesHidden(context, film.Section(args.Section).Tracks.Visual.Any(c => c.Map is { } map && (map.Title is not null || map.Stops.Count > 0))),
        });
    }

    private static Task<AgentReply> AutoAsync(AgentContext context, AutoArgs args, CancellationToken ct)
    {
        return PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "map.auto", args, ct, edited =>
        {
            var maps = edited.Section(args.Section).Tracks.Visual.Where(c => c.Kind == Core.Model.ClipKind.Map).Select(c => c.Id).ToList();
            // it is only made when there is a journey to show
            return new { map_scenes = maps, note = args.On && maps.Count == 0 ? UnreadPlaces.Note(context.Files, edited.Section(args.Section)) ?? Out.Say(Core.Localization.Loc.T("mcp.map.notNeeded")) : null };
        });
    }

    private static async Task<AgentReply> SetAsync(AgentContext context, SetArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        JsonElement? places = args.Stops?.Any(s => s.Place is not null) == true ? await PlacesAsync(context, film, args.Section, ct).ConfigureAwait(false) : null;
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "map.set", new { args.Scene, args.Stops, args.Legs, args.Vehicle, args.Color, args.Title, args.Style, args.Seconds, args.AutomaticSeconds, places }, ct).ConfigureAwait(false);
    }

    private static async Task<AgentReply> ImportAsync(AgentContext context, RouteArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        // the panel is only open in a film whose photos have been read already for their dates, and the route is of no use without them
        var dated = (await context.Engine.CallAsync("map.stops", new { project = film.View(args.Section) }, null, ct).ConfigureAwait(false)).GetProperty("project");
        var reply = await context.Engine.CallAsync("gpx.import", new { project = dated, path = args.File.Value }, null, ct).ConfigureAwait(false);
        var summary = reply.GetProperty("summary");
        var told = new
        {
            // often «Sunday walk in ...», and many files have none
            name = Out.Place(summary.Str("name")),
            points = summary.GetProperty("points").GetInt32(),
            km = Math.Round(summary.GetProperty("km").GetDouble(), 1),
            has_times = summary.GetProperty("hasTimes").GetBoolean(),
            photos_placed = summary.GetProperty("placed").GetInt32(),
            photos_with_time = summary.GetProperty("timed").GetInt32(),
        };
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.adopt", new { view = reply.GetProperty("project") }, ct, told: told).ConfigureAwait(false);
    }

    private static async Task<AgentReply> ClearAsync(AgentContext context, FilmEditArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var reply = await context.Engine.CallAsync("gpx.clear", new { project = film.View(args.Section) }, null, ct).ConfigureAwait(false);
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.adopt", new { view = reply.GetProperty("project") }, ct).ConfigureAwait(false);
    }
}
