using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>How a panoramic photo is shown.</summary>
public static class PanoramaModes
{
    /// <summary>Not a panorama, or shown whole (letterboxed over its own blur).</summary>
    public const string Off = "off";

    /// <summary>Slow, smooth horizontal pan from one end to the other at the full height of the frame.</summary>
    public const string Pan = "pan";

    /// <summary>360° equirectangular picture: a tighter window sweeping over the whole width.</summary>
    public const string Sweep = "sweep";

    /// <summary>360° picture as a "tiny planet": stereographic projection looking down, slowly spinning.</summary>
    public const string Planet = "planet";

    /// <summary>360° picture that starts as a tiny planet and unfolds into a normal wide view.</summary>
    public const string Unfold = "unfold";

    /// <summary>The modes that project the 360° picture (the renderer draws them, there is no camera move to plan).</summary>
    public static bool IsProjected(string? mode)
    {
        return mode is Planet or Unfold;
    }
}

/// <summary>
/// Panoramic photos (very wide, or 360° equirectangular) are panned across instead of letterboxed. The maths are in layout space, the output frame
/// normalised to 0..1, like <see cref="FocusKenBurns"/>; the app mirrors them in <c>app/src/lib/panorama.ts</c>.
/// </summary>
public static class Panoramas
{
    /// <summary>
    /// Width over height from which a photo counts as a panorama. Above the 20:9 (2.22) and 21:9 (2.33) of a phone's full-screen photo, which is a normal photo
    /// to be shown filling the frame, not cropped, panned and held longer.
    /// </summary>
    public const double MinAspect = 2.4;

    /// <summary>The aspect the panorama time factor counts from (unchanged when <see cref="MinAspect"/> was raised, so a panorama keeps its time).</summary>
    private const double TimeFactorFrom = 2.2;

    /// <summary>How far from 2:1 a picture may be and still be a 360° candidate (it also needs the metadata).</summary>
    private const double EquirectTolerance = 0.12;

    /// <summary>A wide photo by shape alone.</summary>
    public static bool IsWide(int width, int height)
    {
        return height > 0 && (double)width / height >= MinAspect;
    }

    /// <summary>Reads the start of the file for the Google panorama tag (<c>GPano:ProjectionType = equirectangular</c>). Cheap: only for 2:1 pictures. Called once, by the probe.</summary>
    public static bool IsEquirect(string path, int width, int height)
    {
        if (height <= 0 || Math.Abs(((double)width / height) - 2.0) > EquirectTolerance)
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[Math.Min(262144, stream.Length)];
            var read = stream.Read(buffer, 0, buffer.Length);
            var text = System.Text.Encoding.Latin1.GetString(buffer, 0, read);
            return text.Contains("equirectangular", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The panorama mode of a probed photo: what the probe found (<see cref="MediaItem.Panorama"/>, from <see cref="Detect"/>), or its shape alone when it
    /// was not probed. Never reads the file, so the same input gives the same film even when the library has moved. Off for a video.
    /// </summary>
    public static string Of(MediaItem media)
    {
        if (media.Kind == ClipKind.Video)
        {
            return PanoramaModes.Off;
        }

        return media.Panorama ?? (IsWide(media.Width, media.Height) ? PanoramaModes.Pan : PanoramaModes.Off);
    }

    /// <summary>How a photo scene is shown: its <see cref="Clip.Panorama"/> (set from the probe when the scene was made), else its shape. Off for anything but a photo.</summary>
    public static string Of(Clip clip)
    {
        if (clip.Kind != ClipKind.Photo)
        {
            return PanoramaModes.Off;
        }

        return clip.Panorama ?? (IsWide(clip.SourceWidth, clip.SourceHeight) ? PanoramaModes.Pan : PanoramaModes.Off);
    }

    /// <summary>
    /// A photo scene shown as a panorama, or wide enough to be one: not a candidate for a diptych or 3D. The same rule as the app
    /// (<c>app/src/lib/depth3d.ts</c>): a picture the person chose to show whole (<c>off</c>) is an ordinary photo.
    /// </summary>
    public static bool IsPanorama(Clip clip)
    {
        return clip.Kind == ClipKind.Photo && ((clip.Panorama is { } mode && mode != PanoramaModes.Off) || IsWide(clip.SourceWidth, clip.SourceHeight));
    }

    /// <summary>
    /// How much longer than a normal photo a panorama stays on screen (the director's timing): proportional to its width, about 1.66x for the narrowest
    /// panorama up to 2.5x for a very wide one, 2x for a 360° picture. Still counted in beats by the caller.
    /// </summary>
    public static double TimeFactor(MediaItem media)
    {
        return TimeFactor(Of(media), (double)media.Width / Math.Max(1, media.Height));
    }

    /// <summary>The same factor from the mode and the picture's aspect ratio (width over height).</summary>
    public static double TimeFactor(string mode, double aspect)
    {
        if (mode == PanoramaModes.Off)
        {
            return 1.0;
        }

        if (mode is PanoramaModes.Sweep or PanoramaModes.Planet or PanoramaModes.Unfold)
        {
            return 2.0;
        }

        return Math.Clamp(1.6 + ((aspect - TimeFactorFrom) * 0.3), 1.6, 2.5);
    }

    /// <summary>The mode of a photo file: pan, sweep or off. Reads the file (see <see cref="IsEquirect"/>): the probe calls it and the result travels on <see cref="MediaItem.Panorama"/>.</summary>
    public static string Detect(string path, int width, int height)
    {
        if (IsEquirect(path, width, height))
        {
            return PanoramaModes.Sweep;
        }

        return IsWide(width, height) ? PanoramaModes.Pan : PanoramaModes.Off;
    }

    /// <summary>Fit for a photo: panoramas fill the frame (the move shows the rest), everything else follows the usual aspect rule.</summary>
    public static FitMode FitFor(int width, int height, OutputSettings output, string mode)
    {
        if (mode != PanoramaModes.Off)
        {
            return FitMode.Cover;
        }

        var aspect = (double)width / Math.Max(1, height);
        var outputRatio = (double)output.Width / output.Height;
        return Math.Abs((aspect / outputRatio) - 1.0) < 0.08 ? FitMode.Cover : FitMode.ContainBlur;
    }

    /// <summary>
    /// The move over a panorama in cover mode: windows as big as the frame (a tighter one for a 360° sweep) that go from one end of the picture to the
    /// other. <paramref name="rightToLeft"/> reverses the direction. Null when the picture is not wider than the window (nothing to pan).
    /// </summary>
    public static KenBurns? Move(string mode, int width, int height, OutputSettings output, bool rightToLeft)
    {
        if (mode == PanoramaModes.Off || PanoramaModes.IsProjected(mode))
        {
            return null;
        }

        var image = FocusKenBurns.ImageRect(FitMode.Cover, width, height, output.Width, output.Height);
        var size = mode == PanoramaModes.Sweep ? 0.5 : 1.0;
        var left = image.X;
        var right = image.X + image.W - size;
        if (right - left < 0.02)
        {
            return null;
        }

        var top = mode == PanoramaModes.Sweep ? image.Y + ((image.H - size) * 0.45) : 0.0;
        var a = new Rect(Math.Round(left, 4), Math.Round(top, 4), size, size);
        var b = new Rect(Math.Round(right, 4), Math.Round(top, 4), size, size);
        return rightToLeft ? new KenBurns { From = b, To = a, Easing = Easing.EaseInOut } : new KenBurns { From = a, To = b, Easing = Easing.EaseInOut };
    }
}
