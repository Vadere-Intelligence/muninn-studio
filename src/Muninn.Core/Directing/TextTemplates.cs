using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

/// <summary>A ready-made look for a text item: font, size, colours, position and animation. The same JSON file (renderer/src/text-templates.json) feeds the app's picker.</summary>
/// <param name="Text">The example text in Spanish; <paramref name="TextEn"/> is the English one (see <see cref="Example"/>).</param>
public sealed record TextTemplate(string Id, string Name, string Group, string Kind, string Text, double Duration, JsonObject Item, string? TextEn = null)
{
    /// <summary>The example text in the language in use, as the renderer gives it to the app's picker.</summary>
    public string Example => Muninn.Core.Localization.Loc.IsEnglish && !string.IsNullOrEmpty(TextEn) ? TextEn : Text;
}

/// <summary>The catalogue of text templates and the one place that turns a template into a <see cref="TextItem"/>.</summary>
public sealed class TextTemplates
{
    private static readonly Lazy<TextTemplates> LazyDefault = new(Load);

    private readonly Dictionary<string, TextTemplate> _byId;

    private TextTemplates(List<TextTemplate> all)
    {
        All = all;
        _byId = all.ToDictionary(t => t.Id, StringComparer.Ordinal);
    }

    public static TextTemplates Default => LazyDefault.Value;

    public IReadOnlyList<TextTemplate> All { get; }

    public TextTemplate? Find(string id)
    {
        return _byId.GetValueOrDefault(id);
    }

    private sealed record Raw(List<TextTemplate> Templates);

    private static TextTemplates Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("text-templates.json")
            ?? throw new InvalidOperationException("text-templates.json resource is missing.");
        var raw = JsonSerializer.Deserialize<Raw>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidDataException("Bad text-templates.json");
        return new TextTemplates(raw.Templates);
    }

    /// <summary>
    /// The item the template describes, with the given text and timing. Unknown template ids fall back to a plain centred title,
    /// so a project made with a newer catalogue still opens.
    /// </summary>
    public TextItem Create(string templateId, string id, string? text, TextAnchor anchor, string? clipId, double start, double? duration)
    {
        var template = Find(templateId);
        var node = template is null ? new JsonObject() : (JsonObject)template.Item.DeepClone();
        node["id"] = id;
        node["text"] = text ?? template?.Example ?? string.Empty;
        node["anchor"] = JsonSerializer.SerializeToNode(anchor, ProjectJson.Options);
        node["clipId"] = clipId;
        node["start"] = start;
        node["duration"] = duration ?? template?.Duration ?? 4;
        node["template"] = template?.Id;
        return node.Deserialize<TextItem>(ProjectJson.Options) ?? throw new InvalidDataException("Bad text template " + templateId);
    }

    /// <summary>Gives an existing item another template's look and keeps its text, timing and links.</summary>
    public TextItem Restyle(TextItem item, string templateId)
    {
        var fresh = Create(templateId, item.Id, item.Text, item.Anchor, item.ClipId, item.Start, item.Duration);
        return fresh with { Auto = item.Auto, Locked = item.Locked };
    }
}
