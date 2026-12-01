using System.Text.Json;
using System.Text.Json.Serialization;

namespace Muninn.Core.Model;

/// <summary>JSON contract shared with the TypeScript renderer and the future UI. All names are camelCase.</summary>
public static class ProjectJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower));
        return options;
    }

    public static string Serialize<T>(T value)
    {
        return JsonSerializer.Serialize(value, Options) + "\n";
    }

    public static T Deserialize<T>(string json)
    {
        return JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidDataException("Empty JSON document.");
    }
}

public enum ClipKind
{
    Photo,
    Video,

    /// <summary>An animated travel map (see <see cref="Clip.Map"/>): no source file, drawn by the renderer.</summary>
    Map,
}

public enum FitMode
{
    /// <summary>Fill the frame, cropping the overflow.</summary>
    Cover,

    /// <summary>Show the whole media centred over a blurred, zoomed copy of itself.</summary>
    ContainBlur,
}

public enum AudioTrackKind
{
    Music,
    Original,
    Voice,
}

public enum Easing
{
    Linear,
    EaseInOut,
    EaseIn,
    EaseOut,
    EaseOutCubic,

    /// <summary>Ease out with a small overshoot (pop-in).</summary>
    EaseOutBack,
}

/// <summary>Where a photo or video was captured: the town (offline reverse geocoding) and the exact GPS. Stays on this machine.</summary>
public sealed record ClipPlace(string Name, string? Region, string? Country, double? Lat = null, double? Lon = null);

/// <summary>Rational frame rate (24000/1001 for Blu-ray 23.976).</summary>
public sealed record Fps(int Num, int Den = 1)
{
    [JsonIgnore]
    public double Value => (double)Num / Den;

    public static Fps Parse(string text)
    {
        var parts = text.Split('/');
        if (parts.Length == 2)
        {
            return new Fps(int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
        }

        var value = double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        if (Math.Abs(value - 23.976) < 0.01)
        {
            return new Fps(24000, 1001);
        }

        if (Math.Abs(value - 29.97) < 0.01)
        {
            return new Fps(30000, 1001);
        }

        if (Math.Abs(value - 59.94) < 0.01)
        {
            return new Fps(60000, 1001);
        }

        return new Fps((int)Math.Round(value), 1);
    }

    public override string ToString()
    {
        return Den == 1 ? Num.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{Num}/{Den}";
    }
}

public sealed record OutputSettings
{
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public Fps Fps { get; init; } = new(25, 1);

    /// <summary>
    /// Picture size from a name: <c>720p</c>, <c>1080p</c>, <c>2160p</c> (also <c>4k</c> / <c>uhd</c>) or <c>WIDTHxHEIGHT</c> (even numbers).
    /// </summary>
    public static bool TryParseResolution(string? text, out int width, out int height)
    {
        width = 0;
        height = 0;
        var t = (text ?? string.Empty).Trim().ToLowerInvariant();
        switch (t)
        {
            case "720p":
                (width, height) = (1280, 720);
                return true;
            case "1080p":
            case "hd":
            case "fullhd":
                (width, height) = (1920, 1080);
                return true;
            case "2160p":
            case "4k":
            case "uhd":
                (width, height) = (3840, 2160);
                return true;
        }

        var parts = t.Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out width) && int.TryParse(parts[1], out height) && width >= 16 && height >= 16 && width % 2 == 0 && height % 2 == 0)
        {
            return true;
        }

        width = 0;
        height = 0;
        return false;
    }

    /// <summary>Same settings with another picture size (the project layout is normalised, so a project can be rendered at any size of its aspect ratio).</summary>
    public OutputSettings WithResolution(string text)
    {
        if (!TryParseResolution(text, out var w, out var h))
        {
            throw new ArgumentException($"Unknown resolution '{text}': use 720p, 1080p, 2160p (4k) or WIDTHxHEIGHT.");
        }

        return this with { Width = w, Height = h };
    }
}

/// <summary>Normalised view window in layout space (0..1, origin top-left). The window aspect equals the output aspect, so W == H.</summary>
public sealed record Rect(double X, double Y, double W, double H);

public sealed record KenBurns
{
    public required Rect From { get; init; }
    public required Rect To { get; init; }
    public Easing Easing { get; init; } = Easing.EaseInOut;
}

