using Muninn.Analysis.Pipeline;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>Photos whose files say where they were taken, in a film that does not know it: without a word, an agent tells the person that they have no place.</summary>
internal static class UnreadPlaces
{
    /// <summary>One is enough, and the first ones are like the rest.</summary>
    private const int MostRead = 60;

    /// <returns>Why the film has no places and how it gets them. Null when it has some, or its photos have none.</returns>
    public static SentenceText? Note(AgentFiles files, Film film)
    {
        var photos = film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo).ToList();
        return film.Tracks.Visual.Any(c => c.Place is not null) || !photos.Select(c => c.Source).Where(files.Exists).Where(MediaProbe.IsPhoto).Take(MostRead).Any(HasPlace)
            ? null
            : Out.Say(Loc.T("mcp.map.placesNotRead", ("page", Remedies.Page)));
    }

    private static bool HasPlace(string photo)
    {
        return MediaMetadata.ReadPhoto(photo).Gps is not null;
    }
}
