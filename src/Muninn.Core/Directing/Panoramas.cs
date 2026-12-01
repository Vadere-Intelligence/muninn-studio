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
}

/// <summary>
/// Panoramic photos (very wide, or 360° equirectangular) are panned across instead of letterboxed. The maths are in layout space, the output frame
/// normalised to 0..1, like <see cref="FocusKenBurns"/>; the app mirrors them in <c>app/src/lib/panorama.ts</c>.
/// </summary>
public static class Panoramas
{
    /// <summary>Width over height from which a photo counts as a panorama.</summary>
    public const double MinAspect = 2.2;

    /// <summary>How far from 2:1 a picture may be and still be a 360° candidate (it also needs the metadata).</summary>
    private const double EquirectTolerance = 0.12;

    /// <summary>A wide photo by shape alone.</summary>
    public static bool IsWide(int width, int height)
    {
        return height > 0 && (double)width / height >= MinAspect;
    }

    /// <summary>Reads the start of the file for the Google panorama tag (<c>GPano:ProjectionType = equirectangular</c>). Cheap: only for 2:1 pictures.</summary>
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

    /// <summary>The mode the director picks for a photo: pan, sweep or off.</summary>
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
        if (mode == PanoramaModes.Off)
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
