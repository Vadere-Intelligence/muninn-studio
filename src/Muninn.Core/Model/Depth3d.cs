namespace Muninn.Core.Model;

/// <summary>
/// «Foto en 3D»: a still photo becomes a 2.5D scene. The camera moves a little and the foreground moves against the background (parallax), like the
/// "3D photo" effect of phones. The depth map and the background behind the foreground are baked per photo (see <c>IPhotoDepth3d</c>); the renderer does the rest.
/// </summary>
public sealed record Depth3dSpec
{
    /// <summary>False keeps the settings but plays the photo flat.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>How far the camera travels, 0..1 (null = <see cref="Looks.Depth3dPolicy.DefaultAmount"/>). 1 is a peak parallax of 6 % of the frame between the nearest and the farthest thing.</summary>
    public double? Amount { get; init; }

    /// <summary>Camera move: <c>orbit</c> (default), <c>slide</c> or <c>dolly</c> (see <see cref="Depth3dMotions"/>).</summary>
    public string? Motion { get; init; }

    /// <summary>True when the director chose it («Fotos en 3D automáticas»), so the editor can say so.</summary>
    public bool? Auto { get; init; }
}

public static class Depth3dMotions
{
    public const string Orbit = "orbit";
    public const string Slide = "slide";
    public const string Dolly = "dolly";

    public static readonly IReadOnlyList<string> All = new[] { Orbit, Slide, Dolly };

    public static string Normalize(string? motion)
    {
        return All.FirstOrDefault(m => string.Equals(m, motion, StringComparison.OrdinalIgnoreCase)) ?? Orbit;
    }
}
