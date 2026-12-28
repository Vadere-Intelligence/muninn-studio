using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Analysis.Runtime;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What goes over the film: stickers, pictures, videos, logos, particles and blurs. And the collages, which put several photos in one scene.</summary>
internal static class LayerArea
{
    private const string IdHelp = "The layer, by its id in layer.view.";

    public enum SplitSlot
    {
        Full,
        Left,
        Right,
        Top,
        Bottom,
    }

    public enum LayerShape
    {
        None,
        Rounded,
        Circle,
        Heart,
        Star,
        Soft,
    }

    public enum LayerFit
    {
        Cover,
        Contain,
    }

    public enum LayerBlend
    {
        Normal,
        Multiply,
        Screen,
        Overlay,
    }

    public enum RemovedColour
    {
        None,
        Green,
        Blue,
        Dark,
        Light,
    }

    public enum LayerEntrance
    {
        None,
        Fade,
        Pop,
        Zoom,
        Spin,
        SlideRight,
        SlideLeft,
        SlideUp,
        SlideDown,
    }

    public enum LayerExit
    {
        None,
        Fade,
        Pop,
        Zoom,
        SlideRight,
        SlideLeft,
        SlideUp,
        SlideDown,
    }

    public enum LayerIdle
    {
        None,
        Bounce,
        Float,
        Spin,
        Pulse,
        Sway,
    }

    public enum LayerSound
    {
        Original,
        Effects,
    }

    public enum BlurStyle
    {
        Soft,
        Mosaic,
    }

    public sealed record MoveArg
    {
        [Description("Where its middle ends, 0 left edge to 1 right edge.")]
        [Range(0.0, 1.0)]
        public double? X { get; init; }

        [Description("Where its middle ends, 0 top to 1 bottom.")]
        [Range(0.0, 1.0)]
        public double? Y { get; init; }

        [Description("Its width at the end, as a fraction of the width of the film.")]
        [Range(0.03, 1.0)]
        public double? Size { get; init; }

        [Description("Its turn at the end, in degrees clockwise.")]
        [Range(-180.0, 180.0)]
        public double? Rotation { get; init; }
    }

    public sealed record ParticlesArg
    {
        [Description("What falls, rises or floats: one of particles in layer.options. Another one brings its own amount and colours.")]
        [AgentText]
        public string? Style { get; init; }

        [Description("How many.")]
        [Range(0.02, 1.0)]
        public double? Density { get; init; }

        [Description("How fast; 1 is natural.")]
        [Range(0.2, 3.0)]
        public double? Speed { get; init; }

        [Description("How big; 1 is natural.")]
        [Range(0.4, 2.5)]
        public double? Size { get; init; }

        [Description("Their colour, #rrggbb, or none for their own.")]
        [AgentText]
        [RegularExpression("^(#[0-9a-fA-F]{6}|none)$")]
        public string? Color { get; init; }

        [Description("Scatters them another way.")]
        public bool? Reshuffle { get; init; }
    }

    /// <summary>All that the panels of a layer change. Which belongs to which kind is said in the descriptions, and the rule refuses the others.</summary>
    public record StyleArgs : FilmEditArgs
    {
        [Description("Its width, as a fraction of the width of the film. Not for particles, which fill it.")]
        [Range(0.03, 1.0)]
        public double? Size { get; init; }

        [Description("Where its middle is, 0 left edge to 1 right edge. Not for particles.")]
        [Range(0.0, 1.0)]
        public double? X { get; init; }

        [Description("Where its middle is, 0 top to 1 bottom. Not for particles.")]
        [Range(0.0, 1.0)]
        public double? Y { get; init; }

        [Description("Degrees clockwise. Not for particles.")]
        [Range(-180.0, 180.0)]
        public double? Rotation { get; init; }

        [Description("1 covers what is behind. For stickers, pictures and videos.")]
        [Range(0.1, 1.0)]
        public double? Opacity { get; init; }

        [Description("Split screen: a picture or a video fills that half of the film, or all of it. It leaves out borders, shadow, turn and movement.")]
        public SplitSlot? Split { get; init; }

        [Description("The shape it is cut to. A blur has none, rounded and circle; pictures and videos, all.")]
        public LayerShape? Shape { get; init; }

        [Description("A thin white border round a picture or a video.")]
        public bool? WhiteBorder { get; init; }

        [Description("A shadow under a sticker, a picture or a video; 0.6 is the usual one and 0 none.")]
        [Range(0.0, 1.0)]
        public double? Shadow { get; init; }

        [Description("Round corners of a picture or a video with shape none: 0.5 is a half of its height.")]
        [Range(0.0, 0.5)]
        public double? Corners { get; init; }

        [Description("In a picture or a video of another shape: cover fills it and cuts what is left over, contain shows it whole.")]
        public LayerFit? Fit { get; init; }

