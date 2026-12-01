using System.CommandLine;
using Muninn.Core.Model;
using Muninn.Disc;

namespace Muninn.Cli;

/// <summary><c>muninn disc-art</c>: the printable label of the disc and the cover of its case, made from the film's own pictures.</summary>
public static class ArtworkCommand
{
    public static Command Build()
    {
        var project = new Argument<string>("project") { Description = "Project JSON file (its first film is used)." };
        var outDir = new Option<string>("--out") { Description = "Folder for the files.", DefaultValueFactory = _ => "out/disc-art" };
        var template = new Option<string>("--template") { Description = "Colours and type of the menu template: " + string.Join(" | ", MenuThemes.All.Select(t => t.Id)), DefaultValueFactory = _ => MenuThemes.DefaultId };
        var title = new Option<string?>("--title") { Description = "Title (default: the film's name)." };
        var subtitle = new Option<string?>("--subtitle") { Description = "Line under the title (default: the length)." };
        var caseKind = new Option<string>("--case") { Description = "bd (Blu-ray case, 273 x 148 mm) | dvd (DVD case, 273 x 183 mm).", DefaultValueFactory = _ => "bd" };
        var bleed = new Option<bool>("--bleed") { Description = "Add 3 mm of bleed around the cover." };
        var cache = new Option<string>("--cache") { Description = "Cache folder.", DefaultValueFactory = _ => "cache" };
        var cmd = new Command("disc-art", "Write the disc label (118 mm round, 41 mm hole) and the case cover as PNG and PDF.");
        cmd.Arguments.Add(project);
        foreach (Option o in new Option[] { outDir, template, title, subtitle, caseKind, bleed, cache })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var p = Project.Load(parse.GetValue(project)!);
            var theme = MenuThemes.Find(parse.GetValue(template));
            var kind = parse.GetValue(caseKind)!.ToLowerInvariant() == "dvd" ? CaseKind.Dvd : CaseKind.BluRay;
            var content = await MenuPreview.ArtworkAsync(p, p.Films[0], parse.GetValue(title), parse.GetValue(subtitle), theme, parse.GetValue(cache)!, ct).ConfigureAwait(false);
            var dir = parse.GetValue(outDir)!;
            DiscArtwork.SaveLabelPng(content, Path.Combine(dir, "label.png"));
            DiscArtwork.SaveLabelPdf(content, Path.Combine(dir, "label.pdf"));
            DiscArtwork.SaveCoverPng(content, kind, Path.Combine(dir, "cover.png"), 200, parse.GetValue(bleed));
            DiscArtwork.SaveCoverPdf(content, kind, Path.Combine(dir, "cover.pdf"), parse.GetValue(bleed));
            Console.WriteLine($"Written to {Path.GetFullPath(dir)}: label.png, label.pdf, cover.png, cover.pdf");
            return 0;
        });
        return cmd;
    }
}
