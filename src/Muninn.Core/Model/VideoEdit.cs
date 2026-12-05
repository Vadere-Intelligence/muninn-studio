namespace Muninn.Core.Model;

/// <summary>How hard the stabiliser works: a bigger value smooths longer wobbles and crops a little more.</summary>
public enum StabilizeLevel
{
    Off,
    Soft,
    Normal,
    Strong,
}

/// <summary>How the missing frames of a slow-motion clip are made.</summary>
public enum SlowMotionQuality
{
    /// <summary>Blends the neighbouring frames: quick, a little ghosting on fast movement.</summary>
    Blend,

    /// <summary>Motion-compensated interpolation (optical flow): smooth, but several times slower to prepare.</summary>
    Flow,

    /// <summary>Neural interpolation (RIFE): the sharpest and smoothest; needs the optional model and a GPU to be quick.</summary>
    Rife,

    /// <summary>RIFE for clips slowed below 0.75x when the model is present, blending otherwise.</summary>
    Auto,
}

public enum DenoiseLevel
{
    Off,
    Light,
    Strong,
}

/// <summary>A point of a speed ramp: at <see cref="At"/> (0 = the scene begins, 1 = it ends, as it plays on the timeline) the video runs at <see cref="Speed"/>.</summary>
public sealed record SpeedKey(double At, double Speed);

/// <summary>
/// Hand edits of a video clip: speed, direction, stabilisation, rotation and clean-up. A clip without this record (or with every field at its default)
/// plays the source as it is. <see cref="Clip.Duration"/> is always the time on the film's timeline: the clip consumes <c>seconds * Speed</c> of the source.
/// </summary>
public sealed record VideoEdit
{
    public const double MinSpeed = 0.25;
    public const double MaxSpeed = 16;

    /// <summary>1 = as filmed, 0.5 = slow motion (half speed), 4 = four times faster. Between <see cref="MinSpeed"/> and <see cref="MaxSpeed"/>.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>Plays the chosen part of the source backwards.</summary>
    public bool Reverse { get; init; }

    public SlowMotionQuality SlowQuality { get; init; } = SlowMotionQuality.Auto;

    public StabilizeLevel Stabilize { get; init; } = StabilizeLevel.Off;

    /// <summary>Extra turn in degrees clockwise: 0, 90, 180 or 270 (on top of the rotation the file already declares).</summary>
    public int Rotate { get; init; }

    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }

    /// <summary>Interlaced footage is detected from the file and cleaned automatically; turn off to leave it alone.</summary>
    public bool Deinterlace { get; init; } = true;

    public DenoiseLevel Denoise { get; init; } = DenoiseLevel.Off;

    /// <summary>
    /// Speed ramp: the speed changes along the scene, going linearly from key to key (2 to 8 keys; the app offers up to 4). When present it replaces <see cref="Speed"/>.
    /// <c>Clip.Duration</c> stays the time on the timeline and the scene consumes its mean speed times that of the source. The scene's own sound is dropped.
    /// </summary>
    public List<SpeedKey>? Ramp { get; init; }

    /// <summary>Objects removed from the picture (see <see cref="VideoEraseOp"/>); null or empty = none. Needs the optional video removal pack.</summary>
    public List<VideoEraseOp>? Erase { get; init; }

    /// <summary>Shows the frame at the clip's in point for the whole scene (the sound is dropped). Speed, direction and stabilising are ignored.</summary>
    public bool Freeze { get; init; }

    /// <summary>True when every field is at its default (the clip plays as filmed).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDefault => this == new VideoEdit();
}
