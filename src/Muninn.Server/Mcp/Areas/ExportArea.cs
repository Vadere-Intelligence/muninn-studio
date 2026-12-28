using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Processing;
using Muninn.Disc;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The files a film is given away in: videos, GIFs, pictures and sound.</summary>
internal static class ExportArea
{
    private static readonly string[] Profiles = { "hq", "small", "mobile", "youtube", "custom" };
    private static readonly string[] Destinations = { "whatsapp", "telegram", "tv" };
    private static readonly string[] Sizes = { "720p", "1080p", "2160p", "4320p", "1080x1920" };
    private static readonly string[] Rates = { "same", "24", "25", "30", "60" };
    private static readonly string[] Qualities = { "light", "good", "max" };
    private static readonly string[] Codecs = { "h264", "hevc" };
    private static readonly string[] Cuts = { "smart", "centre", "bands" };

    public sealed record OptionsArgs
    {
        [Description("A film, to be told how big each file of it would be.")]
        [AgentPath(PathRole.Film)]
        public CheckedPath? Film { get; init; }

        [Description("Which section of the film, from 1. Without it, all of them.")]
        public int? Section { get; init; }
    }

    /// <summary>What the custom profile of the app lets choose.</summary>
    public sealed record CustomVideo
    {
        [Description("720p, 1080p, 2160p (4K), 4320p (8K; only with hevc and a powerful computer) or 1080x1920 (vertical).")]
        [AgentText]
        public string Size { get; init; } = "1080p";

        [Description("Pictures per second: same (those of the film), 24, 25, 30 or 60.")]
        [AgentText]
        public string Fps { get; init; } = "same";

        [Description("light, good or max. More quality is a bigger file.")]
        [AgentText]
        public string Quality { get; init; } = "good";

        [Description("h264 plays everywhere; hevc takes half the space.")]
        [AgentText]
        public string Codec { get; init; } = "h264";

        [Description("The kind of file, one of export.options.")]
        [AgentText]
        public string Format { get; init; } = "mp4";

        [Description("HDR10 colours. Only with hevc and mp4, mkv or mov.")]
        public bool Hdr { get; init; }

        [Description("Draw the pictures that are missing when 'fps' is more than the videos have. It needs the extra 'slow-motion'.")]
        public bool Smooth { get; init; }
    }

    public sealed record VideoArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Name of the video, without ending, in the output folder. A file that exists is never written over.")]
        [AgentPath(PathRole.NewName)]
        public required CheckedPath Out { get; init; }

        [Description("What it is for: hq, small, mobile (vertical), youtube (4K), whatsapp (up to 64 MB), telegram (up to 2 GB), tv (a USB stick) or custom. export.options explains each.")]
        [AgentText]
        public string Profile { get; init; } = "hq";

        [Description("The settings, only with the profile custom.")]
        public CustomVideo? Custom { get; init; }

        [Description("Only this section of the film, from 1. Without it, one video with all of them.")]
        public int? Section { get; init; }

        [Description("One video for each section, called '<out> - 1 <section>' and so on.")]
        public bool EachSection { get; init; }

