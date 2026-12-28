using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Muninn.Core.Directing;

/// <summary>Why a piece of shader code cannot be told to end soon.</summary>
internal enum ShaderCodeProblem
{
    /// <summary>A loop that is not a <c>for</c> from one constant to another, in steps that the code inside leaves alone.</summary>
    LoopWithoutLimit,

    /// <summary>A loop that goes round more than <see cref="ShaderCode.MaxTurns"/> times, or for ever.</summary>
    LoopTooLong,

    /// <summary>Loops inside loops, or functions that call others, that together repeat more than <see cref="ShaderCode.MaxWork"/> times.</summary>
    TooMuchWork,

    /// <summary>The code cannot be followed (a bracket that is not closed, a loop where no statement goes).</summary>
    NotUnderstood,
}

/// <summary>A number that the renderer writes before the code with a name: a parameter of an effect.</summary>
internal sealed record ShaderConstant(string Type, string Name, double Value);

/// <summary>
/// Reads the code of an imported shader as the compiler does, to tell whether it ends soon: a shader that never does takes the graphics card with it. What is read
/// is <see cref="Plain"/>, the same text the renderer draws (<c>renderer/src/shaderText.ts</c>), so nothing can be hidden in a comment.
/// </summary>
internal sealed partial class ShaderCode
{
    /// <summary>Times one loop may go round.</summary>
    public const int MaxTurns = 1024;

    /// <summary>Times that everything in one function may be repeated, with its loops one inside another and the functions it calls.</summary>
    public const double MaxWork = 16384;

    private const int MaxNesting = 64;
    private const int MaxCalls = 100;

    private static readonly HashSet<string> Assigns = new(StringComparer.Ordinal) { "=", "+=", "-=", "*=", "/=", "%=", "<<=", ">>=", "&=", "|=", "^=", "++", "--" };

    private static readonly HashSet<string> Writers = new(StringComparer.Ordinal) { "modf", "frexp", "uaddCarry", "usubBorrow", "umulExtended", "imulExtended" };

