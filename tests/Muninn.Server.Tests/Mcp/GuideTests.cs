using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Pipeline;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The guide says what the agent can do as the actions say it themselves. To write the lists again: <c>MUNINN_WRITE_GUIDE=1 dotnet test --filter GuideTests</c>.</summary>
public class GuideTests
{
    private const string Begin = "<!-- actions: written by GuideTests -->\n";
    private const string End = "<!-- end of the actions -->\n";

    private static string Guide => Path.Combine(RendererLocator.FindRepoRoot(), "docs", "MCP.md");

    [Fact]
    public void TheListsOfToolsAndActionsAreThoseThereAre()
    {
        var text = File.ReadAllText(Guide).ReplaceLineEndings("\n");
        var (start, end) = (text.IndexOf(Begin, StringComparison.Ordinal) + Begin.Length, text.IndexOf(End, StringComparison.Ordinal));
        var written = Written(AgentRegistry.Default());

        if (Environment.GetEnvironmentVariable("MUNINN_WRITE_GUIDE") == "1")
        {
            File.WriteAllText(Guide, text[..start] + written + text[end..]);
            return;
        }

        Assert.Equal(written, text[start..end]);
    }

    [Fact]
    public void EveryArgumentOfTheServerIsExplained()
    {
        var text = File.ReadAllText(Guide);

        Assert.All(Enum.GetValues<AgentSetting>().Select(McpSettings.ArgumentFor).Append(McpSettings.AllowArg).Append(McpSettings.OutputArg).Append(McpSettings.CacheArg).Append(McpSettings.ConfirmInChatArg), a => Assert.Single(text.Split('\n'), l => l.StartsWith($"| `{a}", StringComparison.Ordinal)));
    }

