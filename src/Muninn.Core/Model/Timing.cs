using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Muninn.Core.Model;

/// <summary>"auto" or a number of seconds. In JSON it is the string <c>"auto"</c> or a plain number.</summary>
[JsonConverter(typeof(TimeSettingConverter))]
public sealed record TimeSetting
{
    public static readonly TimeSetting Auto = new();

    /// <summary>Fixed seconds, or null for automatic.</summary>
    public double? Seconds { get; init; }

    [JsonIgnore]
    public bool IsAuto => Seconds is null;

    public static TimeSetting Fixed(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Seconds must be a finite number of zero or more.");
        }

        return new TimeSetting { Seconds = seconds };
    }

    /// <summary>Parses "auto" (any case) or a number with a dot or a comma as decimal separator.</summary>
    public static TimeSetting Parse(string text)
    {
        var t = text.Trim();
        if (t.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return Auto;
        }

        if (double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return Fixed(value);
        }

        throw new FormatException($"'{text}' is neither 'auto' nor a number of seconds.");
    }

    public override string ToString()
    {
        return Seconds is { } s ? s.ToString("0.###", CultureInfo.InvariantCulture) : "auto";
    }
}

public sealed class TimeSettingConverter : JsonConverter<TimeSetting>
{
    public override TimeSetting Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number => TimeSetting.Fixed(reader.GetDouble()),
            JsonTokenType.String => TimeSetting.Parse(reader.GetString() ?? "auto"),
            JsonTokenType.Null => TimeSetting.Auto,
            _ => throw new JsonException("Expected \"auto\" or a number of seconds."),
        };
    }

    public override void Write(Utf8JsonWriter writer, TimeSetting value, JsonSerializerOptions options)
    {
        if (value.Seconds is { } s)
        {
            writer.WriteNumberValue(s);
        }
        else
        {
            writer.WriteStringValue("auto");
        }
    }
}

/// <summary>
/// Film-level timing: how long a photo stays on screen and how long a transition lasts. Both default to automatic
/// (fitted to the music). A clip with <c>durationLocked</c> and a transition with <c>locked</c> keep their own values on top of this.
/// </summary>
public sealed record Timing
{
    /// <summary>"auto" (fit to the music, cut on bars) or fixed seconds per photo. Videos keep their own length.</summary>
    public TimeSetting PhotoSeconds { get; init; } = TimeSetting.Auto;

    /// <summary>Fixed photo time only: nudge every cut to the nearest beat / downbeat so it still feels musical.</summary>
    public bool SnapToBeat { get; init; } = true;

    /// <summary>"auto" (style and tempo) or fixed seconds (0 = hard cut), never more than half of the shorter adjacent clip.</summary>
    public TimeSetting TransitionSeconds { get; init; } = TimeSetting.Auto;

    [JsonIgnore]
    public double? FixedPhoto => PhotoSeconds.Seconds is { } s && s > 0 ? s : null;
}
