using System.Collections;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Muninn.Server.Mcp;

/// <summary>
/// The marks of an answer. A plain string is taken for something other people wrote: it is cleaned and cut short. These say that it is something else.
/// </summary>
public static class Out
{
    /// <summary>A path, given exactly as it is because the agent may have to give it back.</summary>
    public static PathText? Path(string? path)
    {
        return path is null ? null : new PathText(path);
    }

    /// <summary>The name of a place, or a text that may have one (the title of a chapter). It goes out only if the person switched <see cref="AgentSetting.PlaceNames"/> on.</summary>
    public static PlaceText? Place(string? place)
    {
        return place is null ? null : new PlaceText(place);
    }

    /// <summary>A sentence of Muninn, which may be long. It is cleaned like the rest: it may name a film or a file.</summary>
    public static SentenceText? Say(string? sentence)
    {
        return sentence is null ? null : new SentenceText(Untrusted.Text(sentence, SentenceText.Longest));
    }
}

public sealed record PathText(string Value);

public sealed record PlaceText(string Value);

public sealed record SentenceText(string Value)
{
    public const int Longest = 1500;

    public override string ToString()
    {
        return Value;
    }
}

/// <summary>The one JSON that goes out as it is, because Muninn makes it from its own code: the arguments of an action. Nothing else can be put in it.</summary>
internal sealed record OwnJson
{
    private OwnJson(JsonElement value)
    {
        Value = value;
    }

    public JsonElement Value { get; }

    public static OwnJson ArgumentsOf(AgentAction action)
    {
        return new OwnJson(action.Schema);
    }

    /// <summary>Only some of them, each whole by itself.</summary>
    public static OwnJson ArgumentsOf(AgentAction action, IEnumerable<string> names)
    {
        var all = action.Schema.GetProperty("properties");
        return new OwnJson(JsonSerializer.SerializeToElement(names.Where(n => all.TryGetProperty(n, out _)).ToDictionary(n => n, n => AgentJson.Whole(action.Schema, all.GetProperty(n)))));
    }
}

/// <summary>
/// The answer of a job as it is kept on disk. What was marked stays marked, because the settings that count are those of the day it is read and not those of the
/// day the job ran.
/// </summary>
public sealed record StoredAnswer
{
    /// <summary>For the file it is kept in. It is made by <see cref="Of"/>, which writes it as an answer: JSON of the engine cannot be put here.</summary>
    [JsonConstructor]
    private StoredAnswer(JsonElement data, IReadOnlyList<AgentImage>? images)
    {
        Data = data;
        Images = images;
    }

    public JsonElement Data { get; }

    public IReadOnlyList<AgentImage>? Images { get; }

    internal static StoredAnswer Of(AgentReply reply, McpSettings settings)
    {
        return new StoredAnswer(JsonSerializer.SerializeToElement(reply.Data, AnswerJson.For(settings.PlaceNames, stored: true)), reply.Images);
    }
}

/// <summary>
/// What leaves for the agent, and so for the provider of its model. It can only be made here, from what an action answers: texts cleaned and cut, names of
/// places and pictures only if they are switched on, coordinates never, and never an object of the engine or a piece of its JSON as they are.
/// </summary>
public sealed class AgentAnswer
{
    private AgentAnswer(JsonElement data, IReadOnlyList<AgentImage> images, bool isError)
    {
        Data = data;
        Images = images;
        IsError = isError;
    }

    public JsonElement Data { get; }

    public IReadOnlyList<AgentImage> Images { get; }

    public bool IsError { get; }

    internal static AgentAnswer Of(AgentReply reply, McpSettings settings, PathGate gate)
    {
        var images = (reply.Images ?? Array.Empty<AgentImage>()).Where(i => i.Lacks(settings) is null).ToList();
        if (images.FirstOrDefault(i => !gate.CanBeShown(i.Path)) is { } stranger)
        {
            throw new InvalidOperationException($"A picture that is not one of the agent server's was about to be sent: {stranger.Path}");
        }

        return new AgentAnswer(Write(reply.Data, settings), images, false);
    }