    /// <summary>Names that the renderer gives to others around the code of the person (<c>effects.ts</c>, <c>transitions.ts</c>): two for one thing.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["amount"] = "uFxAmount",
        ["time"] = "uTime",
        ["ratio"] = "uOutAspect",
        ["texture2D"] = "texture",
    };

    private readonly List<string> _tokens;
    private readonly int[] _pair;
    private readonly Dictionary<string, Number> _constants = new(StringComparer.Ordinal);
    private readonly HashSet<string> _globals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _announced = new(StringComparer.Ordinal);
    private readonly HashSet<string> _writers = new(Writers, StringComparer.Ordinal);
    private readonly List<Function> _functions = new();
    private readonly List<int> _loops = new();

    private ShaderCode(List<string> tokens)
    {
        _tokens = tokens;
        _pair = new int[tokens.Count];
    }

    /// <summary>
    /// The code without its comments, read once from start to end as GLSL says: first the lines that go on after a <c>\</c> are joined, then whichever of
    /// <c>//</c> and <c>/*</c> comes first is the comment. A block comment leaves a space and its line breaks. Null when one is never closed.
    /// </summary>
    public static string? Plain(string glsl)
    {
        var text = glsl.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\\\n", string.Empty, StringComparison.Ordinal);
        var plain = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var two = i + 1 < text.Length && text[i] == '/' ? text[i + 1] : '\0';
            if (two == '/')
            {
                var end = text.IndexOf('\n', i);
                if (end < 0)
                {
                    break;
                }

                i = end;
                plain.Append('\n');
            }
            else if (two == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    return null;
                }

                plain.Append(' ').Append('\n', text.AsSpan(i, end - i).Count('\n'));
                i = end + 1;
            }
            else
            {
                plain.Append(text[i]);
            }
        }

        return plain.ToString();
    }

    /// <summary>What in the code may not end, or null when all of it ends soon.</summary>
    /// <param name="plain">The code, already <see cref="Plain"/>.</param>
    /// <param name="constants">Values that the renderer writes before the code as constants: the parameters of an effect.</param>
    public static ShaderCodeProblem? WhyItMayNotEnd(string plain, IEnumerable<ShaderConstant>? constants = null)
    {
        var code = new ShaderCode(Token().Matches(plain).Select(m => Aliases.GetValueOrDefault(m.Value, m.Value)).ToList());
        try
        {
            code.Read(constants);
            return null;
        }
        catch (Refused refused)
        {
            return refused.Problem;
        }
    }

    [GeneratedRegex(@"0[xX][0-9a-fA-F]+[uU]?|(?:\d+\.\d*|\.\d+|\d+(?=[eE]))(?:[eE][+-]?\d+)?[fF]?|\d+[uU]?|[A-Za-z_]\w*|<<=|>>=|\+\+|--|&&|\|\||\^\^|[-+*/%<>=!&|^]=|<<|>>|\S")]
    private static partial Regex Token();

    private void Read(IEnumerable<ShaderConstant>? constants)
    {
        PairBrackets();
        ReadConstants(constants);
        for (var at = 0; at < _tokens.Count;)
        {
            at = ReadOutside(at);
        }

        // every loop of the text was understood as a statement: none is somewhere this reading did not look
        if (_loops.Count != _tokens.Count(t => t == "for"))
        {
            throw new Refused(ShaderCodeProblem.NotUnderstood);
        }

        foreach (var function in _functions)
        {
            if (WorkOf(function, 0) > MaxWork)
            {
                throw new Refused(ShaderCodeProblem.TooMuchWork);
            }
        }
    }

    private void PairBrackets()
    {
        var open = new Stack<int>();
        for (var i = 0; i < _tokens.Count; i++)
        {
            _pair[i] = -1;
            if (_tokens[i] is "(" or "[" or "{")
            {
                open.Push(i);
                if (open.Count > MaxNesting)
                {
                    throw new Refused(ShaderCodeProblem.NotUnderstood);
                }
            }
            else if (_tokens[i] is ")" or "]" or "}")
            {
                if (open.Count == 0 || (_tokens[open.Peek()], _tokens[i]) is not (("(", ")") or ("[", "]") or ("{", "}")))
                {
                    throw new Refused(ShaderCodeProblem.NotUnderstood);
                }

                (_pair[i], _pair[open.Peek()]) = (open.Peek(), i);
                open.Pop();
            }
        }

        if (open.Count > 0)
        {
            throw new Refused(ShaderCodeProblem.NotUnderstood);
        }
    }

    // ---- constants ----

    /// <summary>The numbers with a name (<c>const int STEPS = 8;</c>). A name that is declared twice stands for either, so for none.</summary>
    private void ReadConstants(IEnumerable<ShaderConstant>? given)
    {
        foreach (var same in (given ?? Array.Empty<ShaderConstant>()).GroupBy(c => Aliases.GetValueOrDefault(c.Name, c.Name), StringComparer.Ordinal))
        {
            if (same.Count() == 1 && Declarations(same.Key) == 0 && KindOf(same.First().Type) is { } kind)
            {
                _constants[same.Key] = Fit(same.First().Value, kind);
            }
        }

        for (var i = 0; i < _tokens.Count; i++)
        {
            if (_tokens[i] != "const")
            {
                continue;
            }

            var type = AfterPrecision(i + 1);
            if (KindOf(At(type)) is not { } kind)
            {
                continue;
            }

            foreach (var (from, to) in Split(type + 1, EndOf(type + 1, ";"), ","))
            {
                if (to - from > 2 && At(from + 1) == "=" && Declarations(At(from)) == 1 && new Sum(this, from + 2, to).Value() is { } value)
                {
                    _constants[At(from)] = Fit(value.Value, kind);
                }
            }
        }
    }

    /// <summary>How many times a name is declared, as a variable, an argument or anything else.</summary>
    private int Declarations(string name)
    {
        var count = 0;
        var depth = 0;
        for (var i = 0; i < _tokens.Count; i++)
        {
            depth += _tokens[i] is "(" or "[" ? 1 : _tokens[i] is ")" or "]" ? -1 : 0;
            if (_tokens[i] != name || i == 0)
            {
                continue;
            }

            var before = _tokens[i - 1];
            if ((IsName(before) && before is not ("return" or "else" or "case")) || At(i + 1) == "=" || (depth == 0 && before == "," && At(i + 1) is ";" or "," or "["))
            {
                count++;
            }
        }

        return count;
    }

    // ---- what is outside the functions ----

    private int ReadOutside(int at)
    {
        var end = at;
        while (end < _tokens.Count && _tokens[end] is not (";" or "{"))
        {
            end = _tokens[end] is "(" or "[" ? _pair[end] + 1 : end + 1;
        }

        if (end >= _tokens.Count)
        {
            throw new Refused(ShaderCodeProblem.NotUnderstood);
        }

        var closes = end - 1;
        var opens = closes > at && _tokens[closes] == ")" ? _pair[closes] : -1;
        var called = opens > at + 1 && IsName(_tokens[opens - 1]) && !Enumerable.Range(at, opens - at).Any(i => _tokens[i] == "=") ? _tokens[opens - 1] : null;
        if (_tokens[end] == ";")
        {
            if (called is not null)
            {
                _announced.Add(called);
                NoteWriter(called, opens, closes);
            }
            else
            {
                _globals.UnionWith(_tokens.GetRange(at, end - at));
            }

            return end + 1;
        }

        if (called is null)
        {
            // the fields of a struct or of a block: no code
            return _tokens[at] is "struct" or "uniform" or "const" ? EndOf(_pair[end] + 1, ";") + 1 : throw new Refused(ShaderCodeProblem.NotUnderstood);
        }

        NoteWriter(called, opens, closes);
        var function = new Function(called, _functions.Count, at);
        var next = end;
        ReadStatement(function, ref next, 1, 0);
        _functions.Add(function);
        return next;
    }

    private void NoteWriter(string function, int opens, int closes)
    {
        if (_tokens.Skip(opens).Take(closes - opens).Any(t => t is "out" or "inout"))
        {
            _writers.Add(function);
        }
    }

    // ---- statements ----

    /// <param name="turns">How many times this statement is repeated by the loops around it.</param>
    private void ReadStatement(Function function, ref int at, double turns, int depth)
    {
        if (depth > MaxNesting || at >= _tokens.Count)
        {
            throw new Refused(ShaderCodeProblem.NotUnderstood);
        }

        switch (_tokens[at])
        {
            case "{":
                for (var end = _pair[at++]; at < end;)
                {
                    ReadStatement(function, ref at, turns, depth + 1);
                }

                at++;
                return;
            case "for" when At(at + 1) == "(":
                ReadLoop(function, ref at, turns, depth);
                return;
            case "if" or "switch" when At(at + 1) == "(":
                ReadWords(function, at + 2, _pair[at + 1], turns);
                at = _pair[at + 1] + 1;
                ReadStatement(function, ref at, turns, depth + 1);
                return;
            case "else":
                at++;
                ReadStatement(function, ref at, turns, _tokens[at] == "if" ? depth : depth + 1);
                return;
            case "case" or "default":
                at = EndOf(at, ":") + 1;
                return;
            case "struct":
                at = EndOf(at, ";") + 1;
                return;
            default:
                var stop = EndOf(at, ";");
                ReadWords(function, at, stop, turns);
                at = stop + 1;
                return;
        }
    }

    private void ReadWords(Function function, int from, int to, double turns)
    {
        for (var i = from; i < to; i++)
        {
            if (_tokens[i] is "for" or "{" or "}")
            {
                throw new Refused(ShaderCodeProblem.NotUnderstood);
            }

            if (IsName(_tokens[i]) && At(i + 1) == "(")
            {
                function.Calls.Add((_tokens[i], turns));
            }
        }
    }

    private void ReadLoop(Function function, ref int at, double turns, int depth)
    {
        _loops.Add(at);
        var (open, close) = (at + 1, _pair[at + 1]);
        var parts = Split(open + 1, close, ";").ToList();
        if (parts.Count != 3)
        {
            throw new Refused(ShaderCodeProblem.LoopWithoutLimit);
        }

        var body = close + 1;
        var next = body;
        var own = Turns(function, parts[0], parts[1], parts[2], () => EndOfStatement(body, depth + 1));
        var inside = turns * Math.Max(1, own);
        function.Work += inside;
        ReadWords(function, open + 1, close, inside);
        ReadStatement(function, ref next, inside, depth + 1);
        at = next;
    }

    /// <summary>Where a statement ends, without looking at what it does.</summary>
    private int EndOfStatement(int at, int depth)
    {
        ReadStatementOnly:
        if (depth > MaxNesting || at >= _tokens.Count)
        {
            throw new Refused(ShaderCodeProblem.NotUnderstood);
        }

        switch (_tokens[at])
        {
            case "{":
                return _pair[at] + 1;
            case "for" or "if" or "switch" when At(at + 1) == "(":
                var isIf = _tokens[at] == "if";
                var end = EndOfStatement(_pair[at + 1] + 1, depth + 1);
                if (!isIf || At(end) != "else")
                {
                    return end;
                }

                at = end + 1;
                goto ReadStatementOnly;
            default:
                return EndOf(at, ";") + 1;
        }
    }

    // ---- loops ----

    /// <summary>How many times a loop goes round, by doing what its three parts say.</summary>
    private int Turns(Function function, (int From, int To) start, (int From, int To) goes, (int From, int To) step, Func<int> bodyEnd)
    {
        var tooLong = false;
        if (Enumerable.Range(goes.From, goes.To - goes.From).Any(i => _tokens[i] is "||" or "^^" or "?" or ","))
        {
            // any of these can make it go on whatever the counter says
            throw new Refused(ShaderCodeProblem.LoopWithoutLimit);
        }

        foreach (var (from, to) in Split(goes.From, goes.To, "&&").Select(Bare))
        {
            if (Limit(from, to) is not { } limit || StartOf(function, start, limit.Name) is not { } first || _globals.Contains(limit.Name))
            {
                continue;
            }

            if (IsChanged(limit.Name, goes.From, goes.To) || IsChanged(limit.Name, step.To + 1, bodyEnd()) || StepOf(step, limit.Name) is not { } next)
            {
                continue;
            }

            var turns = 0;
            for (var value = first; Holds(value.Value, limit.Sign, limit.Bound.Value) && turns <= MaxTurns; value = Fit(next(value).Value, first.Kind))
            {
                turns++;
            }

            if (turns <= MaxTurns)
            {
                return turns;
            }

            tooLong = true;
        }

        throw new Refused(tooLong ? ShaderCodeProblem.LoopTooLong : ShaderCodeProblem.LoopWithoutLimit);
    }

    /// <summary><c>i &lt; 8</c>, or the same said the other way round.</summary>
    private (string Name, string Sign, Number Bound)? Limit(int from, int to)
    {
        var sign = Enumerable.Range(from, Math.Max(0, to - from)).FirstOrDefault(i => _tokens[i] is "<" or "<=" or ">" or ">=" or "!=", -1);
        if (sign < 0)
        {
            return null;
        }

        var (left, right) = (Bare((from, sign)), Bare((sign + 1, to)));
        if (left.To - left.From == 1 && IsName(At(left.From)) && new Sum(this, right.From, right.To).Value() is { } bound)
        {
            return (At(left.From), At(sign), bound);
        }

        var turned = At(sign) switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", var same => same };
        return right.To - right.From == 1 && IsName(At(right.From)) && new Sum(this, left.From, left.To).Value() is { } other ? (At(right.From), turned, other) : null;
    }

    private Number? StartOf(Function function, (int From, int To) start, string name)
    {
        var at = AfterPrecision(start.From);
        var kind = KindOf(At(at));
        foreach (var (from, to) in Split(kind is null ? start.From : at + 1, start.To, ","))
        {
            if (At(from) == name && At(from + 1) == "=" && to > from + 2)
            {
                return (kind ?? DeclaredAs(function, name)) is { } own && new Sum(this, from + 2, to).Value() is { } value ? Fit(value.Value, own) : null;
            }
        }

        return null;
    }

    /// <summary>What a variable of a function was declared as, when it was not in the loop: <c>int i; for (i = 0; ...)</c>.</summary>
    private Kind? DeclaredAs(Function function, string name)
    {
        var kinds = new HashSet<Kind>();
        for (var i = function.From; i < _tokens.Count; i++)
        {
            if (KindOf(_tokens[i]) is { } kind && At(i + 1) != "(" && Split(i + 1, EndOf(i + 1, ";", ")"), ",").Any(p => At(p.From) == name))
            {
                kinds.Add(kind);
            }
        }

        return kinds.Count == 1 ? kinds.First() : null;
    }

    private Func<Number, Number>? StepOf((int From, int To) step, string name)
    {
        Func<Number, Number>? found = null;
        foreach (var (from, to) in Split(step.From, step.To, ",").Select(Bare))
        {
            var words = _tokens.GetRange(from, to - from);
            if (words.Count == 2 && words.Contains(name) && (words.Contains("++") || words.Contains("--")))
            {
                if (found is not null)
                {
                    return null;
                }

                double one = words.Contains("++") ? 1 : -1;
                found = v => new Number(v.Value + one, v.Kind);
            }
            else if (words.Count > 2 && words[0] == name && words[1] is "+=" or "-=" or "*=" or "/=" or "=")
            {
                var read = words[1] == "=" ? null : words[1][..1];
                Number? Next(Number v)
                {
                    var value = new Sum(this, from + 2, to, name, v).Value();
                    return value is null ? null : read is null ? value : Calculate(v, read, value.Value);
                }

                if (found is not null || Next(new Number(1, Kind.Int)) is null)
                {
                    return null;
                }

                found = v => Next(v) ?? v;
            }
            else if (IsChanged(name, from, to))
            {
                return null;
            }
        }

        return found;
    }

    /// <summary>Whether some code may change a variable: it gives it a value, or hands it to a function that may.</summary>
    private bool IsChanged(string name, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            if (_tokens[i] == name && At(i - 1) != ".")
            {
                var (left, right) = (i - 1, i + 1);
                while (At(left) == "(" && At(right) == ")")
                {
                    (left, right) = (left - 1, right + 1);
                }

                if (Assigns.Contains(At(right)) || At(left) is "++" or "--" || KindOf(At(i - 1)) is not null)
                {
                    return true;
                }
            }

            if (_writers.Contains(_tokens[i]) && At(i + 1) == "(" && Split(i + 2, _pair[i + 1], ",").Select(Bare).Any(p => p.To - p.From == 1 && At(p.From) == name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Holds(double value, string sign, double bound)
    {
        return sign switch
        {
            "<" => value < bound,
            "<=" => value <= bound,
            ">" => value > bound,
            ">=" => value >= bound,
            // not a number is different from everything, for ever
            _ => value != bound,
        };
    }

    // ---- work ----

    /// <summary>
    /// The work of a function with that of those it calls. A call may only mean a function written before it, or one announced before it is written; one that ends up
    /// calling itself is not GLSL.
    /// </summary>
    private double WorkOf(Function function, int depth)
    {
        if (function.Total is { } known)
        {
            return known;
        }

        if (function.Open || depth > MaxCalls)
        {
            throw new Refused(ShaderCodeProblem.TooMuchWork);
        }

        function.Open = true;
        var total = function.Work;
        foreach (var (name, turns) in function.Calls)
        {
            var meant = _functions.Where(f => f.Name == name && f != function && (f.Order < function.Order || _announced.Contains(name))).ToList();
            total += meant.Count == 0 ? 0 : turns * (1 + meant.Max(f => WorkOf(f, depth + 1)));
        }

        function.Open = false;
        function.Total = total;
        return total;
    }

    // ---- words ----

    private string At(int i)
    {
        return i >= 0 && i < _tokens.Count ? _tokens[i] : string.Empty;
    }

    /// <summary>The first of some marks from a place on, outside its brackets.</summary>
    private int EndOf(int from, params string[] marks)
    {
        var i = from;
        while (i < _tokens.Count && !marks.Contains(_tokens[i]))
        {
            i = _tokens[i] is "(" or "[" or "{" ? _pair[i] + 1 : i + 1;
        }

        return i < _tokens.Count ? i : throw new Refused(ShaderCodeProblem.NotUnderstood);
    }

    private IEnumerable<(int From, int To)> Split(int from, int to, string mark)
    {
        var start = from;
        for (var i = from; i < to; i++)
        {
            if (_tokens[i] is "(" or "[" or "{")
            {
                i = _pair[i];
            }
            else if (_tokens[i] == mark)
            {
                yield return (start, i);
                start = i + 1;
            }
        }

        yield return (start, to);
    }

    /// <summary>The same without the brackets around all of it.</summary>
    private (int From, int To) Bare((int From, int To) part)
    {
        while (part.To - part.From > 1 && _tokens[part.From] == "(" && _pair[part.From] == part.To - 1)
        {
            part = (part.From + 1, part.To - 1);
        }

        return part;
    }

    private int AfterPrecision(int at)
    {
        return At(at) is "highp" or "mediump" or "lowp" or "const" ? AfterPrecision(at + 1) : at;
    }

    private static bool IsName(string token)
    {
        return token.Length > 0 && (char.IsAsciiLetter(token[0]) || token[0] == '_');
    }

    private static Kind? KindOf(string token)
    {
        return token switch { "int" => Kind.Int, "uint" => Kind.Unsigned, "float" => Kind.Float, _ => null };
    }

    private static Number Fit(double value, Kind kind)
    {
        return new Number(kind switch
        {
            Kind.Float => (float)value,
            _ when !double.IsFinite(value) => 0,
            Kind.Int => unchecked((int)(long)Math.Truncate(value)),
            _ => unchecked((uint)(long)Math.Truncate(value)),
        }, kind);
    }

    private static Number? Calculate(Number a, string sign, Number b)
    {
        var kind = a.Kind == Kind.Float || b.Kind == Kind.Float ? Kind.Float : a.Kind;
        if (kind != Kind.Float && b.Value == 0 && sign is "/" or "%")
        {
            return null;
        }

        return Fit(sign switch
        {
            "+" => a.Value + b.Value,
            "-" => a.Value - b.Value,
            "*" => a.Value * b.Value,
            "/" => a.Value / b.Value,
            _ => a.Value % b.Value,
        }, kind);
    }

    private enum Kind
    {
        Int,
        Unsigned,
        Float,
    }

    private readonly record struct Number(double Value, Kind Kind);

    private sealed class Refused(ShaderCodeProblem problem) : Exception
    {
        public ShaderCodeProblem Problem { get; } = problem;
    }

    private sealed class Function(string name, int order, int from)
    {
        public string Name { get; } = name;

        public int Order { get; } = order;

        public int From { get; } = from;

        public double Work { get; set; }

        public List<(string Name, double Turns)> Calls { get; } = new();

        public double? Total { get; set; }

        public bool Open { get; set; }
    }

    /// <summary>A sum of numbers and constants; anything else in it, and it has no value.</summary>
    private sealed class Sum(ShaderCode code, int from, int to, string? variable = null, Number value = default)
    {
        private int _at = from;

        public Number? Value()
        {
            var result = Terms();
            return _at == to ? result : null;
        }

        private Number? Terms()
        {
            var left = Factors();
            while (left is not null && _at < to && code.At(_at) is "+" or "-")
            {
                var sign = code.At(_at++);
                left = Factors() is { } right ? Calculate(left!.Value, sign, right) : null;
            }

            return left;
        }

        private Number? Factors()
        {
            var left = One();
            while (left is not null && _at < to && code.At(_at) is "*" or "/" or "%")
            {
                var sign = code.At(_at++);
                left = One() is { } right ? Calculate(left!.Value, sign, right) : null;
            }

            return left;
        }

        private Number? One()
        {
            var minus = false;
            while (_at < to && code.At(_at) is "-" or "+")
            {
                minus ^= code.At(_at++) == "-";
            }

            if (_at >= to)
            {
                return null;
            }

            var token = code.At(_at++);
            Number? read = null;
            if (KindOf(token) is { } kind && code.At(_at) == "(")
            {
                read = InBrackets() is { } inside ? Fit(inside.Value, kind) : null;
            }
            else if (token == "(")
            {
                _at--;
                read = InBrackets();
            }
            else if (token == variable)
            {
                read = value;
            }
            else if (char.IsAsciiDigit(token[0]) || token[0] == '.')
            {
                read = Literal(token);
            }
            else if (code._constants.TryGetValue(token, out var known))
            {
                read = known;
            }

            return read is { } number && minus ? Fit(-number.Value, number.Kind) : read;
        }

        private Number? InBrackets()
        {
            var close = code._pair[_at];
            var inside = new Sum(code, _at + 1, close, variable, value).Value();
            _at = close + 1;
            return inside;
        }

        private static Number? Literal(string token)
        {
            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                var unsigned = token[^1] is 'u' or 'U';
                return ulong.TryParse(token[2..].TrimEnd('u', 'U'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? Fit(hex, unsigned ? Kind.Unsigned : Kind.Int) : null;
            }

            if (token.AsSpan().ContainsAny('.', 'e', 'E'))
            {
                return double.TryParse(token.TrimEnd('f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out var real) ? Fit(real, Kind.Float) : null;
            }

            var digits = token.TrimEnd('u', 'U');
            var octal = digits.Length > 1 && digits[0] == '0';
            if (digits.Length > 12 || (octal && digits.AsSpan().ContainsAny('8', '9')))
            {
                return null;
            }

            var number = octal ? Convert.ToInt64(digits, 8) : long.Parse(digits, CultureInfo.InvariantCulture);
            return Fit(number, token.Length > digits.Length ? Kind.Unsigned : Kind.Int);
        }
    }
}
