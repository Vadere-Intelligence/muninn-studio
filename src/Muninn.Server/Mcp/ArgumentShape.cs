using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Muninn.Server.Mcp;

/// <summary>A path given by the agent: the property is a <see cref="CheckedPath"/> or a list of them, and the gate makes them while the arguments are read.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AgentPathAttribute(PathRole role, string? extension = null) : Attribute
{
    public PathRole Role { get; } = role;

    public string? Extension { get; } = extension;
}

/// <summary>A text that is not a path. Every text of an action has to say so, or the action is not registered.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AgentTextAttribute : Attribute;

/// <summary>
/// What the arguments of an action can be: numbers, yes or no, known words (enums), texts marked <see cref="AgentTextAttribute"/>, paths marked
/// <see cref="AgentPathAttribute"/>, lists of those, and records declared beside the action. Anything else stops the server from starting, because nobody would
/// have looked at what it lets through: a type of the engine, a list of lists, a dictionary, free JSON, an address.
/// </summary>
internal sealed class ArgumentShape
{
    private static readonly Type[] Numbers = { typeof(int), typeof(long), typeof(double) };

    private readonly List<Field> _fields = new();

    private ArgumentShape()
    {
    }

    private sealed record Field(string Name, Func<object, object?> Get, RangeAttribute? Range, MinLengthAttribute? Least, MaxLengthAttribute? Most, RegularExpressionAttribute? Form, ArgumentShape? Record);

    /// <summary>The roles of the paths in the arguments, at any depth.</summary>
    public IReadOnlySet<PathRole> Paths { get; private init; } = new HashSet<PathRole>();

    /// <param name="action">For the error.</param>
    public static ArgumentShape Of(string action, Type args)
    {
        var paths = new HashSet<PathRole>();
        var shape = new ArgumentShape { Paths = paths };
        Fill(shape, action, args, args.Assembly, new Dictionary<Type, ArgumentShape> { [args] = shape }, paths);
        return shape;
    }

    /// <summary>Checks the numbers, lists and texts that have limits, and that nothing is written over unless the call says so. The gate checked the paths when they were read.</summary>
    public void Check(object args, bool overwrites)
    {
        foreach (var field in _fields)
        {
            if (field.Get(args) is not { } value)
            {
                continue;
            }

            if (field.Least is { } least && !least.IsValid(value))
            {
                throw AgentException.Say("too-few-values", ("name", field.Name), ("min", least.Length));
            }

            if (field.Most is { } most && !most.IsValid(value))
            {
                throw AgentException.Say("too-many-values", ("name", field.Name), ("max", most.Length));
            }

            foreach (var one in value is IEnumerable many and not string ? many.Cast<object?>() : new[] { value })
            {
                if (one is null)
                {
                    throw AgentException.Say("empty-value", ("name", field.Name));
                }

                if (field.Range is { } range && !IsWithin(range, one))
                {
                    throw AgentException.Say("out-of-range", ("name", field.Name), ("min", range.Minimum), ("max", range.Maximum));
                }

                if (field.Form is { } form && !form.IsValid(one))
                {
                    throw AgentException.Say("wrong-form", ("name", field.Name), ("pattern", form.Pattern));
                }

                if (!overwrites && one is CheckedPath { Role: PathRole.OutputFile } path && File.Exists(path))
                {
                    throw AgentException.Say("already-exists", ("path", path));
                }

                field.Record?.Check(one, overwrites);
            }
        }
    }

    /// <summary>The attribute itself turns the number into the type of its limits: it rounds a fraction, and fails with one that is too big for it.</summary>
    private static bool IsWithin(RangeAttribute range, object value)
    {
        var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return number >= Convert.ToDouble(range.Minimum, CultureInfo.InvariantCulture) && number <= Convert.ToDouble(range.Maximum, CultureInfo.InvariantCulture);
    }

