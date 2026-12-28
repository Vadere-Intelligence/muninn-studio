using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Timeline;
using Muninn.Core.Localization;

namespace Muninn.Core.Directing;

/// <summary>A transition or image effect the user imported ("Mis efectos"). <see cref="Id"/> is <c>user:&lt;slug&gt;</c>.</summary>
public sealed record UserShader(string Id, string Kind, string Label, string Glsl, string? Mask = null);

/// <summary>
/// The folder of imported shaders (<c>~/.local/share/muninn/shaders</c>, or <c>MUNINN_SHADERS</c>). Code is checked here before it is stored
/// (no preprocessor directives, no samplers of its own, no unbounded loops, a size cap); the app also compiles it in WebGL before saving. What an agent brings goes
/// through a stricter check: its loops are followed to their end (<see cref="ShaderCode"/>), for nobody has written them with care and looked at what they draw.
/// </summary>
public static partial class UserShaders
{
    public const string Prefix = "user:";
    public const int MaxChars = 24000;

    public static string Directory => Environment.GetEnvironmentVariable("MUNINN_SHADERS") is { Length: > 0 } env
        ? env
        : Path.Combine(Muninn.Core.Platforms.PlatformPaths.DataRoot(), "shaders");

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

    /// <summary>The same for an agent: any directive and any character that is not GLSL too, so that its loops are what they seem.</summary>
    private static readonly Regex[] ForbiddenToAgents =
    {
        new(@"#\s*\w*|[^\t\n\v\f -~]|[\\$@`'""]", RegexOptions.Compiled),
        new(@"\bdo\b", RegexOptions.Compiled),
    };

    /// <summary>Problems that stop a shader from being imported (empty = fine). <c>kind</c> is <c>transition</c> or <c>effect</c>.</summary>
    /// <param name="strict">For what an agent writes or brings in. What a person writes in the app has the rules it has always had.</param>
    public static List<string> Check(string kind, string glsl, bool strict = false)
    {
        var problems = new List<string>();
        if (kind is not ("transition" or "effect"))
        {
            problems.Add(Loc.T("core.shader.unknownKind"));
            return problems;
        }

        if (string.IsNullOrWhiteSpace(glsl))
        {
            problems.Add(Loc.T("core.shader.empty"));
            return problems;
        }

        if (glsl.Length > MaxChars)
        {
            problems.Add(Loc.T("core.shader.tooBig"));
        }

        if (ShaderCode.Plain(glsl) is not { } plain)
        {
            problems.Add(Loc.T("core.shader.notUnderstood"));
            return problems;
        }

        if (strict && kind == "effect")
        {
            plain = Parameter().Replace(plain, " ");
        }

        foreach (var re in strict ? Forbidden.Concat(ForbiddenToAgents) : Forbidden)
        {
            if (re.Match(plain) is { Success: true } m)
            {
                var problem = Loc.T("core.shader.notAllowed", ("token", m.Value));
                if (!problems.Contains(problem))
                {
                    problems.Add(problem);
                }
            }
        }

        if (!strict && Loop().Matches(plain).Any(l => !BoundedLoop().IsMatch(l.Value)))
        {
            problems.Add(Loc.T("core.shader.loops"));
        }

        // with something else that cannot be there, the loops may not be what they seem
        if (strict && problems.Count == 0 && ShaderCode.WhyItMayNotEnd(plain, kind == "effect" ? Constants(glsl) : null) is { } endless)
        {
            problems.Add(endless switch
            {
                ShaderCodeProblem.LoopWithoutLimit => Loc.T("core.shader.loopWithoutLimit"),
                ShaderCodeProblem.LoopTooLong => Loc.T("core.shader.loopTooLong", ("max", ShaderCode.MaxTurns)),
                ShaderCodeProblem.TooMuchWork => Loc.T("core.shader.tooMuchWork"),
                _ => Loc.T("core.shader.notUnderstood"),
            });
        }

        var entry = kind == "transition" ? @"vec4\s+transition\s*\(\s*vec2\s+\w+\s*\)" : @"vec4\s+effect\s*\(\s*vec2\s+\w+\s*\)";
        if (!Regex.IsMatch(plain, entry))
        {
            problems.Add(Loc.T(kind == "transition" ? "core.shader.missingTransition" : "core.shader.missingEffect"));
        }

        return problems;
    }

