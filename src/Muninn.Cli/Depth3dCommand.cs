using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using Muninn.Analysis.Depth;
using Muninn.Core.Directing;
using Muninn.Core.Looks;

namespace Muninn.Cli;

/// <summary><c>muninn depth3d</c>: bakes the layers of a «Foto en 3D» for one photo (depth map and the background behind the foreground), for trying the engine without the app.</summary>
public static class Depth3dCommand
{
    public static Command Build()
    {
        var photo = new Argument<string>("photo") { Description = "The photo." };
        var output = new Option<string?>("--out") { Description = "Folder where the layers are copied (depth.png, background.png and facts.txt)." };
        var factsOnly = new Option<bool>("--facts-only") { Description = "Only measure the depth map (what the automatic mode reads); no layers." };
        var cache = new Option<string>("--cache") { Description = "Cache folder.", DefaultValueFactory = _ => "cache" };
        var cmd = new Command("depth3d", "Bake the depth map and the background behind the foreground of a photo for the 3D effect (Depth Anything V2 Small, LaMa when installed).");
        cmd.Arguments.Add(photo);
        cmd.Options.Add(output);
        cmd.Options.Add(factsOnly);
        cmd.Options.Add(cache);
        cmd.SetAction(async (parse, ct) =>
        {
            var path = parse.GetValue(photo)!;
            var cacheDir = parse.GetValue(cache)!;
            var baker = new Depth3dBaker();
            if (!baker.Available)
            {
                Console.Error.WriteLine("The depth model is not installed (pack 'depth'): download it in Muninn preferences, under Extras.");
                return 1;
            }

            var watch = Stopwatch.StartNew();
            Depth3dFacts facts;
            var lines = new List<string>();
            if (parse.GetValue(factsOnly))
            {
                facts = await baker.AnalyseAsync(path, cacheDir, ct).ConfigureAwait(false) ?? throw new InvalidOperationException("The photo could not be measured.");
            }
            else
            {
                var bake = await baker.BakeAsync(path, cacheDir, ct).ConfigureAwait(false);
                facts = bake.Facts;
                lines.Add($"fill: {bake.Fill}");
                lines.Add($"layered: {Depth3dLayers.Layered(facts)}");
                if (parse.GetValue(output) is { } dir)
                {
                    Directory.CreateDirectory(dir);
                    File.Copy(bake.Depth.Path, Path.Combine(dir, "depth.png"), true);
                    File.Copy(bake.Background.Path, Path.Combine(dir, "background.png"), true);
                }
            }

            lines.Add(string.Create(CultureInfo.InvariantCulture, $"foreground {facts.ForegroundShare:P0} of the frame, border {facts.BorderShare:P0}, separation {facts.Separation:F2}, gap {facts.Gap:F2}, main piece {facts.MainShare:P0}, contrast {facts.Contrast:F2}"));
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"good for automatic 3D: {Depth3dDirector.IsGoodCandidate(facts)} ({baker.Device}, {watch.Elapsed.TotalSeconds:F1} s)"));
            foreach (var line in lines)
            {
                Console.WriteLine(line);
            }

            if (parse.GetValue(output) is { } outDir)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllLines(Path.Combine(outDir, "facts.txt"), lines);
            }

            return 0;
        });
        return cmd;
    }
}