    private static void Fill(ArgumentShape shape, string action, Type type, Assembly home, Dictionary<Type, ArgumentShape> known, HashSet<PathRole> paths)
    {
        // what the serializer says it fills, so that nothing it fills is missed
        var info = AgentJson.Options.GetTypeInfo(type);
        if (info.Kind != JsonTypeInfoKind.Object || info.PolymorphismOptions is not null)
        {
            throw Refuse(action, type.Name, "is not a plain record");
        }

        foreach (var property in info.Properties)
        {
            var attributes = property.AttributeProvider;
            var name = $"{type.Name}.{property.Name}";
            var leaf = ElementOf(property.PropertyType) ?? property.PropertyType;
            leaf = Nullable.GetUnderlyingType(leaf) ?? leaf;
            var path = Attribute<AgentPathAttribute>(attributes);
            var isText = Attribute<AgentTextAttribute>(attributes) is not null;
            if (property.IsExtensionData || property.CustomConverter is not null || Attribute<JsonConverterAttribute>(attributes) is not null)
            {
                throw Refuse(action, name, "reads its own JSON");
            }

            if ((leaf == typeof(string)) != isText)
            {
                throw Refuse(action, name, isText ? "is marked [AgentText] and is not a text" : "is a text: mark it [AgentText], or make it a CheckedPath with [AgentPath] if it is a path");
            }

            if ((leaf == typeof(CheckedPath)) != path is not null)
            {
                throw Refuse(action, name, path is null ? "is a path: say which with [AgentPath]" : "is marked [AgentPath] and is not a CheckedPath");
            }

            ArgumentShape? record = null;
            if (path is not null)
            {
                paths.Add(path.Role);
            }
            else if (!isText && leaf != typeof(bool) && !leaf.IsEnum && !Numbers.Contains(leaf))
            {
                // the assembly of the action, or this one, which has the arguments that all share
                if ((leaf.Assembly != home && leaf.Assembly != typeof(ArgumentShape).Assembly) || typeof(IEnumerable).IsAssignableFrom(leaf))
                {
                    throw Refuse(action, name, $"is a {leaf.Name}, which the agent cannot give: declare a record with the fields it needs");
                }

                if (!known.TryGetValue(leaf, out record))
                {
                    known[leaf] = record = new ArgumentShape();
                    Fill(record, action, leaf, home, known, paths);
                }
            }

            shape._fields.Add(new Field(property.Name, property.Get ?? throw Refuse(action, name, "cannot be read back, so nobody could check it"), Attribute<RangeAttribute>(attributes), Attribute<MinLengthAttribute>(attributes), Attribute<MaxLengthAttribute>(attributes), Attribute<RegularExpressionAttribute>(attributes), record));
        }
    }

    /// <summary>What a list has, when it is one of the plain lists. Another collection stays as it is, and is refused.</summary>
    private static Type? ElementOf(Type type)
    {
        return type.IsArray ? type.GetElementType()
            : type.IsGenericType && type.GetGenericTypeDefinition() is var generic && (generic == typeof(IReadOnlyList<>) || generic == typeof(List<>)) ? type.GetGenericArguments()[0]
            : null;
    }

    private static T? Attribute<T>(ICustomAttributeProvider? provider)
        where T : Attribute
    {
        return provider?.GetCustomAttributes(typeof(T), true).OfType<T>().FirstOrDefault();
    }

    private static InvalidOperationException Refuse(string action, string name, string why)
    {
        return new InvalidOperationException($"{action}: '{name}' {why}.");
    }
}

/// <summary>Reads the paths of the arguments, wherever they are, through the gate.</summary>
internal static class CheckedPaths
{
    /// <summary>The options that read the arguments of an action: the same shapes, with the gate in every property marked <see cref="AgentPathAttribute"/>.</summary>
    public static JsonSerializerOptions Through(PathGate gate)
    {
        return new JsonSerializerOptions(AgentJson.Options)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver
            {
                Modifiers =
                {
                    info =>
                    {
                        foreach (var property in info.Properties)
                        {
                            if (property.AttributeProvider?.GetCustomAttributes(typeof(AgentPathAttribute), true).FirstOrDefault() is AgentPathAttribute path)
                            {
                                property.CustomConverter = property.PropertyType == typeof(CheckedPath) ? new One(gate, path) : new Many(gate, path);
                            }
                        }
                    },
                },
            },
        };
    }

    private sealed class One(PathGate gate, AgentPathAttribute path) : JsonConverter<CheckedPath>
    {
        public override CheckedPath? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType == JsonTokenType.String ? gate.Check(path.Role, reader.GetString()!, path.Extension) : throw new JsonException("A path is a text.");
        }

        public override void Write(Utf8JsonWriter writer, CheckedPath value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.Value);
        }
    }

    private sealed class Many(PathGate gate, AgentPathAttribute path) : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert)
        {
            return true;
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            var list = typeof(List<>).MakeGenericType(typeof(CheckedPath));
            return typeToConvert.IsArray ? new Listed<CheckedPath[]>(gate, path, l => l.ToArray())
                : typeToConvert == list ? new Listed<List<CheckedPath>>(gate, path, l => l)
                : new Listed<IReadOnlyList<CheckedPath>>(gate, path, l => l);
        }
    }

    private sealed class Listed<T>(PathGate gate, AgentPathAttribute path, Func<List<CheckedPath>, T> make) : JsonConverter<T>
        where T : class, IEnumerable<CheckedPath>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var texts = JsonSerializer.Deserialize<List<string?>>(ref reader, options) ?? throw new JsonException("A list of paths is needed.");
            return make(texts.Select(t => gate.Check(path.Role, t ?? throw new JsonException("A path is a text."), path.Extension)).ToList());
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            JsonSerializer.Serialize(writer, value.Select(p => p.Value), options);
        }
    }
}
