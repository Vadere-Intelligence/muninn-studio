using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The photo editor: filters, light, colour, local adjustments, crop, retouching and its history. The rules are in <c>app/src/agent/lookRules.ts</c>.</summary>
internal static class LookArea
{
    private const string SceneHelp = "The scene, by its id in scene.list (the right photo of a diptych is the id followed by #pair).";
    private const string ScenesHelp = "The scenes to change, by their id in scene.list (the right photo of a diptych is the id followed by #pair).";

    /// <summary>A people selection takes this much more around them (the app's <c>PEOPLE_GROW</c>); anything else, <c>DEFAULT_GROW</c>.</summary>
    private const int PeopleGrow = 12;
    private const int UsualGrow = 6;

    public sealed record ViewArgs : FilmReadArgs
    {
        [Description(SceneHelp + " Without it, the look of the whole film.")]
        [AgentText]
        public string? Scene { get; init; }
    }

    public sealed record SceneReadArgs : FilmReadArgs
    {
        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }
    }

    public enum LookGroup
    {
        All,
        Filter,
        Light,
        Curve,
        Mixer,
        Wheels,
        Masks,
        Effects,
        ImageEffect,
        Frame,
        Lut,
        Crop,
        RedEye,
        Erase,
        Retouch,
        Portrait,
        Backdrop,
        Upscale,
        Restore,
        Colorize,
        ArtStyle,
    }

    public enum Leak
    {
        None,
        Warm,
        Sunset,
        Cool,
        Golden,
        Bokeh,
        BokehGold,
    }

    public enum FrameStyle
    {
        None,
        Thin,
        White,
        Polaroid,
        Rounded,
        Shadow,
    }

    public sealed record FrameArg
    {
        [Description("none takes the frame away.")]
        public FrameStyle? Style { get; init; }

        [Description("Colour of the border as #rrggbb (only thin, white and polaroid have one). Muninn offers white (no colour), #f1e8d4, #9aa1b3 and #111111.")]
        [AgentText]
        [RegularExpression("^#[0-9a-fA-F]{6}$")]
        public string? Color { get; init; }

        [Description("Width of the border, 0 to 1 (0.4 if it is not given).")]
        [Range(0.0, 1.0)]
        public double? Size { get; init; }
    }

    public sealed record CurvePointArg
    {
        [Description("How light it is before: 0 = black, 1 = white.")]
        [Range(0.0, 1.0)]
        public required double X { get; init; }

        [Description("How light it becomes: 0 = black, 1 = white. More than x makes it lighter, less makes it darker.")]
        [Range(0.0, 1.0)]
        public required double Y { get; init; }
    }

    public sealed record CurveArg
    {
        [Description("Points of the curve of all the colours, from the darkest (x 0) to the lightest (x 1). Two or more.")]
        [MinLength(2)]
        public IReadOnlyList<CurvePointArg>? Master { get; init; }

        [Description("The curve of the red only.")]
        [MinLength(2)]
        public IReadOnlyList<CurvePointArg>? Red { get; init; }

        [Description("The curve of the green only.")]
        [MinLength(2)]
        public IReadOnlyList<CurvePointArg>? Green { get; init; }

        [Description("The curve of the blue only.")]
        [MinLength(2)]
        public IReadOnlyList<CurvePointArg>? Blue { get; init; }
    }

    public sealed record BandArg
    {
        [Description("Turns the colour towards its neighbours, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Hue { get; init; }

        [Description("-1 (grey) to 1.")]
        [Range(-1.0, 1.0)]
        public double? Saturation { get; init; }

        [Description("Darker or lighter, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Luminance { get; init; }
    }

    /// <summary>The eight colours of the mixer.</summary>
    public sealed record MixerArg
    {
        public BandArg? Red { get; init; }

        public BandArg? Orange { get; init; }

        public BandArg? Yellow { get; init; }

        public BandArg? Green { get; init; }

        public BandArg? Aqua { get; init; }

        public BandArg? Blue { get; init; }

        public BandArg? Purple { get; init; }

        public BandArg? Magenta { get; init; }
    }

    public sealed record WheelArg
    {
        [Description("The colour it is tinted with, in degrees: 0 red, 120 green, 240 blue.")]
        [Range(0.0, 360.0)]
        public double? Hue { get; init; }

        [Description("How much of that colour, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Saturation { get; init; }

        [Description("Darker or lighter, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Luminance { get; init; }
    }

    public sealed record WheelsArg
    {
        public WheelArg? Shadows { get; init; }

        public WheelArg? Midtones { get; init; }

        public WheelArg? Highlights { get; init; }

        public WheelArg? Global { get; init; }

        [Description("How much the three zones overlap, 0 to 1 (0.5 if it is not given).")]
        [Range(0.0, 1.0)]
        public double? Blending { get; init; }

        [Description("Moves the border between shadows and highlights, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Balance { get; init; }
    }

    public sealed record PerspectiveArg
    {
        [Description("Buildings that lean back or forward, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Vertical { get; init; }

        [Description("A front seen from one side, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Horizontal { get; init; }

        [Description("The bulge of a wide lens, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Distortion { get; init; }
    }

    public sealed record CropArg
    {
        [Range(0.0, 0.92)]
        public required double X { get; init; }

        [Range(0.0, 0.92)]
        public required double Y { get; init; }

        [Range(0.08, 1.0)]
        public required double W { get; init; }

        [Range(0.08, 1.0)]
        public required double H { get; init; }
    }

    public enum CropRatio
    {
        [JsonStringEnumMemberName("16:9")]
        Wide,
        [JsonStringEnumMemberName("4:3")]
        Classic,
        [JsonStringEnumMemberName("3:2")]
        Photo,
        [JsonStringEnumMemberName("1:1")]
        Square,
        [JsonStringEnumMemberName("9:16")]
        Phone,
    }

    public enum Turn
    {
        Right,
        Left,
        Half,
    }

    public enum Upscale
    {
        Auto,
        On,
        Off,
    }

    public enum Restore
    {
        Off,
        Faces,
        Old,
    }

    public enum ArtStyle
    {
        None,
        Mosaic,
        Candy,
        Udnie,
        RainPrincess,
        Pointilism,
    }

    public sealed record SetArgs : FilmEditArgs
    {
        [Description(ScenesHelp + " Each one keeps the rest of its own look. Give this or whole_film.")]
        [AgentText]
        public IReadOnlyList<string>? Scenes { get; init; }

        [Description("Changes the look of the whole film, which adds to that of each scene. Only filter, light, colour, effects, frame and LUT.")]
        public bool? WholeFilm { get; init; }

        [Description("Groups that go back to nothing before the rest is applied. A scene then follows the look of the film again. all takes every change away.")]
        public IReadOnlyList<LookGroup>? Reset { get; init; }

        [Description("A filter of look.options. none: no filter, not even that of the film.")]
        [AgentText]
        public string? Filter { get; init; }

        [Description("Strength of the filter, 0 to 1. Without it a scene keeps the one it had (1 if it had no filter).")]
        [Range(0.0, 1.0)]
        public double? Intensity { get; init; }

        [Description("Light, in stops, -2 to 2. 0 is as it was taken, here and in the values below.")]
        [Range(-2.0, 2.0)]
        public double? Exposure { get; init; }

        [Range(-1.0, 1.0)]
        public double? Brightness { get; init; }

        [Range(-1.0, 1.0)]
        public double? Contrast { get; init; }

        [Description("Only the light parts, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Highlights { get; init; }

        [Description("Only the dark parts, -1 to 1.")]
        [Range(-1.0, 1.0)]
        public double? Shadows { get; init; }

        [Description("-1 is black and white.")]
        [Range(-1.0, 1.0)]
        public double? Saturation { get; init; }

        [Description("Saturation of the dull colours only, which respects the skin.")]
        [Range(-1.0, 1.0)]
        public double? Vibrance { get; init; }

        [Description("-1 bluer, 1 more orange.")]
        [Range(-1.0, 1.0)]
        public double? Warmth { get; init; }

        [Description("-1 greener, 1 more magenta.")]
        [Range(-1.0, 1.0)]
        public double? Tint { get; init; }

        [Description("Contrast of big shapes.")]
        [Range(-1.0, 1.0)]
        public double? Clarity { get; init; }

        [Description("Contrast of small detail.")]
        [Range(-1.0, 1.0)]
        public double? Texture { get; init; }

        [Range(0.0, 1.0)]
        public double? Sharpen { get; init; }

        [Range(0.0, 1.0)]
        public double? Dehaze { get; init; }

        [Range(0.0, 1.0)]
        public double? Denoise { get; init; }

        [Description("Darker corners.")]
        [Range(0.0, 1.0)]
        public double? Vignette { get; init; }

        [Range(0.0, 1.0)]
        public double? Grain { get; init; }

        [Range(0.0, 1.0)]
        public double? Glow { get; init; }

        [Description("Blurs the whole picture. To blur only what is behind the subject, look.background_blur.")]
        [Range(0.0, 1.0)]
        public double? Blur { get; init; }

        [Description("Tone curves. A curve that is a straight line is no curve. look.options has some ready.")]
        public CurveArg? Curve { get; init; }

        [Description("Changes one colour of the picture without touching the others. What is not given stays.")]
        public MixerArg? Mixer { get; init; }

        [Description("Tints the shadows, the midtones, the highlights or everything.")]
        public WheelsArg? Wheels { get; init; }

        [Description("A flash of light over the picture. none: not even that of the film.")]
        public Leak? Leak { get; init; }

        [Description("Strength of the flash, 0 to 1. Without it a scene keeps the one it had (0.6 if it had none).")]
        [Range(0.0, 1.0)]
        public double? LeakAmount { get; init; }

        [Description("An image effect of look.options. none: not even that of the film.")]
        [AgentText]
        public string? ImageEffect { get; init; }

        [Description("Strength of the image effect, 0 to 1 (its own if it is not given).")]
        [Range(0.0, 1.0)]
        public double? ImageEffectAmount { get; init; }

        [Description("A border around the picture.")]
        public FrameArg? Frame { get; init; }

        [Description("Strength of the imported LUT, 0 to 1. Import one with look.import_lut.")]
        [Range(0.0, 1.0)]
        public double? LutIntensity { get; init; }

        [Description("Takes the LUT away, also that of the film.")]
        public bool? RemoveLut { get; init; }

        [Description("Photos: a quarter turn to the right or to the left, or half a turn, on top of how it is now. Its crop goes away.")]
        public Turn? Turn { get; init; }

        [Description("Photos: degrees clockwise to level the horizon, -15 to 15.")]
        [Range(-15.0, 15.0)]
        public double? Straighten { get; init; }

        [Description("Photos: puts leaning buildings straight. look.straighten_auto does it by itself.")]
        public PerspectiveArg? Perspective { get; init; }

        [Description("Photos: the part that stays, as fractions of the picture already turned and straightened, from its top left corner. x + w and y + h cannot pass 1.")]
        public CropArg? Crop { get; init; }

        [Description("Photos: the biggest centred crop of this shape, instead of crop.")]
        public CropRatio? CropRatio { get; init; }

        [Description("Photos: enlarges a small photo with AI when the film is made. auto does it when it is too small (look.check says so).")]
        public Upscale? Upscale { get; init; }

        [Description("Photos: faces sharpens blurry faces with AI; old also takes dust and scratches away. It is done when the film is made.")]
        public Restore? Restore { get; init; }

        [Description("How much of the restored faces is mixed in, 0 to 1. Without it a scene keeps what it had (1 if it had none).")]
        [Range(0.0, 1.0)]
        public double? RestoreAmount { get; init; }

        [Description("Photos: adds colour to a black and white photo with AI.")]
        public bool? Colorize { get; init; }

        [Description("Strength of that colour, 0.1 to 1. Without it a scene keeps the one it had (0.8 if it had none).")]
        [Range(0.1, 1.0)]
        public double? ColorizeAmount { get; init; }

        [Description("Photos: paints it in this style with AI.")]
        public ArtStyle? ArtStyle { get; init; }

        [Description("How much of the painting is mixed in, 0.1 to 1 (0.85 if it is not given).")]
        [Range(0.1, 1.0)]
        public double? ArtStyleAmount { get; init; }
    }

    public sealed record AutoArgs : FilmJobArgs
    {
        [Description("The photos, by their id in scene.list. Without them, every photo of the section.")]
        [AgentText]
        public IReadOnlyList<string>? Scenes { get; init; }
    }

    public sealed record MatchArgs : FilmJobArgs
    {
        [Description("The photos, two or more, by their id in scene.list: all of them take the tones of the group. Without them, each photo of the section takes those of its neighbours.")]
        [AgentText]
        public IReadOnlyList<string>? Scenes { get; init; }

        [Description("How much they approach each other, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double Strength { get; init; } = 1;
    }

    public sealed record LutArgs : FilmEditArgs
    {
        [Description("Full path of a .cube file in an allowed folder. The film uses it from where it is.")]
        [AgentPath(PathRole.InputFile, ".cube")]
        public required CheckedPath File { get; init; }

        [Description(ScenesHelp + " Give this or whole_film.")]
        [AgentText]
        public IReadOnlyList<string>? Scenes { get; init; }

        [Description("Puts it on the whole film.")]
        public bool? WholeFilm { get; init; }

        [Description("0 to 1 (1 if it is not given).")]
        [Range(0.0, 1.0)]
        public double? Intensity { get; init; }
    }

    public sealed record StraightenArgs : FilmEditArgs
    {
        [Description("The photos, by their id in scene.list.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Scenes { get; init; }
    }

    // ---- masks ----

    public sealed record AdjustArg
    {
        [Description("Stops, -2 to 2.")]
        [Range(-2.0, 2.0)]
        public double? Exposure { get; init; }

        [Range(-1.0, 1.0)]
        public double? Contrast { get; init; }

        [Range(-1.0, 1.0)]
        public double? Highlights { get; init; }

        [Range(-1.0, 1.0)]
        public double? Shadows { get; init; }

        [Range(-1.0, 1.0)]
        public double? Warmth { get; init; }

        [Range(-1.0, 1.0)]
        public double? Tint { get; init; }

        [Range(-1.0, 1.0)]
        public double? Saturation { get; init; }

        [Range(-1.0, 1.0)]
        public double? Clarity { get; init; }

        [Range(0.0, 1.0)]
        public double? Sharpen { get; init; }

        [Range(-1.0, 1.0)]
        public double? Dehaze { get; init; }
    }

    public sealed record RadiusArg
    {
        [Description("Half the width of the ellipse, as a fraction of the width of the picture.")]
        [Range(0.02, 1.5)]
        public required double X { get; init; }

        [Description("Half its height, as a fraction of the height of the picture.")]
        [Range(0.02, 1.5)]
        public required double Y { get; init; }
    }

    public sealed record BrushArg
    {
        [Description("The points the brush goes through, in order. One is a dot.")]
        [MinLength(1)]
        public required IReadOnlyList<PointArg> Points { get; init; }

        [Description("Width of the brush, as a fraction of the height of the picture, 0.02 to 0.5.")]
        [Range(0.02, 0.5)]
        public double Size { get; init; } = 0.12;

        [Description("Softness of its edge, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double Feather { get; init; } = 0.6;

        [Description("How much it paints, 0.05 to 1.")]
        [Range(0.05, 1.0)]
        public double Flow { get; init; } = 1;

        [Description("Rubs out instead of painting.")]
        public bool Erase { get; init; }
    }

    public enum ShapeKind
    {
        Linear,
        Radial,
        Brush,
    }

    public enum SmartKind
    {
        Subject,
        Sky,
        Background,
    }

    public record MaskShapeArgs : FilmEditArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("linear: where the change is whole.")]
        public PointArg? From { get; init; }

        [Description("linear: where it has faded away.")]
        public PointArg? To { get; init; }

        [Description("radial: its centre.")]
        public PointArg? Center { get; init; }

        [Description("radial: its size.")]
        public RadiusArg? Radius { get; init; }

        [Description("radial: degrees it is turned, -90 to 90.")]
        [Range(-90.0, 90.0)]
        public double? Angle { get; init; }

        [Description("radial: softness of its edge, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Feather { get; init; }

        [Description("brush: strokes to add.")]
        public IReadOnlyList<BrushArg>? Strokes { get; init; }

        [Description("Changes everything except what is inside.")]
        public bool? Invert { get; init; }

        [Description("What changes there. A new mask has only these; without them, an exposure that can be seen.")]
        public AdjustArg? Adjust { get; init; }
    }

    public sealed record MaskAddArgs : MaskShapeArgs
    {
        [Description("linear: a gradient (a sky, a floor). radial: an ellipse. brush: strokes.")]
        public required ShapeKind Kind { get; init; }
    }

    public sealed record MaskSetArgs : MaskShapeArgs
    {
        [Description("Which mask, from 1, as look.view counts them.")]
        [Range(1, 8)]
        public required int Mask { get; init; }

        [Description("Switches it off without losing it.")]
        public bool? Enabled { get; init; }
    }

    public sealed record MaskSelectArgs : FilmJobArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("What the AI looks for in the photo.")]
        public required SmartKind Kind { get; init; }

        [Description("What changes there. Without it, a change that can be seen.")]
        public AdjustArg? Adjust { get; init; }
    }

    public sealed record MaskRemoveArgs : FilmEditArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Which mask, from 1, as look.view counts them.")]
        [Range(1, 8)]
        public required int Mask { get; init; }
    }

    // ---- retouching ----

    public sealed record EyeArg
    {
        [Range(0.0, 1.0)]
        public required double X { get; init; }

        [Range(0.0, 1.0)]
        public required double Y { get; init; }

        [Description("Radius as a fraction of the height of the photo. A mark near an eye that look.check found takes its place and size.")]
        [Range(0.004, 0.05)]
        public double Radius { get; init; } = 0.012;
    }

    public sealed record RedEyeArgs : FilmEditArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Finds the red pupils by itself and marks them, instead of the marks there were. Needs the extra faces.")]
        public bool Auto { get; init; }

        [Description("Eyes to mark by hand, 16 at most in a photo.")]
        [MaxLength(16)]
        public IReadOnlyList<EyeArg>? Marks { get; init; }

        [Description("Takes the marks there were away first.")]
        public bool Replace { get; init; }
    }

    public enum SpotTool
    {
        Heal,
        Clone,
    }

    public sealed record SpotArg
    {
        [Description("heal fills it with what is around. clone copies another place of the photo.")]
        public SpotTool Kind { get; init; }

        [Description("The points the brush goes through, in order. One is a dot.")]
        [MinLength(1)]
        public required IReadOnlyList<PointArg> Points { get; init; }

        [Description("Where the first point is copied from; the rest keep the same distance. clone needs it.")]
        public PointArg? Source { get; init; }

        [Description("Radius of the brush as a fraction of the long side of the photo.")]
        [Range(0.0005, 0.06)]
        public double Radius { get; init; } = 0.012;

        [Description("Softness of the edge, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double Feather { get; init; } = 0.5;

        [Range(0.05, 1.0)]
        public double Opacity { get; init; } = 1;
    }

    public sealed record RetouchArgs : FilmEditArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Strokes to add, 96 at most in a photo.")]
        [MinLength(1)]
        [MaxLength(96)]
        public required IReadOnlyList<SpotArg> Strokes { get; init; }
    }

    public enum ItemChange
    {
        On,
        Off,
        Remove,
    }

    public sealed record ItemsArgs : FilmEditArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Which ones, from 1, as look.view counts them.")]
        [MinLength(1)]
        public required IReadOnlyList<int> Items { get; init; }

        [Description("off leaves them out without losing them.")]
        public required ItemChange Change { get; init; }
    }

    public sealed record PortraitArgs : FilmJobArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Switches it on or off.")]
        public bool? Enabled { get; init; }

        [Description("Strength of everything, 0 to 1 (0.6 if it is not given).")]
        [Range(0.0, 1.0)]
        public double? Amount { get; init; }

        [Description("Share of the strength for the skin, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Skin { get; init; }

        [Description("Share of the strength for the eyes, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Eyes { get; init; }

        [Description("Share of the strength for the teeth, 0 to 1.")]
        [Range(0.0, 1.0)]
        public double? Teeth { get; init; }

        [Description("Only these faces, from 1, as look.check counts them from the left. Without it, the ones there were (everybody at first).")]
        [MinLength(1)]
        public IReadOnlyList<int>? Faces { get; init; }
    }

    public sealed record BackgroundArgs : FilmJobArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("false takes the blur away.")]
        public bool Enabled { get; init; } = true;

        [Description("How blurred, 0 to 1 (0.5 if it is not given).")]
        [Range(0.0, 1.0)]
        public double? Amount { get; init; }

        [Description("Softness of the edge around the subject, 0 to 1 (0.4 if it is not given).")]
        [Range(0.0, 1.0)]
        public double? Softness { get; init; }

        [Description("How much the lights behind become round spots, 0 to 1 (0 if it is not given).")]
        [Range(0.0, 1.0)]
        public double? Bloom { get; init; }
    }

    public sealed record ClickArg
    {
        [Range(0.0, 1.0)]
        public required double X { get; init; }

        [Range(0.0, 1.0)]
        public required double Y { get; init; }

        [Description("false: this place is not part of it.")]
        public bool Add { get; init; } = true;
    }

    public sealed record StrokeArg
    {
        [Description("The points the brush goes through, in order.")]
        [MinLength(1)]
        public required IReadOnlyList<PointArg> Points { get; init; }

        [Description("Radius of the brush as a fraction of the long side of the photo.")]
        [Range(0.0005, 0.05)]
        public double Radius { get; init; } = 0.012;

        [Description("false rubs out.")]
        public bool Add { get; init; } = true;
    }

    public enum FillQuality
    {
        Standard,
        High,
    }

    public sealed record EraseArgs : FilmJobArgs
    {
        [Description("The photo. " + SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Places inside the object (or outside it, with add false). The AI finds its outline.")]
        public IReadOnlyList<ClickArg>? Points { get; init; }

        [Description("A box around the object. The AI finds its outline.")]
        public BoxArg? Box { get; init; }

        [Description("Strokes over what is to go, exactly as painted; this needs no AI to choose.")]
        public IReadOnlyList<StrokeArg>? Strokes { get; init; }

        [Description("Whole people, from 1, as look.people counts them from the left.")]
        public IReadOnlyList<int>? People { get; init; }

        [Description("Margin around what is chosen, in pixels of a photo of 1024 on its long side, 0 to 24. 6 if it is not given, 12 with people.")]
        [Range(0, 24)]
        public int? Grow { get; init; }

        [Description("high is slower and better for big holes, and needs the extra erase-hq.")]
        public FillQuality Quality { get; init; }

        [Description("high: another number fills the hole in another way.")]
        [Range(0, 5)]
        public int Seed { get; init; }
    }

    public enum CopyPart
    {
        Look,
        Frame,
        Effects,
        Transition,
    }

    public sealed record PasteArgs : FilmEditArgs
    {
        [Description("The scene to copy the settings of, by its id in scene.list.")]
        [AgentText]
        public required string From { get; init; }

        [Description("The scenes to give them to.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> To { get; init; }

        [Description("look: filter, light, colour and masks. frame: crop and camera movement. effects: effects, retouching and style. transition: the one that follows. Without it, everything the scene has to give. What belongs to one picture (its spots, its faces, its silhouettes) never travels.")]
        [MinLength(1)]
        public IReadOnlyList<CopyPart>? Parts { get; init; }
    }

    public sealed record HistoryArgs : FilmEditArgs
    {
        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Leaves the photo as it was after this step of look.view. 0 is as it was taken. The later steps stay and can be done again until something else changes.")]
        [Range(0, 60)]
        public int? GoTo { get; init; }

        [Description("Takes one step out, from 1, and keeps the later ones.")]
        [Range(1, 60)]
        public int? Remove { get; init; }
    }

    public sealed record CompareArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }

        [Description("Only what this step of its history did, from 1. Without it, everything.")]
        [Range(1, 60)]
        public int? Step { get; init; }
    }

    public sealed record PictureArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description("The scenes to paint, 6 at most, by their id in scene.list.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(6)]
        public required IReadOnlyList<string> Scenes { get; init; }

        [Description("Moments of each scene, from 0 (its beginning) to 1 (its end), 4 at most. Texts and layers come in and go out, so the middle shows the most.")]
        [MinLength(1)]
        [MaxLength(4)]
        [Range(0.0, 1.0)]
        public IReadOnlyList<double> Moments { get; init; } = new[] { 0.5 };
    }

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("look.options", "Lists the filters, image effects, light leaks, frames, art styles and ready curves, and which extras of the photo editor are installed.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<ViewArgs>("look.view", "Says the look of a scene (with its masks, retouches and history, numbered for the other actions) or of the whole film.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Create<SceneReadArgs>("look.check", "Looks at a photo: whether it is black and white, too small for the film or crooked, and its faces (numbered from the left) and red eyes when the extra faces is installed.", AgentEffect.Reads, CheckAsync);
        yield return AgentAction.Create<SetArgs>("look.set", "Changes the look of scenes or of the whole film: filter, light, colour, curve, effects, frame, crop, turn, restoration, colour for old photos and art style. Only what is given changes.", AgentEffect.Edits, SetAsync);
        yield return AgentAction.Planned<AutoArgs>("look.auto", "Improves the light and colour of photos by itself.", AgentEffect.Edits, longJob: true, PlanAutoAsync);
        yield return AgentAction.Planned<MatchArgs>("look.match", "Makes the light and colour of photos agree with each other.", AgentEffect.Edits, longJob: true, PlanMatchAsync);
        yield return AgentAction.Create<LutArgs>("look.import_lut", "Puts a colour filter of a .cube file (a LUT) on scenes or on the whole film.", AgentEffect.Edits, ImportLutAsync);
        yield return AgentAction.Create<StraightenArgs>("look.straighten_auto", "Levels the horizon and puts leaning buildings straight, where it is sure of it.", AgentEffect.Edits, StraightenAsync);
        yield return AgentAction.Edit<MaskAddArgs>("look.mask_add", "Adds a local adjustment to a photo: a gradient, an ellipse or brush strokes. 8 masks at most.");
        yield return AgentAction.Planned<MaskSelectArgs>("look.mask_select", "Adds a local adjustment to the subject of a photo, to its sky or to its background, chosen by AI.", AgentEffect.Edits, longJob: true, PlanMaskSelectAsync);
        yield return AgentAction.Edit<MaskSetArgs>("look.mask_set", "Changes a local adjustment: its shape, what it does, more strokes, or switches it off. Only what is given changes.");
        yield return AgentAction.Edit<MaskRemoveArgs>("look.mask_remove", "Takes a local adjustment away.");
        yield return AgentAction.Create<RedEyeArgs>("look.red_eye", "Takes the red out of the eyes of a photo: found by itself, or marked by place. look.set with reset red-eye takes the marks away.", AgentEffect.Edits, RedEyeAsync);
        yield return AgentAction.Edit<RetouchArgs>("look.retouch_add", "Heals spots of a photo or clones one part of it over another.");
        yield return AgentAction.Edit<ItemsArgs>("look.retouch_change", "Switches strokes of look.retouch_add on or off, or takes them away.");
        yield return AgentAction.Planned<PortraitArgs>("look.portrait", "Smooths the skin and brightens the eyes and teeth of the faces of a photo.", AgentEffect.Edits, longJob: true, PlanPortraitAsync);
        yield return AgentAction.Planned<BackgroundArgs>("look.background_blur", "Blurs what is behind the subject of a photo, as a portrait lens does.", AgentEffect.Edits, longJob: true, PlanBackgroundAsync);
        yield return AgentAction.Planned<SceneJobArgs>("look.people", "Finds the people of a photo, numbered from the left, to erase some with look.erase.", AgentEffect.Reads, longJob: true, PlanPeopleAsync);
        yield return AgentAction.Planned<EraseArgs>("look.erase", "Takes objects or people out of a photo and fills the hole. Choose them with points, a box, strokes or people.", AgentEffect.Edits, longJob: true, PlanEraseAsync);
        yield return AgentAction.Edit<ItemsArgs>("look.erase_change", "Switches removals of look.erase on or off, or brings back what they took out.");
        yield return AgentAction.Create<PasteArgs>("look.paste", "Copies the settings of one scene to others.", AgentEffect.Edits, PasteAsync);
        yield return AgentAction.Create<HistoryArgs>("look.history", "Goes back or forward in the history of a scene, or takes one step out of it. Give go_to or remove.", AgentEffect.Edits, HistoryAsync);
        yield return AgentAction.Planned<PictureArgs>("look.picture", "Paints the scenes you choose as they are in the film, with their texts and layers, in one picture (film_preview goes over the whole film). You get the picture only if the person allowed it in the configuration.", AgentEffect.Reads, longJob: true, PlanPictureAsync);
        yield return AgentAction.Planned<CompareArgs>("look.compare", "Paints a scene before and after its look, side by side, in one picture. You get the picture only if the person allowed it in the configuration.", AgentEffect.Reads, longJob: true, PlanCompareAsync);
    }

    public sealed record SceneJobArgs : LongJobArgs
    {
        [Description("The film: its handle, or the path of its .muninn file.")]
        [AgentPath(PathRole.Film)]
        public required CheckedPath Film { get; init; }

        [Description("Which section of the film, from 1. Needed only when the film has several.")]
        public int? Section { get; init; }

        [Description(SceneHelp)]
        [AgentText]
        public required string Scene { get; init; }
    }

    // ---- looking ----

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        var options = await PictureSupport.ReadAsync<LookOptions>(context, "look.options", null, null, args, ct).ConfigureAwait(false);
        var styles = await context.Engine.CallAsync("look.styleInfo", new { }, null, ct).ConfigureAwait(false);
        return new AgentReply(new
        {
            options,
            my_image_effects = (await MyEffectsAsync(context, ct).ConfigureAwait(false)),
            art_styles = ReadViews.To<IReadOnlyList<ArtStyleView>>(styles.GetProperty("styles")),
            extras = PictureSupport.Extras(ModelFeatures.Faces, ModelFeatures.Select, ModelFeatures.Erase, ModelFeatures.EraseSelect, ModelFeatures.EraseHigh, ModelFeatures.Captions, ModelFeatures.Upscale, ModelFeatures.Restore, ModelFeatures.Colorize, ModelFeatures.Style),
        });
    }

    /// <summary>The image effects the person brought to Muninn.</summary>
    private static async Task<IReadOnlyList<ChoiceView>> MyEffectsAsync(AgentContext context, CancellationToken ct)
    {
        var reply = await context.Engine.CallAsync("shaders.list", new { }, null, ct).ConfigureAwait(false);
        return reply.GetProperty("shaders").EnumerateArray()
            .Where(s => s.GetProperty("kind").GetString() == "effect")
            .Select(s => new ChoiceView(s.GetProperty("id").GetString()!, s.Str("label") ?? string.Empty))
            .ToList();
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, ViewArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        return new AgentReply(new { film = film.Handle, film.Revision, view = await PictureSupport.ReadAsync<SceneLookView>(context, "look.view", film, args.Section, args, ct).ConfigureAwait(false) });
    }

    private static async Task<AgentReply> CheckAsync(AgentContext context, SceneReadArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var photo = PictureSupport.Photo(context, film, args.Section, args.Scene);
        var color = (await context.Engine.CallAsync("look.colorInfo", new { source = photo.Source }, null, ct).ConfigureAwait(false)).GetProperty("info");
        var small = (await context.Engine.CallAsync("look.upscaleInfo", new { project = film.View(args.Section) }, null, ct).ConfigureAwait(false)).GetProperty("items").EnumerateArray().FirstOrDefault(i => i.GetProperty("clipId").GetString() == photo.Id);
        var perspective = await DetectAsync(context, photo, ct).ConfigureAwait(false);
        var faces = PictureSupport.Has(ModelFeatures.Faces);
        return new AgentReply(new
        {
            scene = photo.Id,
            width = photo.SourceWidth,
            height = photo.SourceHeight,
            colour = color.GetProperty("kind").GetString(),
            worth_colorizing = color.GetProperty("suggest").GetBoolean(),
            too_small_for_the_film = small.ValueKind == JsonValueKind.Object ? new { enlarge_by = Math.Round(small.GetProperty("scale").GetDouble(), 2) } : null,
            crooked = perspective.GetProperty("applicable").GetBoolean(),
            faces = faces ? await FacesAsync(context, photo, ct).ConfigureAwait(false) is var found ? found.Select((f, i) => new { face = i + 1, box = BoxOf(f) }) : null : null,
            red_eyes = faces ? (await context.Engine.CallAsync("look.faces", new { source = photo.Source }, null, ct).ConfigureAwait(false)).GetProperty("spots").EnumerateArray()
                .Select(s => new RedEyeView(s.GetProperty("x").GetDouble(), s.GetProperty("y").GetDouble(), s.GetProperty("r").GetDouble())).ToList() : null,
            note = faces ? null : Out.Say(Loc.T("mcp.look.noFaceExtra", ("extra", Loc.T("mcp.extra.faces")))),
        });
    }

    private static Task<JsonElement> DetectAsync(AgentContext context, Clip photo, CancellationToken ct)
    {
        return context.Engine.CallAsync("perspective.detect", new { source = photo.Source, rotate = photo.Look?.Rotate ?? 0 }, null, ct);
    }

    private static BoxView BoxOf(JsonElement box)
    {
        return new BoxView(box.GetProperty("x").GetDouble(), box.GetProperty("y").GetDouble(), box.GetProperty("w").GetDouble(), box.GetProperty("h").GetDouble());
    }

    /// <summary>The faces of a photo from left to right, as the portrait tool counts them.</summary>
    private static async Task<IReadOnlyList<JsonElement>> FacesAsync(AgentContext context, Clip photo, CancellationToken ct)
    {
        return (await context.Engine.CallAsync("retouch.faces", new { source = photo.Source }, null, ct).ConfigureAwait(false)).GetProperty("faces").EnumerateArray().ToList();
    }

    // ---- changing ----

    private static async Task<AgentReply> SetAsync(AgentContext context, SetArgs args, CancellationToken ct)
    {
        if (args.Crop is not null && args.CropRatio is not null)
        {
            throw AgentException.Say("one-of", ("fields", "crop, crop_ratio"));
        }

        if (args.ImageEffect?.StartsWith("user:", StringComparison.Ordinal) == true && (await MyEffectsAsync(context, ct).ConfigureAwait(false)).All(e => e.Id != args.ImageEffect))
        {
            throw AgentException.Say("unknown-choice", ("value", Untrusted.Text(args.ImageEffect)), ("what", "image_effect"));
        }

        // what the AI does when the film is made would be passed over without its pack: it is said before
        PictureSupport.RequireModels(new[]
        {
            args.Restore is Restore.Faces or Restore.Old ? ModelFeatures.Restore : null,
            args.Colorize == true ? ModelFeatures.Colorize : null,
            args.ArtStyle is not null and not ArtStyle.None ? ModelFeatures.Style : null,
            args.Upscale == Upscale.On ? ModelFeatures.Upscale : null,
        }.OfType<string>().ToArray());
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.set", args, ct).ConfigureAwait(false);
    }

    private static async Task<AgentPlan> PlanAutoAsync(AgentContext context, AutoArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        foreach (var scene in args.Scenes ?? Array.Empty<string>())
        {
            PictureSupport.Photo(context, film, args.Section, scene);
        }

        return PictureSupport.Plan(film, token => AdoptAsync(context, args, film, "look.autoAll", new { project = film.View(args.Section), clipIds = args.Scenes }, token));
    }

    private static async Task<AgentPlan> PlanMatchAsync(AgentContext context, MatchArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        foreach (var scene in args.Scenes ?? Array.Empty<string>())
        {
            PictureSupport.Photo(context, film, args.Section, scene);
        }

        if (args.Scenes?.FirstOrDefault(s => s != HostOf(s)) is { } right)
        {
            // the engine passes over it, and the agent would take it for matched
            throw AgentException.Say("not-for-the-right-photo", ("scene", Untrusted.Text(right)));
        }

        if ((args.Scenes ?? film.Section(args.Section).Tracks.Visual.Where(c => c.Kind == ClipKind.Photo).Select(c => c.Id)).Distinct().Count() < 2)
        {
            throw AgentException.Say("two-photos");
        }

        return PictureSupport.Plan(film, token => AdoptAsync(context, args, film, "look.match", new { project = film.View(args.Section), clipIds = args.Scenes, mode = args.Scenes is null ? "neighbours" : "group", strength = args.Strength }, token));
    }

    /// <summary>An edit the engine makes by itself, taken as the editor takes it.</summary>
    internal static async Task<AgentReply> AdoptAsync(AgentContext context, FilmJobArgs args, OpenFilm film, string method, object parameters, CancellationToken ct)
    {
        var reply = await PictureSupport.CallAsync(context, method, parameters, ct).ConfigureAwait(false);
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.adopt", new { view = reply.GetProperty("project") }, ct).ConfigureAwait(false);
    }

    private static async Task<AgentReply> ImportLutAsync(AgentContext context, LutArgs args, CancellationToken ct)
    {
        await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var lut = await context.Engine.CallAsync("look.importLut", new { path = args.File.Value }, null, ct).ConfigureAwait(false);
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.import_lut", new { args.Scenes, args.WholeFilm, args.Intensity, lut = lut.GetProperty("path").GetString() }, ct).ConfigureAwait(false);
    }

    private static async Task<AgentReply> StraightenAsync(AgentContext context, StraightenArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var estimates = new List<(string Scene, JsonElement Estimate)>();
        foreach (var scene in args.Scenes.Distinct())
        {
            estimates.Add((scene, await DetectAsync(context, PictureSupport.Photo(context, film, args.Section, scene), ct).ConfigureAwait(false)));
        }

        var told = estimates.Select(e => new
        {
            scene = e.Scene,
            straightened = e.Estimate.GetProperty("applicable").GetBoolean(),
            why_not = e.Estimate.Str("reason") is { } reason ? JsonNamingPolicy.SnakeCaseLower.ConvertName(reason) : null,
        }).ToList();
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.straighten_auto", new { estimates = estimates.Select(e => new { scene = e.Scene, estimate = e.Estimate }) }, ct, told: told).ConfigureAwait(false);
    }

    private static async Task<AgentPlan> PlanMaskSelectAsync(AgentContext context, MaskSelectArgs args, CancellationToken ct)
    {
        if (args.Kind != SmartKind.Sky)
        {
            // the sky is found without a model
            PictureSupport.RequireModels(ModelFeatures.Select);
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var photo = PictureSupport.Photo(context, film, args.Section, args.Scene);
        return PictureSupport.Plan(film, async token =>
        {
            var raster = await SelectAsync(context, photo, args.Kind == SmartKind.Sky ? "sky" : "subject", token).ConfigureAwait(false);
            return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.mask_add", new { args.Scene, args.Kind, args.Adjust, raster }, token).ConfigureAwait(false);
        });
    }

    /// <summary>The silhouette of the subject or the sky. One that covers almost nothing is none, as in the panel.</summary>
    private static async Task<object> SelectAsync(AgentContext context, Clip photo, string kind, CancellationToken ct)
    {
        var found = await PictureSupport.CallAsync(context, "masks.select", new { source = photo.Source, kind }, ct).ConfigureAwait(false);
        if (found.GetProperty("coverage").GetDouble() < 0.004)
        {
            throw AgentException.Say("nothing-found", ("what", kind));
        }

        return new { width = found.GetProperty("width"), height = found.GetProperty("height"), data = found.GetProperty("data") };
    }

    private static async Task<AgentReply> RedEyeAsync(AgentContext context, RedEyeArgs args, CancellationToken ct)
    {
        if (!args.Auto && args.Marks is not { Count: > 0 })
        {
            throw AgentException.Say("one-of", ("fields", "auto, marks"));
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var photo = PictureSupport.Photo(context, film, args.Section, args.Scene);
        if (args.Auto)
        {
            PictureSupport.RequireModels(ModelFeatures.Faces);
        }

        // without the models there are no eyes to go to, and the marks stay where they are put
        var faces = await context.Engine.CallAsync("look.faces", new { source = photo.Source }, null, ct).ConfigureAwait(false);
        var spots = faces.GetProperty("spots");
        if (args.Auto && spots.GetArrayLength() == 0 && args.Marks is null)
        {
            throw AgentException.Say("nothing-found", ("what", "red_eye"));
        }

        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.red_eye", new { args.Scene, args.Marks, args.Replace, eyes = faces.GetProperty("eyes"), found = args.Auto ? spots : (JsonElement?)null }, ct).ConfigureAwait(false);
    }

    private static async Task<AgentPlan> PlanPortraitAsync(AgentContext context, PortraitArgs args, CancellationToken ct)
    {
        if (args.Enabled != false)
        {
            PictureSupport.RequireModels(ModelFeatures.Faces);
        }

        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var photo = PictureSupport.Photo(context, film, args.Section, args.Scene);
        return PictureSupport.Plan(film, async token =>
        {
            var found = args.Faces is null ? null : await FacesAsync(context, photo, token).ConfigureAwait(false);
            return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.portrait", new { args.Scene, args.Enabled, args.Amount, args.Skin, args.Eyes, args.Teeth, args.Faces, found }, token).ConfigureAwait(false);
        });
    }

    private static async Task<AgentPlan> PlanBackgroundAsync(AgentContext context, BackgroundArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var photo = PictureSupport.Photo(context, film, args.Section, args.Scene);
        // the silhouette the photo already has is used again
        var known = !args.Enabled || photo.Look?.BackgroundBlur?.Raster is not null || photo.Look?.Masks?.Any(m => m.Kind is "subject" or "background" && m.Raster is not null) == true;
        if (!known)
        {
            PictureSupport.RequireModels(ModelFeatures.Select);
        }

        return PictureSupport.Plan(film, async token =>
        {
            var raster = known ? null : await SelectAsync(context, photo, "subject", token).ConfigureAwait(false);
            return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.background_blur", new { args.Scene, args.Enabled, args.Amount, args.Softness, args.Bloom, raster }, token).ConfigureAwait(false);
        });
    }

    // ---- taking things out ----

    private static async Task<AgentPlan> PlanPeopleAsync(AgentContext context, SceneJobArgs args, CancellationToken ct)
    {
        PictureSupport.RequireModels(ModelFeatures.EraseSelect, ModelFeatures.Captions);
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var photo = PictureSupport.Photo(context, film, args.Section, args.Scene);
        return PictureSupport.Plan(film, async token =>
        {
            var people = await PeopleAsync(context, photo, token).ConfigureAwait(false);
            return new AgentReply(new { scene = photo.Id, people = people.Select((p, i) => new { person = i + 1, box = BoxOf(p.GetProperty("box")), coverage = p.GetProperty("coverage").GetDouble() }) });
        });
    }

    private static async Task<IReadOnlyList<JsonElement>> PeopleAsync(AgentContext context, Clip photo, CancellationToken ct)
    {
        return (await PictureSupport.CallAsync(context, "erase.people", new { source = photo.Source, removals = photo.Look?.Erase }, ct).ConfigureAwait(false)).GetProperty("people").EnumerateArray().ToList();
    }

    private static async Task<AgentPlan> PlanEraseAsync(AgentContext context, EraseArgs args, CancellationToken ct)
    {
        var picked = args.Points is { Count: > 0 } || args.Box is not null;
        var people = args.People is { Count: > 0 };
        if (!picked && !people && args.Strokes is not { Count: > 0 })
        {
            throw AgentException.Say("one-of", ("fields", "points, box, strokes, people"));
        }

        PictureSupport.RequireModels(new[]
        {
            args.Quality == FillQuality.High ? ModelFeatures.EraseHigh : ModelFeatures.Erase,
            picked || people ? ModelFeatures.EraseSelect : null,
            people ? ModelFeatures.Captions : null,
        }.OfType<string>().ToArray());
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        var photo = PictureSupport.Photo(context, film, args.Section, args.Scene);
        return PictureSupport.Plan(film, token => EraseAsync(context, args, photo, token));
    }

    /// <summary>Chooses, fills and only then keeps it, as the editor does: a hole that cannot be filled is no edit. The filling stays in the cache for the film.</summary>
    private static async Task<AgentReply> EraseAsync(AgentContext context, EraseArgs args, Clip photo, CancellationToken ct)
    {
        object[] prompts = Array.Empty<object>();
        if (args.People is { Count: > 0 } wanted)
        {
            var found = await PeopleAsync(context, photo, ct).ConfigureAwait(false);
            if (wanted.FirstOrDefault(p => p < 1 || p > found.Count, -1) is var missing and not -1)
            {
                throw AgentException.Say("no-person", ("person", missing), ("count", found.Count));
            }

            prompts = wanted.Distinct().Select(p => (object)new { box = found[p - 1].GetProperty("box"), points = found[p - 1].GetProperty("points") }).ToArray();
        }

        var selection = new
        {
            points = args.Points?.Select(p => new { x = p.X, y = p.Y, add = p.Add }).ToArray() ?? Array.Empty<object>(),
            box = args.Box is { } b ? new { x = b.X, y = b.Y, w = b.W, h = b.H } : null,
            strokes = args.Strokes?.Select(s => new { points = s.Points.Select(p => new[] { p.X, p.Y }), radius = s.Radius, add = s.Add }).ToArray() ?? Array.Empty<object>(),
            people = prompts,
        };
        var mask = await PictureSupport.CallAsync(context, "erase.select", new { source = photo.Source, selection.points, selection.box, selection.strokes, selection.people, removals = photo.Look?.Erase }, ct).ConfigureAwait(false);
        var coverage = mask.GetProperty("coverage").GetDouble();
        if (coverage <= 0)
        {
            throw AgentException.Say("nothing-found", ("what", "erase"));
        }

        var ruleArgs = new { args.Scene, selection, mask = new { width = mask.GetProperty("width"), height = mask.GetProperty("height"), mask = mask.GetProperty("mask") }, grow = args.Grow ?? (prompts.Length > 0 ? PeopleGrow : UsualGrow), args.Quality, args.Seed };
        var removals = (photo.Look?.Erase ?? new List<EraseOp>()).Append(new EraseOp
        {
            Id = "new",
            MaskWidth = mask.GetProperty("width").GetInt32(),
            MaskHeight = mask.GetProperty("height").GetInt32(),
            Mask = mask.GetProperty("mask").GetString()!,
            Grow = ruleArgs.grow,
            Quality = args.Quality == FillQuality.High ? "high" : null,
            Seed = args.Quality == FillQuality.High ? args.Seed : null,
        });
        await PictureSupport.CallAsync(context, "erase.preview", new { source = photo.Source, removals }, ct).ConfigureAwait(false);
        var told = new { share_of_the_photo = Math.Round(coverage, 3), note = coverage > 0.35 ? Out.Say(Loc.T("mcp.look.bigHole")) : null };
        return await PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.erase", ruleArgs, ct, told: told).ConfigureAwait(false);
    }

    // ---- copying, history ----

    private static Task<AgentReply> PasteAsync(AgentContext context, PasteArgs args, CancellationToken ct)
    {
        return PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.paste", args, ct);
    }

    private static Task<AgentReply> HistoryAsync(AgentContext context, HistoryArgs args, CancellationToken ct)
    {
        return PictureSupport.EditAsync(context, args.Film, args.Revision, args.Section, "look.history", args, ct);
    }

    private static async Task<AgentPlan> PlanCompareAsync(AgentContext context, CompareArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Rendering());
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        Preflight.RequireMedia(film);
        var pair = await context.Films.ReadAsync("look.compared", film, args.Section, args, ct).ConfigureAwait(false);
        return PictureSupport.Plan(film, async token =>
        {
            var pictures = new List<FramePainter.Frame>();
            foreach (var side in new[] { "before", "after" })
            {
                pictures.Add(await FramePainter.PaintAsync(context, pair.GetProperty(side).Deserialize<Project>(RpcJson.Options)!, film.Typed, HostOf(args.Scene), 0.5, side, token).ConfigureAwait(false));
            }

            return await FramePainter.ReplyAsync(context, film.View(args.Section), pictures, args.Step is { } step ? $"step-{step}" : "before-after", token).ConfigureAwait(false);
        });
    }

    private static async Task<AgentPlan> PlanPictureAsync(AgentContext context, PictureArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Rendering());
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        Preflight.RequireMedia(film);
        var scenes = args.Scenes.Select(id => HostOf(PictureSupport.Scene(film, args.Section, id).Id)).Distinct().ToList();
        return PictureSupport.Plan(film, async token =>
        {
            var pictures = new List<FramePainter.Frame>();
            foreach (var scene in scenes)
            {
                foreach (var moment in args.Moments)
                {
                    pictures.Add(await FramePainter.PaintAsync(context, film.View(args.Section), film.Typed, scene, moment, $"{pictures.Count + 1}", token).ConfigureAwait(false));
                }
            }

            return await FramePainter.ReplyAsync(context, film.View(args.Section), pictures, "scenes", token).ConfigureAwait(false);
        });
    }

    /// <summary>The right photo of a diptych is painted with its scene.</summary>
    private static string HostOf(string scene)
    {
        return scene.Replace("#pair", string.Empty, StringComparison.Ordinal);
    }
}