        [Description("How the picture is cut when the video has another shape than the film: smart (follows the faces), centre, or bands (whole, with bands). Without it, as the film has it.")]
        [AgentText]
        public string? Reframe { get; init; }
    }

    public sealed record GifArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("Name of the .gif file, in the output folder.")]
        [AgentPath(PathRole.NewFile, ".gif")]
        public required CheckedPath Out { get; init; }

        [Description("Second of the film it starts at.")]
        [Range(0, 24 * 3600)]
        public double Start { get; init; }

        [Description("How many seconds it lasts.")]
        [Range(1, 20)]
        public double Seconds { get; init; } = 5;

        [Description("Width in pixels.")]
        [Range(120, 1920)]
        public int Width { get; init; } = 480;

        [Description("Pictures per second.")]
        [Range(5, 30)]
        public int Fps { get; init; } = 12;
    }

    public sealed record FramesArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("Name of the folder for the pictures, to be made in the output folder.")]
        [AgentPath(PathRole.NewFolder)]
        public required CheckedPath OutFolder { get; init; }

        [Description("Pictures per second of film: 0.1 is one every ten seconds.")]
        [Range(0.1, 25)]
        public double PerSecond { get; init; } = 1;

        [Description("jpg or png.")]
        [AgentText]
        public string Format { get; init; } = "jpg";
    }

    public sealed record SoundArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("Name of the file, without ending, in the output folder.")]
        [AgentPath(PathRole.NewName)]
        public required CheckedPath Out { get; init; }

        [Description("mp3, m4a, flac or wav.")]
        [AgentText]
        public string Format { get; init; } = "mp3";
    }

    public sealed record PictureArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("Name of the picture, without ending, in the output folder.")]
        [AgentPath(PathRole.NewName)]
        public required CheckedPath Out { get; init; }

        [Description("Second of the film.")]
        [Range(0, 24 * 3600)]
        public required double At { get; init; }

        [Description("jpg or png.")]
        [AgentText]
        public string Format { get; init; } = "jpg";
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<OptionsArgs>("export.options", "What a film can be exported as: profiles, destinations, kinds of file and their settings. With a film, also how big each would be.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Planned<VideoArgs>("export.video", "Exports the film to a video in the output folder, for what it is wanted for. It takes about as long as the film lasts, or more.", AgentEffect.MakesFiles, longJob: true, PlanVideoAsync, waitSeconds: 5);
        yield return AgentAction.Planned<GifArgs>("export.gif", "Makes a moving GIF of a moment of the film.", AgentEffect.MakesFiles, longJob: true, PlanGifAsync);
        yield return AgentAction.Planned<FramesArgs>("export.frames", "Saves pictures of the film, one every so often, in a new folder.", AgentEffect.MakesFiles, longJob: true, PlanFramesAsync);
        yield return AgentAction.Planned<SoundArgs>("export.sound", "Saves only the sound of the film: music, voices and all.", AgentEffect.MakesFiles, longJob: true, PlanSoundAsync);
        yield return AgentAction.Planned<PictureArgs>("export.picture", "Saves one moment of the film as a picture of its full size.", AgentEffect.MakesFiles, longJob: true, PlanPictureAsync);
    }

    private static bool Hardware => Environment.GetEnvironmentVariable("MUNINN_HW") != "none";

    // ---- what there is ----

    private static async Task<AgentReply> OptionsAsync(AgentContext context, OptionsArgs args, CancellationToken ct)
    {
        var known = await context.Rules.QueryAsync("export.profiles", new { }, ct).ConfigureAwait(false);
        var available = (await context.Engine.CallAsync("export.formats", new { }, null, ct).ConfigureAwait(false)).GetProperty("formats").EnumerateArray().Where(f => f.GetProperty("available").GetBoolean()).Select(f => f.Str("id")).ToHashSet();
        var film = args.Film is null ? null : await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var json = film is null ? default : args.Section is null ? film.Json : Json(film.View(args.Section));
        var profiles = new List<object>();
        foreach (var p in known.GetProperty("profiles").EnumerateArray())
        {
            var settings = p.GetProperty("settings");
            JsonElement? size = film is null ? null : await context.Engine.CallAsync("render.estimate", new { project = json, resolution = settings.Str("resolution"), crf = settings.GetProperty("crf"), codec = settings.Str("codec"), format = settings.Str("format") }, null, ct).ConfigureAwait(false);
            profiles.Add(new
            {
                profile = p.Str("id"),
                name = p.Str("title"),
                about = p.Str("for"),
                size = settings.Str("resolution"),
                codec = settings.Str("codec"),
                bytes_from = size?.GetProperty("low").GetInt64(),
                bytes_to = size?.GetProperty("high").GetInt64(),
            });
        }

        foreach (var destination in Destinations)
        {
            var plan = film is null ? default : await context.Engine.CallAsync("share.plan", new { project = json, preset = destination }, null, ct).ConfigureAwait(false);
            profiles.Add(film is null
                ? new { profile = destination, about = Out.Say(Loc.T("mcp.export." + destination)) }
                : new
                {
                    profile = destination,
                    about = Out.Say(Loc.T("mcp.export." + destination)),
                    size = $"{plan.GetProperty("width")}x{plan.GetProperty("height")}",
                    most_bytes = plan.GetProperty("limitBytes").GetInt64() is > 0 and var limit ? limit : (long?)null,
                    bytes_to = plan.GetProperty("estimatedBytes").GetInt64(),
                    too_long = plan.GetProperty("blocked").GetBoolean() ? true : (bool?)null,
                    warnings = plan.GetProperty("warnings").EnumerateArray().Select(w => w.Str("code")),
                });
        }

        return new AgentReply(new
        {
            seconds = film is null ? (double?)null : Math.Round(args.Section is null ? film.Project.Films.Sum(f => FilmViews.Seconds(film.Project, f)) : FilmViews.Seconds(film.Project, film.Section(args.Section)), 1),
            shape = film?.Project.Output.Aspect,
            profiles,
            custom = new
            {
                sizes = Sizes,
                fps = Rates,
                qualities = Qualities,
                codecs = Codecs,
                formats = known.GetProperty("formats").EnumerateArray().Select(f => new { format = f.Str("id"), name = f.Str("name"), ending = "." + f.Str("extension"), about = f.Str("about"), works_here = available.Contains(f.Str("id")) }),
            },
            reframe = Cuts,
            sound = OutputExtras.AudioFormats,
            pictures = OutputExtras.ImageFormats,
        });
    }

    private static JsonElement Json(Project project)
    {
        return JsonSerializer.SerializeToElement(project, RpcJson.Options);
    }

    // ---- a video ----

    private sealed record Video(string Target, JsonElement Params);

    private static async Task<AgentPlan> PlanVideoAsync(AgentContext context, VideoArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("profile", args.Profile, Profiles.Concat(Destinations));
        if (args.Custom is not null != (args.Profile == "custom"))
        {
            throw AgentException.Say("custom-profile");
        }

        if (args.Section is not null && args.EachSection)
        {
            throw AgentException.Say("one-or-each");
        }

        if (args.Reframe is not null)
        {
            AreaTools.OneOf("reframe", args.Reframe, Cuts);
        }

        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        Preflight.RequireMedia(film);
        Preflight.Require(Preflight.Rendering());
        var view = args.Section is null ? film.Project : film.View(args.Section);
        var whole = Json(OnlineMaps.Drawn(context.Settings, view));
        var videos = Destinations.Contains(args.Profile) ? await ForDestinationAsync(context, args, film, whole, ct).ConfigureAwait(false) : await ForProfileAsync(context, args, whole, ct).ConfigureAwait(false);
        long bytes = 0;
        foreach (var video in videos)
        {
            AppMethods.CheckWritable(video.Target);
            var p = video.Params;
            if (!p.TryGetProperty("preset", out _))
            {
                await CheckLimitsAsync(context, p, ct).ConfigureAwait(false);
                bytes += (await context.Engine.CallAsync("render.estimate", new { project = p.GetProperty("project"), resolution = p.Str("resolution"), crf = p.GetProperty("crf"), codec = p.Str("codec"), fps = p.GetProperty("fps"), format = p.Str("format") }, null, ct).ConfigureAwait(false)).GetProperty("bytes").GetInt64();
            }
        }

        DiskSpace.Ensure(new[] { (videos[0].Target, bytes) });
        return new AgentPlan(async token =>
        {
            var made = new List<object>();
            for (var i = 0; i < videos.Count; i++)
            {
                JsonElement reply = default;
                var path = await AreaTools.MakeAsync(context, videos[i].Target, async part =>
                {
                    reply = await context.Engine.CallAsync("render.start", With(videos[i].Params, "out", part), AreaTools.Follow(context, i, videos.Count), token).ConfigureAwait(false);
                }).ConfigureAwait(false);
                made.Add(new { path = Out.Path(path), bytes = context.Files.Length(path), size = ExportSizeEstimator.Format(context.Files.Length(path)), warnings = reply.Said("warnings") });
            }

            return new AgentReply(new { videos = made, maps = AreaTools.Maps(context, view) });
        }, Binding: string.Join('\n', videos.Select(v => v.Target).Prepend($"{film.Handle} {film.Revision}")));
    }

    private static Dictionary<string, object?> With(JsonElement parameters, string name, object value)
    {
        var copy = parameters.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        copy[name] = value;
        return copy;
    }

    /// <summary>One of the app's profiles, with the parameters the app itself would send.</summary>
    private static async Task<IReadOnlyList<Video>> ForProfileAsync(AgentContext context, VideoArgs args, JsonElement film, CancellationToken ct)
    {
        if (args.Custom is { } custom)
        {
            AreaTools.OneOf("size", custom.Size, Sizes);
            AreaTools.OneOf("fps", custom.Fps, Rates);
            AreaTools.OneOf("quality", custom.Quality, Qualities);
            AreaTools.OneOf("codec", custom.Codec, Codecs);
            var known = (await context.Engine.CallAsync("export.formats", new { }, null, ct).ConfigureAwait(false)).GetProperty("formats").EnumerateArray().Where(f => f.GetProperty("available").GetBoolean()).Select(f => f.Str("id")!);
            AreaTools.OneOf("format", custom.Format, known);
            if (custom.Size == "4320p" && custom.Codec != "hevc")
            {
                throw AgentException.Say("hevc-needed");
            }
        }

        var smooth = (await context.Engine.CallAsync("models.status", new { }, null, ct).ConfigureAwait(false)).GetProperty("features").EnumerateArray().Any(f => f.Str("id") == "slow-motion" && f.GetProperty("available").GetBoolean());
        if (args.Custom?.Smooth == true && !smooth)
        {
            throw AgentException.Say("needs-extra", ("extra", "slow-motion"));
        }

        var asked = await context.Rules.QueryAsync("export.params", new { film, profile = args.Profile, custom = args.Custom is null ? (JsonElement?)null : JsonSerializer.SerializeToElement(args.Custom, AgentJson.Rule), hw = Hardware, reframe = args.Reframe, canSmooth = smooth, each = args.EachSection }, ct).ConfigureAwait(false);
        var ending = "." + asked.Str("extension");
        var names = asked.GetProperty("names").EnumerateArray().Select(n => n.GetString() ?? string.Empty).ToList();
        return asked.GetProperty("params").EnumerateArray().Select((p, i) => new Video(Target(context, args, names, i, ending), p.Clone())).ToList() is { Count: > 0 } videos ? videos : throw AgentException.From(RpcException.Say(-32602, "server.film.noScenes"));
    }

    private static async Task<IReadOnlyList<Video>> ForDestinationAsync(AgentContext context, VideoArgs args, OpenFilm film, JsonElement whole, CancellationToken ct)
    {
        var parts = args.EachSection ? film.Project.Films.Select((f, i) => (f, i)).Where(x => x.f.Tracks.Visual.Count > 0).Select(x => (x.f.Name, Film: Json(OnlineMaps.Drawn(context.Settings, film.View(x.i + 1))))).ToList() : new List<(string Name, JsonElement Film)> { (film.Project.Name, whole) };
        var videos = new List<Video>();
        for (var i = 0; i < parts.Count; i++)
        {
            if ((await context.Engine.CallAsync("share.plan", new { project = parts[i].Film, preset = args.Profile }, null, ct).ConfigureAwait(false)).GetProperty("blocked").GetBoolean())
            {
                throw AgentException.From(RpcException.Say(-32000, "server.share.blocked"));
            }

            var parameters = JsonSerializer.SerializeToElement(new { project = parts[i].Film, preset = args.Profile, hw = Hardware ? "auto" : null, loudness = "file" }, RpcJson.Options);
            videos.Add(new Video(Target(context, args, parts.Select(p => p.Name).ToList(), i, ".mp4"), parameters));
        }

        return videos.Count > 0 ? videos : throw AgentException.From(RpcException.Say(-32602, "server.film.noScenes"));
    }

    private static string Target(AgentContext context, VideoArgs args, IReadOnlyList<string> names, int index, string ending)
    {
        var name = args.EachSection ? $"{args.Out} - {index + 1} {AreaTools.FileName(names[index])}" : args.Out;
        return context.Paths.NewFile(name, ending);
    }

    /// <summary>What the app asks when 8K or HDR is chosen: whether this computer can.</summary>
    private static async Task CheckLimitsAsync(AgentContext context, JsonElement p, CancellationToken ct)
    {
        var hdr = p.GetProperty("hdr").GetBoolean();
        if (p.Str("resolution") != "4320p" && !hdr)
        {
            return;
        }

        var limits = await context.Engine.CallAsync("render.limits", new { project = p.GetProperty("project"), resolution = p.Str("resolution"), codec = p.Str("codec"), hw = p.Str("hw"), hdr, format = p.Str("format") }, null, ct).ConfigureAwait(false);
        if (!limits.GetProperty("ok").GetBoolean())
        {
            throw AgentException.Say("cannot-export", ("detail", string.Join(' ', limits.Lines("problems"))));
        }
    }

    // ---- the small ones ----

    /// <summary>The film, what is shown of it, and that as it is drawn.</summary>
    private static async Task<(OpenFilm Film, Project View, JsonElement Drawn)> OpenSectionAsync(AgentContext context, CheckedPath film, int? section, double at, CancellationToken ct)
    {
        var open = await context.OpenAsync(film, ct).ConfigureAwait(false);
        Preflight.RequireMedia(open);
        var view = open.View(section);
        var seconds = FilmViews.Seconds(view, view.Films[0]);
        if (seconds <= 0)
        {
            throw AgentException.From(RpcException.Say(-32602, "server.film.noScenes"));
        }

        if (at >= seconds)
        {
            throw AgentException.Say("after-the-end", ("at", at.ToString("0.#", CultureInfo.InvariantCulture)), ("seconds", seconds.ToString("0.#", CultureInfo.InvariantCulture)));
        }

        Preflight.Require(Preflight.Rendering());
        return (open, view, Json(OnlineMaps.Drawn(context.Settings, view)));
    }

    private static async Task<AgentPlan> PlanGifAsync(AgentContext context, GifArgs args, CancellationToken ct)
    {
        var (film, view, drawn) = await OpenSectionAsync(context, args.Film, args.Section, args.Start, ct).ConfigureAwait(false);
        AppMethods.CheckWritable(args.Out);
        return Extra(context, film, args.Out, AreaTools.Maps(context, view), part => new { kind = "gif", @out = part, project = drawn, start = args.Start, seconds = args.Seconds, width = args.Width, fps = args.Fps });
    }

    private static async Task<AgentPlan> PlanSoundAsync(AgentContext context, SoundArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("format", args.Format, OutputExtras.AudioFormats);
        var (film, _, drawn) = await OpenSectionAsync(context, args.Film, args.Section, 0, ct).ConfigureAwait(false);
        var target = context.Paths.NewFile(args.Out, "." + args.Format);
        AppMethods.CheckWritable(target);
        return Extra(context, film, target, null, part => new { kind = "audio", @out = part, project = drawn, format = args.Format });
    }

    private static AgentPlan Extra(AgentContext context, OpenFilm film, string target, SentenceText? maps, Func<string, object> parameters)
    {
        return new AgentPlan(async token =>
        {
            var path = await AreaTools.MakeAsync(context, target, part => context.Engine.CallAsync("export.extra", parameters(part), AreaTools.Follow(context), token)).ConfigureAwait(false);
            return new AgentReply(new { path = Out.Path(path), bytes = context.Files.Length(path), maps });
        }, Binding: $"{film.Handle} {film.Revision} {target}");
    }

    private static async Task<AgentPlan> PlanFramesAsync(AgentContext context, FramesArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("format", args.Format, OutputExtras.ImageFormats);
        var (film, view, drawn) = await OpenSectionAsync(context, args.Film, args.Section, 0, ct).ConfigureAwait(false);
        if (PathGate.Exists(args.OutFolder))
        {
            throw AgentException.Say("already-exists", ("path", args.OutFolder));
        }

        return new AgentPlan(async token =>
        {
            var part = Path.Combine(context.Job!.Staging(args.OutFolder), "frames");
            await context.Engine.CallAsync("export.extra", new { kind = "frames", @out = part, project = drawn, perSecond = args.PerSecond, format = args.Format }, AreaTools.Follow(context), token).ConfigureAwait(false);
            if (PathGate.Exists(args.OutFolder))
            {
                throw AgentException.Say("already-exists", ("path", args.OutFolder));
            }

            context.Files.MoveToNew(part, args.OutFolder);
            var files = context.Files.List(args.OutFolder);
            return new AgentReply(new { folder = Out.Path(args.OutFolder), pictures = files.Count, first = Path.GetFileName(files.FirstOrDefault()), bytes = files.Sum(context.Files.Length), maps = AreaTools.Maps(context, view) });
        }, Binding: $"{film.Handle} {film.Revision}");
    }

    private static async Task<AgentPlan> PlanPictureAsync(AgentContext context, PictureArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("format", args.Format, OutputExtras.ImageFormats);
        var (film, view, drawn) = await OpenSectionAsync(context, args.Film, args.Section, args.At, ct).ConfigureAwait(false);
        var target = context.Paths.NewFile(args.Out, "." + args.Format);
        AppMethods.CheckWritable(target);
        return new AgentPlan(async token =>
        {
            context.Progress(new JobProgress("render"));
            var path = await AreaTools.MakeAsync(context, target, part => context.Engine.CallAsync("export.frame", new { project = drawn, at = args.At, @out = part }, AreaTools.Follow(context), token)).ConfigureAwait(false);
            return AreaTools.Pictured(context, path, args.Format == "png" ? "image/png" : "image/jpeg", !PaintedPlaces.InFilm(view, args.At, film.Typed), new { bytes = context.Files.Length(path), maps = AreaTools.Maps(context, view) });
        }, Binding: $"{film.Handle} {film.Revision} {target}");
    }
}
