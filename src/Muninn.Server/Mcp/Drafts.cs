using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Covers;
using Muninn.Core.Library;
using Muninn.Core.Media;
using Muninn.Core.Photobook;
using Muninn.Server.Mcp.Areas;

namespace Muninn.Server.Mcp;

/// <summary>
/// Designs the agent is working on and has not saved: covers and photobooks; and the filters it took out of albums. A change makes another draft and leaves the one before as it was, so going back is
/// using the earlier id. The agent gets the id and a view; what is inside (paths, places, coordinates) stays here.
/// </summary>
internal static partial class Drafts
{
    private const int MostKept = 400;

    private static readonly TimeSpan Kept = TimeSpan.FromDays(14);

    /// <param name="Film">Handle of the film it was made from.</param>
    /// <param name="Own">Texts the agent or the person wrote: they can be told back, while the ones Muninn writes may have the name of a place.</param>
    /// <param name="Places">The names of places of the film (<see cref="PaintedPlaces.NamesIn"/>).</param>
    public sealed record Cover(string Film, JsonElement Design, JsonElement? Basics, IReadOnlyList<JsonElement> Pictures, bool MapAvailable, IReadOnlyList<string> Own, IReadOnlyList<string> Places);

    /// <param name="Own">Title and subtitle, when the agent or the person wrote them.</param>
    /// <param name="Places">As in <see cref="Cover"/>.</param>
    public sealed record Book(string Film, JsonElement Layout, IReadOnlyList<IReadOnlyList<int>> Spreads, int Skipped, IReadOnlyList<string> Own, IReadOnlyList<string> Places);

    /// <summary>The filter an album had before it was changed. The agent may not know all that is in it, and can put it back.</summary>
    public sealed record AlbumFilter(long Album, LibraryFilter Filter);

    [GeneratedRegex("^(cover|book|filter)-[0-9a-f]{12}$")]
    private static partial Regex Id();

    public static string Keep<T>(AgentContext context, string kind, T draft)
    {
        var folder = Folder(context);
        var files = new DirectoryInfo(folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        foreach (var old in files.Where((f, i) => i >= MostKept || DateTime.UtcNow - f.LastWriteTimeUtc > Kept))
        {
            AppMethods.DeleteQuietly(old.FullName);
        }

        var id = $"{kind}-{Guid.NewGuid().ToString("N")[..12]}";
        StateFiles.Write(Path.Combine(folder, id + ".json"), draft);
        return id;
    }

    public static Cover GetCover(AgentContext context, string id)
    {
        var draft = Get<Cover>(context, "cover", id);
        context.Paths.CheckFiles(FilesOf(draft.Design.As<CoverDesign>()));
        return draft;
    }

    public static Book GetBook(AgentContext context, string id)
    {
        var draft = Get<Book>(context, "book", id);
        context.Paths.CheckFiles(draft.Layout.As<BookLayout>().Photos.Values.Select(p => p.Path));
        return draft;
    }

    public static LibraryFilter GetFilter(AgentContext context, string id, long album)
    {
        var draft = Get<AlbumFilter>(context, "filter", id);
        return draft.Album == album ? draft.Filter : throw AgentException.Say("unknown-draft", ("draft", id), ("kind", "filter"));
    }

    private static T Get<T>(AgentContext context, string kind, string id)
        where T : class
    {
        return Id().IsMatch(id) && id.StartsWith(kind, StringComparison.Ordinal) && StateFiles.Read<T>(Path.Combine(Folder(context), id + ".json")) is { } draft
            ? draft
            : throw AgentException.Say("unknown-draft", ("draft", Untrusted.Text(id)), ("kind", kind));
    }

    private static string Folder(AgentContext context)
    {
        return StateFiles.PrivateFolder(Path.Combine(context.Settings.StateDir, "drafts"));
    }

    /// <summary>Every file a design names, the video a still can be taken from again included.</summary>
    public static IEnumerable<string> FilesOf(CoverDesign design)
    {
        return design.Images.Append(design.Hero).Append(design.ThumbHero).Where(i => i is not null).SelectMany(i => new[] { i!.Path, i.VideoSource }).Where(p => !string.IsNullOrEmpty(p)).Select(p => p!).Distinct();
    }

    /// <summary>
    /// The design saved beside a film, or null when there is none. It is a file anyone may have written: it has to be a real file of an allowed folder, and so
    /// have the pictures it names.
    /// </summary>
    public static async Task<string?> SavedCoverAsync(AgentContext context, OpenFilm film, CancellationToken ct)
    {
        var path = (await context.Rules.QueryAsync("covers.sidecar", new { film = film.Path }, ct).ConfigureAwait(false)).Str("path");
        if (path is null)
        {
            return null;
        }

        // asked before the disk is: beside the film there may be a link to anywhere
        if (!context.Paths.MayLook(path))
        {
            throw AgentException.Say("path-not-allowed", ("path", Untrusted.Text(path, 300)));
        }

        if (!File.Exists(path) || RealFile.Info(path).Length > BookCover.MaxBytes)
        {
            return null;
        }

        try
        {
            var design = Muninn.Core.Model.ProjectJson.Deserialize<CoverDesign>(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false));
            context.Paths.CheckFiles(FilesOf(design));
            return path;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NullReferenceException)
        {
            return null;
        }
    }
}
