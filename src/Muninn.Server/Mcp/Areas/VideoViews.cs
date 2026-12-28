namespace Muninn.Server.Mcp.Areas;

public sealed record VideoOptions(SpeedsView Speeds, IReadOnlyList<RampView> Ramps, IReadOnlyList<SoundChoiceView> Sound);

public sealed record SpeedsView(IReadOnlyList<double> Stops, double Min, double Max);

public sealed record RampView(string Id, string Name, IReadOnlyList<SpeedKeyView> Keys);

public sealed record SpeedKeyView(double At, double Speed);

public sealed record SoundChoiceView(string Id, SoundLevelsView Levels);

public sealed record SoundLevelsView(double Voices, double Music, double Noise);

public sealed record VideoView
{
    public string? Scene { get; init; }

    public string? Kind { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    public double? Seconds { get; init; }

    public double? VisibleSeconds { get; init; }

    public double? StartsInFile { get; init; }

    public double? Speed { get; init; }

    public string? Ramp { get; init; }

    public IReadOnlyList<SpeedKeyView>? RampKeys { get; init; }

    public bool? Reverse { get; init; }

    public bool? Freeze { get; init; }

    public string? SlowQuality { get; init; }

    public string? Stabilize { get; init; }

    public string? Denoise { get; init; }

    public double? TurnedDegrees { get; init; }

    public bool? FlipHorizontal { get; init; }

    public bool? FlipVertical { get; init; }

    public VideoSoundView? Sound { get; init; }

    public FacesView? Faces { get; init; }

    public IReadOnlyList<InnerChapterView>? Chapters { get; init; }

    public IReadOnlyList<VideoRemovalView>? Removals { get; init; }

    public IReadOnlyList<FollowerView>? FollowedBy { get; init; }
}

public sealed record VideoSoundView(bool Has, bool Heard, SoundLevelsView Levels);

/// <summary>How a scene hides faces: only where they are and when, nothing that says who they are.</summary>
public sealed record FacesView
{
    public bool? Enabled { get; init; }

    public string? Style { get; init; }

    public double? Strength { get; init; }

    public double? Margin { get; init; }

    public string? Scope { get; init; }

    public bool? Searched { get; init; }

    public IReadOnlyList<PersonView>? People { get; init; }

    public IReadOnlyList<FaceView>? Faces { get; init; }
}

public sealed record PersonView(int Person, bool Chosen, int Sightings);

public sealed record FaceView
{
    public int Face { get; init; }

    public int? Person { get; init; }

    public bool? ByHand { get; init; }

    public bool? Hidden { get; init; }

    public double? From { get; init; }

    public double? To { get; init; }

    public BoxView? Box { get; init; }
}

/// <summary>A chapter is often named after its place.</summary>
public sealed record InnerChapterView(int Chapter, PlaceText? Title, double? At);

public sealed record VideoRemovalView
{
    public int Removal { get; init; }

    public bool? Enabled { get; init; }

    public IReadOnlyList<double?>? MarkedAt { get; init; }

    public double? Grow { get; init; }
}

public sealed record FollowerView(string? Text = null, string? Layer = null, string? How = null);