        [Description("Zoom inside a picture or a video.")]
        [Range(1.0, 3.0)]
        public double? Zoom { get; init; }

        [Description("Softens the edge of a picture, a video or a blur.")]
        [Range(0.0, 1.0)]
        public double? Feather { get; init; }

        [Description("One side of a picture or a video fades away, or not.")]
        public bool? FadeSide { get; init; }

        [Description("Towards where it fades, in degrees. Needs fade_side.")]
        [Range(0.0, 360.0)]
        public double? FadeAngle { get; init; }

        [Description("Where it begins to fade, as a fraction of the way. Needs fade_side.")]
        [Range(0.0, 0.95)]
        public double? FadeFrom { get; init; }

        [Description("How a sticker, a picture or a video mixes with what is behind: multiply darkens, screen lightens.")]
        public LayerBlend? Blend { get; init; }

        [Description("Makes a colour of a picture or a video see-through: a green or blue background, the dark parts, the light ones, or none. It leaves out borders and shadow.")]
        public RemovedColour? RemoveColor { get; init; }

        [Description("How much of the colour goes. Needs remove_color.")]
        [Range(0.0, 1.0)]
        public double? ColorTolerance { get; init; }

        [Description("How soft the edge of what goes is. Needs remove_color.")]
        [Range(0.0, 1.0)]
        public double? ColorSoftness { get; init; }

        [Description("Takes the green or blue shine off what stays. Needs remove_color green or blue.")]
        [Range(0.0, 1.0)]
        public double? ColorSpill { get; init; }

        [Description("true makes a picture or a video a logo: small, in the top right corner, for the whole film. What is given with it goes on top.")]
        public bool? Logo { get; init; }

        [Description("Volume of the own sound of a video; 0 is silent.")]
        [Range(0.0, 1.5)]
        public double? Volume { get; init; }

        [Description("The track the sound of a video joins.")]
        public LayerSound? AudioTrack { get; init; }

        [Description("How a blur hides: soft, or mosaic in big squares.")]
        public BlurStyle? BlurStyle { get; init; }

        [Description("How much a blur hides.")]
        [Range(0.1, 1.0)]
        public double? Strength { get; init; }

        [Description("How particles are. Only what is given changes.")]
        public ParticlesArg? Particles { get; init; }

        [Description("How it comes in: slide-right comes from the left. For stickers, pictures and videos.")]
        public LayerEntrance? In { get; init; }

        [Range(0.1, 3.0)]
        public double? InSeconds { get; init; }

        [Description("How it goes out. For stickers, pictures and videos.")]
        public LayerExit? Out { get; init; }

        [Range(0.1, 3.0)]
        public double? OutSeconds { get; init; }

        [Description("What a sticker does while it stays.")]
        public LayerIdle? Idle { get; init; }

        [Description("A sticker, a picture or a video goes from where it is to here while it is seen.")]
        public MoveArg? MoveTo { get; init; }

        [Description("true: it no longer goes elsewhere.")]
        public bool? Still { get; init; }

        [Description("The scene it goes on, by its id in scene.list; it moves with it.")]
        [AgentText]
        public string? Scene { get; init; }

        [Description("Seconds after its scene begins.")]
        [Range(0.0, 20.0)]
        public double? Start { get; init; }

        [Description("Instead of scene: when it appears, in seconds of the section.")]
        [Range(0.0, 36000.0)]
        public double? At { get; init; }

        [Description("How long it is seen, in seconds.")]
        [Range(0.5, 600.0)]
        public double? Seconds { get; init; }

        [Description("From the beginning of the film to its end.")]
        public bool? WholeFilm { get; init; }

        [Description("From the beginning of its scene to its end. A new blur does this if nothing else is said.")]
        public bool? WholeScene { get; init; }
    }

    public sealed record AddArgs : StyleArgs
    {
        [Description("A photo or a video to put on top: its full path, in an allowed folder.")]
        [AgentPath(PathRole.Picture)]
        public CheckedPath? File { get; init; }

        [Description("A sticker of layer.options.")]
        [AgentText]
        public string? Sticker { get; init; }

        [Description("true: particles over the whole picture (snow, if particles does not say another style).")]
        public bool WithParticles { get; init; }

        [Description("true: a blur to hide something. To hide faces that are found and followed, video.hide_faces.")]
        public bool Blur { get; init; }
    }

    public sealed record SetArgs : StyleArgs
    {
        [Description(IdHelp)]
        [AgentText]
        public required string Layer { get; init; }
    }

    public enum OrderTo
    {
        Forward,
        Backward,
        Front,
        Back,
    }

    public sealed record OrderArgs : FilmEditArgs
    {
        [Description(IdHelp)]
        [AgentText]
        public required string Layer { get; init; }

