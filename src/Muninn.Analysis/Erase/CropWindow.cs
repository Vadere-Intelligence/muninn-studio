namespace Muninn.Analysis.Erase;

/// <summary>The square piece of the photo the inpainting model sees: the hole plus enough context around it.</summary>
public readonly record struct CropWindow(int X, int Y, int Side)
{
    /// <summary>
    /// Square window centred on the mask box: <paramref name="context"/> times the box's long side, but never smaller than <paramref name="minSide"/>
    /// photo pixels (so a small hole is filled at the photo's own resolution) and never bigger than the photo's short side. Shifted to stay inside the photo.
    /// </summary>
    public static CropWindow Around(int x0, int y0, int x1, int y1, int imageWidth, int imageHeight, double context = 2.5, int minSide = 512)
    {
        var longSide = Math.Max(x1 - x0 + 1, y1 - y0 + 1);
        var limit = Math.Min(imageWidth, imageHeight);
        var side = (int)Math.Ceiling(Math.Max(longSide * context, minSide));
        side = Math.Clamp(side, 1, limit);
        var cx = (x0 + x1 + 1) / 2.0;
        var cy = (y0 + y1 + 1) / 2.0;
        var x = (int)Math.Round(cx - (side / 2.0));
        var y = (int)Math.Round(cy - (side / 2.0));
        x = Math.Clamp(x, 0, imageWidth - side);
        y = Math.Clamp(y, 0, imageHeight - side);
        return new CropWindow(x, y, side);
    }

    public bool Contains(int px, int py) => px >= X && py >= Y && px < X + Side && py < Y + Side;
}
