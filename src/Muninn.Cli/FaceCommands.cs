using System.CommandLine;
using Muninn.Analysis.Faces;
using Muninn.Core.Model;

namespace Muninn.Cli;

/// <summary>
/// <c>muninn faceblur</c> and <c>muninn reframe</c>: the face tools on a project file, without the app. Both write a project that <c>muninn render</c> then plays:
/// the faces found (tracks and people) and the crop windows are stored in it.
/// </summary>
public static class FaceCommands
{
    public static IEnumerable<Command> Build()
    {
        yield return BuildBlur();
        yield return BuildReframe();
    }

    private static Command BuildBlur()
    {
        var project = new Argument<string>("project") { Description = "Project file." };
        var output = new Option<string>("--out") { Description = "Project file to write.", Required = true };
        var clips = new Option<string[]>("--clip") { Description = "Clip ids to hide faces on (default: every photo and video).", AllowMultipleArgumentsPerToken = true };
        var style = new Option<string>("--style") { Description = "blur | pixelate | block.", DefaultValueFactory = _ => "blur" };
        var strength = new Option<double>("--strength") { Description = "0.1 .. 1.", DefaultValueFactory = _ => 0.8 };
        var margin = new Option<double>("--margin") { Description = "Room around the face, 0 .. 1.", DefaultValueFactory = _ => 0.3 };
        var cache = new Option<string>("--cache") { Description = "Cache folder.", DefaultValueFactory = _ => "cache" };
        var cmd = new Command("faceblur", "Find the faces of the scenes (YuNet + SFace, tracked) and hide them with a blur, pixelation or block. Writes a project.");
        cmd.Arguments.Add(project);
        foreach (Option o in new Option[] { output, clips, style, strength, margin, cache })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var loaded = Project.Load(parse.GetValue(project)!);
            var only = parse.GetValue(clips) ?? Array.Empty<string>();
            using var analyzer = new FaceBlurAnalyzer();
            var specs = new Dictionary<string, FaceBlurSpec>(StringComparer.Ordinal);
            foreach (var clip in loaded.Films.SelectMany(f => f.Tracks.Visual).Where(c => c.Kind is ClipKind.Photo or ClipKind.Video && (only.Length == 0 || only.Contains(c.Id))))
            {
                var seed = (clip.FaceBlur ?? new FaceBlurSpec()) with
                {
                    Enabled = true,
                    Style = Enum.Parse<FaceBlurStyle>(parse.GetValue(style)!, true),
                    Strength = Math.Clamp(parse.GetValue(strength), 0.1, 1),
                    Margin = Math.Clamp(parse.GetValue(margin), 0, 1),
                };
                var spec = await FaceBlurWorkflow.AnalyzeAsync(analyzer, clip with { FaceBlur = seed }, parse.GetValue(cache)!, ct).ConfigureAwait(false);
                specs[clip.Id] = spec;
                Console.WriteLine($"{clip.Id}: {spec.Analysis!.Persons.Count} people, {spec.Analysis.Tracks.Count} face tracks");
            }

            var result = loaded with
            {
                Films = loaded.Films.Select(f => f with { Tracks = f.Tracks with { Visual = f.Tracks.Visual.Select(c => specs.TryGetValue(c.Id, out var s) ? c with { FaceBlur = s } : c).ToList() } }).ToList(),
            };
            result.Save(Path.GetFullPath(parse.GetValue(output)!));
            return 0;
        });
        return cmd;
    }

    private static Command BuildReframe()
    {
        var project = new Argument<string>("project") { Description = "Project file." };
        var output = new Option<string>("--out") { Description = "Project file to write.", Required = true };
        var aspect = new Option<string>("--aspect") { Description = "16:9 | 9:16 | 1:1 | 4:5 | 4:3 | 21:9.", DefaultValueFactory = _ => "9:16" };
        var mode = new Option<string>("--mode") { Description = "smart (the crop follows the subject) | centre | bands.", DefaultValueFactory = _ => "smart" };
        var cache = new Option<string>("--cache") { Description = "Cache folder.", DefaultValueFactory = _ => "cache" };
        var cmd = new Command("reframe", "Lay a project out for another picture shape; in smart mode the crop of every video and photo follows its subject. Writes a project.");
        cmd.Arguments.Add(project);
        foreach (Option o in new Option[] { output, aspect, mode, cache })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var loaded = Project.Load(parse.GetValue(project)!);
            var target = loaded.Output.WithCanvas(parse.GetValue(aspect)!);
            var result = await FaceBlurWorkflow.ReframeAsync(loaded, target, parse.GetValue(mode), null, parse.GetValue(cache)!, ct, line => Console.WriteLine(line)).ConfigureAwait(false);
            result.Save(Path.GetFullPath(parse.GetValue(output)!));
            Console.WriteLine($"{target.Width}x{target.Height}, mode {Muninn.Core.Model.ReframeModes.Normalize(result.Reframe)}");
            return 0;
        });
        return cmd;
    }
}
