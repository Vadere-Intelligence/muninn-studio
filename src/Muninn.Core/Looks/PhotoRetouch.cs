using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Core.Looks;

/// <summary>Spot healing, clone and portrait retouching of a normalised photo (implemented in Muninn.Analysis; Core only knows the contract).</summary>
public interface IPhotoRetoucher
{
    /// <summary>True when the face detector that portrait retouching needs is installed (healing and clone need no model).</summary>
    bool PortraitAvailable { get; }

    /// <summary>
    /// What besides the strokes decides how big heals come out (empty when nothing does; «L» when the LaMa inpainter takes them). Every key that names a
    /// spot result (preview, markers, the cache itself) includes it, so installing the model later cannot leave the preview on an older picture than the export.
    /// </summary>
    string SpotFlavour => "";

    /// <summary>The photo with every spot operation applied in order, at the same size. Cached by the implementation.</summary>
    Task<NormalizedAsset> SpotsAsync(NormalizedAsset source, IReadOnlyList<SpotOp> ops, string cacheDir, CancellationToken ct);

    /// <summary>The photo with the faces retouched, at the same size. Returns <paramref name="source"/> when no face qualifies. Cached by the implementation.</summary>
    Task<NormalizedAsset> PortraitAsync(NormalizedAsset source, PortraitRetouch portrait, string cacheDir, CancellationToken ct);
}

/// <summary>Which spot operations and portrait settings of a clip count, their defaults and the keys that say "same retouching".</summary>
public static class RetouchPolicy
{
    /// <summary>Most spot operations a clip keeps.</summary>
    public const int MaxSpots = 96;

    public const string Heal = "heal";
    public const string Clone = "clone";
    public const double DefaultAmount = 0.6;
    public const double DefaultFeather = 0.5;

    private const string SpotVersion = "sp1";
    private const string PortraitVersion = "po1";

    /// <summary>The spot operations that do something, in order, at most <see cref="MaxSpots"/>.</summary>
    public static IReadOnlyList<SpotOp> ActiveSpots(Clip clip)
    {
        if (clip.Kind != ClipKind.Photo || clip.Look?.Spots is not { Count: > 0 } ops)
        {
            return Array.Empty<SpotOp>();
        }

        return ops.Where(IsUsable).Take(MaxSpots).ToList();
    }

    public static bool IsUsable(SpotOp op)
    {
        if (op.Enabled == false || op.Points.Count == 0 || op.Radius <= 0)
        {
            return false;
        }

        return op.Kind switch
        {
            Heal => true,
            Clone => op.Source is not null,
            _ => false,
        };
    }

    public static bool WantsSpots(Clip clip) => ActiveSpots(clip).Count > 0;

    /// <summary>The portrait settings when the switch is on and at least one tool has strength; otherwise null.</summary>
    public static PortraitRetouch? ActivePortrait(Clip clip)
    {
        if (clip.Kind != ClipKind.Photo || clip.Look?.Portrait is not { Enabled: true } portrait)
        {
            return null;
        }

        return SkinAmount(portrait) + EyesAmount(portrait) + TeethAmount(portrait) > 0.001 ? portrait : null;
    }

    public static bool WantsPortrait(Clip clip) => ActivePortrait(clip) is not null;

    public static double Master(PortraitRetouch p) => Math.Clamp(p.Amount ?? DefaultAmount, 0, 1);

    public static double SkinAmount(PortraitRetouch p) => Master(p) * Math.Clamp(p.Skin ?? 1, 0, 1);

    public static double EyesAmount(PortraitRetouch p) => Master(p) * Math.Clamp(p.Eyes ?? 1, 0, 1);

    public static double TeethAmount(PortraitRetouch p) => Master(p) * Math.Clamp(p.Teeth ?? 1, 0, 1);

    /// <summary>Stable text of the usable spot operations mixed with the algorithm version; empty when there are none.</summary>
    public static string SpotKey(IReadOnlyList<SpotOp> ops)
    {
        if (ops.Count == 0)
        {
            return "";
        }

        var text = new StringBuilder(SpotVersion);
        foreach (var o in ops)
        {
            text.Append('|').Append(o.Kind).Append(':').Append(F(o.Radius)).Append(':').Append(F(o.Feather ?? DefaultFeather)).Append(':').Append(F(o.Opacity ?? 1));
            if (o.Source is { } s)
            {
                text.Append(":s").Append(F(s.X)).Append(',').Append(F(s.Y));
            }

            foreach (var p in o.Points)
            {
                text.Append(':').Append(F(p.X)).Append(',').Append(F(p.Y));
            }
        }

        return Hash(text.ToString());
    }

    public static string SpotKey(Clip clip) => SpotKey(ActiveSpots(clip));

    /// <summary>Stable text of the portrait settings (strengths and chosen faces) with the algorithm version; empty when nothing is on.</summary>
    public static string PortraitKey(PortraitRetouch? portrait)
    {
        if (portrait is null || SkinAmount(portrait) + EyesAmount(portrait) + TeethAmount(portrait) <= 0.001)
        {
            return "";
        }

        var faces = portrait.Centers is { Count: > 0 } centers
            ? "c" + string.Join(';', centers.Select(c => F(c.X) + "," + F(c.Y)).OrderBy(t => t, StringComparer.Ordinal))
            : portrait.Faces is { Count: > 0 } list ? string.Join(',', list.Distinct().OrderBy(i => i)) : "all";
        return Hash($"{PortraitVersion}|{F(SkinAmount(portrait))}|{F(EyesAmount(portrait))}|{F(TeethAmount(portrait))}|{faces}");
    }

    public static string PortraitKey(Clip clip) => PortraitKey(ActivePortrait(clip));

    private static string F(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);

    private static string Hash(string text) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..16];
}

/// <summary>Process-wide default retoucher, registered like <see cref="PhotoErasers"/>.</summary>
public static class PhotoRetouchers
{
    public static IPhotoRetoucher? Default { get; set; }
}
