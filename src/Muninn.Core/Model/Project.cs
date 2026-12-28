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
        options.Converters.Add(new FiniteDoubleConverter());
        options.Converters.Add(new FiniteNullableDoubleConverter());
        options.Converters.Add(new FiniteFloatConverter());
        return options;
    }

    /// <summary>
    /// A number that is not finite (an EXIF fraction with a zero denominator, a division by an empty duration) must never make a whole reply or a save fail:
    /// it is written as 0, and as null where the value may be missing.
    /// </summary>
    public sealed class FiniteDoubleConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.GetDouble();
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
        {
            writer.WriteNumberValue(double.IsFinite(value) ? value : 0);
        }
    }

    /// <inheritdoc cref="FiniteDoubleConverter"/>
    public sealed class FiniteNullableDoubleConverter : JsonConverter<double?>
    {
        public override bool HandleNull => true;

        public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType == JsonTokenType.Null ? null : reader.GetDouble();
        }

        public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options)
        {
            if (value is { } v && double.IsFinite(v))
            {
                writer.WriteNumberValue(v);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }

    /// <inheritdoc cref="FiniteDoubleConverter"/>
    public sealed class FiniteFloatConverter : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.GetSingle();
        }

        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options)
        {
            writer.WriteNumberValue(float.IsFinite(value) ? value : 0);
        }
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

    /// <summary>Several photos on one scene (see <see cref="Clip.Collage"/>): no source file, drawn by the renderer.</summary>
    Collage,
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

    /// <summary>Sound effects and ambiences (clips placed on the timeline like the voice).</summary>
    Effects,
}

/// <summary>Where an audio clip came from (the app shows a different icon and offers different edits for each).</summary>
public enum AudioOrigin
{
    /// <summary>A file the user brought.</summary>
    Import,

    /// <summary>Recorded with the microphone in the app.</summary>
    Recording,

    /// <summary>Made from text by the local voice (Piper).</summary>
    Speech,

    /// <summary>Taken from the music and effects library.</summary>
    Library,
}

/// <summary>A volume keyframe: <see cref="Gain"/> (a multiplier, 1 = unchanged) at <see cref="Time"/> seconds. Straight lines join the points.</summary>
public sealed record VolumePoint(double Time, double Gain)
{
    /// <summary>On the line of a whole voice or sound track: the clip it goes with, in a film whose songs were changed.</summary>
    public SceneHook? Hook { get; init; }
}

/// <summary>A peaking band of the free equaliser: centre frequency in Hz, gain in dB and Q.</summary>
public sealed record EqBand(double Freq, double Gain, double Q = 1);

/// <summary>
/// Free parametric equaliser: low shelf, up to three peaking bands and high shelf (gains in dB, -18..18).
/// A gain of 0 leaves a band out of the filter chain.
/// </summary>
public sealed record AudioEq
{
    public double LowGain { get; init; }
    public double LowFreq { get; init; } = 100;
    public List<EqBand> Bands { get; init; } = new();
    public double HighGain { get; init; }
    public double HighFreq { get; init; } = 8000;
}

/// <summary>Part of a song that repeats: playing runs from the song's <c>in</c> to <see cref="End"/>, jumps back to <see cref="Start"/> and goes on until the song's length is filled.</summary>
public sealed record LoopRange(double Start, double End);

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

    /// <summary>Export only: make the missing frames with RIFE when a clip has fewer frames per second than the output (24/30 fps footage into 60).</summary>
    public bool SmoothFrames { get; init; }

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
            case "1440p":
            case "2k":
                (width, height) = (2560, 1440);
                return true;
            case "4320p":
            case "8k":
                (width, height) = (7680, 4320);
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

    /// <summary>
    /// Same settings with another picture size. The named sizes (<c>720p</c>, <c>1080p</c>, <c>1440p</c>, <c>2160p</c> / <c>4k</c>, <c>4320p</c> / <c>8k</c>) are the
    /// length of the SHORT side and keep the canvas shape of the project, so 1080p is 1920x1080 for a 16:9 film, 1080x1920 for a vertical one and
    /// 1080x1080 for a square one. <c>WIDTHxHEIGHT</c> is taken as it is (another shape reframes the film, see <c>OutputReframer</c>).
    /// </summary>
    public OutputSettings WithResolution(string text)
    {
        var t = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (CanvasAspects.TryParseShortSide(t, out var shortSide))
        {
            var (w, h) = CanvasAspects.SizeFor(Width, Height, shortSide);
            return this with { Width = w, Height = h };
        }

        if (!TryParseResolution(t, out var width, out var height))
        {
            throw new ArgumentException($"Unknown resolution '{text}': use 720p, 1080p, 2160p (4k), 4320p (8k) or WIDTHxHEIGHT.");
        }

        return this with { Width = width, Height = height };
    }

    /// <summary>Same short side (the "quality" of the film), another canvas shape.</summary>
    public OutputSettings WithCanvas(string aspect)
    {
        var (w, h) = CanvasAspects.SizeFor(aspect, CanvasAspects.ShortSide(Width, Height));
        return this with { Width = w, Height = h };
    }

    /// <summary>The canvas shape of the film (<c>16:9</c>, <c>9:16</c>, <c>1:1</c>, <c>4:5</c>, <c>4:3</c>, <c>21:9</c>, or <c>custom</c>).</summary>
    public string Aspect => CanvasAspects.Name(Width, Height);
}