    /// <summary>An action that has another name since, or none, sends the agent nowhere.</summary>
    [Fact]
    public void EveryActionNamedInATextExists()
    {
        var registry = AgentRegistry.Default();
        // arguments, and a file of the examples
        var others = new[] { "job_id", "muninn_music", "video.mp4" };
        var known = registry.Tools.Concat(registry.Actions).Select(a => a.Name).Append(McpHost.RunTool).Concat(others).ToHashSet(StringComparer.Ordinal);
        var areas = string.Join('|', registry.Actions.Select(a => a.Area).Distinct());
        var name = new Regex($@"(?<![\w./-])((?:{areas})\.[a-z][a-z_0-9]*(?:\.[a-z]+)?|(?:film|disc|job|media|actions|action|muninn)_[a-z]+)(?![\w(])");
        var folder = Path.Combine(RendererLocator.FindRepoRoot(), "src", "Muninn.Core", "Localization");
        var texts = new[] { "en", "es" }.SelectMany(l => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(folder, l, "mcp.json")))!.Values)
            .Concat(registry.Tools.Concat(registry.Actions).SelectMany(a => new[] { a.Description, a.Schema.GetRawText() }))
            .Append(McpHost.Instructions)
            .Append(File.ReadAllText(Guide));

        var unknown = texts.SelectMany(t => name.Matches(t).Select(m => m.Value)).Where(n => !known.Contains(n)).Distinct().Order(StringComparer.Ordinal);

        Assert.Empty(unknown);
    }

    /// <summary>The numbers of the coverage are those of its rows, and each row that is said to have an action names one that is there.</summary>
    [Fact]
    public void TheCoverageCountsWhatItsRowsSay()
    {
        var text = File.ReadAllText(Path.Combine(RendererLocator.FindRepoRoot(), "docs", "MCP_COVERAGE.md")).ReplaceLineEndings("\n");
        var rows = Regex.Matches(text, @"^\| (\d+) \| [^|]+ \|([^|]*)\| ([a-z ]+) \|", RegexOptions.Multiline).Select(m => (Number: int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), Actions: Regex.Matches(m.Groups[2].Value, "`(.+?)`").Select(a => a.Groups[1].Value).ToList(), Result: m.Groups[3].Value)).ToList();
        var registry = AgentRegistry.Default();
        var known = registry.Tools.Concat(registry.Actions).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(Enumerable.Range(1, 206), rows.Select(r => r.Number));
        Assert.Empty(rows.SelectMany(r => r.Actions).Where(a => !known.Contains(a)));
        Assert.All(rows.Where(r => r.Result != "screen"), r => Assert.NotEmpty(r.Actions));
        Assert.Equal(
            Regex.Matches(text, @"^\| \*\*(.+?)\*\*.*\| (\d+) \|$", RegexOptions.Multiline).Select(m => (m.Groups[1].Value.ToLowerInvariant(), int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture))),
            new[] { "shown", "partly", "not shown", "screen" }.Select(result => (result, rows.Count(r => r.Result == result))));
    }

    /// <summary>What an answer says to do can be done: the extras it names are those there are, and what has no download is not said to have one.</summary>
    [Fact]
    public void EveryExtraNamedInATextCanBeDownloaded()
    {
        var registry = AgentRegistry.Default();
        var known = File.ReadAllLines(Path.Combine(RendererLocator.FindRepoRoot(), "app", "shared", "models.ts")).Select(l => Regex.Match(l, "^    id: '([a-z0-9-]+)'")).Where(m => m.Success).Select(m => m.Groups[1].Value).Append("sounds").ToHashSet(StringComparer.Ordinal);
        Assert.Contains("photos", known);
        var folder = Path.Combine(RendererLocator.FindRepoRoot(), "src", "Muninn.Core", "Localization");
        var texts = new[] { "en", "es" }.SelectMany(l => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(folder, l, "mcp.json")))!.Values)
            .Concat(registry.Tools.Concat(registry.Actions).SelectMany(a => new[] { a.Description, a.Schema.GetRawText().Replace("\\u0027", "'", StringComparison.Ordinal) }))
            .Append(File.ReadAllText(Guide)).ToList();

        var named = texts.SelectMany(t => Regex.Matches(t, @"\bextras? (?:«|'|`)([a-z][a-z0-9-]*)(?:»|'|`)").Select(m => m.Groups[1].Value)).ToList();

        Assert.NotEmpty(named);
        Assert.Empty(named.Where(n => !known.Contains(n)).Distinct());
        Assert.Empty(Remedies.Extras.Values.Except(known));
    }

    /// <summary>The pages the answers send the person to are in the repository, with the place they name.</summary>
    [Fact]
    public void ThePagesTheAnswersNameAreThere()
    {
        foreach (var link in new[] { "en", "es" }.Select(Remedies.PageIn).Append(Remedies.Guide))
        {
            var (path, place) = link[(link.IndexOf("/main/", StringComparison.Ordinal) + 6)..].Split('#') is [var p, var a] ? (p, a) : (link[(link.IndexOf("/main/", StringComparison.Ordinal) + 6)..], null);
            var page = File.ReadAllLines(Path.Combine(RendererLocator.FindRepoRoot(), path));
            Assert.True(place is null || page.Any(l => l.StartsWith('#') && l.TrimStart('#', ' ').ToLowerInvariant().Replace(' ', '-') == place), link);
        }
    }

    private static string Written(AgentRegistry registry)
    {
        var text = new StringBuilder();
        void Table(string title, IEnumerable<AgentAction> actions)
        {
            text.Append($"\n### {title}\n\n| | Permission | |\n|---|---|---|\n");
            foreach (var action in actions)
            {
                var job = action.LongJob ? " *Job.*" : string.Empty;
                text.Append($"| `{action.Name}` | {Permission(action)} | {action.Description.Replace("|", "\\|")}{job} |\n");
            }
        }

        Table("The tools", registry.Tools);
        foreach (var area in registry.Actions.GroupBy(a => a.Area).OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            Table($"`{area.Key}`", area);
        }

        return text.Append('\n').ToString();
    }

    private static string Permission(AgentAction action)
    {
        var asks = action.CanAsk ? "**asks**" : action.ReadOnly ? "looks" : action.Effects.Contains(AgentEffect.MakesFiles) ? "makes files" : action.Effects.Contains(AgentEffect.Edits) ? "edits" : "free";
        return action.Setting is { } setting ? $"{asks}, off without `{McpSettings.ArgumentFor(setting)}`" : asks;
    }
}
