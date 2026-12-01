namespace Muninn.Core.Model;

/// <summary>Look of the offline travel map.</summary>
public static class MapStyles
{
    public const string Classic = "classic";
    public const string Dark = "dark";
    public const string Vintage = "vintage";
    public static readonly string[] All = { Classic, Dark, Vintage };
}

/// <summary>What travels along the route.</summary>
public static class MapTransports
{
    public const string Car = "car";
    public const string Plane = "plane";
    public const string Walk = "walk";
    public const string Train = "train";
    public const string Boat = "boat";
    public const string Dot = "dot";
    public static readonly string[] All = { Car, Plane, Walk, Train, Boat, Dot };
}

/// <summary>One place on the route of a travel map.</summary>
public sealed record MapStop
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required double Lat { get; init; }
    public required double Lon { get; init; }

    /// <summary>Photos that were taken here (informative).</summary>
    public int Photos { get; init; }

    /// <summary>The label is drawn.</summary>
    public bool ShowLabel { get; init; } = true;
}

/// <summary>
/// A travel map shown as a scene of the film (<see cref="ClipKind.Map"/>): an animated line that goes from stop to stop in the given order with a
/// moving marker. Drawn from bundled offline data by default; photo coordinates never leave the machine.
/// </summary>
public sealed record MapSpec
{
    public List<MapStop> Stops { get; init; } = new();
    public string Style { get; init; } = MapStyles.Classic;
    public string Transport { get; init; } = MapTransports.Car;

    /// <summary>Optional heading over the map ("Nuestro viaje").</summary>
    public string? Title { get; init; }

    /// <summary>Only with the project's explicit opt-in: ask an online map service for the tiles of the map area (see <see cref="MapSettings.OnlineTiles"/>).</summary>
    public bool Online { get; init; }

    /// <summary>The map was suggested and added by Muninn (refreshed when the places change) as opposed to added by hand.</summary>
    public bool Auto { get; init; }
}

/// <summary>Film-level map settings.</summary>
public sealed record MapSettings
{
    /// <summary><c>auto</c> adds a map at the start when the film has places far apart; <c>off</c> never does.</summary>
    public string Mode { get; init; } = "off";
    public string Style { get; init; } = MapStyles.Classic;
    public string Transport { get; init; } = MapTransports.Car;

    /// <summary>Opt-in (per project): detailed map from an online tile service. Off by default; the map area (not the photos) is requested from the provider.</summary>
    public bool OnlineTiles { get; init; }
}