/// <summary>The picture shapes a project can be made in (the "canvas"): the preview, the Ken Burns, the safe areas and the export all follow it.</summary>
public static class CanvasAspects
{
    public const string Default = "16:9";

    public static readonly IReadOnlyList<(string Name, int W, int H)> All = new[]
    {
        ("16:9", 16, 9), ("9:16", 9, 16), ("1:1", 1, 1), ("4:5", 4, 5), ("4:3", 4, 3), ("21:9", 21, 9),
    };

    public static bool TryParse(string? name, out int w, out int h)
    {
        foreach (var a in All)
        {
            if (string.Equals(a.Name, name?.Trim(), StringComparison.Ordinal))
            {
                (w, h) = (a.W, a.H);
                return true;
            }
        }

        (w, h) = (0, 0);
        return false;
    }

    /// <summary>Name of the standard shape closest to the size (within 1 %), or <c>custom</c>.</summary>
    public static string Name(int width, int height)
    {
        var ratio = (double)width / Math.Max(1, height);
        foreach (var a in All)
        {
            if (Math.Abs((ratio / ((double)a.W / a.H)) - 1) < 0.01)
            {
                return a.Name;
            }
        }

        return "custom";
    }

    /// <summary>The size of a shape whose short side is <paramref name="shortSide"/> pixels (even numbers): 16:9 at 1080 is 1920x1080, 9:16 is 1080x1920, 21:9 is 2520x1080.</summary>
    public static (int Width, int Height) SizeFor(string aspect, int shortSide)
    {
        if (!TryParse(aspect, out var w, out var h))
        {
            throw new ArgumentException($"Unknown canvas '{aspect}': use 16:9, 9:16, 1:1, 4:5, 4:3 or 21:9.");
        }

        return SizeFor(w, h, shortSide);
    }

    public static (int Width, int Height) SizeFor(int ratioW, int ratioH, int shortSide)
    {
        var even = (int s) => Math.Max(2, ((s + 1) / 2) * 2);
        return ratioW >= ratioH
            ? (even((int)Math.Round((double)shortSide * ratioW / ratioH)), even(shortSide))
            : (even(shortSide), even((int)Math.Round((double)shortSide * ratioH / ratioW)));
    }

    /// <summary>Short side of a name like <c>1080p</c>, <c>4k</c> or <c>8k</c>; false for anything else.</summary>
    public static bool TryParseShortSide(string name, out int shortSide)
    {
        shortSide = name switch
        {
            "720p" => 720,
            "1080p" or "hd" or "fullhd" => 1080,
            "1440p" or "2k" => 1440,
            "2160p" or "4k" or "uhd" => 2160,
            "4320p" or "8k" or "8k-uhd" => 4320,
            _ => 0,
        };
        return shortSide > 0;
    }

    /// <summary>The short side of the size, which is what the named sizes (720p ... 8k) count.</summary>
    public static int ShortSide(int width, int height)
    {
        return Math.Min(width, height);
    }
}

/// <summary>Normalised view window in layout space (0..1, origin top-left). The window aspect equals the output aspect, so W == H.</summary>
public sealed record Rect(double X, double Y, double W, double H);