        [Description("One place forward or backward, or right to the front or to the back.")]
        public required OrderTo To { get; init; }
    }

    public sealed record RemoveArgs : FilmEditArgs
    {
        [Description("The layers, by their id in layer.view.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Layers { get; init; }
    }

    public sealed record BlurFacesArgs : FilmJobArgs
    {
        [Description("The video, by its id in scene.list.")]
        [AgentText]
        public required string Scene { get; init; }

        public BlurStyle Style { get; init; } = BlurStyle.Soft;

        [Range(0.1, 1.0)]
        public double Strength { get; init; } = 0.7;

        [Description("A blur these take the place of, by its id in layer.view.")]
        [AgentText]
        public string? Instead { get; init; }
    }

    public sealed record CollageCreateArgs : FilmEditArgs
    {
        [Description("The photos, by the id of their scenes in scene.list. They become one scene. When the template has more spots, the photos next to them come in too.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Scenes { get; init; }

        [Description("One of collages in layer.options.")]
        [AgentText]
        public required string Template { get; init; }
    }

    public enum CollageBackground
    {
        Blur,
        Dark,
        Light,
    }

    public enum CollageEntrance
    {
        Pop,
        Fade,
        Slide,
        None,
    }

    public sealed record CollageSetArgs : FilmEditArgs
    {
        [Description("The collage, by the id of its scene in layer.view.")]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Another of collages in layer.options, with the same photos.")]
        [AgentText]
        public string? Template { get; init; }

        [Description("Space between the photos, as a fraction of the width of the film.")]
        [Range(0.0, 0.05)]
        public double? Gap { get; init; }

        [Description("Round corners of the photos.")]
        [Range(0.0, 0.2)]
        public double? Corners { get; init; }

        [Description("How much the photos move; 0 is still.")]
        [Range(0.0, 2.0)]
        public double? Motion { get; init; }

        [Description("Seconds between one photo coming in and the next.")]
        [Range(0.0, 1.0)]
        public double? Stagger { get; init; }

        [Description("How the photos come in.")]
        public CollageEntrance? Entrance { get; init; }

        [Description("What is behind: the photos blurred, or a dark or light colour.")]
        public CollageBackground? Background { get; init; }

        [Description("How long it is seen, in seconds. It stays so.")]
        [Range(2.0, 20.0)]
        public double? Seconds { get; init; }

        [Description("Gives the length back to Muninn.")]
        public bool AutomaticSeconds { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("layer.options", "Lists the stickers, the particles and the templates of the collages.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<FilmReadArgs>("layer.view", "Lists the layers over the film with their ids, from the back to the front, and its collages.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<AddArgs>("layer.add", "Puts a layer over the film: a photo or a video (file), a sticker, particles or a blur, on a scene or at a moment, with any change of layer.set.", AgentEffect.Edits, AddAsync);
        yield return AgentAction.Create<SetArgs>("layer.set", "Changes a layer: size, place, shape, colours, times, how it comes in and goes out, where it moves to. Only what is given changes. To follow something of a video, video.follow. A voice or a sound is moved with audio.change.", AgentEffect.Edits, SetAsync);
        yield return AgentAction.Edit<OrderArgs>("layer.order", "Moves a layer to the front or to the back of the others.");
        yield return AgentAction.Edit<RemoveArgs>("layer.remove", "Takes layers away.");
        yield return AgentAction.Planned<BlurFacesArgs>("layer.blur_faces", "Finds the faces of a video and puts on each a blur layer that follows it. video.hide_faces does it better and in photos too; this one leaves layers to change one by one.", AgentEffect.Edits, longJob: true, PlanBlurFacesAsync);
        yield return AgentAction.Create<CollageCreateArgs>("layer.collage_create", "Joins photos in one scene, a collage. Their own scenes go.", AgentEffect.Edits, CreateCollageAsync);
        yield return AgentAction.Edit<CollageSetArgs>("layer.collage_set", "Changes a collage: template, space, corners, background, movement and length. Only what is given changes.");
    }

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        return new AgentReply(await PictureSupport.ReadAsync<LayerOptions>(context, "layer.options", null, null, args, ct).ConfigureAwait(false));
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, FilmReadArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var view = await PictureSupport.ReadAsync<LayersView>(context, "layer.view", film, args.Section, new { starts = PictureSupport.Starts(film, args.Section), filmSeconds = PictureSupport.FilmSeconds(film, args.Section) }, ct).ConfigureAwait(false);
        return new AgentReply(new { film = film.Handle, film.Revision, view });
    }

    private static async Task<AgentReply> AddAsync(AgentContext context, AddArgs args, CancellationToken ct)
    {
        if (new[] { args.File is not null, args.Sticker is not null, args.WithParticles, args.Blur }.Count(x => x) != 1)
        {
            throw AgentException.Say("one-of", ("fields", "file, sticker, with_particles, blur"));
        }

        if ((args.Scene is not null) == (args.At is not null))
        {
            throw AgentException.Say("one-of", ("fields", "scene, at"));
        }

        if (args.Sticker is { } sticker && OverlayFactory.Stickers.All(s => s.Id != sticker))
        {
            throw AgentException.Say("unknown-choice", ("value", Untrusted.Text(sticker)), ("what", "sticker"));
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        // a layer goes over a whole scene: that of a diptych, not one of its photos
        var scene = args.Scene is null ? null : PictureSupport.Scene(film, args.Section, args.Scene).Id.Replace("#pair", string.Empty, StringComparison.Ordinal);
        if (args.File is not null)
        {
            Preflight.Require(Preflight.Media());
        }

        var source = args.File?.Value ?? (args.Sticker is not null ? "sticker:" + args.Sticker : args.Blur ? "blur:soft" : "particles:snow");
        var role = args.Blur ? "blur" : args.WithParticles ? "particles" : null;
        var made = await context.Engine.CallAsync("overlay.create", new { project = film.View(args.Section), source, role, clipId = scene, start = args.At ?? args.Start ?? 0 }, null, ct).ConfigureAwait(false);
        var given = Given(film, args.Section, args);
        // what the engine has made is not one of the arguments
        given.Remove("file");
        given["item"] = JsonNode.Parse(made.GetProperty("item").GetRawText());
        var layer = made.GetProperty("item").GetProperty("id").GetString();
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "layer.add", given, ct, told: new { layer }).ConfigureAwait(false);
    }

    private static async Task<AgentReply> SetAsync(AgentContext context, SetArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "layer.set", Given(film, args.Section, args), ct).ConfigureAwait(false);
    }

    private static JsonObject Given(OpenFilm film, int? section, StyleArgs args)
    {
        var given = JsonSerializer.SerializeToNode(args, args.GetType(), AgentJson.Rule)!.AsObject();
        given["starts"] = JsonSerializer.SerializeToNode(PictureSupport.Starts(film, section), AgentJson.Rule);
        given["filmSeconds"] = PictureSupport.FilmSeconds(film, section);
        return given;
    }

    private static async Task<AgentPlan> PlanBlurFacesAsync(AgentContext context, BlurFacesArgs args, CancellationToken ct)
    {
        PictureSupport.RequireModels(ModelFeatures.Faces);
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var video = PictureSupport.Video(context, film, args.Section, args.Scene);
        if (args.Instead is { } instead && film.Section(args.Section).Overlays.All(o => o.Id != instead))
        {
            throw AgentException.Say("no-layer", ("layer", Untrusted.Text(instead)));
        }

        return PictureSupport.Plan(film, async token =>
        {
            var found = await PictureSupport.CallAsync(context, "blur.faces", new { project = film.View(args.Section), clipId = video.Id, style = args.Style == BlurStyle.Mosaic ? "mosaic" : "soft", strength = args.Strength }, token).ConfigureAwait(false);
            var items = found.GetProperty("items");
            if (items.GetArrayLength() == 0)
            {
                throw AgentException.Say("nothing-found", ("what", "faces"));
            }

            return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "layer.blur_faces", new { args.Instead, items }, token, told: new { layers = items.EnumerateArray().Select(i => i.GetProperty("id").GetString()).ToList() }).ConfigureAwait(false);
        });
    }

    private static async Task<AgentReply> CreateCollageAsync(AgentContext context, CollageCreateArgs args, CancellationToken ct)
    {
        var template = OverlayFactory.CollageTemplates.FirstOrDefault(t => t.Id == args.Template) ?? throw AgentException.Say("unknown-choice", ("value", Untrusted.Text(args.Template)), ("what", "template"));
        if (args.Scenes.Distinct().Count() > template.Count)
        {
            // the engine would leave the others out without a word
            throw AgentException.Say("too-many-photos", ("template", Untrusted.Text(template.Id)), ("count", template.Count));
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        foreach (var scene in args.Scenes)
        {
            if (PictureSupport.Scene(film, args.Section, scene) is { } clip && (clip.Kind != ClipKind.Photo || clip.Id.EndsWith("#pair", StringComparison.Ordinal)))
            {
                throw AgentException.Say("photo-only", ("scene", Untrusted.Text(clip.Id)));
            }
        }

        var made = await context.Engine.CallAsync("collage.create", new { project = film.View(args.Section), clipIds = args.Scenes, templateId = args.Template }, null, ct).ConfigureAwait(false);
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.adopt", new { view = made.GetProperty("project") }, ct, told: new { scene = made.GetProperty("clipId").GetString() }).ConfigureAwait(false);
    }
}
