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
    /// <summary>A number of zero or more, or "auto". A value that is neither (a negative number, a word, a hand-edited file) reads as "auto" instead of making the whole project unreadable.</summary>
    public override TimeSetting Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.TryGetDouble(out var seconds) && double.IsFinite(seconds) && seconds >= 0 ? TimeSetting.Fixed(seconds) : TimeSetting.Auto;
            case JsonTokenType.String:
                var text = (reader.GetString() ?? "auto").Trim();
                return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) && parsed >= 0
                    ? TimeSetting.Fixed(parsed)
                    : TimeSetting.Auto;
            case JsonTokenType.Null:
                return TimeSetting.Auto;
            default:
                throw new JsonException("Expected \"auto\" or a number of seconds.");
        }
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

    /// <summary>
    /// «Ajustar a la música»: while on, the film is exactly as long as its music (the playlist as played) and the pictures follow the music
    /// (the music is never trimmed to the pictures). Every edit is fitted again from the clips' <c>fitWeight</c>s. Off: the times stay as they are.
    /// </summary>
    public bool FitToMusic { get; init; }

    /// <summary>What the fit stretches or shrinks: <c>both</c> (photos and transitions, default), <c>photos</c> or <c>transitions</c>. Videos never change.</summary>
    public string FitScope { get; init; } = FitScopes.Both;

    /// <summary>Factor the fit last applied to the photos (visible seconds = <c>fitWeight</c> x factor). Used to turn a time typed by hand back into a weight. Null when the fit is off.</summary>
    public double? FitFactor { get; init; }

    /// <summary>Factor the fit last applied to the transitions. Null when the fit is off.</summary>
    public double? FitTransitionFactor { get; init; }

    /// <summary>
    /// Written by the engine after every fit: a signature of what the fit depended on (see <c>Retimer.FitSignature</c>: the timing settings, the playlist, the scenes and their order,
    /// the hand-set lengths and the lengths of the videos). While it still matches, the film counts as fitted to its music even with <see cref="FitToMusic"/> off
    /// (a one-off fit, or the mode turned off): ordinary edits keep the fitted times and the whole playlist. Null = never fitted, or the fit was undone by a change.
    /// </summary>
    public string? FitStamp { get; init; }

    /// <summary>
    /// Written by the engine with a fit: whether the mode or a one-off fit made it, and the photo and transition times that were set then (<c>once|auto|auto</c>).
    /// A change of songs keeps a one-off fit while those times are the same; it never brings back a mode that was turned off. Null = fitted by an older version.
    /// </summary>
    public string? FitSettings { get; init; }

    [JsonIgnore]
    public double? FixedPhoto => PhotoSeconds.Seconds is { } s && s > 0 ? s : null;
}

/// <summary>Values of <see cref="Timing.FitScope"/>.</summary>
public static class FitScopes
{
    public const string Both = "both";
    public const string Photos = "photos";
    public const string Transitions = "transitions";

    /// <summary>Unknown or empty values fall back to <see cref="Both"/>.</summary>
    public static string Normalize(string? scope)
    {
        return scope?.Trim().ToLowerInvariant() switch
        {
            Photos => Photos,
            Transitions => Transitions,
            _ => Both,
        };
    }
}