public sealed record KenBurns
{
    public required Rect From { get; init; }
    public required Rect To { get; init; }
    public Easing Easing { get; init; } = Easing.EaseInOut;

    /// <summary>Optional waypoints the camera passes through between <see cref="From"/> and <see cref="To"/>, evenly spaced in time.</summary>
    public List<Rect>? Via { get; init; }

    /// <summary>
    /// Optional timing of the points, parallel to <c>From, Via..., To</c> (entry 0 is From, the last is To; a missing entry means no pause and normal speed).
    /// When present the camera follows a smooth path with a speed per stretch and pauses (see <see cref="KenBurnsPath"/>);
    /// when absent the old behaviour applies (the eased time split in equal parts between the points).
    /// </summary>
    public List<KenBurnsStop>? Timing { get; init; }
}

/// <summary>Timing of one point of a camera path: the pause on it and the speed of the stretch that arrives at it.</summary>
public sealed record KenBurnsStop
{
    /// <summary>Seconds the camera rests on this point (fixed time, not scaled).</summary>
    public double Hold { get; init; }

    /// <summary>Speed multiplier of the stretch that arrives at this point: 0.5 slow, 1 normal, 2 fast. Ignored on the first point.</summary>
    public double Speed { get; init; } = 1;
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

    /// <summary>
    /// Base length of the fit to the music («Ajustar a la música»): the transition lasts this many seconds times the fit's transition factor.
    /// Kept between edits so the proportions never drift; null when the fit is off.
    /// </summary>
    public double? FitWeight { get; init; }

    /// <summary>The length a person gave it (or, after the opening slide, the one it was made with) while the scenes it joins are too short for it or a fit has stretched it.</summary>
    public OwnLength? Own { get; init; }
}

/// <summary>
/// «Recortar los vídeos largos automáticamente»: a video longer than <see cref="MinSourceSeconds"/> that is added to the film is cut down to its best
/// <see cref="Seconds"/> (in <see cref="Pieces"/> piece(s)), once, unless its in or out point has been set by hand. The scene can always be put back with undo.
/// </summary>
public sealed record HighlightSettings
{
    /// <summary>Shortest video that is trimmed on its own (a clip of 20 s is kept whole).</summary>
    public const double MinSourceSeconds = 30;

    public const double MinSeconds = 3;
    public const double MaxSeconds = 20;
    public const double DefaultSeconds = 6;

    public bool Auto { get; init; } = true;

    /// <summary>Total seconds kept (3 to 20).</summary>
    public double Seconds { get; init; } = DefaultSeconds;

    /// <summary>Pieces kept (1 to 3).</summary>
    public int Pieces { get; init; } = 1;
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

    /// <summary>
    /// «Historial de retoques»: the steps that made <see cref="Look"/>, in order, and how many are applied (written and read by the app, see
    /// <c>app/src/lib/retouchHistory.ts</c>). The engine never reads it: it is kept as it came so that the history survives every round trip through the
    /// server. Null in projects made before it (the app then starts the history from the look).
    /// </summary>
    public JsonElement? Retouches { get; init; }

    /// <summary>Transition into the next clip. Null on the last clip.</summary>
    public Transition? Transition { get; init; }

    /// <summary>Video only: the source has an audio stream.</summary>
    public bool HasAudio { get; init; }

    /// <summary>Volume of the original sound of this clip (0 mutes it).</summary>
    public double Volume { get; init; } = 1.0;

    /// <summary>Video only: how loud the music plays while this scene is on screen (0..1). Null = as the film says (<see cref="Film.MusicUnderVideo"/>).</summary>
    public double? MusicUnderVideo { get; init; }

    /// <summary>Video only: «Separar sonido», the levels of the voices, the music and the noise of the scene's own sound (null or all at 1 = as filmed).</summary>
    public SoundSeparation? Separation { get; init; }

    /// <summary>
    /// Legacy flat fields of lot 6d (speed, stabilise, freeze). Everything about the picture and speed of a video now lives in <see cref="Video"/>; these are only read
    /// from older project files and moved into <see cref="Video"/> the next time the project is normalised (<c>VideoFx.EditOf</c> reads through them meanwhile).
    /// </summary>
    public double? Speed { get; init; }

    /// <inheritdoc cref="Speed"/>
    public bool? Stabilize { get; init; }

    /// <inheritdoc cref="Speed"/>
    public bool? Freeze { get; init; }

