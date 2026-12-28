using System.Text.RegularExpressions;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>
/// Text that other people wrote (the tags of a song, the credits of a project, the code of an effect) goes to the agent as data, clean and cut to
/// <see cref="Untrusted.MaxLength"/>. What is marked with <see cref="Out.Say"/> goes whole, as something Muninn says: it has to come from the catalogue, or be in the
/// list below with the reason. It is the code that is read, so a new one is found without an example of it.
/// </summary>
public sealed partial class AnswerTextTests
{
    /// <summary>What is said and is not a call to the catalogue on the spot. Whoever adds a line follows the text to where it is written, and has it read by another person.</summary>
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
        ["ActionsArea.cs: a.Description"] = "written in the code of the action",
        ["AgentAnswer.cs: error.Message"] = "the sentence of an error, whose values are looked at below",
        ["AgentRunner.cs: l.Text"] = "what the person is asked: a Question, which is only made of the catalogue and of names in their marks",
        ["AppArea.cs: Remedies.Hint(i.Str(\"id\")!, i.Str(\"hint\"))"] = "SystemCheck: from the catalogue, with a command written in the code",
        ["AreaTools.cs: OnlineMaps.Note(context.Settings, films)"] = "from the catalogue",
        ["AreaTools.cs: Untrusted.Text(l, LongestWarning)"] = "warnings of the engine: from the catalogue, but the name of a file or a section may be in them, so they are cut",
        ["CheckArea.cs: Preflight.DiscNotes(format)"] = "from the catalogue",
        ["CheckArea.cs: missing"] = "from the catalogue",
        ["CheckArea.cs: missingForFilm"] = "from the catalogue",
        ["DiscArea.cs: problems"] = "from the catalogue: what the check of the disc found",
        ["DiscMenuArea.cs: Preflight.DiscNotes(format)"] = "from the catalogue",
        ["ExtrasArea.cs: e.Enables"] = "from the catalogue of the app",
        ["FilmArea.cs: AppMethods.SkippedMessage(s.Reason)"] = "from the catalogue: a reason it does not know has a sentence too",
        ["FilmArea.cs: ExcludedReasons.Describe(g.First().Reasons.FirstOrDefault() ?? string.Empty).Text"] = "from the catalogue: a reason it does not know has a sentence too",
        ["Preflight.cs: missing"] = "from the catalogue",
        ["ReadViews.cs: t"] = "only for the fields of the test below",
        ["SceneArea.cs: r.GetString()"] = "ExcludedReasons.Describe: from the catalogue, a reason it does not know has a sentence too",
        ["SceneArea.cs: u.Reason"] = "AppMethods.SkippedMessage: from the catalogue, a reason it does not know has a sentence too",
        ["VideoArea.cs: VideoErasePack.LicenceNote"] = "from the catalogue",
        ["Views.cs: error.Message"] = "the sentence of an error, whose values are looked at below",
    };

    /// <summary>The sentences that the rules of the app write themselves. A field that the project may fill is a plain string.</summary>
    private static readonly Dictionary<string, string> Sentences = new(StringComparer.Ordinal)
    {
    };

    /// <summary>Values of a sentence that look like a text of a file and are not.</summary>
    private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal)
    {
        ["person.Id"] = "a number",
        ["job.Id"] = "Muninn makes it",
        ["action.Name"] = "the name of an action, written in its code",
        ["film.Path"] = "a path that was opened, which the agent has to be able to give back",
        ["field.Name"] = "the name of an argument, written in the code of the action",
        ["MenuThemes.FindOrDefault(menu.Template).Name"] = "from the catalogue",
    };

    [Fact]
    public void WhatMuninnSaysComesFromTheCatalogue()
    {
        var said = Code().SelectMany(f => SaidIn(f.Code).Select(s => $"{f.Name}: {s}")).Where(s => !Regex.IsMatch(s, @"^\S+: (?:Core\.Localization\.)?Loc\.T\(")).Distinct().ToList();

        None(said.Except(Reviewed.Keys).Order(StringComparer.Ordinal));
        None(Reviewed.Keys.Except(said));
    }

    [Fact]
    public void AnAnswerOfTheRulesOnlyHasSentencesWhereTheyWriteThem()
    {
        var found = typeof(AgentAction).Assembly.GetTypes().Where(t => t.Namespace == "Muninn.Server.Mcp.Areas" && !t.Name.StartsWith('<'))
            .SelectMany(t => t.GetProperties().Where(p => p.PropertyType.ToString().Contains(nameof(SentenceText), StringComparison.Ordinal)).Select(p => $"{t.Name}.{p.Name}")).ToList();

        None(found.Except(Sentences.Keys));
        Assert.Empty(Sentences.Keys.Except(found));
    }

    [Fact]
    public void ANameInsideASentenceIsCutLikeAnyOther()
    {
        var loose = Code().SelectMany(f => SayCall().Matches(f.Code).SelectMany(m => Parts(Inside(f.Code, m.Index + m.Length - 1))).Select(p => Value().Match(p)).Where(m => m.Success).Select(m => (f.Name, Value: m.Groups[1].Value.Trim())))
            .Where(v => FromAFile().IsMatch(v.Value) && !Values.ContainsKey(v.Value)).Select(v => $"{v.Name}: {v.Value}").Distinct().Order(StringComparer.Ordinal);

        None(loose);
    }

    [Fact]
    public void WhatIsSaidIsFoundHoweverItIsWritten()
    {
        const string code = "a = Out.Say(Text(r, \"why\")), b = lines.Split(\"(\").Select(Out.Say), c = song.Credits().Select(Out.Say).ToList(), d = Out.Say(Loc.T(\"x\", (\"n\", 1)))";

        Assert.Equal(new[] { "Text(r, \"why\")", "lines.Split(\"(\")", "song.Credits()", "Loc.T(\"x\", (\"n\", 1))" }.Order(), SaidIn(code).Order());
    }

    /// <summary>With all of them in the message: a list is cut where it is needed most.</summary>
    private static void None(IEnumerable<string> found)
    {
        var all = string.Join(Environment.NewLine, found);
        Assert.True(all.Length == 0, all);
    }

    private static IEnumerable<(string Name, string Code)> Code()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Muninn.sln")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new InvalidOperationException("Not in the repository.");
        }

        return Directory.EnumerateFiles(Path.Combine(folder, "src", "Muninn.Server", "Mcp"), "*.cs", SearchOption.AllDirectories).Select(f => (Path.GetFileName(f), File.ReadAllText(f)));
    }

    /// <summary>What is given to <c>Out.Say</c>: its argument, or the list whose every line goes through it.</summary>
    private static IEnumerable<string> SaidIn(string code)
    {
        foreach (Match call in Regex.Matches(code, @"\bOut\.Say\b"))
        {
            var after = call.Index + call.Length;
            if (code[after] == '(')
            {
                yield return Inside(code, after);
            }
            else if (code[..call.Index].EndsWith(".Select(", StringComparison.Ordinal))
            {
                yield return ListBefore(code, call.Index - ".Select(".Length);
            }
            else if (code[after] != '"' && !code[..call.Index].EndsWith("cref=\"", StringComparison.Ordinal))
            {
                yield return "handed over: " + code[Math.Max(0, call.Index - 60)..after];
            }
        }
    }

    private static string Inside(string code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            i = SkipText(code, i);
            depth += code[i] is '(' or '[' or '{' ? 1 : code[i] is ')' or ']' or '}' ? -1 : 0;
            if (depth == 0)
            {
                return code[(open + 1)..i];
            }
        }

        throw new InvalidOperationException("A bracket is not closed.");
    }

    /// <summary>The expression that ends at a place: names, points, texts and brackets, backwards.</summary>
    private static string ListBefore(string code, int end)
    {
        var start = end;
        for (var depth = 0; start > 0; start--)
        {
            var before = code[start - 1];
            if (before == '"')
            {
                start = code.LastIndexOf('"', start - 2) + 1;
                continue;
            }

            if (depth == 0 && !(char.IsLetterOrDigit(before) || before is '.' or '_' or '?' or '!' or ')' or ']'))
            {
                break;
            }

            depth += before is ')' or ']' ? 1 : before is '(' or '[' ? -1 : 0;
        }

        return code[start..end];
    }

    private static IEnumerable<string> Parts(string arguments)
    {
        var start = 0;
        var depth = 0;
        for (var i = 0; i < arguments.Length; i++)
        {
            i = SkipText(arguments, i);
            depth += arguments[i] is '(' or '[' or '{' ? 1 : arguments[i] is ')' or ']' or '}' ? -1 : 0;
            if (depth == 0 && arguments[i] == ',')
            {
                yield return arguments[start..i].Trim();
                start = i + 1;
            }
        }

        yield return arguments[start..].Trim();
    }

    /// <summary>The closing quote of a text, or the same place outside one.</summary>
    private static int SkipText(string code, int at)
    {
        if (code[at] != '"')
        {
            return at;
        }

        for (at++; code[at] != '"'; at++)
        {
            at += code[at] == '\\' ? 1 : 0;
        }

        return at;
    }

    [GeneratedRegex(@"\b(?:AgentException\.Say|MontageSupport\.Say|Loc\.T)\(")]
    private static partial Regex SayCall();

    [GeneratedRegex(@"^\(\s*""\w+""\s*,(.*)\)$", RegexOptions.Singleline)]
    private static partial Regex Value();

    [GeneratedRegex(@"^(?!Untrusted\.Text\().*\.(?:Id|Name|Title|Artist|Album|Label|Text|Source|File|Path|Credit)!?$", RegexOptions.Singleline)]
    private static partial Regex FromAFile();
}
