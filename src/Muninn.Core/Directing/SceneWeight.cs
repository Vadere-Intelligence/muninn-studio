using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>
/// How many normal photo shots a scene is worth: 1 for a photo or a video, <see cref="PairLayout.TimeFactor"/> for a diptych, the panorama factor for a panorama
/// (and both for a panorama in a diptych, which never happens). The one rule for the director's ideal length, its longest-shot limit, the retimer's music trim and
/// «Seguir la estructura de la canción», so a film generated at the style's pace is not re-cut at a different one by the first re-fit.
/// </summary>
public static class SceneWeight
{
    /// <summary>The weight of a scene of a film that is already made.</summary>
    public static double Of(Clip clip)
    {
        if (clip.Kind != ClipKind.Photo)
        {
            return 1.0;
        }

        return Panoramas.TimeFactor(clip.Panorama ?? PanoramaModes.Off, (double)clip.SourceWidth / Math.Max(1, clip.SourceHeight)) * (clip.Pair is null ? 1.0 : PairLayout.TimeFactor);
    }

    /// <summary>The weight of a scene the director is planning (a photo carrying its diptych companion counts as a diptych).</summary>
    public static double Of(MediaItem media)
    {
        if (media.Kind != ClipKind.Photo)
        {
            return 1.0;
        }

        return Panoramas.TimeFactor(media.Path, media.Width, media.Height) * (media.Companion is null ? 1.0 : PairLayout.TimeFactor);
    }
}
