namespace Muninn.Core.Directing;

/// <summary>
/// The person's global preferences for the automatic transition pick: favourites (picked more often) and banned ones (never
/// picked automatically, still selectable by hand). Each list holds transition names and/or family names («3D», «Cortinillas»).
/// The app sends them with <c>transition.setPrefs</c> at start-up and whenever they change; the server keeps them in memory.
/// </summary>
public sealed record TransitionPrefs(string[] Favourite, string[] Banned)
{
    /// <summary>How much more a favourite weighs in the random pick (tunable).</summary>
    public const double FavouriteBoost = 4.0;

    /// <summary>What is used when the whole pool is banned.</summary>
    public const string Fallback = "fade";

    public static TransitionPrefs None { get; } = new([], []);

    private static volatile TransitionPrefs _current = None;

    /// <summary>The preferences the picks use when none are passed explicitly.</summary>
    public static TransitionPrefs Current
    {
        get => _current;
        set => _current = value is null ? None : new TransitionPrefs(value.Favourite ?? [], value.Banned ?? []);
    }

    private static bool Matches(string[]? list, TransitionInfo t)
    {
        return list is { Length: > 0 } && (Array.IndexOf(list, t.Name) >= 0 || Array.IndexOf(list, t.Family ?? "Efectos") >= 0);
    }

    public bool IsBanned(TransitionInfo t)
    {
        return Matches(Banned, t);
    }

    /// <summary>Weight multiplier: 1 normally, <see cref="FavouriteBoost"/> for a favourite (a ban wins over a favourite).</summary>
    public double Multiplier(TransitionInfo t)
    {
        return Matches(Favourite, t) ? FavouriteBoost : 1.0;
    }
}
