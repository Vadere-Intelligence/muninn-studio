using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Media;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The clocks of the phones and cameras the photos of the library come from.</summary>
internal static class ClocksArea
{
    public sealed record OfArgs
    {
        [Description("Which photos and videos of the library.")]
        public required LibraryView.Selection Of { get; init; }
    }

    public sealed record AlignArgs : LongJobArgs
    {
        [Description("Which photos and videos of the library: a trip works best.")]
        public required LibraryView.Selection Of { get; init; }

        [Description("The device whose clock is right, from clocks.devices. Without it, the one with the most photos.")]
        [AgentText]
        public string? Right { get; init; }
    }

    public sealed record Clock
    {
        [Description("The device, from clocks.devices.")]
        [AgentText]
        public required string Device { get; init; }

        [Description("Seconds to add to the time of its photos. An hour is 3600; negative when its clock is fast.")]
        [Range(-(double)DeviceClock.MaxOffsetSeconds, DeviceClock.MaxOffsetSeconds)]
        public required long AddSeconds { get; init; }

        [Description("Seconds more to add for each day after 'counted_from', for a clock that runs slow.")]
        [Range(-DeviceClock.MaxDriftSecondsPerDay, DeviceClock.MaxDriftSecondsPerDay)]
        public double AddSecondsPerDay { get; init; }

        [Description("The time of its clock 'add_seconds_per_day' counts from, in seconds, as clocks.align gives it: one of the days of its photos.")]
        public long CountedFrom { get; init; }

        [Description("Whether this is the clock that is right.")]
        public bool Right { get; init; }
    }

    public sealed record ClocksArgs
    {
        [Description("Which photos and videos of the library. A clock is put right for the days these cover, not for others.")]
        public required LibraryView.Selection Of { get; init; }

        [Description("The clock of each device, as clocks.align proposes them or the person says.")]
        public required IReadOnlyList<Clock> Clocks { get; init; }
    }

    public sealed record ResetArgs
    {
        [Description("Which photos and videos of the library the devices are looked for in.")]
        public required LibraryView.Selection Of { get; init; }

        [Description("The devices, from clocks.devices. Without it, all those of the selection.")]
        [AgentText]
        public IReadOnlyList<string>? Devices { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<OfArgs>("clocks.devices", "Which phones and cameras took some photos of the library, and whether their clocks were put right.", AgentEffect.Reads, async (c, a, ct) => View(await FindAsync(c, a.Of, ct).ConfigureAwait(false)));
        yield return AgentAction.Planned<AlignArgs>("clocks.align", "Works out how far the clocks of several phones are from each other, from photos of the same scene. It proposes and changes nothing: clocks.apply does.", AgentEffect.Reads, longJob: true, PlanAlignAsync);
        yield return AgentAction.Create<ClocksArgs>("clocks.same_moments", "With these clocks, which photos of different devices are of the same moment, and which one is the best of each.", AgentEffect.Reads, MomentsAsync);
        yield return AgentAction.Planned<ClocksArgs>("clocks.apply", "Puts the clocks of some devices right in the library: the dates of their photos change in the whole library, not in the files. clocks.reset undoes it. The person has to allow it each time.", AgentEffect.ChangesOutside, longJob: false, PlanApplyAsync);
        yield return AgentAction.Planned<ResetArgs>("clocks.reset", "Dates the photos of some devices by their files again. The person has to allow it each time.", AgentEffect.ChangesOutside, longJob: false, PlanResetAsync);
    }

    /// <summary>A device is called by a short name: its key has the number of the camera, or a folder.</summary>
    private static string Handle(string? key)
    {
        return "device-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key ?? string.Empty)))[..10];
    }

    private sealed record Devices(IReadOnlyList<long> Ids, IReadOnlyList<JsonElement> List)
    {
        public JsonElement Find(string handle)
        {
            var found = List.FirstOrDefault(d => Handle(d.Str("key")) == handle);
            return found.ValueKind == JsonValueKind.Object ? found : throw AgentException.Say("unknown-device", ("device", Untrusted.Text(handle)));
        }
    }

