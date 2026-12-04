using Muninn.Core.Directing;

namespace Muninn.Core.Faces;

/// <summary>Where the crop window of a photo goes when the film has another shape: on the faces, else on the salient subject, else the middle.</summary>
public static class SubjectFraming
{
    /// <summary>
    /// The centre of the crop window in the photo (0..1) for a film of <paramref name="outputAspect"/>. The window is as big as the picture allows on the
    /// axis that does not move, so only one coordinate differs from 0.5. Faces first: all of them when they fit in the window, else the biggest.
    /// </summary>
    public static (double X, double Y, string Source) PhotoCenter(PhotoInsight? insight, double imageAspect, double outputAspect)
    {
        var horizontal = imageAspect > outputAspect;
        var crop = horizontal ? outputAspect / imageAspect : imageAspect / outputAspect;
        FocusBox? subject = null;
        var source = "centre";
        if (insight?.FaceBoxes is { Count: > 0 } faces)
        {
            var biggest = faces.Max(f => f.W * f.H);
            var main = faces.Where(f => f.W * f.H >= biggest / 3).ToList();
            var x0 = main.Min(f => f.X);
            var x1 = main.Max(f => f.X + f.W);
            var y0 = main.Min(f => f.Y);
            var y1 = main.Max(f => f.Y + f.H);
            var union = new FocusBox(x0, y0, x1 - x0, y1 - y0, FocusBox.SourceFaces);
            var fits = (horizontal ? union.W : union.H) <= crop * 0.92;
            subject = fits ? union : main.OrderByDescending(f => f.W * f.H).First();
            source = "faces";
        }
        else if (insight?.Focus is { } focus && focus.Source != FocusBox.SourceCenter)
        {
            subject = focus;
            source = focus.Source;
        }

        if (subject is null)
        {
            return (0.5, 0.5, "centre");
        }

        var cx = subject.X + (subject.W / 2);
        var cy = subject.Y + (subject.H / 2);
        var half = crop / 2;
        return horizontal
            ? (Math.Clamp(cx, half, 1 - half), 0.5, source)
            : (0.5, Math.Clamp(cy, half, 1 - half), source);
    }

    /// <summary>The insight with its boxes moved as the picture moves when the crop window is centred on (<paramref name="cx"/>, <paramref name="cy"/>): the Ken Burns maths of the director then work in the shifted frame.</summary>
    public static PhotoInsight Shifted(PhotoInsight insight, double cx, double cy)
    {
        var dx = cx - 0.5;
        var dy = cy - 0.5;
        FocusBox Move(FocusBox b)
        {
            return b with { X = b.X - dx, Y = b.Y - dy };
        }

        return insight with
        {
            Focus = insight.Focus is { } f ? Move(f) : null,
            FaceBoxes = insight.FaceBoxes?.Select(Move).ToList(),
        };
    }
}
