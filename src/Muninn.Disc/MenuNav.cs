namespace Muninn.Disc;

/// <summary>Where each arrow key of the remote leads from one button.</summary>
public sealed record NavLinks(string Up, string Down, string Left, string Right);

/// <summary>
/// The arrow-key navigation OpenBDAuth writes into the disc (<c>MenuLayoutEngine.link_spatial</c>), ported so the app can simulate the remote
/// and the tests can check that every button can be reached: in each direction the nearest button in the 45 degree cone whose centre lies
/// more than half a button further (sideways offset counts double); with none in the cone, the nearest ahead; with none ahead, the opposite
/// side (wrap-around); else the button itself.
/// </summary>
public static class MenuNav
{
    public static Dictionary<string, NavLinks> Links(IReadOnlyList<MenuButtonDef> buttons)
    {
        var result = new Dictionary<string, NavLinks>();
        // OpenBDAuth numbers buttons from 1 in page order and breaks ties by that number.
        var order = buttons.Select((b, i) => (b, i)).ToDictionary(x => x.b.Id, x => x.i);
        double Cx(MenuButtonDef b) => b.Rect.X + (b.Rect.W / 2.0);
        double Cy(MenuButtonDef b) => b.Rect.Y + (b.Rect.H / 2.0);

        string Target(MenuButtonDef from, int axis, int sign)
        {
            var size = axis == 1 ? from.Rect.H : from.Rect.W;
            double Primary(MenuButtonDef o) => ((axis == 1 ? Cy(o) - Cy(from) : Cx(o) - Cx(from)) * sign);
            double Lateral(MenuButtonDef o) => axis == 1 ? Math.Abs(Cx(o) - Cx(from)) : Math.Abs(Cy(o) - Cy(from));
            var others = buttons.Where(o => o.Id != from.Id).ToList();
            var ahead = others.Where(o => Primary(o) > size / 2.0).ToList();
            var inCone = ahead.Where(o => Lateral(o) <= Primary(o)).ToList();
            var behind = others.Where(o => Primary(o) < -size / 2.0).ToList();
            MenuButtonDef? pick = null;
            if (inCone.Count > 0)
            {
                pick = inCone.OrderBy(o => Primary(o) + (2 * Lateral(o))).ThenBy(o => order[o.Id]).First();
            }
            else if (ahead.Count > 0)
            {
                pick = ahead.OrderBy(o => Primary(o) + (2 * Lateral(o))).ThenBy(o => order[o.Id]).First();
            }
            else if (behind.Count > 0)
            {
                var far = behind.Min(Primary);
                pick = behind.OrderBy(o => (2 * Lateral(o)) + Primary(o) - far).ThenBy(o => order[o.Id]).First();
            }

            return (pick ?? from).Id;
        }

        foreach (var b in buttons)
        {
            result[b.Id] = new NavLinks(Target(b, 1, -1), Target(b, 1, 1), Target(b, 0, -1), Target(b, 0, 1));
        }

        return result;
    }

    /// <summary>Buttons that can be reached from <paramref name="start"/> using only the arrow keys.</summary>
    public static HashSet<string> Reachable(IReadOnlyList<MenuButtonDef> buttons, string start)
    {
        var links = Links(buttons);
        var seen = new HashSet<string> { start };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var at = links[queue.Dequeue()];
            foreach (var next in new[] { at.Up, at.Down, at.Left, at.Right })
            {
                if (seen.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        return seen;
    }

    /// <summary>
    /// Checks a whole menu set like a person with a remote: every page can be reached from the main menu by pressing OK on buttons,
    /// every button of a page can be reached with the arrow keys, and every target exists. Returns the problems (empty = fine).
    /// </summary>
    public static List<string> Verify(MenuSet menus, IEnumerable<string> filmTargets)
    {
        var problems = new List<string>();
        var pages = menus.All().ToDictionary(p => p.Id);
        var films = new HashSet<string>(filmTargets);
        var visited = new HashSet<string> { MenuLayout.MainId };
        var queue = new Queue<string>();
        queue.Enqueue(MenuLayout.MainId);
        while (queue.Count > 0)
        {
            var page = pages[queue.Dequeue()];
            if (page.Buttons.Count == 0)
            {
                problems.Add($"{page.Id} has no buttons");
                continue;
            }

            var reachable = Reachable(page.Buttons, page.Buttons[0].Id);
            foreach (var b in page.Buttons.Where(b => !reachable.Contains(b.Id)))
            {
                problems.Add($"{page.Id}: button {b.Id} cannot be reached with the arrow keys");
            }

            foreach (var b in page.Buttons)
            {
                if (b.Role == MenuButtonRole.Navigate && b.Target is { } target)
                {
                    if (pages.ContainsKey(target))
                    {
                        if (visited.Add(target))
                        {
                            queue.Enqueue(target);
                        }
                    }
                    else if (!films.Contains(target))
                    {
                        problems.Add($"{page.Id}: button {b.Id} leads to unknown target {target}");
                    }
                }
                else if (b.Role != MenuButtonRole.Navigate && b.FilmId is null)
                {
                    problems.Add($"{page.Id}: button {b.Id} has no film");
                }
            }
        }

        problems.AddRange(pages.Keys.Where(k => !visited.Contains(k)).Select(k => $"page {k} cannot be reached from the main menu"));
        return problems;
    }
}
