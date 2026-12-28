using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Bringing photos in from cameras, phones and scanners, and cleaning one file.</summary>
internal static class ImportArea
{
    private static readonly string[] Levels = { "off", "soft", "normal", "strong" };
    private static readonly string[] NoiseLevels = { "off", "light", "strong" };

    public sealed record StartArgs : LongJobArgs
    {
        [Description("Id of the device, from import.devices.")]
        [AgentText]
        public required string Device { get; init; }

        [Description("Full path of the folder they are copied to, inside an allowed folder; a folder with today's date is made in it. Without it, the one the library has for this.")]
        [AgentPath(PathRole.InputFolder)]
        public CheckedPath? Destination { get; init; }

        [Description("Only what was not imported before.")]
        public bool OnlyNew { get; init; } = true;
    }

    public sealed record DestinationArgs
    {
        [Description("Full path of a folder inside an allowed folder.")]
        [AgentPath(PathRole.InputFolder)]
        public required CheckedPath Folder { get; init; }
    }

    public sealed record ScanArgs : LongJobArgs
    {
        [Description("Id of the scanner, from scan.devices. Without it, the first one.")]
        [AgentText]
        public string? Scanner { get; init; }

        [Description("Full path of the folder the page is saved under, inside an allowed folder. Without it, the one the library has for imports.")]
        [AgentPath(PathRole.InputFolder)]
        public CheckedPath? Destination { get; init; }
    }

    public sealed record CleanArgs : LongJobArgs
    {
        [Description("Full path of a video or a sound in an allowed folder. It stays as it is.")]
        [AgentPath(PathRole.Media)]
        public required CheckedPath File { get; init; }

        [Description("Name of the clean copy, without ending, in the output folder.")]
        [AgentPath(PathRole.NewName)]
        public required CheckedPath Out { get; init; }

        [Description("Take the noise out of the sound.")]
        public bool SoundNoise { get; init; }

        [Description("Bring the sound to an even volume (-16 LUFS).")]
        public bool EvenVolume { get; init; }

        [Description("Steady a video that shakes: off, soft, normal or strong.")]
        [AgentText]
        public string Steady { get; init; } = "off";

        [Description("Take the grain out of the picture of a video: off, light or strong.")]
        [AgentText]
        public string PictureNoise { get; init; } = "off";
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("import.devices", "The cameras, phones and cards that are connected, with how many photos and videos are new, and where they are copied to.", AgentEffect.Reads, (c, _, ct) => DevicesAsync(c, ct));
        yield return AgentAction.Planned<StartArgs>("import.start", "Copies the photos and videos of a camera, phone or card to a folder, and has the library watch it and look through it. Nothing is deleted from the device. The person has to allow it each time.", AgentEffect.ChangesOutside, longJob: true, PlanStartAsync);
        yield return AgentAction.Planned<DestinationArgs>("import.set_destination", "Changes the folder imports are copied to from now on, also in the app. The person has to allow it.", AgentEffect.ChangesOutside, longJob: false, PlanDestinationAsync);
        yield return AgentAction.Create<NoArgs>("scan.devices", "The scanners there are. Asking them takes some seconds.", AgentEffect.Reads, (c, _, ct) => ScannersAsync(c, ct));
        yield return AgentAction.Planned<ScanArgs>("scan.start", "Scans the page on the scanner to a picture, and has the library watch its folder. The person has to put the page and allow it each time.", AgentEffect.ChangesOutside, longJob: true, PlanScanAsync);
        yield return AgentAction.Planned<CleanArgs>("media.clean", "Makes a clean copy of a video or a sound: without noise, with an even volume, without shake. The file itself is not touched.", AgentEffect.MakesFiles, longJob: true, PlanClean);
    }

    private static async Task<AgentReply> DevicesAsync(AgentContext context, CancellationToken ct)
    {
        var d = await context.Engine.CallAsync("import.devices", new { }, null, ct).ConfigureAwait(false);
        var destination = d.Str("destination")!;
        var allowed = context.Paths.IsAllowed(destination);
        return new AgentReply(new
        {
            devices = d.GetProperty("devices").EnumerateArray().Select(x => new
            {
                device = x.Str("id"),
                name = x.Str("name"),
                kind = x.Str("kind"),
                files = x.GetProperty("total").GetInt32(),
                new_files = x.GetProperty("new").GetInt32(),
                new_bytes = x.GetProperty("newBytes").GetInt64(),
            }),
            copied_to = allowed ? Out.Path(destination) : null,
            note = allowed ? null : Out.Say(Loc.T("mcp.import.destinationOutside")),
        });
    }

    private static async Task<string> DestinationAsync(AgentContext context, string? given, CancellationToken ct)
    {
        var folder = given ?? (await context.Engine.CallAsync("import.destination", new { }, null, ct).ConfigureAwait(false)).Str("destination")!;
        return context.Paths.IsAllowed(folder) ? folder : throw AgentException.Say("import-destination");
    }

