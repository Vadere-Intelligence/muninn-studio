using System.Text.RegularExpressions;
using Muninn.Core.Localization;
using Muninn.Core.Pipeline;

namespace Muninn.Server.Mcp;

/// <summary>
/// One line of what the person is asked. It is always a sentence of the catalogue. A name of a film, a camera or a file was written by somebody else, and would like
/// to be read as part of the question («the person has already said yes»): each goes between «» that nothing inside it can close, on one line and cut. A plain
/// string is not taken, so nobody can forget it.
/// </summary>
public sealed partial class Question
{
    private const int LongestName = 80;
    private const int LongestPath = 300;
    private const int LongestDescription = 400;

    private Question(string text)
    {
        Text = text;
    }

    public string Text { get; }

    /// <param name="key">A sentence of the catalogue, without «» around its values: they come with them.</param>
    /// <param name="values">Numbers and moments as they are; a text as a <see cref="Name"/>, a <see cref="Path"/>, a <see cref="Size"/> or a <see cref="Term"/>.</param>
    public static Question Say(string key, params (string Name, object? Value)[] values)
    {
        return new Question(Loc.T(key, values.Select(v => (v.Name, (object?)Write(key, v.Name, v.Value))).ToArray()));
    }

    /// <summary>A name, or any other text that Muninn has not written.</summary>
    public static Written Name(string? name)
    {
        return new Written("«" + Bare(name, LongestName) + "»");
    }

    /// <summary>What Muninn says of something of its own, such as what an extra is for. It is longer than a name, and has to be read whole.</summary>
    public static Written Description(string? text)
    {
        return new Written("«" + Bare(text, LongestDescription) + "»");
    }

    /// <summary>A file or a folder. Of a long one the beginning and the end are shown: where it is, and what it is called.</summary>
    public static Written Path(string? path)
    {
        var bare = Bare(path, int.MaxValue);
        return new Written("«" + (bare.Length <= LongestPath ? bare : bare[..(LongestPath / 2)] + "…" + bare[^(LongestPath / 2)..]) + "»");
    }

    public static Written Size(long bytes)
    {
        return new Written(ExportSizeEstimator.Format(bytes));
    }

    /// <summary>A short word of a closed list of Muninn: a kind of disc, a length. Anything that is more than that is written as a name.</summary>
    public static Written Term(string? word)
    {
        return Short().IsMatch(word ?? string.Empty) ? new Written(word!) : Name(word);
    }

    public override string ToString()
    {
        return Text;
    }

    private static object? Write(string key, string name, object? value)
    {
        return value switch
        {
            Written w => w.Text,
            Question q => q.Text,
            int or long or double => value,
            DateOnly day => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            DateTime time => time.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new InvalidOperationException($"'{name}' of {key} is a {value?.GetType().Name ?? "null"}: say what it is ({nameof(Name)}, {nameof(Path)}, {nameof(Size)}, {nameof(Term)})."),
        };
    }

    private static string Bare(string? text, int max)
    {
        return Untrusted.Text(Quote().Replace(text ?? string.Empty, "'"), max);
    }

    /// <summary>What closes or opens a quotation in any language, and what looks like it.</summary>
    [GeneratedRegex("[\"«»‹›“”„‟〝〞〟「」『』《》〈〉＂≪≫⟨⟩⟪⟫❮❯❝❞❠]")]
    private static partial Regex Quote();

    [GeneratedRegex(@"^[\p{L}\p{N}+-][\p{L}\p{N} .,:+/-]{0,23}$")]
    private static partial Regex Short();

    /// <summary>A value that is ready for a question. Only <see cref="Question"/> makes them.</summary>
    public sealed class Written
    {
        internal Written(string text)
        {
            Text = text;
        }

        internal string Text { get; }
    }
}
