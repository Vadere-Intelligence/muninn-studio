namespace Muninn.Server.Mcp.Areas;

public sealed record MapOptions(IReadOnlyList<ChoiceView> Vehicles, IReadOnlyList<ChoiceView> Colors);

/// <summary>The maps of a film. Places are told by number and by the scenes taken there; their names, only if the person allows them, and where they are, never.</summary>
public sealed record MapsView(bool Automatic, bool Online, bool RouteLoaded, IReadOnlyList<MapSceneView> Maps, IReadOnlyList<FilmPlaceView> Places, IReadOnlyList<MiniMapView> Corners);

public sealed record MapSceneView
{
    public required string Scene { get; init; }

    public bool RefreshedByItself { get; init; }

    public PlaceText? Title { get; init; }

    public string? Style { get; init; }

    public string? Vehicle { get; init; }

    public string? Color { get; init; }

    public double Seconds { get; init; }

    public bool LengthHeld { get; init; }

    public bool FollowsTheRoute { get; init; }

    public IReadOnlyList<MapStopView>? Stops { get; init; }

    public IReadOnlyList<int>? CanAdd { get; init; }
}

public sealed record MapStopView(int Stop, PlaceText? Label, IReadOnlyList<string> Scenes, string? VehicleFromHere = null);

public sealed record FilmPlaceView(int Place, PlaceText? Label, int Photos, IReadOnlyList<string> Scenes);

public sealed record MiniMapView(string Scene, string? Corner);
