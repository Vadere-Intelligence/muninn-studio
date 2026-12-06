using System.CommandLine;
using System.Globalization;
using Muninn.Analysis.Video.Highlights;

namespace Muninn.Cli;

/// <summary><c>muninn highlights</c>: the best moments of a long video (what the editor's «Mejores momentos» suggests), with the score of every second.</summary>
public static class HighlightsCommand
{
    public static Command Build()
    {
        var input = new Argument<string>("input") { Description = "Video file." };
        var seconds = new Option<double>("--seconds") { Description = "Total length to keep, in seconds.", DefaultValueFactory = _ => HighlightOptions.DefaultTargetSeconds };
        var pieces = new Option<int>("--pieces") { Description = "How many pieces to keep (1 to 3).", DefaultValueFactory = _ => 1 };
        var cache = new Option<string?>("--cache") { Description = "Analysis cache folder (default: the app's)." };
        var scores = new Option<bool>("--scores") { Description = "Also print the score of every second." };
        var cmd = new Command("highlights", "Find the best moments of a long video: the range(s) worth keeping and the score of every second.");
        cmd.Arguments.Add(input);
        foreach (Option o in new Option[] { seconds, pieces, cache, scores })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction((parse, ct) =>
        {
            var file = Path.GetFullPath(parse.GetValue(input)!);
            var options = new HighlightOptions { TargetSeconds = parse.GetValue(seconds), Segments = parse.GetValue(pieces) };
            var result = Muninn.Analysis.Video.Highlights.VideoHighlights.Analyze(file, parse.GetValue(cache), options, Console.Error.WriteLine, ct);
            string N(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
            Console.WriteLine($"{Path.GetFileName(file)}: {N(result.Duration)} s{(result.Cached ? " (measures from the cache)" : string.Empty)}; look {result.HasAesthetic}, faces {result.HasFaces}, sound {result.HasAudio}, voice {result.HasSpeech}");
            foreach (var s in result.Segments)
            {
                Console.WriteLine($"  keep {N(s.Start)} - {N(s.End)}  ({N(s.Length)} s, score {N(s.Score)}; {string.Join(", ", s.Reasons)})");
            }

            Console.WriteLine($"  best still at {N(result.BestFrame)} s");
            if (parse.GetValue(scores))
            {
                Console.WriteLine("  " + string.Join(' ', result.Scores.Select((v, i) => $"{i}:{v.ToString("0.00", CultureInfo.InvariantCulture)}")));
            }

            return Task.FromResult(0);
        });
        return cmd;
    }
}
