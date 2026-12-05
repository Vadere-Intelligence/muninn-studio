using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Core.Model;

namespace Muninn.Analysis.Retouch;

public static class PortraitEngine
{
    /// <summary>The faces from left to right (by the centre of the box) that are big enough to retouch; the order the <c>faces</c> choice counts.</summary>
    public static List<DetectedFace> OrderFaces(IReadOnlyList<DetectedFace> faces, int width, int height)
    {
        return faces.Where(f => f.Landmarks.Length >= 10 && Math.Max(f.W * width, f.H * height) >= 0.02 * Math.Max(width, height)).OrderBy(f => f.X + (f.W / 2)).ToList();
    }

    public static RgbImage? Apply(RgbImage image, IReadOnlyList<DetectedFace> faces, PortraitRetouch settings)
    {
        return null;
    }
}