    /// <summary>Source is HDR (HLG/PQ) and is tone-mapped to SDR when normalised.</summary>
    public bool Hdr { get; init; }

    /// <summary>Video only: speed, direction, stabilisation, rotation and clean-up chosen by hand (null = as filmed).</summary>
    public VideoEdit? Video { get; init; }

    /// <summary>Video only: chapters put by hand inside this video. The ones outside the part that is shown are kept but do nothing. Null = none.</summary>
    public List<ChapterMark>? ChapterMarks { get; init; }

    /// <summary>Photos and videos: hides faces with a tracked blur (null = none).</summary>
    public FaceBlurSpec? FaceBlur { get; init; }

    /// <summary>Photos and videos in a film of another shape: the path of the crop window that follows the subject (null = centred crop or bars).</summary>
    public ReframeSpec? Reframe { get; init; }

    /// <summary>Kept when the director is re-run with another seed.</summary>
    public bool Locked { get; init; }

    /// <summary>
    /// Hand-set length: <see cref="Duration"/> is kept when the director (or <c>muninn retime</c>) re-runs and the other clips are fitted
    /// around it. Independent of <see cref="Locked"/> (which keeps the framing).
    /// </summary>
    public bool DurationLocked { get; init; }

    /// <summary>
    /// Fit to the music: base visible seconds of this scene (photos, maps and collages; never videos). The fit gives it <c>fitWeight</c> x factor seconds,
    /// so a scene that was given twice the time of another keeps twice the time at any film length. Null when the fit is off.
    /// </summary>
    public double? FitWeight { get; init; }

    /// <summary>Photos only: how a panoramic photo is shown (<c>pan</c>, <c>sweep</c> for a 360° picture, <c>planet</c> / <c>unfold</c> for a 360° picture projected as a tiny planet, <c>off</c> to show it whole). Null = decided from its shape.</summary>
    public string? Panorama { get; init; }

    /// <summary>Photos and videos: a small map in a corner with the position along the GPX track (needs a track in <see cref="MapSettings.Track"/>).</summary>
    public MiniMapSpec? MiniMap { get; init; }

    /// <summary>Map clips only: what the map shows.</summary>
    public MapSpec? Map { get; init; }

    /// <summary>Collage clips only: the template and its photos.</summary>
    public CollageSpec? Collage { get; init; }

    /// <summary>
    /// Photos only: a second portrait photo shown beside this one in the same scene (a diptych, see <see cref="PairSpec"/>). The clip's own photo fills the left
    /// half of the frame and the companion the right half. Null = a single photo, as every project made before this existed.
    /// </summary>
    public PairSpec? Pair { get; init; }

    /// <summary>Photos only: «Foto en 3D», the camera moves a little and the foreground moves against the background (see <see cref="Depth3dSpec"/>). Null = a flat photo. Never together with <see cref="Pair"/>.</summary>
    public Depth3dSpec? Depth3d { get; init; }

    /// <summary>Photos only: the moving part of a motion photo (Samsung, Google, Live Photo) and how this scene shows it. Null = a plain photo.</summary>
    public MotionSpec? Motion { get; init; }

    /// <summary>Where it was captured (null without GPS). Used for the chapter captions and the travel map.</summary>
    public ClipPlace? Place { get; init; }

    /// <summary>Real capture time of the media (null when only the file date is known).</summary>
    public DateTimeOffset? TakenAt { get; init; }

    /// <summary>Visible seconds of a video or of a hand-set scene when nothing moves its cut (never on an automatic photo: the engine works that length out every time).</summary>
    public OwnLength? Own { get; init; }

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

    /// <summary>Volume of this song (multiplier, 1 = as it is).</summary>
    public double Volume { get; init; } = 1.0;

    /// <summary>Seconds of fade at the start and the end of this song (0 = none).</summary>
    public double FadeIn { get; init; }
    public double FadeOut { get; init; }

    /// <summary>Volume keyframes in seconds from the start of the song (as played, after trimming).</summary>
    public List<VolumePoint> Envelope { get; init; } = new();

    /// <summary>A section of the song that repeats to fill <see cref="Duration"/>.</summary>
    public LoopRange? Loop { get; init; }

    /// <summary>Library id, when the song was taken from the library.</summary>
    public string? LibraryId { get; init; }

