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
    public const string Van = "van";
    public const string Motorbike = "motorbike";
    public const string Motorhome = "motorhome";
    public const string Bike = "bike";
    public const string Bus = "bus";
    public const string Helicopter = "helicopter";
    public const string Classic = "classic";
    public const string Suv = "suv";
    public const string Cruise = "cruise";
    public static readonly string[] All = { Car, Plane, Walk, Train, Boat, Dot, Van, Motorbike, Motorhome, Bike, Bus, Helicopter, Classic, Suv, Cruise };

    /// <summary>Vehicles that fly or sail straight between two stops even when the film has a GPX track.</summary>
    public static bool LeavesTheTrack(string transport)
    {
        return transport is Plane or Helicopter;
    }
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

    /// <summary>Colour of the vehicle, <c>#rrggbb</c>. Null = the style's own.</summary>
    public string? Color { get; init; }

    /// <summary>Vehicle of each leg (stop i to stop i + 1). A missing, null or empty entry uses <see cref="Transport"/>.</summary>
    public List<string?>? Vehicles { get; init; }

    /// <summary>A real GPS track (simplified) the route follows between the stops: <c>[lat, lon]</c> or <c>[lat, lon, unixSeconds]</c>.</summary>
    public List<double[]>? Track { get; init; }

    /// <summary>The vehicle of leg <paramref name="leg"/>.</summary>
    public string VehicleOf(int leg)
    {
        return Vehicles is not null && leg >= 0 && leg < Vehicles.Count && !string.IsNullOrEmpty(Vehicles[leg]) ? Vehicles[leg]! : Transport;
    }
}

/// <summary>Where a small map is drawn on a photo or video.</summary>
public static class MiniMapCorners
{
    public const string TopLeft = "tl";
    public const string TopRight = "tr";
    public const string BottomLeft = "bl";
    public const string BottomRight = "br";
    public static readonly string[] All = { TopLeft, TopRight, BottomLeft, BottomRight };
}

/// <summary>Corner inset on a photo or video that shows where on the GPX track it was taken.</summary>
public sealed record MiniMapSpec
{
    public string Corner { get; init; } = MiniMapCorners.BottomRight;
}

/// <summary>Film-level map settings.</summary>
public sealed record MapSettings
{
    /// <summary><c>auto</c> adds a map at the start when the film has places far apart; <c>off</c> never does.</summary>
    public string Mode { get; init; } = "off";
    public string Style { get; init; } = MapStyles.Classic;
    public string Transport { get; init; } = MapTransports.Car;

    /// <summary>Colour of the vehicle (<c>#rrggbb</c>); null = the style's own.</summary>
    public string? Color { get; init; }

    /// <summary>The GPS track loaded for this film (GPX): maps follow it and photos are placed on it by time.</summary>
    public List<double[]>? Track { get; init; }

    /// <summary>Opt-in (per project): detailed map from an online tile service. Off by default; the map area (not the photos) is requested from the provider.</summary>
    public bool OnlineTiles { get; init; }
}
