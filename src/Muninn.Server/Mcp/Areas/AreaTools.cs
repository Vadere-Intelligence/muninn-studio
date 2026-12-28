using System.Globalization;
using System.Text.Json;
using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The arguments of an action that takes none.</summary>
public sealed record NoArgs;

/// <summary>What several areas need around the calls to the engine: its progress, results that get their name when they are whole, and sheets of pictures.</summary>
internal static class AreaTools
{
    private const int MostNames = 100;

    /// <summary>Tells the job how far a call to the engine is.</summary>
    /// <param name="part">Which one it is, when the job makes several.</param>
    /// <param name="stage">What it is doing, for a method that does not say it.</param>
    public static Action<string, JsonElement> Follow(AgentContext context, int part = 0, int parts = 1, string? stage = null)
    {
        return (method, p) =>
        {
            if (method == "progress" && (p.Str("stage") ?? p.Str("task") ?? stage) is { } doing)
            {
                long Number(string name)
                {
                    return p.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt64(out var value) ? value : 0;
                }

                var (film, films) = parts > 1 ? (part + 1, parts) : ((int)Number("film"), (int)Number("films"));
                context.Progress(new JobProgress(doing, Number("done"), Number("total"), films > 0 ? film : null, films > 0 ? films : null));
            }
            else if (method == "log" && p.TryGetProperty("line", out var line))
            {
                Console.Error.WriteLine(line.GetString());
            }
        };
    }

    /// <summary>
    /// Makes a new file: <paramref name="make"/> writes it in the hidden folder of the job, and it gets its name when it is whole. If somebody took the name
    /// meanwhile it gets the next one, and nothing is written over.
    /// </summary>
    public static async Task<string> MakeAsync(AgentContext context, string target, Func<string, Task> make)
    {
        var part = Path.Combine(context.Job!.Staging(target), Path.GetFileName(target));
        await make(part).ConfigureAwait(false);
        return Name(context, part, target);
    }

    /// <summary>Moves a finished file to its name, or to the first free one after it.</summary>
    public static string Name(AgentContext context, string part, string target)
    {
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? target : Path.Combine(Path.GetDirectoryName(target)!, $"{Path.GetFileNameWithoutExtension(target)} ({n}){Path.GetExtension(target)}");
            if (PathGate.Exists(name) && n < MostNames)
            {
                continue;
            }

            try
            {
                context.Files.MoveToNew(part, name);
                return name;
            }
            catch (AgentException ex) when (ex.Code == "already-exists" && n < MostNames)
            {
                // somebody took it just now: the next one
            }
        }
    }

    /// <summary>
    /// One JPEG with several pictures of any shape and kind, in order, from left to right and from top to bottom, small enough to be sent. It stays some days in
    /// the state of the server, where the person can open it.
    /// </summary>
    public static async Task<string> SheetAsync(AgentContext context, IReadOnlyList<string> pictures, string name, CancellationToken ct, int width = 480, int height = 360)
    {
        var folder = context.Files.NewPictureFolder();
        var parts = context.Files.Folder(Path.Combine(folder, name + "-parts"));
        for (var i = 0; i < pictures.Count; i++)
        {
            await context.Files.FfmpegAsync(new[]
            {
                "-i", pictures[i], "-frames:v", "1",
                "-vf", $"scale={width}:{height}:force_original_aspect_ratio=decrease,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1",
            }, Path.Combine(parts, (i + 1).ToString("000", CultureInfo.InvariantCulture) + ".png"), ct).ConfigureAwait(false);
        }

        var columns = (int)Math.Ceiling(Math.Sqrt(pictures.Count));
        var rows = (int)Math.Ceiling((double)pictures.Count / columns);
        var sheet = Path.Combine(folder, name + ".jpg");
        await context.Files.FfmpegAsync(new[]
        {
            "-f", "image2", "-framerate", "1", "-i", Path.Combine(parts, "%03d.png"), "-vf", $"tile={columns}x{rows}:padding=6:margin=6", "-frames:v", "1", "-q:v", "4",
        }, sheet, ct).ConfigureAwait(false);
        context.Files.DeleteOwn(parts);
        return sheet;
    }

    /// <summary>Height of a frame of a film on a sheet that is 480 wide for each picture.</summary>
    public static int FrameHeight(Project film)
    {
        return (int)Math.Round(480.0 * film.Output.Height / film.Output.Width / 2) * 2;
    }

    /// <summary>An answer with a picture. It says where the picture is, and why the agent does not have it when the person did not allow it.</summary>
    /// <param name="noPlaces">It shows no name of a place Muninn worked out; see <see cref="PaintedPlaces"/>.</param>
    /// <param name="about">What else there is to say.</param>
    public static AgentReply Pictured(AgentContext context, string path, string mediaType, bool noPlaces, object about)
    {
        var image = new AgentImage(path, mediaType, noPlaces);
        return new AgentReply(new { picture = Out.Path(path), shown_to_the_agent = image.Lacks(context.Settings) is null, note = image.WhyNot(context.Settings), about }, new[] { image });
    }

    /// <summary>What the person has to know of the maps of what was drawn (<see cref="OnlineMaps"/>), for an answer.</summary>
    /// <param name="films">As the person has them, not as they were drawn.</param>
    public static SentenceText? Maps(AgentContext context, params IEnumerable<Project> films)
    {
        return Out.Say(OnlineMaps.Note(context.Settings, films));
    }

    /// <summary>Keeps a picture the engine left in its cache where the agent may be given it.</summary>
    public static string Keep(AgentContext context, string picture)
    {
        var kept = Path.Combine(context.Files.NewPictureFolder(), Path.GetFileName(picture));
        context.Files.Copy(picture, kept);
        return kept;
    }

    /// <summary>One of some known words, or an error with all of them.</summary>
    public static string OneOf(string name, string value, IEnumerable<string> known)
    {
        var all = known.ToList();
        return all.Contains(value) ? value : throw AgentException.Say("unknown-option", ("name", name), ("value", Untrusted.Text(value)), ("known", string.Join(", ", all)));
    }

    /// <summary>A text of anybody, as part of a file name.</summary>
    public static string FileName(string name)
    {
        var clean = new string(Untrusted.Text(name, 60).Select(c => Path.GetInvalidFileNameChars().Contains(c) || "<>:\"/\\|?*".Contains(c) ? ' ' : c).ToArray()).Trim();
        return clean.Length > 0 ? clean : "-";
    }

    public static T As<T>(this JsonElement element)
    {
        return element.Deserialize<T>(RpcJson.Options)!;
    }

    /// <summary>What may not be there: the engine leaves out what is null and the rules of the app write it.</summary>
    public static JsonElement? Maybe(this JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;
    }

    public static string? Str(this JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    public static IReadOnlyList<string> Lines(this JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(l => l.GetString()!).ToList() : Array.Empty<string>();
    }

    /// <summary>The sentences of a list, for an answer.</summary>
    public static IReadOnlyList<SentenceText> Said(this JsonElement element, string name)
    {
        return Said(element.Lines(name));
    }

    /// <summary>Warnings of the engine, for an answer. They may name a file or a section of the film, whose name can be as long as anyone wants.</summary>
    public static IReadOnlyList<SentenceText> Said(IEnumerable<string> lines)
    {
        return lines.Select(l => Out.Say(Untrusted.Text(l, LongestWarning))!).ToList();
    }

    private const int LongestWarning = 400;
}