    /// <summary>Attribution line to print in the credits (CC BY music); null when none is needed.</summary>
    public string? Credit { get; init; }

    /// <summary>
    /// The person decided how long this song plays: they added it to a film that was already made, or set its length by hand. The automatic pace never shortens it to
    /// the pictures, the pictures take its time.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Whole { get; init; }

    /// <summary>
    /// The engine repeated this song to fill a fixed photo time or a wanted length: it stands for the song of the list it repeats, and goes when the songs are changed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Repeat { get; init; }

    /// <summary>The length this song has when nothing cuts it short.</summary>
    public OwnLength? Own { get; init; }
}

/// <summary>A piece of sound placed on the timeline of a voice or effects track.</summary>
public sealed record AudioClip
{
    public string Id { get; init; } = "";
    public required string File { get; init; }

    /// <summary>Position on the film timeline, in seconds.</summary>
    public required double Start { get; init; }
    public double Volume { get; init; } = 1.0;

    /// <summary>Start offset inside the file, in seconds.</summary>
    public double In { get; init; }

    /// <summary>Played length in seconds. 0 = from <see cref="In"/> to the end of the file (the fade out then needs the length, so the app always fills it in).</summary>
    public double Duration { get; init; }
    public double FadeIn { get; init; }
    public double FadeOut { get; init; }

    /// <summary>Volume keyframes in seconds from the start of the clip.</summary>
    public List<VolumePoint> Envelope { get; init; } = new();

    public string? Label { get; init; }
    public AudioOrigin Origin { get; init; } = AudioOrigin.Import;

    /// <summary>The text that made this clip (<see cref="AudioOrigin.Speech"/>), so it can be edited and spoken again.</summary>
    public string? Text { get; init; }

    /// <summary>Voice id of a spoken clip.</summary>
    public string? Voice { get; init; }

    /// <summary>Reduce background noise (RNNoise).</summary>
    public bool Denoise { get; init; }

    /// <summary>Voice preset: <c>voice-clear</c> or <c>warm</c> (see <see cref="AudioFx"/>). Null = untouched.</summary>
    public string? Enhance { get; init; }

    /// <summary>Free equaliser of the clip (applied after the preset).</summary>
    public AudioEq? Eq { get; init; }
    public string? LibraryId { get; init; }
    public string? Credit { get; init; }

    /// <summary>Where it belongs, in a film whose songs were changed.</summary>
    public SceneHook? Hook { get; init; }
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

    /// <summary>Music only: the crossfade the track has when its songs are long enough for it (see <see cref="OwnLength"/>).</summary>
    public OwnLength? OwnCrossfade { get; init; }

    /// <summary>Voice and effects: the pieces placed on the timeline.</summary>
    public List<AudioClip> Clips { get; init; } = new();

    /// <summary>The track is silent in the film (and in the preview).</summary>
    public bool Muted { get; init; }

    /// <summary>Only the tracks marked solo are heard (all of them when none is).</summary>
    public bool Solo { get; init; }

    /// <summary>Volume keyframes of the whole track in seconds of film time.</summary>
    public List<VolumePoint> Envelope { get; init; } = new();

    /// <summary>Reduce background noise of the whole track (the original sound of the videos, a voice track).</summary>
    public bool Denoise { get; init; }

    /// <summary>Voice preset for the whole track (see <see cref="AudioFx"/>).</summary>
    public string? Enhance { get; init; }

    /// <summary>Free equaliser of the whole track (applied after the preset).</summary>
    public AudioEq? Eq { get; init; }
}

public sealed record Ducking
{
    public bool Enabled { get; init; } = true;

    /// <summary>Sidechain threshold (linear, 0..1).</summary>
    public double Threshold { get; init; } = 0.015;
    public double Ratio { get; init; } = 12;
    public double AttackMs { get; init; } = 30;
    public double ReleaseMs { get; init; } = 700;

    /// <summary>What makes the music go down: the voice track, the original sound of the videos and the effects.</summary>
    public bool Voice { get; init; } = true;
    public bool Original { get; init; } = true;
    public bool Effects { get; init; }
}

/// <summary>One subtitle, in film time. <see cref="Words"/> (when known) lets the highlighted-word style follow the speech.</summary>
public sealed record SubtitleCue
{
    public string Id { get; init; } = "";
    public required double Start { get; init; }
    public required double End { get; init; }
    public required string Text { get; init; }
    public List<SubtitleWord> Words { get; init; } = new();