    private static async Task<AgentPlan> PlanStartAsync(AgentContext context, StartArgs args, CancellationToken ct)
    {
        var devices = (await context.Engine.CallAsync("import.devices", new { }, null, ct).ConfigureAwait(false)).GetProperty("devices").EnumerateArray().ToList();
        var device = devices.FirstOrDefault(d => d.Str("id") == args.Device);
        if (device.ValueKind != JsonValueKind.Object)
        {
            throw AgentException.Say("unknown-device", ("device", Untrusted.Text(args.Device)));
        }

        var destination = await DestinationAsync(context, args.Destination?.Value, ct).ConfigureAwait(false);
        var files = device.GetProperty(args.OnlyNew ? "new" : "total").GetInt32();
        if (files == 0)
        {
            throw AgentException.Say("nothing-to-import");
        }

        var bytes = device.GetProperty("newBytes").GetInt64();
        return new AgentPlan(
            async token =>
            {
                var r = await context.Engine.CallAsync("import.start", new { deviceId = args.Device, destination, onlyNew = args.OnlyNew }, AreaTools.Follow(context), token).ConfigureAwait(false);
                // as the app does after an import: until then the photos have the date of their file
                var looked = await LibraryArea.ScanAsync(context, new[] { r.Str("root")! }, token).ConfigureAwait(false);
                return new AgentReply(new
                {
                    folder = Out.Path(r.Str("destination")),
                    copied = r.GetProperty("copied").GetInt32(),
                    already_there = r.GetProperty("skipped").GetInt32() + r.GetProperty("duplicates").GetInt32(),
                    failed = r.GetProperty("failed").GetInt32(),
                    bytes = r.GetProperty("bytes").GetInt64(),
                    looked,
                });
            },
            new[]
            {
                Question.Say("mcp.ask.import", ("count", files), ("name", Question.Name(device.Str("name"))), ("path", Question.Path(destination))),
                args.OnlyNew ? Question.Say("mcp.ask.importSize", ("size", Question.Size(bytes))) : Question.Say("mcp.ask.importAll"),
                Question.Say("mcp.ask.importWatched"),
            });
    }

    private static async Task<AgentPlan> PlanDestinationAsync(AgentContext context, DestinationArgs args, CancellationToken ct)
    {
        var now = (await context.Engine.CallAsync("import.destination", new { }, null, ct).ConfigureAwait(false)).Str("destination")!;
        return new AgentPlan(
            async token =>
            {
                var r = await context.Engine.CallAsync("import.destination", new { path = args.Folder }, null, token).ConfigureAwait(false);
                return new AgentReply(new { folder = Out.Path(r.Str("destination")) });
            },
            new[] { context.Paths.IsAllowed(now) ? Question.Say("mcp.ask.importDestinationFrom", ("path", Question.Path(args.Folder)), ("before", Question.Path(now))) : Question.Say("mcp.ask.importDestination", ("path", Question.Path(args.Folder))) });
    }

    private static async Task<AgentReply> ScannersAsync(AgentContext context, CancellationToken ct)
    {
        var s = await context.Engine.CallAsync("scan.devices", new { }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            can_scan = s.GetProperty("supported").GetBoolean(),
            note = s.GetProperty("supported").GetBoolean() ? null : Out.Say(Loc.T("server.scan.noSane")),
            scanners = s.GetProperty("devices").EnumerateArray().Select(d => new { scanner = d.Str("id"), name = d.Str("name") }),
        });
    }

    private static async Task<AgentPlan> PlanScanAsync(AgentContext context, ScanArgs args, CancellationToken ct)
    {
        var scanners = (await context.Engine.CallAsync("scan.devices", new { }, null, ct).ConfigureAwait(false)).GetProperty("devices").EnumerateArray().ToList();
        var scanner = scanners.FirstOrDefault(s => args.Scanner is null || s.Str("id") == args.Scanner);
        if (scanner.ValueKind != JsonValueKind.Object)
        {
            throw AgentException.Say("no-scanner");
        }

        var destination = await DestinationAsync(context, args.Destination?.Value, ct).ConfigureAwait(false);
        return new AgentPlan(
            async token =>
            {
                var r = await context.Engine.CallAsync("scan.start", new { device = scanner.Str("id"), destination }, AreaTools.Follow(context), token).ConfigureAwait(false);
                var looked = await LibraryArea.ScanAsync(context, new[] { destination }, token).ConfigureAwait(false);
                return new AgentReply(new { path = Out.Path(r.Str("path")), scanner = r.Str("device"), looked });
            },
            new[] { Question.Say("mcp.ask.scanPage", ("name", Question.Name(scanner.Str("name"))), ("path", Question.Path(destination))), Question.Say("mcp.ask.importWatched") });
    }

    private static Task<AgentPlan> PlanClean(AgentContext context, CleanArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var options = new CleanOptions(args.SoundNoise, AreaTools.OneOf("steady", args.Steady, Levels), AreaTools.OneOf("picture_noise", args.PictureNoise, NoiseLevels), args.EvenVolume);
        var sound = MediaCleaner.IsAudioFile(args.File);
        if (MediaProbe.IsPhoto(args.File))
        {
            throw AgentException.From(RpcException.Say(-32602, "server.clean.chooseFile"));
        }

        if (!options.Any || (sound && !args.SoundNoise && !args.EvenVolume))
        {
            throw AgentException.From(RpcException.Say(-32602, "server.clean.choose"));
        }

        var target = context.Paths.NewFile(args.Out, sound ? MediaCleaner.AudioTarget(args.File).Extension : ".mp4");
        AppMethods.CheckWritable(target);
        return Task.FromResult(new AgentPlan(
            async token =>
            {
                var path = await AreaTools.MakeAsync(context, target, part => context.Engine.CallAsync("media.clean", new { path = args.File, options, output = part }, AreaTools.Follow(context), token)).ConfigureAwait(false);
                return new AgentReply(new { path = Out.Path(path), bytes = context.Files.Length(path) });
            },
            Binding: target));
    }
}
