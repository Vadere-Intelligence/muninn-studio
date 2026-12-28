using System.Text.Json;
using System.Text.Json.Serialization;

namespace Muninn.Server.Mcp.Areas;

/// <summary>
/// How an answer of a rule of the app becomes one for the agent: a record of this folder with every field it can have, whose type says what each text is (a plain
/// one, a sentence, the name of a place). A field that no record has is an error, so nothing new of the app goes out by itself.
/// </summary>
internal static class ReadViews
{
    private static readonly JsonSerializerOptions Options = new(AgentJson.Rule)
    {
        Converters = { new Reader<PlaceText>(t => Out.Place(t)!), new Reader<SentenceText>(t => Out.Say(t)!) },
    };

    public static T To<T>(JsonElement value)
    {
        return value.Deserialize<T>(Options)!;
    }

    private sealed class Reader<T>(Func<string, T> read) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return read(reader.GetString()!);
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            throw new NotSupportedException("These are only read.");
        }
    }
}

public sealed record PointView(double X, double Y);

public sealed record BoxView(double X, double Y, double W, double H);

/// <summary>One of the values an argument takes, with the name the person sees.</summary>
public sealed record ChoiceView(string Id, string Name);

/// <summary>An extra of <c>extras.list</c> and whether this computer has it.</summary>
public sealed record ExtraView(string Extra, string Name, bool Installed);

/// <summary>Words of the film, line by line. Those that name one of its places go apart: they are given only if the person allows the names of the places.</summary>
public sealed record ToldView
{
    public IReadOnlyList<string>? Lines { get; init; }

    public IReadOnlyList<PlaceText>? NamingAPlace { get; init; }

    public bool? NamesAPlace { get; init; }
}
