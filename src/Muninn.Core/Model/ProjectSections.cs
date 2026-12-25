namespace Muninn.Core.Model;

/// <summary>
/// The sections of a project («Secciones»): each film of <see cref="Project.Films"/> is one, with its own media, music and style, shown on its own in the editor
/// and put together on the same disc. A project with one film is what every version of Muninn wrote before; with several it is written as
/// <see cref="Project.SectionsVersion"/>, so an older Muninn asks to be updated instead of showing the first section as if it were the whole film.
/// </summary>
public static class ProjectSections
{
    /// <summary>The version a project is written with: the oldest one that can read it whole.</summary>
    public static int VersionFor(Project project)
    {
        return project.Films.Count > 1 ? Project.SectionsVersion : Project.CurrentVersion;
    }

    /// <summary>
    /// The project with what the sections rely on made true: every film has an id of its own (the editor and the slow results find a section by it), a film
    /// alone has no style of its own (it is the project's, where older versions look for it), and the version says whether there are sections.
    /// A project that already is so comes back as it is.
    /// </summary>
    public static Project Normalize(Project project)
    {
        var films = WithOwnIds(project.Films);
        var style = project.Style;
        if (films is [{ Style: { } own } only])
        {
            style = own;
            films = new List<Film> { only with { Style = null } };
        }

        var version = films.Count > 1 ? Project.SectionsVersion : Project.CurrentVersion;
        return ReferenceEquals(films, project.Films) && style == project.Style && version == project.Version
            ? project
            : project with { Films = films, Style = style, Version = version };
    }

    /// <summary>
    /// One section as a project of a single film, which is what the director, the preview and the export work on. The film is the same object unless it
    /// has a style of its own, which becomes the project's.
    /// </summary>
    public static Project View(Project project, Film film)
    {
        return project.Films.Count == 1 && ReferenceEquals(project.Films[0], film) && film.Style is null
            ? project
            : project with { Version = Project.CurrentVersion, Style = film.Style ?? project.Style, Films = new List<Film> { film.Style is null ? film : film with { Style = null } } };
    }

    /// <summary>Every section as a project of its own, in order.</summary>
    public static IReadOnlyList<Project> Views(Project project)
    {
        return project.Films.Select(f => View(project, f)).ToList();
    }

    /// <summary>
    /// The project after the same change of every section, each one made as if it were the whole project (its own style and look). What belongs to the project
    /// (its shape, how the media are framed) is taken from the first one.
    /// </summary>
    public static async Task<Project> ChangeEachAsync(Project project, Func<Project, Task<Project>> change)
    {
        if (project.Films.Count <= 1)
        {
            return await change(project).ConfigureAwait(false);
        }

        var changed = new List<Project>();
        foreach (var film in project.Films)
        {
            changed.Add(await change(View(project, film)).ConfigureAwait(false));
        }

        // a section that had the project's style goes on having it
        var films = changed.Select((view, i) => project.Films[i].Style is null && view.Style == project.Style ? view.Films[0] : view.Films[0] with { Style = view.Style }).ToList();
        return Normalize(changed[0] with { Style = project.Style, Films = films });
    }

    /// <summary>The sections that have scenes, each one as a project of its own: an empty one (just added) has nothing to export.</summary>
    public static IReadOnlyList<Project> WithScenes(Project project)
    {
        return Views(project).Where(p => p.Films[0].Tracks.Visual.Count > 0).ToList();
    }

    private static List<Film> WithOwnIds(List<Film> films)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        if (films.All(f => !string.IsNullOrWhiteSpace(f.Id) && taken.Add(f.Id)))
        {
            return films;
        }

        // the first film with an id keeps it; the others get the next free one
        taken = films.Where(f => !string.IsNullOrWhiteSpace(f.Id)).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var next = 1;
        return films.Select(f =>
        {
            if (!string.IsNullOrWhiteSpace(f.Id) && seen.Add(f.Id))
            {
                return f;
            }

            while (!taken.Add($"film-{next}"))
            {
                next++;
            }

            return f with { Id = $"film-{next}" };
        }).ToList();
    }
}