    private static async Task<Devices> FindAsync(AgentContext context, LibraryView.Selection of, CancellationToken ct)
    {
        var ids = (await new LibraryView(context).SelectAsync(of, ct).ConfigureAwait(false)).Rows.Select(r => r.Id).ToList();
        var reply = await context.Engine.CallAsync("devices.list", new { ids }, null, ct).ConfigureAwait(false);
        return new Devices(ids, reply.GetProperty("devices").EnumerateArray().ToList());
    }

    private static AgentReply View(Devices devices)
    {
        return new AgentReply(new
        {
            devices = devices.List.Select(d => new
            {
                device = Handle(d.Str("key")),
                name = d.Str("name"),
                photos = d.GetProperty("photos").GetInt32(),
                videos = d.GetProperty("videos").GetInt32(),
                clock = d.Maybe("clock") is { } c ? new
                {
                    adds_seconds = c.GetProperty("offsetSeconds").GetInt64(),
                    adds_seconds_per_day = c.GetProperty("driftSecondsPerDay").GetDouble(),
                    right = c.GetProperty("reference").GetBoolean() ? true : (bool?)null,
                    set_by = c.Str("origin"),
                }
                : null,
            }),
        });
    }

    private static async Task<AgentPlan> PlanAlignAsync(AgentContext context, AlignArgs args, CancellationToken ct)
    {
        var devices = await FindAsync(context, args.Of, ct).ConfigureAwait(false);
        if (devices.List.Count < 2)
        {
            throw AgentException.Say("one-device");
        }

        var right = args.Right is null ? null : devices.Find(args.Right).Str("key");
        return new AgentPlan(async token =>
        {
            context.Progress(new JobProgress("aligning"));
            var r = await context.Engine.CallAsync("devices.align", new { ids = devices.Ids, reference = right }, null, token).ConfigureAwait(false);
            return new AgentReply(new
            {
                right = r.Str("reference") is { } key ? Handle(key) : null,
                photos_compared = r.GetProperty("embedded").GetInt32(),
                devices = r.GetProperty("devices").EnumerateArray().Select(d => new
                {
                    device = Handle(d.Str("key")),
                    name = d.Str("name"),
                    status = d.Str("status"),
                    add_seconds = d.GetProperty("offsetSeconds").GetInt64(),
                    add_seconds_per_day = d.GetProperty("driftSecondsPerDay").GetDouble(),
                    counted_from = d.GetProperty("anchorUnix").GetInt64(),
                    sure = Math.Round(d.GetProperty("confidence").GetDouble(), 2),
                    pairs_of_photos = d.GetProperty("matches").GetInt32(),
                    already_stored = d.GetProperty("stored").GetBoolean(),
                }),
                same_moments = r.GetProperty("groups").GetArrayLength(),
            });
        }, Binding: string.Join(' ', devices.Ids));
    }

    private static object ToEngine(Devices devices, IReadOnlyList<Clock> clocks)
    {
        if (clocks.Count == 0)
        {
            throw AgentException.Say("no-clocks");
        }

        return clocks.Select(c => new
        {
            key = devices.Find(c.Device).Str("key"),
            offsetSeconds = c.AddSeconds,
            driftSecondsPerDay = c.AddSecondsPerDay,
            anchorUnix = c.CountedFrom,
            reference = c.Right,
            origin = "manual",
        }).ToList();
    }

    private static async Task<AgentReply> MomentsAsync(AgentContext context, ClocksArgs args, CancellationToken ct)
    {
        var devices = await FindAsync(context, args.Of, ct).ConfigureAwait(false);
        var r = await context.Engine.CallAsync("devices.groups", new { ids = devices.Ids, clocks = ToEngine(devices, args.Clocks) }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            moments = r.GetProperty("groups").EnumerateArray().Select(g => new
            {
                best = g.GetProperty("kept").GetInt64(),
                photos = g.GetProperty("members").EnumerateArray().Select(m => new { item = m.GetProperty("id").GetInt64(), device = Handle(m.Str("device")), taken = LibraryView.Taken(m.GetProperty("taken").GetInt64()) }),
            }),
        });
    }

