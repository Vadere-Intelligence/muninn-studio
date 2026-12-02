using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Timeline;

namespace Muninn.Core.Directing;

/// <summary>A transition or image effect the user imported ("Mis efectos"). <see cref="Id"/> is <c>user:&lt;slug&gt;</c>.</summary>
public sealed record UserShader(string Id, string Kind, string Label, string Glsl);

/// <summary>
/// The folder of imported shaders (<c>~/.local/share/muninn/shaders</c>, or <c>MUNINN_SHADERS</c>). Code is checked here before it is stored
/// (no preprocessor directives, no samplers of its own, no unbounded loops, a size cap); the app also compiles it in WebGL before saving.
/// </summary>
public static class UserShaders
{
    public const string Prefix = "user:";
    public const int MaxChars = 24000;

    public static string Directory => Environment.GetEnvironmentVariable("MUNINN_SHADERS") is { Length: > 0 } env
        ? env
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "muninn", "shaders");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly Regex[] Forbidden =
    {
        new(@"#\s*(extension|include|pragma|version|define|undef|if|ifdef|ifndef|else|elif|endif)", RegexOptions.Compiled),
        new(@"\bsampler\w*\b", RegexOptions.Compiled),
        new(@"\bimage\w*\b", RegexOptions.Compiled),
        new(@"\bwhile\b", RegexOptions.Compiled),
        new(@"\bdo\s*\{", RegexOptions.Compiled),
        new(@"\bdiscard\b", RegexOptions.Compiled),
        new(@"\bgl_\w+", RegexOptions.Compiled),
    };

    /// <summary>Problems that stop a shader from being imported (empty = fine). <c>kind</c> is <c>transition</c> or <c>effect</c>.</summary>
    public static List<string> Check(string kind, string glsl)
    {
        var problems = new List<string>();
        if (kind is not ("transition" or "effect"))
        {
            problems.Add("Tipo desconocido.");
            return problems;
        }

        if (string.IsNullOrWhiteSpace(glsl))
        {
            problems.Add("El fichero está vacío.");
            return problems;
        }

        if (glsl.Length > MaxChars)
        {
            problems.Add("El fichero es demasiado grande.");
        }

        var stripped = Regex.Replace(Regex.Replace(glsl, @"//[^\n]*", string.Empty), @"/\*[\s\S]*?\*/", string.Empty);
        foreach (var re in Forbidden)
        {
            if (re.Match(stripped) is { Success: true } m)
            {
                problems.Add($"No se admite «{m.Value}».");
            }
        }

        foreach (Match loop in Regex.Matches(stripped, @"\bfor\s*\([^)]*\)"))
        {
            if (!Regex.IsMatch(loop.Value, @"[<>]=?\s*(\d+|[A-Z][A-Z0-9_]*)\s*;"))
            {
                problems.Add("Los bucles «for» necesitan un límite fijo.");
                break;
            }
        }

        var entry = kind == "transition" ? @"vec4\s+transition\s*\(\s*vec2\s+\w+\s*\)" : @"vec4\s+effect\s*\(\s*vec2\s+\w+\s*\)";
        if (!Regex.IsMatch(stripped, entry))
        {
            problems.Add(kind == "transition" ? "Falta la función «vec4 transition(vec2 uv)»." : "Falta la función «vec4 effect(vec2 uv)».");
        }

        return problems;
    }

    /// <summary><c>transition</c> or <c>effect</c> from the entry function the code defines; null when it defines neither.</summary>
    public static string? DetectKind(string glsl)
    {
        if (Regex.IsMatch(glsl, @"vec4\s+transition\s*\("))
        {
            return "transition";
        }

        return Regex.IsMatch(glsl, @"vec4\s+effect\s*\(") ? "effect" : null;
    }

    /// <summary>The name in a <c>// @name Mi efecto</c> comment, else the file name tidied up.</summary>
    public static string LabelFor(string glsl, string fileName)
    {
        if (Regex.Match(glsl, @"//\s*@name\s+([^\r\n]+)") is { Success: true } m)
        {
            return m.Groups[1].Value.Trim();
        }

        var name = Regex.Replace(Path.GetFileNameWithoutExtension(fileName), @"[-_]+", " ").Trim();
        return name.Length == 0 ? "Mi efecto" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    public static string Slug(string label)
    {
        // Explicit map: Unicode normalisation is not available when the app runs with invariant globalization.
        var folded = new System.Text.StringBuilder();
        foreach (var c in label.Trim().ToLowerInvariant())
        {
            folded.Append(c switch
            {
                'á' or 'à' or 'ä' or 'â' => 'a',
                'é' or 'è' or 'ë' or 'ê' => 'e',
                'í' or 'ì' or 'ï' or 'î' => 'i',
                'ó' or 'ò' or 'ö' or 'ô' => 'o',
                'ú' or 'ù' or 'ü' or 'û' => 'u',
                'ñ' => 'n',
                'ç' => 'c',
                _ => c,
            });
        }

        var s = Regex.Replace(folded.ToString(), @"[^a-z0-9]+", "-").Trim('-');
        return s.Length == 0 ? "shader" : s[..Math.Min(40, s.Length)];
    }

    public static List<UserShader> List()
    {
        var list = new List<UserShader>();
        if (!System.IO.Directory.Exists(Directory))
        {
            return list;
        }

        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                if (JsonSerializer.Deserialize<UserShader>(File.ReadAllText(file), Json) is { } shader && shader.Id.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    list.Add(shader);
                }
            }
            catch (JsonException)
            {
                // a damaged file is ignored
            }
        }

        return list;
    }

    public static UserShader? Find(string id)
    {
        return id.StartsWith(Prefix, StringComparison.Ordinal) ? List().FirstOrDefault(s => s.Id == id) : null;
    }

    public static bool Contains(string id)
    {
        return Find(id) is not null;
    }

    /// <summary>Stores a shader (replacing one with the same name). Throws <see cref="ArgumentException"/> with the problems when the code is not accepted.</summary>
    public static UserShader Save(string kind, string label, string glsl)
    {
        var problems = Check(kind, glsl);
        if (problems.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", problems));
        }

        var slug = Slug(label);
        var shader = new UserShader(Prefix + slug, kind, label.Trim().Length == 0 ? slug : label.Trim(), glsl);
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(Path.Combine(Directory, slug + ".json"), JsonSerializer.Serialize(shader, Json));
        return shader;
    }

    public static bool Delete(string id)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var file = Path.Combine(Directory, Slug(id[Prefix.Length..]) + ".json");
        if (!File.Exists(file))
        {
            return false;
        }

        File.Delete(file);
        return true;
    }

    /// <summary>The imported shaders a plan uses (transitions by name, effects by the look's <c>fx</c>), or null when it uses none.</summary>
    public static List<UserShader>? ForPlan(RenderPlan plan)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in plan.Transitions)
        {
            if (t.Name.StartsWith(Prefix, StringComparison.Ordinal))
            {
                ids.Add(t.Name);
            }
        }

        void Note(Muninn.Core.Model.Look? look)
        {
            if (look?.Fx is { } fx && fx.StartsWith(Prefix, StringComparison.Ordinal))
            {
                ids.Add(fx);
            }
        }

        Note(plan.Look);
        foreach (var c in plan.Clips)
        {
            Note(c.Look);
        }

        if (ids.Count == 0)
        {
            return null;
        }

        var found = ids.Select(Find).Where(s => s is not null).Cast<UserShader>().ToList();
        return found.Count == 0 ? null : found;
    }
}