    /// <summary>Where it belongs, in a film whose songs were changed.</summary>
    public SceneHook? Hook { get; init; }
}

public sealed record SubtitleWord(string Text, double Start, double End);

public sealed record SubtitleStyle
{
    /// <summary>Text height as a percentage of the picture height.</summary>
    public double Size { get; init; } = 5.2;

    /// <summary><c>bottom</c> or <c>top</c>.</summary>
    public string Position { get; init; } = "bottom";

    /// <summary>Dark band behind the text.</summary>
    public bool Background { get; init; } = true;

    /// <summary>The word being said lights up.</summary>
    public bool Highlight { get; init; }

    /// <summary>Look of the text on the picture: <c>classic</c>, <c>box</c>, <c>karaoke</c> or <c>cine</c> (see <see cref="Muninn.Core.Audio.SubtitleLayer"/>). Null = derived from <see cref="Background"/> and <see cref="Highlight"/>.</summary>
    public string? Preset { get; init; }
}

/// <summary>The subtitles of a film. <see cref="Burn"/> paints them on the picture; otherwise the MP4 carries them as a track that players can switch on and off.</summary>
public sealed record SubtitleTrack
{
    public bool Enabled { get; init; } = true;
    public bool Burn { get; init; }
    public string Language { get; init; } = "es";
    public SubtitleStyle Style { get; init; } = new();
    public List<SubtitleCue> Cues { get; init; } = new();
}

/// <param name="Song">Music file the chapter was made for (one chapter per song); null for chapters that follow the pictures (day / place / theme).</param>
public sealed record Chapter(string Title, double Time, string? Song = null)
{
    /// <summary>Made from a <see cref="ChapterMark"/> of a video (see <c>FilmChapters</c>): it can fall in the middle of a scene. Never written to the project.</summary>
    [JsonIgnore]
    public bool FromMark { get; init; }
}

/// <summary>A chapter the person put inside a video. <paramref name="Time"/> is a second of the source file, so the mark stays on its picture when the scene is trimmed, moved, cut or given another speed.</summary>
public sealed record ChapterMark(double Time, string Title);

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

    /// <summary>Where a <see cref="TitleKind.Text"/> belongs, in a film whose songs were changed.</summary>
    public SceneHook? Hook { get; init; }
}

/// <summary>
/// A length the engine had to change, next to the one it stands for: a song cut where the pictures end, a video whose cut went to the beat, an opening slide that ends on a
/// bar. Every re-fit starts from <paramref name="Seconds"/>, never from the result of the last one, so nothing wears away. It only counts while the thing still lasts
/// <paramref name="Now"/>: when it does not, somebody has given it another length, and that one is its own.
/// </summary>
/// <param name="Seconds">Its own length: what the person or the file gives it.</param>
/// <param name="Now">What the engine left it at.</param>
public sealed record OwnLength(double Seconds, double Now)
{
    /// <summary>The length to start from: the own one while the engine's still stands, else what is there now.</summary>
    public static double Of(OwnLength? own, double now, double otherwise)
    {
        return own is { Seconds: > 0 } && Math.Abs(own.Now - now) < 0.002 ? own.Seconds : otherwise;
    }

    /// <summary>What to write next to a length the engine leaves: nothing when it is the own one.</summary>
    public static OwnLength? For(double own, double left, double now)
    {
        return own > 0 && Math.Abs(own - left) > 0.004 ? new OwnLength(Math.Round(own, 3), now) : null;
    }
}

/// <summary>
/// Where something placed on film time belongs, once the songs of the film have been changed: its place in seconds follows from here on every re-fit. It only counts while the
/// thing still starts at <paramref name="Start"/>: when it does not, somebody has moved it, and it belongs where it is now.
/// </summary>
/// <param name="To">Id of the scene; <c>^</c> the start of the film, <c>$</c> its end, <c>$id</c> the end of a scene, <c>*</c> all of it; <c>clip/id</c> or <c>cue/id</c> the voice or the subtitle it was put over.</param>
/// <param name="At">Seconds after the start of that.</param>
/// <param name="Of">Seconds the scene lasted then: in a shorter one the moment comes sooner, in proportion. 0 = the moment never moves.</param>
/// <param name="Start">Where the last re-fit left it.</param>
public sealed record SceneHook(string To, double At, double Of, double Start)
{
    /// <summary>Over a video that plays: the second of its file that was on screen. It is what counts there, so a trim, another speed or playing backwards leave the thing on its picture.</summary>
    public double? Source { get; init; }
}

