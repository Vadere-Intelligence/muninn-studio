namespace Muninn.Server.Mcp.Areas;

public sealed record LayerOptions(IReadOnlyList<StickerView> Stickers, IReadOnlyList<ParticleChoiceView> Particles, IReadOnlyList<CollageChoiceView> Collages);

public sealed record StickerView(string Id, string Name, string Group);

public sealed record ParticleChoiceView(string Id, string Name, double Density);

public sealed record CollageChoiceView(string Id, string Name, int Photos);

/// <param name="OfScenesTakenOut">Layers that nobody sees, for the scene they are on is not in the film.</param>
public sealed record LayersView(IReadOnlyList<LayerView> Layers, IReadOnlyList<CollageView> Collages, IReadOnlyList<string>? OfScenesTakenOut = null);

/// <summary>A layer in the names of <c>layer.set</c>, from the back to the front.</summary>
public sealed record LayerView
{
    public required string Layer { get; init; }

    public required string Kind { get; init; }

    public required string Name { get; init; }

    public int Height { get; init; }

    public string? File { get; init; }

    public string? Sticker { get; init; }

    public bool? Logo { get; init; }

    public string? Scene { get; init; }

    public double? Start { get; init; }

    public double? AtFilmSecond { get; init; }

    public double? Seconds { get; init; }

    public double? Size { get; init; }

    public double? X { get; init; }

    public double? Y { get; init; }

    public double? Rotation { get; init; }

    public double? Opacity { get; init; }

    public string? Split { get; init; }

    public string? Shape { get; init; }

    public bool? WhiteBorder { get; init; }

    public double? Shadow { get; init; }

    public double? Corners { get; init; }

    public string? Fit { get; init; }

    public double? Zoom { get; init; }

    public double? Feather { get; init; }

    public double? FadeAngle { get; init; }

    public double? FadeFrom { get; init; }

    public string? Blend { get; init; }

    public string? RemoveColor { get; init; }

    public double? ColorTolerance { get; init; }

    public double? ColorSoftness { get; init; }

    public double? ColorSpill { get; init; }

    public bool? HasSound { get; init; }

    public double? Volume { get; init; }

    public string? AudioTrack { get; init; }

    public string? BlurStyle { get; init; }

    public double? Strength { get; init; }

    public ParticlesView? Particles { get; init; }

    public string? In { get; init; }

    public double? InSeconds { get; init; }

    public string? Out { get; init; }

    public double? OutSeconds { get; init; }

    public string? Idle { get; init; }

    public MoveView? MoveTo { get; init; }

    public FollowsView? Follows { get; init; }
}

public sealed record ParticlesView(string Style, double Density, double Speed, double Size, string? Color = null);

public sealed record MoveView(double? X = null, double? Y = null, double? Size = null, double? Rotation = null);

public sealed record CollageView
{
    public required string Scene { get; init; }

    public required string Template { get; init; }

    public required IReadOnlyList<string> Files { get; init; }

    public double Gap { get; init; }

    public double Corners { get; init; }

    public string? Background { get; init; }

    public string? Entrance { get; init; }

    public double Stagger { get; init; }

    public double Motion { get; init; }

    public double Seconds { get; init; }

    public bool LengthHeld { get; init; }
}
