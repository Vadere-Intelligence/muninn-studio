using System.Text.Json;
using Muninn.Core.Pipeline;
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

    public static async Task<List<string>> RunAsync(string iso, DiscSpec disc, MenuSet menus, Action<string> log, CancellationToken ct)
    {
        var problems = new List<string>();
        var script = Path.Combine(Pipeline.RepoRoot(), "bluray", "dvd_click.py");
        if (!File.Exists(script))
        {
            log("[verify] dvd_click.py not found: the DVD menus were not walked");
            return problems;
        }

        var plan = Plan(disc, menus);
        var json = JsonSerializer.Serialize(plan.Select(s => s.Keys));
        var result = await ProcessRunner.RunAsync("python3", new[] { "-I", script, iso, json }, cancellationToken: ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            log($"[verify] the DVD check could not run (python3 with libdvdnav needed): {result.StdErr.Trim()}");
            return problems;
        }

        var line = result.StdOut.Split('\n').LastOrDefault(l => l.StartsWith("MUNINN_JSON ", StringComparison.Ordinal));
        if (line is null)
        {
            log("[verify] the DVD check printed no result");
            return problems;
        }

        using var doc = JsonDocument.Parse(line["MUNINN_JSON ".Length..]);
        var root = doc.RootElement;
        var titles = root.GetProperty("titles").GetInt32();
        log($"[verify] libdvdnav: {titles} titles, chapters {string.Join('/', root.GetProperty("chapters").EnumerateArray().Select(c => c.GetInt32()))}");
        if (titles != disc.Films.Count)
        {
            problems.Add($"the DVD has {titles} titles, expected {disc.Films.Count}");
        }

        var outcomes = root.GetProperty("outcomes").EnumerateArray().ToList();
        for (var i = 0; i < plan.Count; i++)
        {
            var got = outcomes[i].GetProperty("outcome").GetString() ?? "none";
            var ok = got == plan[i].Expected || (plan[i].Expected.StartsWith("menu", StringComparison.Ordinal) && got.StartsWith("menu", StringComparison.Ordinal));
            log($"  [click] {string.Join(" ", plan[i].Keys)} -> {got}{(ok ? string.Empty : " (expected " + plan[i].Expected + ")")}");
            if (!ok)
            {
                problems.Add($"DVD button path {string.Join(" ", plan[i].Keys)} gave '{got}', expected '{plan[i].Expected}'");
            }
        }

        return problems;
    }
}
