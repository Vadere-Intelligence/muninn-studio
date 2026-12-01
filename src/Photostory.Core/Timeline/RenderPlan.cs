using System.Text.Json;
using Photostory.Core.Model;

namespace Photostory.Core.Timeline;

/// <summary>
/// Everything the GPU renderer needs to produce a film, frame by frame. This JSON is the contract with
/// renderer/ (TypeScript): the renderer contains no montage logic, it only plays this plan.
/// </summary>
public sealed record RenderPlan
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public required string FilmId { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required Fps Fps { get; init; }
    public required int TotalFrames { get; init; }
    public required double Duration { get; init; }

    /// <summary>Frames of fade from black at the start / to black at the end.</summary>
    public int FadeInFrames { get; init; }
    public int FadeOutFrames { get; init; }

    /// <summary>Visual track in play order. Clips overlap only during transitions.</summary>
    public List<PlanClip> Clips { get; init; } = new();
    public List<PlanTransition> Transitions { get; init; } = new();
    public List<PlanTitle> Titles { get; init; } = new();
}

public sealed record PlanClip
{
    public required string Id { get; init; }
    public required ClipKind Kind { get; init; }

    /// <summary>Normalised asset: oriented PNG for photos; for videos an SDR file at output fps holding exactly <see cref="Frames"/> frames.</summary>
    public required string Asset { get; init; }
    public required int AssetWidth { get; init; }
    public required int AssetHeight { get; init; }

    /// <summary>First frame (inclusive) and number of frames this clip is visible.</summary>
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public required FitMode Fit { get; init; }
    public KenBurns? KenBurns { get; init; }

    /// <summary>Set on the opening slide: <see cref="Asset"/> is only its blurred, darkened backdrop (empty = plain dark) and this is the text on top.</summary>
    public PlanIntro? Intro { get; init; }
}

public sealed record PlanIntro
{
    public string? Place { get; init; }
    public string? Date { get; init; }
}

public sealed record PlanTransition
{
    public required string FromClip { get; init; }
    public required string ToClip { get; init; }

    /// <summary>The transition covers [StartFrame, StartFrame + Frames). Progress at frame f is (f - StartFrame + 0.5) / Frames.</summary>
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public required string Name { get; init; }
    public Dictionary<string, JsonElement> Params { get; init; } = new();
}

public sealed record PlanTitle
{
    public required string Text { get; init; }
    public required int StartFrame { get; init; }
    public required int Frames { get; init; }
    public int FadeFrames { get; init; }
}

public sealed record LayerState(string ClipId, int LocalFrame);

/// <summary>What is on screen at one output frame (used by tests; the renderer implements the same logic in TypeScript).</summary>
public sealed record FrameState(IReadOnlyList<LayerState> Layers, PlanTransition? Transition, double Progress, double Fade);