public sealed record Transition
{
    /// <summary>Name of a gl-transitions shader (see <c>muninn transitions</c>).</summary>
    public required string Name { get; init; }

    /// <summary>Seconds of overlap between this clip and the next.</summary>
    public required double Duration { get; init; }

    /// <summary>Shader uniform overrides; empty means the shader defaults.</summary>
    public Dictionary<string, JsonElement> Params { get; init; } = new();

    public bool Locked { get; init; }
}

public sealed record Clip
{
    public required string Id { get; init; }
    public required ClipKind Kind { get; init; }
    public required string Source { get; init; }

    /// <summary>Display size of the source after rotation.</summary>
    public int SourceWidth { get; init; }
    public int SourceHeight { get; init; }

    /// <summary>Video only: start offset in the source, in seconds.</summary>
    public double In { get; init; }

    /// <summary>Seconds on the timeline (including the half-overlaps of the adjacent transitions).</summary>
    public required double Duration { get; init; }

    public FitMode Fit { get; init; } = FitMode.ContainBlur;
    public KenBurns? KenBurns { get; init; }

    /// <summary>Colour, filter, frame, crop... of this clip (added to the film's look).</summary>
    public Look? Look { get; init; }

    /// <summary>Transition into the next clip. Null on the last clip.</summary>
    public Transition? Transition { get; init; }

    /// <summary>Video only: the source has an audio stream.</summary>
    public bool HasAudio { get; init; }

    /// <summary>Volume of the original sound of this clip (0 mutes it).</summary>
    public double Volume { get; init; } = 1.0;

    /// <summary>Source is HDR (HLG/PQ) and is tone-mapped to SDR when normalised.</summary>
    public bool Hdr { get; init; }

    /// <summary>Kept when the director is re-run with another seed.</summary>
    public bool Locked { get; init; }

    /// <summary>
    /// Hand-set length: <see cref="Duration"/> is kept when the director (or <c>muninn retime</c>) re-runs and the other clips are fitted
    /// around it. Independent of <see cref="Locked"/> (which keeps the framing).
    /// </summary>
    public bool DurationLocked { get; init; }

    /// <summary>Map clips only: what the map shows.</summary>
    public MapSpec? Map { get; init; }

    /// <summary>Where it was captured (null without GPS). Used for the chapter captions and the travel map.</summary>
    public ClipPlace? Place { get; init; }

    /// <summary>Real capture time of the media (null when only the file date is known).</summary>
    public DateTimeOffset? TakenAt { get; init; }

    /// <summary>Why the director chose and framed this clip (analysis reasons and director decisions), for a future "why?" UI.</summary>
    public List<string> Why { get; init; } = new();
}

public sealed record Song
{
    public required string File { get; init; }

    /// <summary>Start offset inside the file, in seconds.</summary>
    public double In { get; init; }

    /// <summary>Used length in seconds.</summary>
    public required double Duration { get; init; }
    public string? Title { get; init; }
    public string? Artist { get; init; }
    public double? Bpm { get; init; }
}

public sealed record VoiceClip
{
    public required string File { get; init; }

    /// <summary>Position on the film timeline, in seconds.</summary>
    public required double Start { get; init; }
    public double Volume { get; init; } = 1.0;
}

public sealed record AudioTrack
{
    public required string Id { get; init; }
    public required AudioTrackKind Kind { get; init; }
    public double Volume { get; init; } = 1.0;

    /// <summary>Music only: playlist played back to back with a crossfade.</summary>
    public List<Song> Songs { get; init; } = new();

    /// <summary>Music only: crossfade between consecutive songs, in seconds.</summary>
    public double Crossfade { get; init; }

    /// <summary>Voice only.</summary>
    public List<VoiceClip> Clips { get; init; } = new();
}

public sealed record Ducking
{
    public bool Enabled { get; init; } = true;

    /// <summary>Sidechain threshold (linear, 0..1).</summary>
    public double Threshold { get; init; } = 0.015;
    public double Ratio { get; init; } = 12;
    public double AttackMs { get; init; } = 30;
    public double ReleaseMs { get; init; } = 700;
}

/// <param name="Song">Music file the chapter was made for (one chapter per song); null for chapters that follow the pictures (day / place / theme).</param>
public sealed record Chapter(string Title, double Time, string? Song = null);

