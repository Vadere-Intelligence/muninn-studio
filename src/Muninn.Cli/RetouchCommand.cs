using System.CommandLine;
using System.Globalization;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Retouch;
using Muninn.Analysis.Runtime;
using Muninn.Core.Looks;
using Muninn.Core.Model;

namespace Muninn.Cli;

/// <summary><c>muninn retouch</c>: spot healing, clone and portrait retouching of one photo, for trying the «Retoque» engines without the app.</summary>
public static class RetouchCommand
{
    public static Command Build()
    {
        var photo = new Argument<string>("photo") { Description = "The photo." };
        var output = new Option<string>("--out") { Description = "Where to write the retouched PNG.", Required = true };
        var spots = new Option<string[]>("--spot") { Description = "A stroke as kind:x,y;x,y;...:radius[:sourceX,sourceY[:feather[:opacity]]] (positions 0..1, radius 0..1 of the long side, kind heal or clone)." };
        var portrait = new Option<double?>("--portrait") { Description = "Portrait retouching strength 0..1 (skin, eyes and teeth)." };
        var skin = new Option<double?>("--skin") { Description = "Share of the strength for skin smoothing, 0..1." };
        var eyes = new Option<double?>("--eyes") { Description = "Share of the strength for eye brightening, 0..1." };
        var teeth = new Option<double?>("--teeth") { Description = "Share of the strength for teeth whitening, 0..1." };
        var faces = new Option<string?>("--faces") { Description = "Faces to retouch, left to right from 0 (default all), e.g. 0,2." };
        var size = new Option<int>("--size") { Description = "Long side of the photo it works on.", DefaultValueFactory = _ => 3840 };
        var lama = new Option<bool>("--lama") { Description = "Let big heals use LaMa (needs the model)." };
        var cmd = new Command("retouch", "Spot healing, clone and portrait retouching of a photo.");
        cmd.Arguments.Add(photo);
        foreach (Option o in new Option[] { output, spots, portrait, skin, eyes, teeth, faces, size, lama })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction((parse, ct) =>
        {
            var image = ImageLoader.Load(parse.GetValue(photo)!, parse.GetValue(size));
            var ops = (parse.GetValue(spots) ?? Array.Empty<string>()).Select(ParseSpot).ToList();
            if (ops.Count > 0)
            {
                IInpainter? inpainter = parse.GetValue(lama) && LamaInpainter.ModelInstalled ? new LamaInpainter() : null;
                image = SpotEngine.Apply(image, ops, inpainter, ct);
            }

            if (parse.GetValue(portrait) is { } amount)
            {
                var settings = new PortraitRetouch
                {
                    Enabled = true,
                    Amount = amount,
                    Skin = parse.GetValue(skin),
                    Eyes = parse.GetValue(eyes),
                    Teeth = parse.GetValue(teeth),
                    Faces = parse.GetValue(faces)?.Split(',').Select(int.Parse).ToList(),
                };
                using var service = new FaceService(new OnnxRuntimeFactory());
                var found = service.Detect(image);
                Console.WriteLine($"{found.Count} face(s) found");
                image = PortraitEngine.Apply(image, found, settings) ?? image;
            }

            FaceRestorer.SavePng(image, parse.GetValue(output)!);
            Console.WriteLine($"wrote {parse.GetValue(output)}");
            return Task.FromResult(0);
        });
        return cmd;
    }

    private static SpotOp ParseSpot(string text)
    {
        var parts = text.Split(':');
        var points = parts[1].Split(';').Select(p => p.Split(',')).Select(v => new CurvePoint(D(v[0]), D(v[1]))).ToList();
        CurvePoint? source = null;
        if (parts.Length > 3 && parts[3].Contains(','))
        {
            var v = parts[3].Split(',');
            source = new CurvePoint(D(v[0]), D(v[1]));
        }

        return new SpotOp
        {
            Id = "cli",
            Kind = parts[0],
            Points = points,
            Radius = D(parts[2]),
            Source = source,
            Feather = parts.Length > 4 && parts[4].Length > 0 ? D(parts[4]) : null,
            Opacity = parts.Length > 5 && parts[5].Length > 0 ? D(parts[5]) : null,
        };
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
