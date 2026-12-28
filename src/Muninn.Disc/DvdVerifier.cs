using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;
using Muninn.Core.Platforms;
using Muninn.Core.Processing;

namespace Muninn.Disc;

/// <summary>
/// Checks a DVD image with libdvdnav (through <c>bluray/dvd_click.py</c>): the disc has one title per film with the right chapters, and pressing every button of every
/// menu page with the arrow keys and OK leads where the menu says. Needs python3 with libdvdnav; without them the check says so and passes nothing silently.
/// </summary>
public static class DvdVerifier
{
    public sealed record Step(List<string> Keys, string Expected);

    /// <summary>Key sequences that reach every button of every page from the first-play menu, and what pressing OK on it must do.</summary>
    public static List<Step> Plan(DiscSpec disc, MenuSet menus)
    {
        var pages = menus.All().ToDictionary(p => p.Id);
        var order = pages.Keys.ToList();
        var steps = new List<Step>();
        var visited = new HashSet<string>();
        var queue = new Queue<(string Page, List<string> Prefix)>();
        queue.Enqueue((MenuLayout.MainId, new List<string>()));
        while (queue.Count > 0)
        {
            var (id, prefix) = queue.Dequeue();
            if (!visited.Add(id))
            {
                continue;
            }

            var page = pages[id];
            var paths = ArrowPaths(page);
            for (var index = 0; index < page.Buttons.Count; index++)
            {
                var b = page.Buttons[index];
                var keys = prefix.Concat(paths[b.Id]).Append("ok").ToList();
                var command = DvdAuthoring.Command(b, disc, order);
                string expected;
                if (b.Role == MenuButtonRole.Chapter)
                {
                    var film = disc.Films.Select(f => f.Id).ToList().IndexOf(b.FilmId!) + 1;
                    var chapter = int.Parse(b.ContentRef![(b.ContentRef.LastIndexOf('c') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
                    expected = $"title {film} chapter {DvdAuthoring.EffectiveChapter(disc.Films[film - 1], chapter)}";
                }
                else if (b.Role == MenuButtonRole.Navigate && b.Target is { } t && pages.ContainsKey(t))
                {
                    expected = "menu button 1";
                    queue.Enqueue((t, keys));
                }
                else if (b.Role == MenuButtonRole.Audio)
                {
                    expected = "menu button 1";
                }
                else
                {
                    var film = command.Contains("jump title ", StringComparison.Ordinal) ? int.Parse(command[(command.IndexOf("jump title ", StringComparison.Ordinal) + 11)..].Split(' ', ';')[0], System.Globalization.CultureInfo.InvariantCulture) : 1;
                    expected = $"title {film} chapter 1";
                }

                steps.Add(new Step(keys, expected));
            }
        }

        return steps;
    }

    private static Dictionary<string, List<string>> ArrowPaths(MenuPageDef page)
    {
        var links = MenuNav.Links(page.Buttons);
        var start = page.Buttons[0].Id;
        var paths = new Dictionary<string, List<string>> { [start] = new() };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            var l = links[at];
            foreach (var (key, next) in new[] { ("up", l.Up), ("down", l.Down), ("left", l.Left), ("right", l.Right) })
            {
                if (!paths.ContainsKey(next))
                {
                    paths[next] = paths[at].Append(key).ToList();
                    queue.Enqueue(next);
                }
            }
        }

        return paths;
    }

    /// <summary>What the check found. <paramref name="NotRun"/>: why the menus could not be walked (technical text), null when they were.</summary>
    public sealed record Outcome(IReadOnlyList<string> Problems, string? NotRun = null);

    /// <summary>Whether the menus of a DVD could be walked on this computer: it takes a Python that finds libdvdnav.</summary>
    public static async Task<bool> CanRunAsync(CancellationToken ct)
    {
        var script = Path.Combine(Pipeline.RepoRoot(), "bluray", "dvd_click.py");
        try
        {
            return File.Exists(script) && (await ProcessRunner.RunAsync(OpenBdAuthTools.BundledPython() ?? "python3", new[] { "-I", script, "--check" }, cancellationToken: ct).ConfigureAwait(false)).ExitCode == 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or ToolFailedException)
        {
            return false;
        }
    }

    /// <summary>Walks the menus of a finished image. The disc is already made, so nothing that stops the check throws: it comes back as <see cref="Outcome.NotRun"/>.</summary>
    public static Task<Outcome> RunAsync(string iso, DiscSpec disc, MenuSet menus, Action<string> log, CancellationToken ct)
    {
        return RunAsync(OpenBdAuthTools.BundledPython() ?? "python3", iso, Plan(disc, menus), disc.Films.Count, log, ct);
    }

    internal static async Task<Outcome> RunAsync(string python, string iso, IReadOnlyList<Step> plan, int films, Action<string> log, CancellationToken ct)
    {
        Outcome NotRun(string reason)
        {
            log($"[verify] the DVD menus were not walked: {reason}");
            return new Outcome(Array.Empty<string>(), reason);
        }

        var script = Path.Combine(Pipeline.RepoRoot(), "bluray", "dvd_click.py");
        if (!File.Exists(script))
        {
            return NotRun("dvd_click.py not found");
        }

        var json = JsonSerializer.Serialize(plan.Select(s => s.Keys));
        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync(python, new[] { "-I", script, iso, json }, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or ToolFailedException)
        {
            return NotRun(ex.Message);
        }

        if (result.ExitCode != 0)
        {
            var error = result.StdErr.Trim();
            if (result.StdErr.Contains(CannotOpen, StringComparison.Ordinal))
            {
                // the library is there and it is the image it refuses: a fault of the disc
                log($"[verify] libdvdnav cannot open the image: {error}");
                return new Outcome(new[] { "libdvdnav cannot open the DVD image" });
            }

            return NotRun(error.Length == 0 ? $"exit code {result.ExitCode}" : error);
        }

        return Read(result.StdOut, plan, films, log) is { } problems ? new Outcome(problems) : NotRun("the check printed no result that can be read");
    }

    /// <summary>
    /// What the person is told when the menus were not walked, or null where they can do nothing about it: no installer carries the tools of a DVD, whoever has
    /// them on Linux or macOS can add libdvdnav the same way, and on Windows nobody distributes it. The log and <c>verified</c> say it everywhere.
    /// </summary>
    internal static string? NotWalkedWarning(OsKind os)
    {
        return os == OsKind.Windows ? null : Loc.T("disc.verify.dvdNotWalked");
    }

    private const string Marker = "MUNINN_JSON ";

    /// <summary>What dvd_click.py writes when libdvdnav refuses the image (and not when the library itself is missing).</summary>
    private const string CannotOpen = "MUNINN_CANNOT_OPEN ";

    /// <summary>
    /// The problems in what dvd_click.py printed, or null when it holds no whole result. libdvdnav and libdvdread write their own notices to the same output, with
    /// no line end, so the result may have their text before and after it on its line.
    /// </summary>
    internal static List<string>? Read(string output, IReadOnlyList<Step> plan, int films, Action<string> log)
    {
        var at = output.LastIndexOf(Marker, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        try
        {
            // one JSON value from there on: what follows it is not part of the result
            var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(output[(at + Marker.Length)..]));
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            var outcomes = root.GetProperty("outcomes").EnumerateArray().Select(o => o.GetProperty("outcome").GetString() ?? "none").ToList();
            if (outcomes.Count != plan.Count)
            {
                return null;
            }

            var problems = new List<string>();
            var titles = root.GetProperty("titles").GetInt32();
            log($"[verify] libdvdnav: {titles} titles, chapters {string.Join('/', root.GetProperty("chapters").EnumerateArray().Select(c => c.GetInt32()))}");
            if (titles != films)
            {
                problems.Add($"the DVD has {titles} titles, expected {films}");
            }

            for (var i = 0; i < plan.Count; i++)
            {
                var got = outcomes[i];
                var ok = got == plan[i].Expected || (plan[i].Expected.StartsWith("menu", StringComparison.Ordinal) && got.StartsWith("menu", StringComparison.Ordinal));
                log($"  [click] {string.Join(" ", plan[i].Keys)} -> {got}{(ok ? string.Empty : " (expected " + plan[i].Expected + ")")}");
                if (!ok)
                {
                    problems.Add($"DVD button path {string.Join(" ", plan[i].Keys)} gave '{got}', expected '{plan[i].Expected}'");
                }
            }

            return problems;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            log($"[verify] the result of the DVD check cannot be read: {ex.Message}");
            return null;
        }
    }
}
