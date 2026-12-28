using Muninn.Core.Localization;

namespace Muninn.Server.Mcp;

/// <summary>How the person gets what is missing. The app says it with its buttons; here it is said with the action that does the same, or with the page to follow.</summary>
internal static class Remedies
{
    /// <summary>What Muninn checks, by the extra that brings it (<c>extras.download</c>).</summary>
    internal static readonly IReadOnlyDictionary<string, string> Extras = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["models-photos"] = "photos",
        ["models-faces"] = "faces",
        ["models-speech"] = "speech",
        ["models-beats"] = "beats",
        ["motion-rife"] = "slow-motion",
        ["erase-fill"] = "erase",
        ["erase-high"] = "erase-hq",
        ["erase-select"] = "erase-select",
        ["search-text"] = "search",
        ["mask-subject"] = "select",
        ["captions"] = "captions",
        ["upscale"] = "upscale",
        ["restore"] = "restore",
        ["colorize"] = "colorize",
        ["style"] = "style",
        ["sound-separation"] = "sound-separation",
        ["audio-library"] = "sounds",
    };

    private static readonly string[] ByHand = { "piper", "whisper", "places", "video-erase" };

    /// <summary>The page that says how to install by hand what has no download yet.</summary>
    public static string Page => PageIn(Loc.Current);

    internal static string PageIn(string language)
    {
        return "https://github.com/Vadere-Intelligence/muninn-studio/blob/main/docs/" + (language == "es" ? "EXTRAS.es.md" : "EXTRAS.md");
    }

    /// <summary>The part of the guide with what each thing needs.</summary>
    public const string Guide = "https://github.com/Vadere-Intelligence/muninn-studio/blob/main/docs/MCP.md#what-each-thing-needs";

    /// <param name="check">What was checked, by its id.</param>
    /// <param name="said">The hint for the person in front of the app.</param>
    public static string? Hint(string check, string? said)
    {
        return said is null ? null
            : Extras.TryGetValue(check, out var extra) ? Loc.T("mcp.hint.extra", ("extra", extra))
            : ByHand.Contains(check) ? Loc.T("mcp.hint.byHand", ("page", Page))
            : said;
    }
}
