using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Core.Model;

namespace Muninn.Cli;

/// <summary><c>muninn erase</c>: take objects out of one photo (SAM 2 selection, LaMa fill), for trying the "Borrar objetos" engine without the app.</summary>
public static class EraseCommand
{
    public static Command Build()
    {
        var photo = new Argument<string>("photo") { Description = "The photo." };
        var output = new Option<string>("--out") { Description = "Where to write the PNG without the objects.", Required = true };
        var clicks = new Option<string[]>("--click") { Description = "Point on the object as x,y (0..1 of the width and height). Repeat for several. Prefix with - for a point that is NOT the object (-0.3,0.4).", AllowMultipleArgumentsPerToken = false };
        var box = new Option<string?>("--box") { Description = "Box around the object as x,y,w,h (0..1)." };
        var strokes = new Option<string[]>("--stroke") { Description = "Brush stroke as x,y;x,y;...@radius (0..1 of the long side, e.g. 0.004). Prefix with - to erase from the selection." };
        var grow = new Option<double?>("--grow") { Description = "Pixels the mask is grown (of a 1024 px long side); by default 5% of the object's size, between 3 and 6." };
        var size = new Option<int>("--size") { Description = "Long side of the photo the fill works on.", DefaultValueFactory = _ => 3840 };
        var context = new Option<double>("--context") { Description = "Window around the hole, times its long side.", DefaultValueFactory = _ => 2.5 };
        var feather = new Option<double>("--feather") { Description = "Soft edge in pixels (0 = automatic).", DefaultValueFactory = _ => 0 };
        var maskOut = new Option<string?>("--mask-out") { Description = "Also write the mask (PNG) here." };
        var noGrain = new Option<bool>("--no-grain") { Description = "Do not match the grain." };
        var noColour = new Option<bool>("--no-colour") { Description = "Do not match the colour." };
        var noTexture = new Option<bool>("--no-texture") { Description = "Do not copy the surroundings' fine texture into the fill." };
        var maskIn = new Option<string?>("--mask-in") { Description = "Use this mask (white = remove, any size) instead of the SAM 2 selection." };
        var hq = new Option<bool>("--hq") { Description = "High quality: Stable Diffusion inpainting instead of LaMa (slower, needs the optional models)." };
        var warm = new Option<bool>("--time-warm") { Description = "Run the LaMa fill a second time to time it warm." };
        var seed = new Option<int>("--seed") { Description = "Variant of the high quality fill.", DefaultValueFactory = _ => 0 };
        var cmd = new Command("erase", "Remove objects from a photo: SAM 2 finds the object from your clicks, LaMa fills the hole.");
        cmd.Arguments.Add(photo);
        foreach (Option o in new Option[] { output, clicks, strokes, box, grow, size, context, feather, maskOut, noGrain, noColour, noTexture, maskIn, hq, seed, warm })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var path = parse.GetValue(photo)!;
            var points = new List<ErasePoint>();
            foreach (var c in parse.GetValue(clicks) ?? Array.Empty<string>())
            {
                var add = !c.StartsWith('-');
                var v = c.TrimStart('-').Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                points.Add(new ErasePoint(v[0], v[1], add));
            }

            Rect? rect = null;
            if (parse.GetValue(box) is { } b)
            {
                var v = b.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                rect = new Rect(v[0], v[1], v[2], v[3]);
            }

            var watch = Stopwatch.StartNew();
            var image = ImageLoader.Load(path, parse.GetValue(size));
            byte[] full;
            double growUsed;
            if (parse.GetValue(maskIn) is { } mi)
            {
                var drawn = ImageLoader.Load(mi, 16384);
                var raw = new byte[drawn.Width * drawn.Height];
                for (var i = 0; i < raw.Length; i++)
                {
                    raw[i] = drawn.Data[i * 3] > 127 ? (byte)1 : (byte)0;
                }

                var sized = MaskOps.Resize(raw, drawn.Width, drawn.Height, image.Width, image.Height);
                var longSide = MaskOps.Bounds(sized, image.Width, image.Height) is { } b0 ? Math.Max(b0.X1 - b0.X0 + 1, b0.Y1 - b0.Y0 + 1) * 1024.0 / Math.Max(image.Width, image.Height) : 0;
                growUsed = parse.GetValue(grow) ?? Muninn.Core.Looks.ErasePolicy.AutoGrow(longSide);
                full = MaskOps.Dilate(sized, image.Width, image.Height, growUsed * Math.Max(image.Width, image.Height) / 1024.0);
            }
            else
            {
                var sam = new Sam2Segmenter();
                var brush = new List<EraseStroke>();
                foreach (var st in parse.GetValue(strokes) ?? Array.Empty<string>())
                {
                    var add = !st.StartsWith('-');
                    var parts = st.TrimStart('-').Split('@');
                    var radius = parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 0.004;
                    var pts = parts[0].Split(';').Select(q => q.Split(',').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray()).ToList();
                    brush.Add(new EraseStroke(pts, radius, add));
                }

                var (mask, mw, mh) = sam.Select(path, points, rect, brush);
                Console.WriteLine($"selection: {MaskOps.Count(mask) * 100.0 / mask.Length:F1}% of the photo, {watch.ElapsedMilliseconds} ms (incl. model load)");
                var op = new EraseOp { Id = "cli", MaskWidth = mw, MaskHeight = mh, Mask = MaskOps.Encode(mask), Grow = parse.GetValue(grow) };
                full = LamaEraser.BuildMask(new[] { op }, image.Width, image.Height);
                growUsed = LamaEraser.GrowFor(op, mask);
            }

            if (parse.GetValue(maskOut) is { } mo)
            {
                var gray = new byte[full.Length * 3];
                for (var i = 0; i < full.Length; i++)
                {
                    gray[i * 3] = gray[(i * 3) + 1] = gray[(i * 3) + 2] = (byte)(full[i] * 255);
                }

                LamaEraser.SavePng(new RgbImage(image.Width, image.Height, gray), mo);
            }

            var sd = parse.GetValue(hq) ? new SdInpainter() : null;
            var lama = new LamaInpainter();
            IInpainter engine = sd is not null ? sd.Variant(parse.GetValue(seed), f => Console.Write($"\r  {f * 100:F0}%")) : lama;
            var settings = new EraseSettings
            {
                Context = parse.GetValue(context),
                Feather = parse.GetValue(feather),
                GrowPixels = growUsed * Math.Max(image.Width, image.Height) / 1024.0,
                MatchGrain = !parse.GetValue(noGrain),
                MatchColour = !parse.GetValue(noColour),
                TransferTexture = !parse.GetValue(noTexture),
            };
            watch.Restart();
            var result = EraseEngine.Fill(image, full, engine, settings, ct);
            Console.WriteLine($"fill: {watch.ElapsedMilliseconds} ms on {lama.Device}");
            if (sd is null && parse.GetValue(warm))
            {
                watch.Restart();
                result = EraseEngine.Fill(image, full, engine, settings, ct);
                Console.WriteLine($"fill again (warm): {watch.ElapsedMilliseconds} ms");
            }

            LamaEraser.SavePng(result, parse.GetValue(output)!);
            await Task.CompletedTask.ConfigureAwait(false);
            return 0;
        });
        return cmd;
    }

    private static double ErasePolicy() => Muninn.Core.Looks.ErasePolicy.DefaultGrow;
}