    internal static AgentAnswer Of(AgentException error, McpSettings settings)
    {
        var message = Out.Say(error.Message);
        try
        {
            return new AgentAnswer(Write(new { error = new { error.Code, message, error.Details } }, settings), Array.Empty<AgentImage>(), true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or JsonException)
        {
            // the error has to arrive, also when its details cannot
            ServerLog.Write($"agent: the details of {error.Code} cannot be sent", null, ex);
            return new AgentAnswer(Write(new { error = new { error.Code, message } }, settings), Array.Empty<AgentImage>(), true);
        }
    }

    private static JsonElement Write(object data, McpSettings settings)
    {
        return JsonSerializer.SerializeToElement(data, AnswerJson.For(settings.PlaceNames, stored: false));
    }
}

/// <summary>How an answer is written. The types it can have are a closed list, so that what nobody thought of does not go out.</summary>
internal static class AnswerJson
{
    private const string PathMark = "$path";
    private const string PlaceMark = "$place";
    private const string SentenceMark = "$say";

    private static readonly HashSet<string> Coordinates = new(StringComparer.Ordinal) { "lat", "lon", "lng", "latitude", "longitude", "altitude", "coordinate", "coordinates", "coords", "gps", "geo" };
    private static readonly HashSet<string> Places = new(StringComparer.Ordinal) { "place", "places", "city", "town", "village", "region", "country", "location", "address", "chapter", "chapters" };

    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase) { "name", "names", "title", "titles", "label", "labels", "text", "value" };

    private static readonly Type[] Plain =
    {
        typeof(string), typeof(bool), typeof(int), typeof(long), typeof(double), typeof(float), typeof(decimal), typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(object),
        typeof(PathText), typeof(PlaceText), typeof(SentenceText), typeof(CheckedPath), typeof(OwnJson), typeof(StoredAnswer),
    };

    private static readonly ConcurrentDictionary<(bool, bool), JsonSerializerOptions> Made = new();