    /// <summary>
    /// The parameters of an effect, which the renderer turns into constants with the value of their comment (<c>parseShaderParams</c> and <c>customEffectSource</c>
    /// in <c>renderer/src/effects.ts</c>). One whose value is not read here for certain is left out: a loop cannot count on it.
    /// </summary>
    private static List<ShaderConstant> Constants(string glsl)
    {
        var found = new List<ShaderConstant>();
        foreach (Match parameter in ParameterWithValue().Matches(glsl))
        {
            var said = parameter.Groups["value"].Value;
            if (string.IsNullOrWhiteSpace(said))
            {
                found.Add(new ShaderConstant(parameter.Groups["type"].Value, parameter.Groups["name"].Value, 0));
            }
            else if (FirstNumber().Match(said) is { Success: true } number)
            {
                // the renderer rounds halves up
                var value = double.Parse(number.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
                found.Add(new ShaderConstant(parameter.Groups["type"].Value, parameter.Groups["name"].Value, parameter.Groups["type"].Value == "int" ? Math.Floor(value + 0.5) : value));
            }
            else
            {
                found.Add(new ShaderConstant("unknown", parameter.Groups["name"].Value, 0));
            }
        }

        return found;
    }

    [GeneratedRegex(@"\bfor\s*\([^)]*\)")]
    private static partial Regex Loop();

    [GeneratedRegex(@"[<>]=?\s*(\d+|[A-Z][A-Z0-9_]*)\s*;")]
    private static partial Regex BoundedLoop();

    [GeneratedRegex(@"uniform\s+(?:float|int|bool|vec2|vec3|vec4)\s+\w+\s*;")]
    private static partial Regex Parameter();

    [GeneratedRegex(@"uniform\s+(?<type>float|int|bool|vec2|vec3|vec4)\s+(?<name>\w+)\s*;\s*(?://\s*=\s*(?<value>[^\n]*))?")]
    private static partial Regex ParameterWithValue();

    [GeneratedRegex(@"^\s*[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?(?=[\s,()]|$)")]
    private static partial Regex FirstNumber();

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
        return name.Length == 0 ? Loc.T("core.shader.defaultName") : char.ToUpperInvariant(name[0]) + name[1..];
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
                    list.Add(shader.Mask is { Length: > 0 } mask ? shader with { Mask = Path.Combine(Directory, Path.GetFileName(mask)) } : shader);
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
    /// <param name="strict">See <see cref="Check"/>.</param>
    public static UserShader Save(string kind, string label, string glsl, bool strict = false)
    {
        var problems = Check(kind, glsl, strict);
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

        var slug = Slug(id[Prefix.Length..]);
        var file = Path.Combine(Directory, slug + ".json");
        if (!File.Exists(file))
        {
            return false;
        }

        File.Delete(file);
        var picture = Path.Combine(Directory, slug + ".png");
        if (File.Exists(picture))
        {
            File.Delete(picture);
        }

        return true;
    }

    /// <summary>GLSL of a transition made from a picture: gl-transitions luma semantics with a soft edge (see renderer/scripts/vendor-transitions.mjs).</summary>
    public const string LumaGlsl = "// @name Cortinilla\nuniform sampler2D luma;\n\n// @param Softness of the edge\nuniform float softness; // = 0.06\n\nvec4 transition(vec2 uv) {\n  float s = max(softness, 0.001);\n  float p = -s + progress * (1.0 + s);\n  float m = texture2D(luma, uv).r;\n  return mix(getToColor(uv), getFromColor(uv), smoothstep(p, p + s, m));\n}\n";

    public const int MaxMaskWidth = 960;
    public const int MaxMaskHeight = 540;
    private const long MaxMaskPixels = 100_000_000;
    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg" };

    public static bool IsImage(string path)
    {
        return ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    }

    /// <summary>
    /// Turns a picture (PNG or JPG) into a luma transition under "Mis efectos": converted to gray, levels stretched so the wipe uses the whole
    /// progress, and shrunk to fit 960x540. Throws <see cref="ArgumentException"/> (Spanish message) when the file is not a usable image.
    /// </summary>
    public static UserShader SaveMask(string path, string label)
    {
        // the file may be small and the picture enormous
        if (new FileInfo(path).Length > 40_000_000 || Muninn.Core.Media.PictureSize.PixelsOf(path) > MaxMaskPixels)
        {
            throw new ArgumentException(Loc.T("core.shader.image.tooBig"));
        }

        using var source = SkiaSharp.SKBitmap.Decode(path) ?? throw new ArgumentException(Loc.T("core.shader.image.unreadableHint"));
        if (source.Width < 2 || source.Height < 2)
        {
            throw new ArgumentException(Loc.T("core.shader.image.tooSmall"));
        }

        var scale = Math.Min(1.0, Math.Min((double)MaxMaskWidth / source.Width, (double)MaxMaskHeight / source.Height));
        var width = Math.Max(2, (int)Math.Round(source.Width * scale));
        var height = Math.Max(2, (int)Math.Round(source.Height * scale));
        using var rgba = source.Resize(new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.Linear))
            ?? throw new ArgumentException(Loc.T("core.shader.image.unreadable"));
        var pixels = rgba.GetPixelSpan();
        var gray = new byte[width * height];
        byte lo = 255;
        byte hi = 0;
        for (var i = 0; i < gray.Length; i++)
        {
            var a = pixels[i * 4 + 3] / 255.0;
            // transparent areas count as white, like a picture shown on paper
            var luma = ((0.2126 * pixels[i * 4]) + (0.7152 * pixels[i * 4 + 1]) + (0.0722 * pixels[i * 4 + 2])) * a + (255 * (1 - a));
            gray[i] = (byte)Math.Clamp((int)Math.Round(luma), 0, 255);
            lo = Math.Min(lo, gray[i]);
            hi = Math.Max(hi, gray[i]);
        }

        if (hi - lo < 8)
        {
            throw new ArgumentException(Loc.T("core.shader.image.flat"));
        }

        for (var i = 0; i < gray.Length; i++)
        {
            gray[i] = (byte)Math.Round((gray[i] - lo) * 255.0 / (hi - lo));
        }

        using var grayBitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Gray8, SkiaSharp.SKAlphaType.Opaque));
        System.Runtime.InteropServices.Marshal.Copy(gray, 0, grayBitmap.GetPixels(), gray.Length);
        using var image = SkiaSharp.SKImage.FromBitmap(grayBitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);

        var name = label.Trim().Length == 0 ? "Cortinilla" : label.Trim();
        var slug = Slug(name);
        System.IO.Directory.CreateDirectory(Directory);
        var pictureName = slug + ".png";
        using (var file = File.Create(Path.Combine(Directory, pictureName)))
        {
            data.SaveTo(file);
        }

        var shader = new UserShader(Prefix + slug, "transition", name, LumaGlsl, pictureName);
        File.WriteAllText(Path.Combine(Directory, slug + ".json"), JsonSerializer.Serialize(shader, Json));
        return Find(shader.Id) ?? shader;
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