    private static async Task<AgentPlan> PlanApplyAsync(AgentContext context, ClocksArgs args, CancellationToken ct)
    {
        var devices = await FindAsync(context, args.Of, ct).ConfigureAwait(false);
        var clocks = ToEngine(devices, args.Clocks);
        var dates = (await context.Engine.CallAsync("devices.preview", new { ids = devices.Ids, clocks }, null, ct).ConfigureAwait(false)).GetProperty("devices").EnumerateArray().ToList();
        var summary = new List<Question>();
        foreach (var c in args.Clocks)
        {
            var device = devices.Find(c.Device);
            var found = dates.FirstOrDefault(d => d.Str("key") == device.Str("key"));
            // counted from another year, a few seconds a day are months: the dates would go anywhere
            if (c.AddSecondsPerDay != 0 && found.ValueKind == JsonValueKind.Object && (found.GetProperty("from").GetInt64(), found.GetProperty("to").GetInt64()) is var (from, to) && (c.CountedFrom < from || c.CountedFrom > to))
            {
                throw AgentException.Say("counted-from-other-days", ("min", from), ("max", to));
            }

            var name = Question.Name(device.Str("name"));
            summary.Add(c.AddSeconds == 0 && c.AddSecondsPerDay == 0 ? Question.Say("mcp.ask.clockSame", ("name", name)) : Question.Say("mcp.ask.clock", ("name", name), ("time", Question.Term((c.AddSeconds < 0 ? "-" : "+") + Span(c.AddSeconds))), ("perDay", c.AddSecondsPerDay)));
            summary.Add(DatesOf(found));
        }

        summary.Add(Question.Say("mcp.ask.clocksWhole"));
        return new AgentPlan(
            async token =>
            {
                await context.Engine.CallAsync("devices.apply", new { ids = devices.Ids, clocks }, null, token).ConfigureAwait(false);
                return View(await FindAsync(context, new LibraryView.Selection { Items = devices.Ids }, token).ConfigureAwait(false));
            },
            summary,
            string.Join(' ', devices.Ids));
    }

    /// <summary>How far the dates of a device move, from what <c>devices.preview</c> says of it.</summary>
    private static Question DatesOf(JsonElement device)
    {
        static DateTime At(JsonElement change, string name) => DateTimeOffset.FromUnixTimeSeconds(change.GetProperty(name).GetInt64()).UtcDateTime;
        return device.ValueKind == JsonValueKind.Object && device.Maybe("change") is { } change
            ? Question.Say("mcp.ask.clockDates", ("count", change.GetProperty("items").GetInt32()), ("first", At(change, "firstBefore")), ("last", At(change, "lastBefore")), ("newFirst", At(change, "firstAfter")), ("newLast", At(change, "lastAfter")))
            : Question.Say("mcp.ask.clockNoDates");
    }

    private static string Span(long seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Abs(seconds));
        return (time.TotalDays >= 1 ? $"{(int)time.TotalDays} d " : string.Empty) + $"{time.Hours:00}:{time.Minutes:00}:{time.Seconds:00}";
    }

    private static async Task<AgentPlan> PlanResetAsync(AgentContext context, ResetArgs args, CancellationToken ct)
    {
        var devices = await FindAsync(context, args.Of, ct).ConfigureAwait(false);
        var chosen = (args.Devices is { Count: > 0 } some ? some.Select(devices.Find) : devices.List).Where(d => d.Maybe("clock") is not null).ToList();
        if (chosen.Count == 0)
        {
            throw AgentException.Say("no-clocks");
        }

        var dates = (await context.Engine.CallAsync("devices.preview", new { keys = chosen.Select(d => d.Str("key")) }, null, ct).ConfigureAwait(false)).GetProperty("devices").EnumerateArray().ToList();
        return new AgentPlan(
            async token =>
            {
                await context.Engine.CallAsync("devices.reset", new { keys = chosen.Select(d => d.Str("key")) }, null, token).ConfigureAwait(false);
                return new AgentReply(new { reset = chosen.Select(d => Handle(d.Str("key"))) });
            },
            chosen.SelectMany(d => new[] { Question.Say("mcp.ask.clockReset", ("name", Question.Name(d.Str("name")))), DatesOf(dates.FirstOrDefault(x => x.Str("key") == d.Str("key"))) }).Append(Question.Say("mcp.ask.clocksWhole")).ToList());
    }
}