public enum TitleKind
{
    ChapterCard,
    Text,
}

public sealed record TextOverlay
{
    public required string Text { get; init; }
    public required double Start { get; init; }
    public required double Duration { get; init; }
    public TitleKind Kind { get; init; } = TitleKind.ChapterCard;
}

public sealed record FilmTracks
{
    /// <summary>The single visual track, in play order.</summary>
    public List<Clip> Visual { get; init; } = new();

    /// <summary>Music, original sound and voice tracks.</summary>
    public List<AudioTrack> Audio { get; init; } = new();
}

/// <summary>A photo the director left out and the reasons (a future UI answers "why is this photo missing?").</summary>
public sealed record ExcludedMedia(string Source, ClipKind Kind, List<string> Reasons);

/// <summary>
/// Opening slide: the town and the date over the first photo, heavily blurred and darkened. Played at the start of the film
/// with the music already running; the director fills it in automatically and a hand-edited value always wins (set <see cref="Locked"/> to keep it when the director is re-run).
/// </summary>
public sealed record Intro
{
    public bool Enabled { get; init; } = true;

    /// <summary>Large line, e.g. "Gijón".</summary>
    public string? Place { get; init; }

    /// <summary>Smaller line, e.g. "12–15 de agosto de 2025".</summary>
    public string? Date { get; init; }

    /// <summary>Seconds from the start of the film to the end of the intro, including the transition into the first clip.</summary>
    public double Duration { get; init; } = 4.5;

    /// <summary>Photo shown blurred behind the text (the first selected photo). Without it the background is plain dark.</summary>
    public string? Backdrop { get; init; }

    /// <summary>Transition into the first clip. Null is a hard cut.</summary>
    public Transition? Transition { get; init; }

    /// <summary>Kept when the director is re-run.</summary>
    public bool Locked { get; init; }

    /// <summary>The slide has something to say.</summary>
    [JsonIgnore]
    public bool Active => Enabled && (!string.IsNullOrWhiteSpace(Place) || !string.IsNullOrWhiteSpace(Date));
}

/// <summary>One title of the project (a disc can carry several films).</summary>
public sealed record Film
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public FilmTracks Tracks { get; init; } = new();
    public Ducking Ducking { get; init; } = new();
    public List<Chapter> Chapters { get; init; } = new();
    public List<TextOverlay> Titles { get; init; } = new();

    /// <summary>Photo and transition times: automatic (default) or fixed. <c>muninn retime</c> applies edits of this block.</summary>
    public Timing Timing { get; init; } = new();

    /// <summary>Text over the film (titles, captions, lower thirds, credits). Chapter cards of older films stay in <see cref="Titles"/>.</summary>
    public List<TextItem> TextItems { get; init; } = new();

    /// <summary>Switches for the chapter captions and the end credits.</summary>
    public AutoTextSettings AutoText { get; init; } = new();

    /// <summary>Settings of the animated travel map.</summary>
    public MapSettings Map { get; init; } = new();

    /// <summary>Opening slide with the place and the date. Null or disabled: the film starts with its first clip.</summary>
    public Intro? Intro { get; init; }

    /// <summary>Film-wide look: added to the look of every clip.</summary>
    public Look? Look { get; init; }

    /// <summary>Media found in the library that the director did not use, with reasons.</summary>
    public List<ExcludedMedia> Excluded { get; init; } = new();

    /// <summary>Fade from black at the start, in seconds.</summary>
    public double FadeIn { get; init; } = 0.6;

    /// <summary>Fade to black (and music fade-out) at the end, in seconds.</summary>
    public double FadeOut { get; init; } = 2.0;
}

public sealed record Project
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public string Name { get; init; } = "Untitled";
    public long Seed { get; init; }
    public string Style { get; init; } = "soft";
    public OutputSettings Output { get; init; } = new();
    public List<Film> Films { get; init; } = new();

    public static Project Load(string path)
    {
        var project = ProjectJson.Deserialize<Project>(File.ReadAllText(path));
        if (project.Version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported project version {project.Version} (expected {CurrentVersion}).");
        }

        return project;
    }

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(path, ProjectJson.Serialize(this));
    }
}