    public static JsonSerializerOptions For(bool places, bool stored)
    {
        return Made.GetOrAdd((places, stored), _ => new JsonSerializerOptions(AgentJson.Options)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { info => Restrict(info, places) } },
            Converters =
            {
                new Writer<string>((w, v) => w.WriteStringValue(Untrusted.Text(v))),
                new Writer<PathText>((w, v) => Marked(w, PathMark, Exact(v.Value), stored)),
                new Writer<CheckedPath>((w, v) => Marked(w, PathMark, Exact(v.Value), stored)),
                new Writer<SentenceText>((w, v) => Marked(w, SentenceMark, v.Value, stored)),
                new Writer<PlaceText>((w, v) => WritePlace(w, v.Value, places, stored)),
                new Writer<OwnJson>((w, v) => v.Value.WriteTo(w)),
                new Writer<StoredAnswer>((w, v) => WriteStored(w, v.Data, places)),
            },
        });
    }

    /// <summary>Called once for each type that is about to be written.</summary>
    private static void Restrict(JsonTypeInfo info, bool places)
    {
        var type = Nullable.GetUnderlyingType(info.Type) ?? info.Type;
        if (!Plain.Contains(type) && !type.IsEnum && info.Kind != JsonTypeInfoKind.Enumerable && !(info.Kind == JsonTypeInfoKind.Object && IsOurs(type)))
        {
            throw new InvalidOperationException($"An answer cannot have a {type.FullName}: pick the fields the agent needs, in an anonymous object or a record of the agent server.");
        }

        foreach (var property in info.Properties)
        {
            var words = property.Name.Split('_');
            var leaf = Leaf(property.PropertyType);
            if (leaf != typeof(bool) && words.Any(Coordinates.Contains))
            {
                throw new InvalidOperationException($"'{property.Name}' looks like coordinates, which are never given to the agent.");
            }

            if (words.Any(Places.Contains) && HidesAPlace(leaf))
            {
                throw new InvalidOperationException($"'{property.Name}' looks like the name of a place: write it with {nameof(Out)}.{nameof(Out.Place)}, which looks at what the person allows.");
            }

            if (property.PropertyType == typeof(object) && property.Get is { } get)
            {
                // an object with fields is looked at by what it is when it is written; for a text, the type of the field is all there is to look at
                property.Get = from => get(from) is var value && value is string or SentenceText or PlaceText or PathText or OwnJson or StoredAnswer
                    ? throw new InvalidOperationException($"'{property.Name}' is declared as an object and has a {value.GetType().Name}: declare it as what it is.")
                    : value;
            }

            if (leaf == typeof(PlaceText) && !places)
            {
                property.ShouldSerialize = (_, _) => false;
            }
        }
    }

    /// <summary>Whether something called a place may have its name in a text that is not marked as one: by itself, in a list of anything, or in the name of an object.</summary>
    private static bool HidesAPlace(Type leaf)
    {
        return IsUnmarked(leaf) || leaf == typeof(object)
            || (IsOurs(leaf) && leaf != typeof(PathText) && leaf != typeof(PlaceText) && leaf.GetProperties().Any(p => Names.Contains(p.Name) && IsUnmarked(Leaf(p.PropertyType))));
    }

    private static bool IsUnmarked(Type leaf)
    {
        return leaf == typeof(string) || leaf == typeof(SentenceText);
    }

    /// <summary>A type written for an answer, and not one that the engine fills.</summary>
    private static bool IsOurs(Type type)
    {
        return type.Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal)
            || (type.Namespace is { } space && (space + ".").StartsWith(typeof(AnswerJson).Namespace + ".", StringComparison.Ordinal));
    }

    private static Type Leaf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsArray ? Leaf(type.GetElementType()!)
            : type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type) && type.IsGenericType ? Leaf(type.GetGenericArguments()[^1])
            : type;
    }

    /// <summary>Longest name of a file or folder in the disks there are: something longer is no path, but a text that wants to be taken for one.</summary>
    private const int LongestPart = 255;

    /// <summary>
    /// A path is given whole, or cleaned and cut like any other text when it has what no path of Muninn has: then it could not be given back anyway.
    /// </summary>
    private static string Exact(string path)
    {
        return Untrusted.IsPlainPath(path) && path.Length <= 4096 && path.Split('/', '\\').All(p => p.Length <= LongestPart) ? path : Untrusted.Text(path);
    }

    private static void Marked(Utf8JsonWriter writer, string mark, string text, bool stored)
    {
        if (!stored)
        {
            writer.WriteStringValue(text);
            return;
        }

        writer.WriteStartObject();
        writer.WriteString(mark, text);
        writer.WriteEndObject();
    }

    private static void WritePlace(Utf8JsonWriter writer, string place, bool places, bool stored)
    {
        if (places)
        {
            Marked(writer, PlaceMark, Untrusted.Text(place), stored);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static void WriteStored(Utf8JsonWriter writer, JsonElement value, bool places)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                writer.WriteStringValue(Untrusted.Text(value.GetString()));
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray().Where(i => places || !Is(i, PlaceMark)))
                {
                    WriteStored(writer, item, places);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.Object when Is(value, PathMark):
                writer.WriteStringValue(Exact(value.GetProperty(PathMark).GetString()!));
                break;
            case JsonValueKind.Object when Is(value, SentenceMark):
                writer.WriteStringValue(Untrusted.Text(value.GetProperty(SentenceMark).GetString(), SentenceText.Longest));
                break;
            case JsonValueKind.Object when Is(value, PlaceMark):
                WritePlace(writer, value.GetProperty(PlaceMark).GetString()!, places, stored: false);
                break;
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().Where(p => places || !HasPlaces(p.Value)))
                {
                    writer.WritePropertyName(property.Name);
                    WriteStored(writer, property.Value, places);
                }

                writer.WriteEndObject();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }

    private static bool HasPlaces(JsonElement value)
    {
        return Is(value, PlaceMark) || (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(i => Is(i, PlaceMark)));
    }

    private static bool Is(JsonElement value, string mark)
    {
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(mark, out var text) && text.ValueKind == JsonValueKind.String;
    }

    private sealed class Writer<T>(Action<Utf8JsonWriter, T> write) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            throw new NotSupportedException("An answer is only written.");
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            write(writer, value);
        }
    }
}
