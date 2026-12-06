using System.CommandLine;
using System.Diagnostics;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;

namespace Muninn.Cli;

/// <summary><c>muninn perspective</c>: what «Automático» would propose for a photo, and optionally the lines it found drawn over the picture.</summary>
public static class PerspectiveCommand
{
    public static Command Build()
    {
        var photo = new Argument<string>("photo") { Description = "The photo." };
        var linesOut = new Option<string?>("--lines-out") { Description = "Write the picture with the detected lines drawn on it (verticals green, horizontals blue, others grey)." };
        var cmd = new Command("perspective", "Find the keystone and the roll of a photo from its straight lines (the «Automático» button of the perspective sliders).");
        cmd.Arguments.Add(photo);
        cmd.Options.Add(linesOut);
        cmd.SetAction(parse =>
        {
            var watch = Stopwatch.StartNew();
            var image = ImageLoader.Load(parse.GetValue(photo)!, 640);
            var lines = LineDetector.Detect(image.ToGray(), image.Width, image.Height);
            var e = PerspectiveDetector.Estimate(lines, image.Width, image.Height);
            Console.WriteLine($"{lines.Count} lines ({e.VerticalLines} near-vertical, {e.HorizonLines} near-horizontal), applicable={e.Applicable}{(e.Reason is null ? "" : $" ({e.Reason})")}, vertical={e.Vertical:F2}, straighten={e.Straighten:F1}, confidence={e.Confidence:F2}, horizon={e.HorizonFound}, {watch.Elapsed.TotalSeconds:F2} s");
            if (parse.GetValue(linesOut) is { } path)
            {
                var data = (byte[])image.Data.Clone();
                foreach (var l in lines)
                {
                    var a = Math.Abs(l.AngleFromVertical);
                    var colour = a <= 28 ? new byte[] { 40, 230, 80 } : a >= 68 ? new byte[] { 60, 140, 255 } : new byte[] { 200, 200, 200 };
                    var n = (int)Math.Ceiling(l.Length);
                    for (var i = 0; i <= n; i++)
                    {
                        var t = n == 0 ? 0 : (double)i / n;
                        var x = (int)Math.Round(l.X1 + ((l.X2 - l.X1) * t));
                        var y = (int)Math.Round(l.Y1 + ((l.Y2 - l.Y1) * t));
                        if (x >= 0 && x < image.Width && y >= 0 && y < image.Height)
                        {
                            var k = ((y * image.Width) + x) * 3;
                            data[k] = colour[0];
                            data[k + 1] = colour[1];
                            data[k + 2] = colour[2];
                        }
                    }
                }

                FaceRestorer.SavePng(new RgbImage(image.Width, image.Height, data), path);
            }

            return 0;
        });
        return cmd;
    }
}
