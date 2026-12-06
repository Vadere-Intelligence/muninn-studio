namespace Muninn.Core.Library;

/// <summary>Where the persistent library lives. The database is one file, shared by every project.</summary>
public static class LibraryPaths
{
    public const string DatabaseEnv = "MUNINN_LIBRARY";
    public const string ImportEnv = "MUNINN_IMPORT_DEST";

    /// <summary>The database file: <c>--library</c> (already resolved by the caller), then <c>MUNINN_LIBRARY</c>, then <c>~/.local/share/muninn/library.db</c>.</summary>
    public static string DatabasePath(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Path.GetFullPath(explicitPath);
        }

        var env = Environment.GetEnvironmentVariable(DatabaseEnv);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return Path.GetFullPath(env);
        }

        return Path.Combine(DataDirectory(), "library.db");
    }

    public static string DataDirectory()
    {
        return Muninn.Core.Platforms.PlatformPaths.DataRoot();
    }

    /// <summary>Default parent folder of the dated import folders (<c>~/Pictures/Muninn</c>), or <c>MUNINN_IMPORT_DEST</c>.</summary>
    public static string DefaultImportDestination()
    {
        var env = Environment.GetEnvironmentVariable(ImportEnv);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return Path.GetFullPath(env);
        }

        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures))
        {
            pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
        }

        return Path.Combine(pictures, "Muninn");
    }
}

/// <summary>Lower case without accents, for searching names and places (invariant globalization: done letter by letter).</summary>
public static class TextFold
{
    private const string Accented = "áàâäãåéèêëíìîïóòôöõúùûüñçý";
    private const string Plain = "aaaaaaeeeeiiiiooooouuuuncy";

    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            if (c is >= '\u0300' and <= '\u036F')
            {
                // a decomposed accent (macOS file names, some sidecars): the letter before it is already there
                continue;
            }

            var at = Accented.IndexOf(c, StringComparison.Ordinal);
            sb.Append(at >= 0 ? Plain[at] : c);
        }

        return sb.ToString();
    }
}
