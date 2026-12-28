namespace Muninn.Server.Mcp;

/// <summary>What the person can switch on for the agent. Everything is off until they do.</summary>
public enum AgentSetting
{
    /// <summary>Pictures of the film travel to the agent, and so to the provider of its model.</summary>
    Previews,

    /// <summary>Names of the places the photos were taken at.</summary>
    PlaceNames,

    /// <summary>The detailed map, whose pictures come from the internet: whoever serves them learns which places are looked at.</summary>
    OnlineMaps,

    /// <summary>Taking objects out of videos, with an extra whose licence does not let the result be used commercially.</summary>
    VideoErase,

    /// <summary>Turning the computer off, or suspending it, when the jobs end. The person is asked each time as well.</summary>
    Power,
}

/// <summary>
/// The configuration of the agent server. It comes only from the command line the person writes in the settings of their client: a tool argument can never
/// change it. Nothing is allowed by default.
/// </summary>
public sealed record McpSettings
{
    public const string AllowArg = "--allow";
    public const string OutputArg = "--output";
    public const string PreviewsArg = "--previews";
    public const string PlaceNamesArg = "--place-names";
    public const string OnlineMapsArg = "--online-maps";
    public const string VideoEraseArg = "--video-erase";
    public const string PowerArg = "--power";
    public const string ConfirmInChatArg = "--confirm-in-chat";
    public const string CacheArg = "--cache";

    public const string Usage = "muninn-server --mcp --allow FOLDER [--allow FOLDER ...] --output FOLDER [--previews] [--place-names] [--online-maps] [--video-erase] [--power] [--confirm-in-chat] [--cache FOLDER]";

    /// <summary>Folders the agent may read photos, videos, music and films from, as the person wrote them (full paths).</summary>
    public IReadOnlyList<string> Allowed { get; init; } = Array.Empty<string>();

    /// <summary>The one folder films and discs are written to; null = nothing can be written.</summary>
    public string? Output { get; init; }

    public bool Previews { get; init; }

    public bool PlaceNames { get; init; }

    public bool OnlineMaps { get; init; }

    public bool VideoErase { get; init; }

    public bool Power { get; init; }

    /// <summary>
    /// With a client that cannot show the person a question, what cannot be undone or leaves the output folder is refused. With this it is enough that the agent says
    /// that the person said yes in the chat.
    /// </summary>
    public bool ConfirmInChat { get; init; }

    public required string CacheDir { get; init; }

    /// <summary>Jobs, open films and pending permissions.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string StateDir => Path.Combine(CacheDir, "agent");

    public bool Allows(AgentSetting setting)
    {
        return setting switch
        {
            AgentSetting.Previews => Previews,
            AgentSetting.PlaceNames => PlaceNames,
            AgentSetting.OnlineMaps => OnlineMaps,
            AgentSetting.VideoErase => VideoErase,
            AgentSetting.Power => Power,
            _ => false,
        };
    }

    /// <summary>What the person adds to the command line to switch a setting on.</summary>
    public static string ArgumentFor(AgentSetting setting)
    {
        return setting switch
        {
            AgentSetting.Previews => PreviewsArg,
            AgentSetting.PlaceNames => PlaceNamesArg,
            AgentSetting.OnlineMaps => OnlineMapsArg,
            AgentSetting.VideoErase => VideoEraseArg,
            AgentSetting.Power => PowerArg,
            _ => throw new ArgumentOutOfRangeException(nameof(setting)),
        };
    }

    /// <summary>Reads the arguments after <c>--mcp</c>. Anything not understood is an error: a misspelt limit must not be taken for no limit.</summary>
    public static McpSettings Parse(IReadOnlyList<string> args, string defaultCache)
    {
        var allowed = new List<string>();
        string? output = null;
        var cache = defaultCache;
        var previews = false;
        var places = false;
        var maps = false;
        var erase = false;
        var power = false;
        var chat = false;
        for (var i = 0; i < args.Count; i++)
        {
            var name = args[i];
            string Value()
            {
                i++;
                return i < args.Count && args[i].Length > 0 && !args[i].StartsWith("--", StringComparison.Ordinal) ? args[i] : throw new ArgumentException($"{name} needs a folder. Usage: {Usage}");
            }

            switch (name)
            {
                case "--mcp":
                    break;
                case AllowArg:
                    allowed.Add(Folder(AllowArg, Value()));
                    break;
                case OutputArg:
                    var folder = Folder(OutputArg, Value());
                    output = output is null ? folder : throw new ArgumentException($"{OutputArg} can be given only once. Usage: {Usage}");
                    break;
                case PreviewsArg:
                    previews = true;
                    break;
                case PlaceNamesArg:
                    places = true;
                    break;
                case OnlineMapsArg:
                    maps = true;
                    break;
                case VideoEraseArg:
                    erase = true;
                    break;
                case PowerArg:
                    power = true;
                    break;
                case ConfirmInChatArg:
                    chat = true;
                    break;
                case CacheArg:
                    cache = Folder(CacheArg, Value());
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{name}'. Usage: {Usage}");
            }
        }

        return new McpSettings { Allowed = allowed, Output = output, Previews = previews, PlaceNames = places, OnlineMaps = maps, VideoErase = erase, Power = power, ConfirmInChat = chat, CacheDir = Path.GetFullPath(cache) };
    }

    /// <summary>A folder of the configuration: a full path, or one that starts at the home folder (clients pass <c>~</c> as it is written).</summary>
    private static string Folder(string argument, string value)
    {
        if (value == "~" || value.StartsWith("~/", StringComparison.Ordinal) || value.StartsWith("~\\", StringComparison.Ordinal))
        {
            value = Muninn.Core.Platforms.PlatformPaths.Home + value[1..];
        }

        return Path.IsPathFullyQualified(value) ? Path.GetFullPath(value) : throw new ArgumentException($"{argument} needs a full path, not '{value}'.");
    }
}
