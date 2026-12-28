using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;
using Muninn.Disc.Burning;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Burning an image on a real disc.</summary>
internal static class BurnArea
{
    public const string Start = "burn.start";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>What an image can be, as <c>burn.start</c> of the engine calls it.</summary>
    private static readonly string[] Kinds = { "bd", "uhd", "dvd", "avchd" };

    public sealed record StartArgs : LongJobArgs
    {
        [Description("The .iso file: a name in the output folder, or a full path in an allowed folder.")]
        [AgentPath(PathRole.DiscImage)]
        public required CheckedPath Image { get; init; }

        [Description("The drive, one of burn.drives. Needed only when there are several.")]
        [AgentText]
        public string? Drive { get; init; }

        [Description("Times the normal speed, from 1 to 16. Without it, as the drive and the disc agree. Slower is safer.")]
        [Range(1, 16)]
        public int? Speed { get; init; }

        [Description("Read the disc back and compare it with the image.")]
        public bool Verify { get; init; } = true;

        [Description("Go through the steps without using the drive: nothing is written or read back.")]
        public bool Rehearse { get; init; }

        [Description("What the image is: bd (Blu-ray), uhd, dvd or avchd, as in disc_create. Needed only for avchd: the others are recognised.")]
        [AgentText]
        public string? Format { get; init; }
    }

    public sealed record CancelArgs
    {
        [Description("The job of burn.start to stop.")]
        [AgentText]
        public required string JobId { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("burn.drives", "The disc drives, what each can write, and the disc that is in it.", AgentEffect.Reads, (context, _, ct) => DrivesAsync(context, ct));
        yield return AgentAction.Planned<StartArgs>(Start, "Burns an .iso on the disc in the drive. What is on a rewritable disc is lost, and a write-once disc is spent. The person has to allow it each time, once the disc is in.", AgentEffect.Burns, longJob: true, PlanStartAsync, waitSeconds: 5);
        yield return AgentAction.Planned<CancelArgs>("burn.cancel", "Stops a burn half way. A write-once disc is ruined by it, so the person has to allow it.", AgentEffect.Burns, longJob: false, PlanCancel);
    }

    private static async Task<AgentReply> DrivesAsync(AgentContext context, CancellationToken ct)
    {
        var d = await context.Engine.CallAsync("burn.devices", new { }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            drives = d.GetProperty("drives").EnumerateArray().Select(drive => new
            {
                drive = drive.Str("path"),
                name = drive.Str("name"),
                writes_blu_ray = drive.GetProperty("writesBluRay").GetBoolean(),
                disc = drive.Maybe("media") is { } media ? new
                {
                    kind = media.Str("kind"),
                    blank = media.GetProperty("blank").GetBoolean(),
                    rewritable = media.GetProperty("rewritable").GetBoolean(),
                    capacity_bytes = media.Maybe("capacityBytes")?.GetInt64(),
                    capacity_is_a_guess = media.GetProperty("capacityIsNominal").GetBoolean() ? true : (bool?)null,
                }
                : null,
            }),
            burns_with = d.Str("tool"),
            how_to_install = d.Str("installHint"),
            cannot_burn_here = d.GetProperty("unavailable").GetBoolean() ? true : (bool?)null,
            only_rehearses = d.GetProperty("dryRun").GetBoolean() ? true : (bool?)null,
        });
    }

    private static async Task<AgentPlan> PlanStartAsync(AgentContext context, StartArgs args, CancellationToken ct)
    {
        var asked = args.Format is null ? null : AreaTools.OneOf("format", args.Format, Kinds);
        var format = asked == "bd" ? "bluray" : asked;
        var known = await context.Engine.CallAsync("burn.devices", new { }, null, ct).ConfigureAwait(false);
        var rehearse = args.Rehearse || known.GetProperty("dryRun").GetBoolean();
        if (!rehearse && known.GetProperty("unavailable").GetBoolean())
        {
            throw AgentException.From(Muninn.Server.ErrorCatalog.Error(ErrorCatalog.DiscBurningUnavailable));
        }

        if (!rehearse && known.Str("tool") is null)
        {
            throw AgentException.From(RpcException.Say(-32000, "server.burn.noProgram", ("install", known.Str("installHint"))));
        }

        var drives = known.GetProperty("drives").EnumerateArray().ToList();
        var names = string.Join(", ", drives.Select(d => d.Str("path")));
        var drive = drives.Count == 0 ? throw AgentException.Say("no-drive")
            : args.Drive is null ? drives.Count == 1 ? drives[0] : throw AgentException.Say("which-drive", ("drives", names))
            : drives.FirstOrDefault(d => d.Str("path") == args.Drive) is { ValueKind: JsonValueKind.Object } found ? found : throw AgentException.Say("which-drive", ("drives", names));
        var path = drive.Str("path")!;
        if (BurnService.FromEnvironment().Check(path, args.Image, format) is { } problem)
        {
            throw AgentException.Say("cannot-burn", ("detail", problem));
        }

        // it may have been taken out since the drives were looked at
        var media = drive.Maybe("media") ?? throw AgentException.Say("cannot-burn", ("detail", Loc.T("disc.burn.noDisc")));
        var blank = media.GetProperty("blank").GetBoolean();
        var (bytes, stamp) = (context.Files.Length(args.Image), context.Files.Stamp(args.Image));
        var summary = new List<Question>
        {
            Question.Say(rehearse ? "mcp.ask.burnRehearse" : "mcp.ask.burn", ("path", Question.Path(args.Image)), ("size", Question.Size(bytes))),
            Question.Say("mcp.ask.burnDrive", ("name", Question.Name(drive.Str("name"))), ("drive", Question.Path(path)), ("kind", Question.Term(media.Str("kind")))),
        };
        if (!rehearse)
        {
            summary.Add(Question.Say(blank ? "mcp.ask.burnForGood" : "mcp.ask.burnErases"));
        }

        if (args.Verify && !rehearse)
        {
            summary.Add(Question.Say("mcp.ask.burnVerify"));
        }

        return new AgentPlan(async token =>
        {
            var r = await context.Engine.CallAsync(Start, new { iso = args.Image, device = path, speed = args.Speed ?? 0, verify = args.Verify, dryRun = args.Rehearse, format }, AreaTools.Follow(context), token).ConfigureAwait(false);
            var rehearsed = r.GetProperty("dryRun").GetBoolean();
            return new AgentReply(new
            {
                image = args.Image,
                drive = path,
                rehearsed,
                // a rehearsal compares the image with itself, which says nothing of the disc
                read_back_and_the_same = rehearsed ? (bool?)null : r.GetProperty("verified").GetBoolean(),
                burned_with = r.Str("tool"),
                warnings = r.Said("warnings"),
            });
        }, summary, $"{stamp} {media.GetRawText()}");
    }

    private static Task<AgentPlan> PlanCancel(AgentContext context, CancelArgs args, CancellationToken ct)
    {
        var job = context.Jobs.Find(args.JobId);
        var state = context.Jobs.Check(job);
        if (job.Request?.Action != Start || state.IsOver)
        {
            throw AgentException.Say("no-burn-to-cancel", ("job", job.Id));
        }

        return Task.FromResult(new AgentPlan(
            async token => new AgentReply(JobViews.Of(job, await context.Jobs.CancelAsync(job, Patience, token).ConfigureAwait(false))),
            new[] { Question.Say("mcp.ask.burnCancel"), Question.Say(state.Status == JobStatus.Queued ? "mcp.ask.burnNotStarted" : "mcp.ask.burnRuins") },
            job.Id));
    }
}
