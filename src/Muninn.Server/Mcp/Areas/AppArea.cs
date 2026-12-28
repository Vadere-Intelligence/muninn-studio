using System.ComponentModel;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Muninn itself: its version, what it finds on this computer and its language.</summary>
internal static class AppArea
{
    private static readonly string[] Languages = { "en", "es" };

    public sealed record InfoArgs;

    public sealed record LanguageArgs
    {
        [Description("en or es.")]
        [AgentText]
        public required string Language { get; init; }
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<InfoArgs>("app.info", "Version and language of Muninn, what it finds on this computer (tools, models, graphics card) with how to get what is missing, and where its licences are.", AgentEffect.Reads, InfoAsync);
        yield return AgentAction.Create<LanguageArgs>("app.set_language", "The language of the answers, of the permissions the person is asked for and of the words Muninn writes in films and discs, from now on in this conversation. The app keeps its own.", AgentEffect.Reversible, SetLanguageAsync);
    }

    private static async Task<AgentReply> InfoAsync(AgentContext context, InfoArgs args, CancellationToken ct)
    {
        var info = await context.Engine.CallAsync("server.info", new { }, null, ct).ConfigureAwait(false);
        var check = await context.Engine.CallAsync("system.check", new { }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            version = info.Str("version"),
            language = Loc.Current,
            ready = check.GetProperty("ok").GetBoolean(),
            checks = check.GetProperty("items").EnumerateArray().Select(i => new { check = i.Str("id"), name = i.Str("label"), needed = i.GetProperty("required").GetBoolean(), ok = i.GetProperty("ok").GetBoolean(), detail = i.Str("detail"), hint = Out.Say(Remedies.Hint(i.Str("id")!, i.Str("hint"))) }),
            licences = Licences().Select(Out.Path),
        });
    }

    private static IReadOnlyList<string> Licences()
    {
        try
        {
            var root = RendererLocator.FindRepoRoot();
            return new[] { "LICENSE", "THIRD_PARTY_NOTICES.md" }.Select(f => Path.Combine(root, f)).Where(File.Exists).ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return Array.Empty<string>();
        }
    }

    private static async Task<AgentReply> SetLanguageAsync(AgentContext context, LanguageArgs args, CancellationToken ct)
    {
        AreaTools.OneOf("language", args.Language, Languages);
        var was = Loc.Current;
        await context.Engine.CallAsync("app.setLocale", new { locale = args.Language }, null, ct).ConfigureAwait(false);
        return new AgentReply(new { language = Loc.Current, was });
    }
}
