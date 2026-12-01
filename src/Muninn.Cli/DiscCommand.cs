using System.CommandLine;
using Muninn.Core.Model;
using Muninn.Disc;

namespace Muninn.Cli;

/// <summary><c>muninn disc</c>: films of one or more projects -> one Blu-ray ISO with a Spanish menu.</summary>
public static class DiscCommand
{
    public static Command Build()
    {
        var projects = new Argument<string[]>("projects") { Description = "Project JSON files; every film of every project goes on the disc, in this order.", Arity = ArgumentArity.OneOrMore };
        var output = new Option<string>("--out") { Description = "ISO to write.", DefaultValueFactory = _ => "out/disc.iso" };
        var bdmv = new Option<string?>("--bdmv") { Description = "Also write the disc as a BDMV folder here (for burning tools)." };
        var title = new Option<string?>("--title") { Description = "Disc title shown in the main menu (default: name of the first project)." };
        var cache = new Option<string>("--cache") { Description = "Cache folder for normalised inputs.", DefaultValueFactory = _ => "cache" };
        var work = new Option<string?>("--work") { Description = "Work folder: encoded streams are kept here and reused (default: disc-work next to the ISO)." };
        var hw = new Option<string?>("--hw") { Description = "Hardware encoder for the intermediate render: vaapi | nvenc (the Blu-ray encode itself is always x264)." };
        var crf = new Option<int>("--crf") { Description = "Quality of the intermediate render (lower = better).", DefaultValueFactory = _ => 16 };
        var preset = new Option<string>("--x264-preset") { Description = "x264 preset of the Blu-ray encode.", DefaultValueFactory = _ => "medium" };
        var rebuild = new Option<bool>("--rebuild") { Description = "Render and encode again even when a matching encode exists in the work folder." };
        var clean = new Option<bool>("--clean-work") { Description = "Delete the work folder (encoded streams included) when done." };
        var noVerify = new Option<bool>("--no-verify") { Description = "Skip the disc simulator and the click-through." };
        var obda = new Option<string?>("--obda") { Description = "OpenBDAuth folder (default $MUNINN_OBDA or ~/projects/photostory-tools/OpenBDAuth)." };
        var python = new Option<string?>("--python") { Description = "Python of the OpenBDAuth venv (Pillow only)." };
        var tsmuxer = new Option<string?>("--tsmuxer") { Description = "Folder with the tsMuxeR binary (fork 4.0.0)." };
        var format = new Option<string>("--format") { Description = "bd = Blu-ray 1080 (H.264, default) | uhd = Ultra HD Blu-ray 2160p (HEVC Main 10, SDR).", DefaultValueFactory = _ => "bd" };
        var discSize = new Option<string?>("--disc-size") { Description = "Target disc: bd25 | bd50 for bd; bd25 | bd50 | bd66 | bd100 for uhd. Default: the smallest that holds the streams (a warning says when it does not fit a given one)." };
        var x265Preset = new Option<string>("--x265-preset") { Description = "uhd: x265 preset of the HEVC encode (medium is about 7 fps at 2160p on this machine).", DefaultValueFactory = _ => "medium" };
        var uhdCrf = new Option<int>("--uhd-crf") { Description = "uhd: x265 constant rate factor (lower = better and bigger).", DefaultValueFactory = _ => UhdEncoding.DefaultCrf };
        var uhdMaxRate = new Option<int>("--uhd-max-rate") { Description = "uhd: video peak in Mbit/s (VBV). 60 keeps a 50 GB disc under the 64 Mbit/s of its inner zone; up to 100 for 66/100 GB discs.", DefaultValueFactory = _ => UhdEncoding.DefaultMaxRateKbps / 1000 };
        var font = new Option<string?>("--font") { Description = "TrueType font for the menus (default Noto Sans)." };

        var cmd = new Command("disc", "Build a Blu-ray ISO (1080 H.264 or, with --format uhd, 2160p HEVC; AC-3, HDMV menus with chapters and audio selection) from one or more projects.");
        cmd.Arguments.Add(projects);
        foreach (Option o in new Option[] { output, bdmv, title, cache, work, hw, crf, preset, rebuild, clean, noVerify, format, discSize, x265Preset, uhdCrf, uhdMaxRate, obda, python, tsmuxer, font })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var sources = new List<DiscBuilder.FilmSource>();
            foreach (var path in parse.GetValue(projects)!)
            {
                var project = Project.Load(path);
                foreach (var film in project.Films)
                {
                    sources.Add(new DiscBuilder.FilmSource(project, film));
                }
            }

            if (sources.Count == 0)
            {
                Console.Error.WriteLine("The projects contain no film.");
                return 2;
            }

            var discFormat = parse.GetValue(format)!.ToLowerInvariant() switch
            {
                "bd" or "bluray" => DiscFormat.Bd,
                "uhd" or "4k" => DiscFormat.Uhd,
                var other => throw new ArgumentException($"--format {other}: use bd or uhd."),
            };
            var options = new DiscOptions
            {
                Format = discFormat,
                DiscSize = parse.GetValue(discSize),
                X265Preset = parse.GetValue(x265Preset)!,
                UhdCrf = parse.GetValue(uhdCrf),
                UhdMaxRateKbps = parse.GetValue(uhdMaxRate) * 1000,
                OutputIso = parse.GetValue(output)!,
                BdmvDirectory = parse.GetValue(bdmv),
                Title = parse.GetValue(title),
                CacheDir = parse.GetValue(cache)!,
                WorkDirectory = parse.GetValue(work),
                Hardware = parse.GetValue(hw),
                Crf = parse.GetValue(crf),
                X264Preset = parse.GetValue(preset)!,
                Rebuild = parse.GetValue(rebuild),
                CleanWork = parse.GetValue(clean),
                Verify = !parse.GetValue(noVerify),
                Tools = OpenBdAuthTools.Locate(parse.GetValue(obda), parse.GetValue(python), parse.GetValue(tsmuxer)),
                Font = parse.GetValue(font),
            };

            var result = await DiscBuilder.BuildAsync(sources, options, Console.WriteLine, ct).ConfigureAwait(false);
            var t = result.Timings;
            Console.WriteLine($"[timing] render {t.RenderSeconds:F1} s, Blu-ray encode + stills {t.EncodeSeconds:F1} s, menus {t.MenuSeconds:F1} s, authoring {t.AuthoringSeconds:F1} s, verification {t.VerifySeconds:F1} s, total {t.TotalSeconds:F1} s");
            Console.WriteLine($"Disc: {result.IsoPath} ({result.IsoBytes / 1_000_000.0:F0} MB), {result.Films.Count} films, {(result.Format == DiscFormat.Uhd ? "Ultra HD Blu-ray" : "Blu-ray")}, target {result.Media?.Name}");
            foreach (var warning in result.Warnings ?? Array.Empty<string>())
            {
                Console.Error.WriteLine("warning: " + warning);
            }

            if (!result.Ok)
            {
                Console.Error.WriteLine("The disc has problems:");
                foreach (var problem in result.Problems)
                {
                    Console.Error.WriteLine("  - " + problem);
                }

                return 3;
            }

            return 0;
        });
        return cmd;
    }
}
