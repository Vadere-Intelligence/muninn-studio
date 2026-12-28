namespace Muninn.Server.Mcp.Areas;

/// <summary>What <c>look.set</c> and the other actions of the photo editor take by name.</summary>
public sealed record LookOptions(
    IReadOnlyList<ChoiceView> Filters,
    IReadOnlyList<ChoiceView> Leaks,
    IReadOnlyList<ChoiceView> Frames,
    IReadOnlyList<ImageEffectView> ImageEffects,
    IReadOnlyList<CurveChoiceView> Curves,
    IReadOnlyList<string> CropRatios,
    IReadOnlyList<RangeView> MaskAdjustments);

public sealed record ImageEffectView(string Id, string Name, string Family, double Amount);

public sealed record CurveChoiceView(string Id, string Name, IReadOnlyList<PointView> Points);

public sealed record RangeView(string Name, double Min, double Max);

/// <summary>The look of a scene, or only that of the film.</summary>
public sealed record SceneLookView
{
    public string? Scene { get; init; }

    public string? Kind { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    public LookView? Look { get; init; }

    public LookView? Film { get; init; }

    public HistoryView? History { get; init; }

    public IReadOnlyList<string>? CanCopy { get; init; }
}

public sealed record HistoryView(int Applied, IReadOnlyList<HistoryStepView> Steps);

public sealed record HistoryStepView(int Step, string What, string? At);

/// <summary>A look in the names of <c>look.set</c>. The selections of the AI are thousands of characters: only that they are there is told.</summary>
public sealed record LookView
{
    public double? Exposure { get; init; }

    public double? Brightness { get; init; }

    public double? Contrast { get; init; }

    public double? Highlights { get; init; }

    public double? Shadows { get; init; }

    public double? Saturation { get; init; }

    public double? Vibrance { get; init; }

    public double? Warmth { get; init; }

    public double? Tint { get; init; }

    public double? Clarity { get; init; }

    public double? Texture { get; init; }

    public double? Sharpen { get; init; }

    public double? Dehaze { get; init; }

    public double? Denoise { get; init; }

    public double? Vignette { get; init; }

    public double? Grain { get; init; }

    public double? Glow { get; init; }

    public double? Blur { get; init; }

    public string? Filter { get; init; }

    public double? Intensity { get; init; }

    public string? Lut { get; init; }

    public double? LutIntensity { get; init; }

    public CurveView? Curve { get; init; }

    public MixerView? Mixer { get; init; }

    public WheelsView? Wheels { get; init; }

    public string? Leak { get; init; }

    public double? LeakAmount { get; init; }

    public string? ImageEffect { get; init; }

    public double? ImageEffectAmount { get; init; }

    public FrameView? Frame { get; init; }

    public BoxView? Crop { get; init; }

    public double? Rotate { get; init; }

    public double? Straighten { get; init; }

    public PerspectiveView? Perspective { get; init; }

    public string? Upscale { get; init; }

    public string? Restore { get; init; }

    public double? RestoreAmount { get; init; }

    public bool? Colorize { get; init; }

    public double? ColorizeAmount { get; init; }

    public string? ArtStyle { get; init; }

    public double? ArtStyleAmount { get; init; }

    public IReadOnlyList<MaskView>? Masks { get; init; }

    public IReadOnlyList<RedEyeView>? RedEye { get; init; }

    public IReadOnlyList<StrokeView>? Strokes { get; init; }

    public IReadOnlyList<RemovalView>? Removals { get; init; }

    public PortraitView? Portrait { get; init; }

    public BackgroundView? BackgroundBlur { get; init; }
}

public sealed record CurveView(IReadOnlyList<PointView>? Master = null, IReadOnlyList<PointView>? Red = null, IReadOnlyList<PointView>? Green = null, IReadOnlyList<PointView>? Blue = null);

public sealed record MixerView
{
    public ShiftView? Red { get; init; }

    public ShiftView? Orange { get; init; }

    public ShiftView? Yellow { get; init; }

    public ShiftView? Green { get; init; }

    public ShiftView? Aqua { get; init; }

    public ShiftView? Blue { get; init; }

    public ShiftView? Purple { get; init; }

    public ShiftView? Magenta { get; init; }
}

public sealed record ShiftView(double? Hue = null, double? Saturation = null, double? Luminance = null);

public sealed record WheelsView
{
    public ShiftView? Shadows { get; init; }

    public ShiftView? Midtones { get; init; }

    public ShiftView? Highlights { get; init; }

    public ShiftView? Global { get; init; }

    public double? Blending { get; init; }

    public double? Balance { get; init; }
}

public sealed record FrameView(string Style, string? Color = null, double? Size = null);

public sealed record PerspectiveView(double? Vertical = null, double? Horizontal = null, double? Distortion = null);

public sealed record MaskView
{
    public int Mask { get; init; }

    public string? Kind { get; init; }

    public bool? Enabled { get; init; }

    public bool? Invert { get; init; }

    public PointView? From { get; init; }

    public PointView? To { get; init; }

    public PointView? Center { get; init; }

    public PointView? Radius { get; init; }

    public double? Angle { get; init; }

    public double? Feather { get; init; }

    public int? Strokes { get; init; }

    public AdjustView? Adjust { get; init; }
}

public sealed record AdjustView
{
    public double? Exposure { get; init; }

    public double? Contrast { get; init; }

    public double? Highlights { get; init; }

    public double? Shadows { get; init; }

    public double? Warmth { get; init; }

    public double? Tint { get; init; }

    public double? Saturation { get; init; }

    public double? Clarity { get; init; }

    public double? Sharpen { get; init; }

    public double? Dehaze { get; init; }
}

public sealed record RedEyeView(double X, double Y, double Radius);

public sealed record StrokeView
{
    public int Stroke { get; init; }

    public string? Kind { get; init; }

    public bool? Enabled { get; init; }

    public PointView? At { get; init; }

    public int? Points { get; init; }

    public double? Radius { get; init; }

    public PointView? Source { get; init; }
}

public sealed record RemovalView
{
    public int Removal { get; init; }

    public bool? Enabled { get; init; }

    public BoxView? Box { get; init; }

    public PointView? At { get; init; }

    public string? Quality { get; init; }
}

public sealed record PortraitView
{
    public bool? Enabled { get; init; }

    public double? Amount { get; init; }

    public double? Skin { get; init; }

    public double? Eyes { get; init; }

    public double? Teeth { get; init; }

    public IReadOnlyList<PointView>? ChosenFacesAt { get; init; }

    public IReadOnlyList<int>? ChosenFaces { get; init; }
}

public sealed record BackgroundView(double Amount, double Softness, double Bloom);

/// <summary>An art style, and whether its model is installed.</summary>
public sealed record ArtStyleView(string Id, string Label, string Hint, bool Available);
