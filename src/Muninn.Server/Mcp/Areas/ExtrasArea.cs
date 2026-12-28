using System.ComponentModel;
using System.Text.Json;
using Muninn.Core.Audio;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp.Areas;

/// <summary>What Muninn can do besides, with files that are downloaded: AI models, and its own music and sounds.</summary>
internal static class ExtrasArea
{
    private const string Sounds = "sounds";

    public sealed record ListArgs;

    public sealed record DownloadArgs : LongJobArgs
    {
        [Description("Ids from extras.list. What each one needs besides is downloaded too.")]
        [AgentText]
        public required IReadOnlyList<string> Extras { get; init; }
    }

    public sealed record RemoveArgs
    {
        [Description("An installed extra, from extras.list.")]
        [AgentText]
        public required string Extra { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<ListArgs>("extras.list", "The extras of Muninn (AI models, music and sounds): what each one is for, whether it is installed, how big it is and its licence, and the space left.", AgentEffect.Reads, ListAsync);
        yield return AgentAction.Planned<DownloadArgs>("extras.download", "Downloads extras from the internet and installs them. One that was cut off goes on where it was.", AgentEffect.Downloads, longJob: true, PlanDownloadAsync, waitSeconds: 5);
        yield return AgentAction.Planned<RemoveArgs>("extras.remove", "Deletes the files of an extra to free space. It can be downloaded again.", AgentEffect.Deletes, longJob: false, PlanRemoveAsync);
    }

    private sealed record Extra(string Id, string Name, string Enables, string Status, long Bytes, long ToDownload, string? Licence, bool Downloadable, IReadOnlyList<string> Requires);

    private static async Task<string> ModelsAsync(AgentContext context, CancellationToken ct)
    {
        return (await context.Engine.CallAsync("models.status", new { }, null, ct).ConfigureAwait(false)).Str("dir")!;
    }

    private static async Task<(IReadOnlyList<Extra> All, string Models, long? Free)> KnownAsync(AgentContext context, CancellationToken ct)
    {
        var models = await ModelsAsync(context, ct).ConfigureAwait(false);
        var known = await context.Rules.QueryAsync("extras.list", new { dir = models }, ct).ConfigureAwait(false);
        var all = known.GetProperty("packs").EnumerateArray().Select(p => new Extra(p.Str("id")!, p.Str("name")!, p.Str("enables")!, p.Str("status")!, p.GetProperty("bytes").GetInt64(), p.GetProperty("toDownload").GetInt64(), p.Str("licence"), p.Str("download") != "none", p.Lines("requires"))).ToList();
        var library = new AudioLibrary();
        var sounds = known.GetProperty("sounds");
        var size = sounds.Maybe("bytes")?.GetInt64() ?? 0;
        all.Add(new Extra(Sounds, Loc.T("mcp.extras.sounds"), Loc.T("mcp.extras.soundsFor"), library.Installed ? "installed" : "missing", size, library.Installed ? 0 : size, null, sounds.GetProperty("downloadable").GetBoolean(), Array.Empty<string>()));
        return (all, models, known.Maybe("freeBytes")?.GetInt64());
    }

    private static async Task<AgentReply> ListAsync(AgentContext context, ListArgs args, CancellationToken ct)
    {
        var (all, models, free) = await KnownAsync(context, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            extras = all.Select(e => new { extra = e.Id, name = e.Name, @for = Out.Say(e.Enables), status = e.Status, bytes = e.Bytes, to_download = e.ToDownload, licence = e.Licence, downloadable = e.Downloadable, needs = e.Requires.Count > 0 ? e.Requires : null }),
            folder = Out.Path(models),
            free_bytes = free,
        });
    }

    private static async Task<AgentPlan> PlanDownloadAsync(AgentContext context, DownloadArgs args, CancellationToken ct)
    {
        var (all, models, free) = await KnownAsync(context, ct).ConfigureAwait(false);
        var wanted = args.Extras.Distinct().Select(id => Find(all, id)).ToList();
        if (wanted.FirstOrDefault(e => !e.Downloadable) is { } byHand)
        {
            throw AgentException.Say("extra-by-hand", ("extra", Untrusted.Text(byHand.Id)));
        }

        // what they need comes with them, and the person has to know
        for (var i = 0; i < wanted.Count; i++)
        {
            wanted.AddRange(wanted[i].Requires.Where(r => wanted.All(w => w.Id != r)).Select(r => Find(all, r)));
        }

        var missing = wanted.Where(e => e.Status != "installed").ToList();
        if (missing.Count == 0)
        {
            throw AgentException.Say("already-installed");
        }

        var bytes = missing.Sum(e => e.ToDownload);
        if (free < bytes)
        {
            throw AgentException.Say("no-room", ("need", ExportSizeEstimator.Format(bytes)), ("free", ExportSizeEstimator.Format(free.Value)));
        }

        var summary = new List<Question> { Question.Say("mcp.ask.download", ("size", Question.Size(bytes))) };
        summary.AddRange(missing.Select(e => e.Licence is null ? Question.Say("mcp.ask.downloadOne", ("name", Question.Name(e.Name)), ("size", Question.Size(e.Bytes))) : Question.Say("mcp.ask.downloadOneLicence", ("name", Question.Name(e.Name)), ("size", Question.Size(e.Bytes)), ("licence", Question.Name(e.Licence)))));
        return new AgentPlan(
            async token =>
            {
                void Progress(JsonElement p)
                {
                    context.Progress(new JobProgress(p.Str("stage") ?? "download", (long)p.GetProperty("done").GetDouble(), (long)p.GetProperty("total").GetDouble()));
                }

                var packs = missing.Where(e => e.Id != Sounds).Select(e => e.Id).ToList();
                if (packs.Count > 0)
                {
                    await context.Rules.QueryAsync("extras.download", new { dir = models, ids = packs }, token, Progress).ConfigureAwait(false);
                }

                if (missing.Any(e => e.Id == Sounds))
                {
                    await context.Rules.QueryAsync("extras.sounds", new { dir = new AudioLibrary().Folder }, token, Progress).ConfigureAwait(false);
                }

                return new AgentReply(new { installed = missing.Select(e => e.Id) });
            },
            summary,
            string.Join(' ', missing.Select(e => e.Id)));
    }

    private static Extra Find(IReadOnlyList<Extra> all, string id)
    {
        return all.FirstOrDefault(e => e.Id == id) ?? throw AgentException.Say("unknown-extra", ("extra", Untrusted.Text(id)));
    }

    private static async Task<AgentPlan> PlanRemoveAsync(AgentContext context, RemoveArgs args, CancellationToken ct)
    {
        var (all, models, _) = await KnownAsync(context, ct).ConfigureAwait(false);
        var extra = Find(all, args.Extra);
        if (extra.Id == Sounds)
        {
            throw AgentException.Say("sounds-stay", ("folder", new AudioLibrary().Folder));
        }

        if (extra.Status == "missing")
        {
            throw AgentException.Say("not-installed", ("extra", Untrusted.Text(extra.Id)));
        }

        return new AgentPlan(
            async token =>
            {
                var freed = (await context.Rules.QueryAsync("extras.remove", new { dir = models, id = extra.Id }, token, repeat: false).ConfigureAwait(false)).GetProperty("freed").GetInt64();
                return new AgentReply(new { removed = extra.Id, freed_bytes = freed });
            },
            new[] { Question.Say("mcp.ask.removeExtra", ("name", Question.Name(extra.Name)), ("size", Question.Size(extra.Bytes))), Question.Say("mcp.ask.removeExtraLoses", ("enables", Question.Description(extra.Enables))) });
    }
}
