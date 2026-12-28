namespace Muninn.Server.Mcp.Areas;

public sealed record TextOptions(IReadOnlyList<TemplateView> Templates, IReadOnlyList<string> ForCaptions, IReadOnlyList<string> ForCredits, IReadOnlyList<FontView> Fonts, IReadOnlyList<string> Positions);

public sealed record TemplateView(string Id, string Name, string Group, string Kind, string? Example, double Seconds);

public sealed record FontView(string Family, string Name, IReadOnlyList<int> Weights, bool Italic);

/// <param name="OfScenesTakenOut">Texts that nobody sees, for the scene they are on is not in the film.</param>
public sealed record TextsView(IReadOnlyList<TextView> Texts, AutomaticView? Automatic = null, IReadOnlyList<ChapterView>? Chapters = null, IReadOnlyList<string>? OfScenesTakenOut = null);

public sealed record TextView
{
    public required string Text { get; init; }

    public ToldView? Words { get; init; }

    public string? Automatic { get; init; }

    public bool? ChangedByHand { get; init; }

    public string? Template { get; init; }

    public string? Scene { get; init; }

    public double? Start { get; init; }

    public double? AtFilmSecond { get; init; }

    public bool? AtTheEnd { get; init; }

    public double? Seconds { get; init; }

    public string? Font { get; init; }

    public int? Weight { get; init; }

    public double? Size { get; init; }

    public string? Color { get; init; }

    public double? X { get; init; }

    public double? Y { get; init; }

    public string? Align { get; init; }

    public FollowsView? Follows { get; init; }

    public double? Opacity { get; init; }

    public bool? Uppercase { get; init; }

    public bool? Italic { get; init; }

    public double? Tracking { get; init; }

    public double? LineHeight { get; init; }

    public double? Outline { get; init; }

    public double? Shadow { get; init; }

    public double? BoxOpacity { get; init; }

    public double? Scrim { get; init; }

    public double? MaxWidth { get; init; }

    public bool? Box { get; init; }

    public bool? Bar { get; init; }

    public string? In { get; init; }

    public double? InSeconds { get; init; }

    public string? Out { get; init; }

    public double? OutSeconds { get; init; }

    public string? Emphasis { get; init; }

    public string? Easing { get; init; }
}

/// <summary>What a text or a layer follows.</summary>
public sealed record FollowsView(string Scene, string How);

public sealed record AutomaticView(bool Captions, string CaptionTemplate, CreditsView Credits);

public sealed record CreditsView(bool Enabled, string Template, ToldView? Closing, bool ShowMusic, IReadOnlyList<ToldView> Lines);

public sealed record ChapterView(int Chapter, PlaceText? Title, double AtFilmSecond);

/// <summary>Words proposed for a scene, a chapter or a film, and the template that suits them. They are made of its places.</summary>
public sealed record IdeaView(PlaceText Text, string Template);
