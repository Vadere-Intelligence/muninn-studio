using System.CommandLine;
using System.Diagnostics;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Select;
using Muninn.Core.Model;

namespace Muninn.Cli;

/// <summary><c>muninn select</c>: the subject or the sky of one photo as a coverage map, for trying the AI selections of the local masks without the app.</summary>
public static class SelectCommand
{
    public static Command Build()
    {
        var photo = new Argument<string>("photo") { Description = "The photo." };
        var kind = new Option<string>("--kind") { Description = "subject, sky or background.", DefaultValueFactory = _ => "subject" };
        var output = new Option<string>("--out") { Description = "Where to write the picture with the selection tinted red.", Required = true };
        var maskOut = new Option<string?>("--mask-out") { Description = "Also write the coverage map as a grey PNG." };
        var rasterOut = new Option<string?>("--raster-out") { Description = "Also write the baked selection (MaskRaster JSON, what a look keeps)." };
        var cmd = new Command("select", "Select the subject, the sky or the background of a photo (the AI selections of the local masks).");
        cmd.Arguments.Add(photo);
        foreach (Option o in new Option[] { kind, output, maskOut, rasterOut })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction((parse, ct) =>
        {
            var watch = Stopwatch.StartNew();
            var path = parse.GetValue(photo)!;
            var which = parse.GetValue(kind)!;
            byte[] plane;
            int w, h;
            if (which == "sky")
            {
                var image = ImageLoader.Load(path, MaskRaster.LongSide);
                plane = SkySegmenter.Segment(image);
                (w, h) = (image.Width, image.Height);
            }
            else
            {
                using var segmenter = new SubjectSegmenter();
                (plane, w, h) = segmenter.Segment(path, ct);
                if (which == "background")
                {
                    plane = plane.Select(v => (byte)(255 - v)).ToArray();
                }
            }

            var raster = MaskRaster.Encode(plane, w, h);
            if (parse.GetValue(rasterOut) is { } r)
            {
                File.WriteAllText(r, ProjectJson.Serialize(raster));
            }

            Console.WriteLine($"{which}: {w}x{h}, covers {MaskRaster.Coverage(plane):P1}, baked {raster.Data.Length / 1024.0:F1} KB, {watch.Elapsed.TotalSeconds:F1} s");
            var shown = ImageLoader.Load(path, MaskRaster.LongSide);
            var tinted = new byte[shown.Data.Length];
            for (var i = 0; i < plane.Length; i++)
            {
                var a = plane[i] / 255.0 * 0.55;
                tinted[i * 3] = (byte)(shown.Data[i * 3] * (1 - a) + (255 * a));
                tinted[(i * 3) + 1] = (byte)(shown.Data[(i * 3) + 1] * (1 - a) + (45 * a));
                tinted[(i * 3) + 2] = (byte)(shown.Data[(i * 3) + 2] * (1 - a) + (85 * a));
            }

            FaceRestorer.SavePng(new RgbImage(shown.Width, shown.Height, tinted), parse.GetValue(output)!);
            if (parse.GetValue(maskOut) is { } m)
            {
                var grey = new byte[plane.Length * 3];
                for (var i = 0; i < plane.Length; i++)
                {
                    grey[i * 3] = grey[(i * 3) + 1] = grey[(i * 3) + 2] = plane[i];
                }

                FaceRestorer.SavePng(new RgbImage(w, h, grey), m);
            }

            return Task.FromResult(0);
        });
        return cmd;
    }
}