/// <summary>Where the last re-fit left a scene.</summary>
/// <param name="Id">Id of the scene.</param>
/// <param name="Start">The moment of the film it starts at.</param>
/// <param name="Seconds">How long it is on screen.</param>
/// <param name="First">A video that plays: the second of its file it starts with.</param>
/// <param name="Last">The one it ends with (before <paramref name="First"/> when it plays backwards).</param>
public sealed record TimedScene(string Id, double Start, double Seconds, double? First = null, double? Last = null);

/// <summary>A song as a film was timed to it: the file, its start point and how long it plays.</summary>
public sealed record TimedSong(string File, double In, double Duration)
{
    public static TimedSong Of(Song song)
    {
        return new TimedSong(song.File, Math.Round(song.In, 2), Math.Round(song.Duration, 2));
    }
}

/// <summary>What a film was last put together on, written by the engine with every re-fit: when the film has other songs, they were changed since.</summary>
public sealed record TimedTo
{
    public List<TimedSong> Songs { get; init; } = new();

    /// <summary>
    /// The film the person saw while they put things on it, once <see cref="Arranged"/>: something placed since belongs to the scene that was there, also when the scenes are
    /// other ones by the time the engine hears of it. Read only for that and to see a film that was left halfway, and written anew with every re-fit.
    /// </summary>
    public List<TimedScene>? Scenes { get; init; }

    /// <summary>
    /// The person has changed the songs of the finished film (order, one more, one less, a length). From then on none of them is left out at the automatic pace, and
    /// every length and place of the film is worked out from the project itself (see <c>NewMusic</c>). False = the film as the director made it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Arranged { get; init; }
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

/// <summary>Looks of the opening slide's text.</summary>
public static class IntroStyles
{
    public const string Classic = "classic";
    public const string Serif = "serif";
    public const string Script = "script";
    public const string Cinema = "cinema";
    public const string Typewriter = "typewriter";
    public const string Bold = "bold";
    public static readonly string[] All = { Classic, Serif, Script, Cinema, Typewriter, Bold };
}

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

    /// <summary>Look of the text (see <see cref="IntroStyles"/>). Null = classic.</summary>
    public string? Style { get; init; }

    /// <summary>Seconds it leaves before the first scene when it does not have to end on a bar.</summary>
    public OwnLength? Own { get; init; }

    /// <summary>The slide has something to say.</summary>
    [JsonIgnore]
    public bool Active => Enabled && (!string.IsNullOrWhiteSpace(Place) || !string.IsNullOrWhiteSpace(Date));
}

