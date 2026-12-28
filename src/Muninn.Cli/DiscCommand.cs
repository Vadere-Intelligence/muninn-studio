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
        var hw = new Option<string?>("--hw") { Description = "Hardware encoder for the intermediate render: auto | nvenc | vaapi | qsv | amf | videotoolbox | none (default: software; the Blu-ray encode itself is always x264)." };
        hw.AcceptOnlyFromAmong("auto", "none", "software", "nvenc", "vaapi", "qsv", "amf", "videotoolbox");
        var crf = new Option<int>("--crf") { Description = "Quality of the intermediate render (lower = better).", DefaultValueFactory = _ => 16 };
        var preset = new Option<string>("--x264-preset") { Description = "x264 preset of the Blu-ray encode.", DefaultValueFactory = _ => "medium" };
        var rebuild = new Option<bool>("--rebuild") { Description = "Render and encode again even when a matching encode exists in the work folder." };
        var clean = new Option<bool>("--clean-work") { Description = "Delete the work folder (encoded streams included) when done." };
        var noVerify = new Option<bool>("--no-verify") { Description = "Skip the disc simulator and the click-through." };
        var obda = new Option<string?>("--obda") { Description = "OpenBDAuth folder (default $MUNINN_OBDA or <tools>/OpenBDAuth (the tools folder is MUNINN_TOOLS or the app data folder))." };
        var python = new Option<string?>("--python") { Description = "Python of the OpenBDAuth venv (Pillow only)." };
        var tsmuxer = new Option<string?>("--tsmuxer") { Description = "Folder with the tsMuxeR binary (fork 4.0.0)." };
        var format = new Option<string>("--format") { Description = "bd = Blu-ray 1080 (H.264, default) | uhd = Ultra HD Blu-ray 2160p (HEVC Main 10, SDR) | dvd = DVD-Video (MPEG-2, menus with dvdauthor) | avchd = AVCHD folder (1080, no menus).", DefaultValueFactory = _ => "bd" };
        var discSize = new Option<string?>("--disc-size") { Description = "Target disc: bd25 | bd50 for bd; bd25 | bd50 | bd66 | bd100 for uhd. Default: the smallest that holds the streams (a warning says when it does not fit a given one)." };
        var x265Preset = new Option<string>("--x265-preset") { Description = "uhd: x265 preset of the HEVC encode (medium is about 7 fps at 2160p on this machine).", DefaultValueFactory = _ => "medium" };
        var uhdCrf = new Option<int>("--uhd-crf") { Description = "uhd: x265 constant rate factor (lower = better and bigger).", DefaultValueFactory = _ => UhdEncoding.DefaultCrf };
        var uhdMaxRate = new Option<int>("--uhd-max-rate") { Description = "uhd: video peak in Mbit/s (VBV). 60 keeps a 50 GB disc under the 64 Mbit/s of its inner zone; up to 100 for 66/100 GB discs.", DefaultValueFactory = _ => UhdEncoding.DefaultMaxRateKbps / 1000 };
        var template = new Option<string>("--template") { Description = "Menu template: " + string.Join(" | ", MenuThemes.All.Select(t => t.Id)) + " (default cine).", DefaultValueFactory = _ => MenuThemes.DefaultId };
        var animated = new Option<bool>("--animated") { Description = "Moving menu background: a loop of the film (Blu-ray 1080 only)." };
        var menuMusic = new Option<string?>("--menu-music") { Description = "Song played on a loop in the main menu." };
        var menuTitle = new Option<string?>("--menu-title") { Description = "Main menu title (default: the disc title)." };
        var background = new Option<string?>("--menu-background") { Description = "Photo for the menu background (default: a still of the film)." };
        var clip = new Option<string?>("--menu-clip") { Description = "Video to loop behind the main menu (with --animated)." };
        var dvdSystem = new Option<string?>("--dvd-system") { Description = "dvd: pal | ntsc | auto (default: PAL for 25/50 fps, NTSC otherwise)." };
        var previewMenus = new Option<string?>("--preview-menus") { Description = "Do not build a disc: paint the menu pages of the chosen template (or 'all') as PNGs in this folder and exit." };
        var font = new Option<string?>("--font") { Description = "TrueType font for the menus (default Noto Sans)." };
        var burnSubtitles = new Option<bool>("--burn-subtitles") { Description = "Paint the films' selectable subtitles on the picture (a disc cannot carry them as a track; without this they are left out, with a warning)." };

        var cmd = new Command("disc", "Build a Blu-ray ISO (1080 H.264 or, with --format uhd, 2160p HEVC; AC-3, HDMV menus with chapters and audio selection) from one or more projects.");
        cmd.Arguments.Add(projects);
        foreach (Option o in new Option[] { output, bdmv, title, cache, work, hw, crf, preset, rebuild, clean, noVerify, format, discSize, x265Preset, uhdCrf, uhdMaxRate, obda, python, tsmuxer, font, template, dvdSystem, animated, menuMusic, menuTitle, background, clip, previewMenus, burnSubtitles })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var sources = await LoadSourcesAsync(parse.GetValue(projects)!, parse.GetValue(cache)!, ct).ConfigureAwait(false);
            if (sources.Count == 0)
            {
                Console.Error.WriteLine("The projects contain no film.");
                return 2;
            }

            var menu = new MenuCustomization
            {
                Template = parse.GetValue(template)!,
                Animated = parse.GetValue(animated),
                MusicFile = parse.GetValue(menuMusic),
                Title = parse.GetValue(menuTitle),
                BackgroundImage = parse.GetValue(background),
                BackgroundClip = parse.GetValue(clip),
            };
            if (parse.GetValue(previewMenus) is { } previewDir)
            {
                var names = menu.Template.Equals("all", StringComparison.OrdinalIgnoreCase) ? MenuThemes.All.Select(t => t.Id).ToList() : new List<string> { menu.Template };
                foreach (var name in names)
                {
                    var one = menu with { Template = name };
                    var shown = await MenuPreview.RenderAsync(sources, parse.GetValue(title) ?? sources[0].Project.Name, one, parse.GetValue(cache)!, Path.Combine(previewDir, name), ct, parse.GetValue(font)).ConfigureAwait(false);
                    Console.WriteLine($"{name}: {shown.Pages.Count} pages, {shown.Problems.Count} problems -> {Path.Combine(previewDir, name)}");
                    foreach (var problem in shown.Problems)
                    {
                        Console.Error.WriteLine("  - " + problem);
                    }
                }

                return 0;
            }

            var discFormat = parse.GetValue(format)!.ToLowerInvariant() switch
            {
                "bd" or "bluray" => DiscFormat.Bd,
                "uhd" or "4k" => DiscFormat.Uhd,
                "dvd" => DiscFormat.Dvd,
                "avchd" => DiscFormat.Avchd,
                var other => throw new ArgumentException($"--format {other}: use bd, uhd, dvd or avchd."),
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
                Tools = OpenBdAuthTools.Locate(parse.GetValue(obda), parse.GetValue(python), parse.GetValue(tsmuxer), discFormat),
                Font = parse.GetValue(font),
                Menu = menu,
                DvdSystem = parse.GetValue(dvdSystem),
                BurnSubtitles = parse.GetValue(burnSubtitles),
            };

            var result = await DiscBuilder.BuildAsync(sources, options, Console.WriteLine, ct).ConfigureAwait(false);
            var t = result.Timings;
            Console.WriteLine($"[timing] render {t.RenderSeconds:F1} s, Blu-ray encode + stills {t.EncodeSeconds:F1} s, menus {t.MenuSeconds:F1} s, authoring {t.AuthoringSeconds:F1} s, verification {t.VerifySeconds:F1} s, total {t.TotalSeconds:F1} s");
            Console.WriteLine($"Disc: {result.IsoPath} ({result.IsoBytes / 1_000_000.0:F0} MB), {result.Films.Count} films, {result.Format switch { DiscFormat.Uhd => "Ultra HD Blu-ray", DiscFormat.Dvd => "DVD-Video", DiscFormat.Avchd => "AVCHD", _ => "Blu-ray" }}, target {result.Media?.Name}");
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

    /// <summary>
    /// Every film of every project, in order, after the scenes that hide faces were searched again where the search no longer covers them (as
    /// <c>muninn render</c> and the app's <c>disc.start</c> do): the disc must not show a face the MP4 of the same project hides.
    /// </summary>
    internal static async Task<List<DiscBuilder.FilmSource>> LoadSourcesAsync(IEnumerable<string> paths, string cacheDir, CancellationToken ct, Func<Project, string, CancellationToken, Task<Project>>? ensure = null)
    {
        ensure ??= Muninn.Analysis.Faces.FaceBlurWorkflow.EnsureAsync;
        var sources = new List<DiscBuilder.FilmSource>();
        foreach (var path in paths)
        {
            var project = Muninn.Core.Directing.Retimer.Settle(Project.Load(path));
            foreach (var film in project.Films)
            {
                sources.Add(new DiscBuilder.FilmSource(project, film));
            }
        }

        return await DiscBuilder.RefreshProjectsAsync(sources, (project, token) => ensure(project, cacheDir, token), ct).ConfigureAwait(false);
    }
}