/// <summary>One title of the project (a disc can carry several films).</summary>
public sealed record Film
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>The style of this section when the project has several (see <see cref="ProjectSections"/>). Null = the project's.</summary>
    public string? Style { get; init; }

    public FilmTracks Tracks { get; init; } = new();
    public Ducking Ducking { get; init; } = new();

    /// <summary>How loud the music plays while a video scene of the main track is on screen (0..1). 1 = unchanged (default), 0 = silent.</summary>
    public double MusicUnderVideo { get; init; } = 1.0;

    /// <summary>Subtitles (spoken text or typed by hand). Null = none.</summary>
    public SubtitleTrack? Subtitles { get; init; }
    public List<Chapter> Chapters { get; init; } = new();
    public List<TextOverlay> Titles { get; init; } = new();

    /// <summary>Photo and transition times: automatic (default) or fixed. <c>muninn retime</c> applies edits of this block.</summary>
    public Timing Timing { get; init; } = new();

    /// <summary>The songs the cuts were last placed on. Null = a film from an older version that no re-fit has seen yet.</summary>
    public TimedTo? TimedTo { get; init; }

    /// <summary>Text over the film (titles, captions, lower thirds, credits). Chapter cards of older films stay in <see cref="Titles"/>.</summary>
    public List<TextItem> TextItems { get; init; } = new();

    /// <summary>Switches for the chapter captions and the end credits.</summary>
    public AutoTextSettings AutoText { get; init; } = new();

    /// <summary>Pictures, videos and stickers over the film (picture in picture, logos, decorations).</summary>
    public List<OverlayItem> Overlays { get; init; } = new();

    /// <summary>Id of the film theme applied (see <c>FilmThemes</c>); null = none. It sets the transition families and the pace the director and the retimer use.</summary>
    public string? Theme { get; init; }

    /// <summary>Settings of the animated travel map.</summary>
    public MapSettings Map { get; init; } = new();

    /// <summary>Opening slide with the place and the date. Null or disabled: the film starts with its first clip.</summary>
    public Intro? Intro { get; init; }

    /// <summary>What a motion photo does by default: <c>still</c>, <c>motion</c> or <c>motion-still</c> (see <see cref="MotionModes"/>). Null = still. A scene's own choice (<see cref="MotionSpec.Mode"/>) wins.</summary>
    public string? MotionPhotos { get; init; }

    /// <summary>«Mejores momentos»: whether long videos are trimmed to their best moments when they are added, and how much is kept.</summary>
    public HighlightSettings Highlights { get; init; } = new();

    /// <summary>
    /// «Juntar fotos verticales»: the director puts two consecutive portrait photos that belong together in one scene (see <see cref="PairSpec"/>) when the film is
    /// landscape. The director writes it when the film is made (true on a landscape canvas unless it was asked not to); null = off, which is what every older project reads as.
    /// </summary>
    public bool? PairPortraits { get; init; }

    /// <summary>«Fotos en 3D automáticas»: the director gives <see cref="Clip.Depth3d"/> to the photos whose depth has a clear foreground (see <c>Depth3dDirector</c>). Null or false = off, which is what every older project reads as.</summary>
    public bool? Depth3dAuto { get; init; }
    /// <summary>
    /// «Seguir la estructura de la canción»: in automatic pace the cuts follow the sections of the music (shorter shots in loud sections, cuts on the section changes, the best photos
    /// in the choruses; see <c>SongStructureTiming</c>). False (also for every project made before this) = the cuts follow only the beat.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FollowSongStructure { get; init; }

    /// <summary>
    /// «Empezar desde cero»: a film the person puts together by hand (see <c>BlankProject</c>). It may have no scenes yet, and the scenes added later get a plain fade
    /// instead of the transitions the style would pick. False (every film the director made) = the usual automatic film.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Manual { get; init; }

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
    /// <summary>A project of one film, as every version of Muninn reads it.</summary>
    public const int CurrentVersion = 1;

    /// <summary>A project of several films (its sections, see <see cref="ProjectSections"/>): Muninn 1.2 and older refuse it and ask to be updated.</summary>
    public const int SectionsVersion = 2;

    /// <summary>The newest version this Muninn reads.</summary>
    public const int NewestVersion = SectionsVersion;

    public int Version { get; init; } = CurrentVersion;
    public string Name { get; init; } = "Untitled";
    public long Seed { get; init; }
    public string Style { get; init; } = "soft";
    public OutputSettings Output { get; init; } = new();

    /// <summary>What to do with media whose shape is not the film's: <c>smart</c> (crop that follows the subject), <c>centre</c> or <c>bands</c> (default, null).</summary>
    public string? Reframe { get; init; }

    public List<Film> Films { get; init; } = new();

    /// <summary>
    /// The clocks of the devices that took the media (several phones, a camera): how far each one is from the film's clock. Capture times, order,
    /// chapters and the duplicate check use the corrected time; the files are never changed. Empty for a film from one device.
    /// </summary>
    public List<Muninn.Core.Media.DeviceClock> Devices { get; init; } = new();

    /// <summary>The device the library recorded for each staged file of the film (see <see cref="Muninn.Core.Media.DeviceFile"/>). Empty: read from the files.</summary>
    public List<Muninn.Core.Media.DeviceFile> DeviceFiles { get; init; } = new();

    /// <summary>Reads a project file (see <see cref="ProjectStore"/>: relative paths resolved, absurd values brought into range).</summary>
    public static Project Load(string path)
    {
        return ProjectStore.Load(path);
    }

    /// <summary>Writes the project atomically, keeping a backup of the previous version (see <see cref="ProjectStore"/>).</summary>
    public void Save(string path)
    {
        ProjectStore.Save(this, path);
    }
}
