using System.Globalization;
using System.Security;
using System.Text;
using Muninn.Core.Model;

namespace Muninn.Disc;

/// <summary>A DVD-Video television system: PAL (720x576, 25 fps) or NTSC (720x480, 29.97 fps).</summary>
public sealed record DvdSystem(string Name, int Width, int Height, string FrameRate, int Gop, string VideoFormat)
{
    public static readonly DvdSystem Pal = new("pal", 720, 576, "25", 15, "PAL");
    public static readonly DvdSystem Ntsc = new("ntsc", 720, 480, "30000/1001", 18, "NTSC");

    /// <summary>Projects at 25 or 50 fps are PAL, everything else (24, 30, 60 and the NTSC rates) NTSC.</summary>
    public static DvdSystem For(Fps fps)
    {
        var v = fps.Value;
        return Math.Abs(v - 25) < 0.6 || Math.Abs(v - 50) < 1.2 ? Pal : Ntsc;
    }

    public static DvdSystem Parse(string? text, Fps fps)
    {
        return text?.ToLowerInvariant() switch
        {
            "pal" => Pal,
            "ntsc" => Ntsc,
            null or "" or "auto" => For(fps),
            _ => throw new ArgumentException($"--dvd-system {text}: use pal, ntsc or auto."),
        };
    }

    /// <summary>A 1920x1080 menu coordinate to a pixel of the SD picture.</summary>
    public int X(int x) => (int)Math.Round(x * Width / (double)MenuLayout.Width);

    public int Y(int y) => (int)Math.Round(y * Height / (double)MenuLayout.Height);
}

/// <summary>One DVD menu page: its still, the subpicture that holds the highlights and the buttons of the page.</summary>
public sealed record DvdMenuPage(MenuPageDef Page, int Number, string Mpg);

/// <summary>
/// The XML that <c>dvdauthor</c> and <c>spumux</c> read, generated from the same <see cref="MenuSet"/> a Blu-ray menu uses. One titleset:
/// the menu pages are its menu PGCs (the first is the root menu) and every film is a title. "Reproducir todo" sets a register that makes each title
/// continue into the next one, so no film is stored twice (a Blu-ray needs a copy per chain element).
/// </summary>
public static class DvdAuthoring
{
    private const string MenuRegister = "g0";

    public static string Escape(string text)
    {
        return SecurityElement.Escape(text) ?? string.Empty;
    }

    /// <summary>"0,0:30,1:05.5" style chapter list of a title, dvdauthor syntax (times of the film).</summary>
    public static string Chapters(IReadOnlyList<DiscChapter> chapters)
    {
        var times = chapters.Select(c => c.Time).Where(t => t > 0.001).Distinct().OrderBy(t => t).ToList();
        var parts = new List<string> { "0" };
        double last = 0;
        foreach (var t in times)
        {
            // Chapters closer than a couple of seconds are merged: players cannot step that finely and dvdauthor needs a GOP boundary.
            if (t - last < 3)
            {
                continue;
            }

            parts.Add(Timecode(t));
            last = t;
        }

        return string.Join(',', parts);
    }

    public static string Timecode(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:D2}:{2:D2}.{3:D2}", (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds / 10);
    }

    /// <summary>The virtual machine command a button runs, from its target as <see cref="MenuLayout"/> wrote it.</summary>
    public static string Command(MenuButtonDef button, DiscSpec disc, IReadOnlyList<string> menuOrder)
    {
        var films = disc.Films.Select(f => f.Id).ToList();
        if (button.Role == MenuButtonRole.Chapter)
        {
            var film = films.IndexOf(button.FilmId!) + 1;
            var chapter = int.Parse(button.ContentRef![(button.ContentRef.LastIndexOf('c') + 1)..], CultureInfo.InvariantCulture);
            // A chapter the author merged (too close to the previous one) is the same as the previous chapter.
            var effective = EffectiveChapter(disc.Films[film - 1], chapter);
            return $"{MenuRegister} = 0; jump title {film} chapter {effective};";
        }

        if (button.Role == MenuButtonRole.Audio)
        {
            var track = int.Parse(button.ContentRef![(button.ContentRef.LastIndexOf('a') + 1)..], CultureInfo.InvariantCulture);
            return $"audio = {track - 1}; jump menu 1;";
        }

        var target = button.Target ?? throw new InvalidOperationException($"Button {button.Id} has no target.");
        var menu = menuOrder.ToList().IndexOf(target);
        if (menu >= 0)
        {
            return $"jump menu {menu + 1};";
        }

        if (target.EndsWith("_all", StringComparison.Ordinal))
        {
            return $"{MenuRegister} = 1; jump title 1;";
        }

        var index = films.IndexOf(target) + 1;
        return index > 0 ? $"{MenuRegister} = 0; jump title {index};" : throw new InvalidOperationException($"Button {button.Id} leads to unknown target {target}.");
    }

    /// <summary>Number of the chapter of the title that contains chapter <paramref name="chapter"/> of the menu (merged chapters collapse).</summary>
    public static int EffectiveChapter(DiscFilm film, int chapter)
    {
        var kept = ChapterTimes(film.Chapters);
        var time = film.Chapters[Math.Clamp(chapter - 1, 0, film.Chapters.Count - 1)].Time;
        var number = 1;
        for (var i = 0; i < kept.Count; i++)
        {
            if (kept[i] <= time + 0.001)
            {
                number = i + 1;
            }
        }

        return number;
    }

    private static List<double> ChapterTimes(IReadOnlyList<DiscChapter> chapters)
    {
        var kept = new List<double> { 0 };
        foreach (var t in chapters.Select(c => c.Time).Where(t => t > 0.001).Distinct().OrderBy(t => t))
        {
            if (t - kept[^1] >= 3)
            {
                kept.Add(t);
            }
        }

        return kept;
    }

    /// <summary>
    /// The dvdauthor project. <paramref name="menuMpgs"/> are the menu pictures with their subpictures (keyed by page id), <paramref name="filmMpgs"/> the program streams of the films.
    /// </summary>
    public static string Build(DiscSpec disc, MenuSet menus, DvdSystem system, IReadOnlyDictionary<string, string> menuMpgs, IReadOnlyDictionary<string, string> filmMpgs, string dest)
    {
        var pages = menus.All().ToList();
        var order = pages.Select(p => p.Id).ToList();
        var maxAudio = disc.Films.Max(f => f.Audio.Count);
        var sb = new StringBuilder();
        sb.AppendLine($"<dvdauthor dest=\"{Escape(dest)}\">");
        sb.AppendLine("  <vmgm>");
        sb.AppendLine("    <fpc>jump titleset 1 menu;</fpc>");
        sb.AppendLine("  </vmgm>");
        sb.AppendLine("  <titleset>");
        sb.AppendLine("    <menus>");
        sb.AppendLine($"      <video format=\"{system.Name}\" aspect=\"16:9\" widescreen=\"nopanscan\" />");
        sb.AppendLine($"      <audio format=\"ac3\" lang=\"{DiscAudioTrack.DefaultLanguage2}\" />");
        sb.AppendLine($"      <subpicture lang=\"{DiscAudioTrack.DefaultLanguage2}\" />");
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            sb.AppendLine(i == 0 ? "      <pgc entry=\"root\">" : "      <pgc>");
            sb.AppendLine($"        <vob file=\"{Escape(menuMpgs[page.Id])}\" pause=\"inf\" />");
            foreach (var b in page.Buttons)
            {
                sb.AppendLine($"        <button name=\"{Escape(b.Id)}\"> {Command(b, disc, order)} </button>");
            }

            sb.AppendLine("      </pgc>");
        }

        sb.AppendLine("    </menus>");
        sb.AppendLine("    <titles>");
        sb.AppendLine($"      <video format=\"{system.Name}\" aspect=\"16:9\" widescreen=\"nopanscan\" />");
        for (var a = 0; a < maxAudio; a++)
        {
            sb.AppendLine($"      <audio format=\"ac3\" lang=\"{DiscAudioTrack.DefaultLanguage2}\" />");
        }

        for (var i = 0; i < disc.Films.Count; i++)
        {
            var film = disc.Films[i];
            sb.AppendLine("      <pgc>");
            sb.AppendLine($"        <vob file=\"{Escape(filmMpgs[film.Id])}\" chapters=\"{Chapters(film.Chapters)}\" />");
            if (i < disc.Films.Count - 1)
            {
                sb.AppendLine($"        <post> if ({MenuRegister} == 1) jump title {i + 2}; {MenuRegister} = 0; call menu; </post>");
            }
            else
            {
                sb.AppendLine($"        <post> {MenuRegister} = 0; call menu; </post>");
            }

            sb.AppendLine("      </pgc>");
        }

        sb.AppendLine("    </titles>");
        sb.AppendLine("  </titleset>");
        sb.AppendLine("</dvdauthor>");
        return sb.ToString();
    }

    /// <summary>The spumux project of one menu page: its buttons with the arrow-key links of <see cref="MenuNav"/>, in SD pixels.</summary>
    public static string SpumuxXml(MenuPageDef page, DvdSystem system, string highlightPng, string selectPng, string normalPng)
    {
        var links = MenuNav.Links(page.Buttons);
        var sb = new StringBuilder();
        sb.AppendLine("<subpictures>");
        sb.AppendLine("  <stream>");
        sb.AppendLine($"    <spu start=\"00:00:00.00\" image=\"{Escape(normalPng)}\" highlight=\"{Escape(highlightPng)}\" select=\"{Escape(selectPng)}\" force=\"yes\">");
        foreach (var b in page.Buttons)
        {
            var r = SdRect(b.Rect, page.Shape, system);
            var l = links[b.Id];
            sb.AppendLine($"      <button name=\"{Escape(b.Id)}\" x0=\"{r.X0}\" y0=\"{r.Y0}\" x1=\"{r.X1}\" y1=\"{r.Y1}\" up=\"{Escape(l.Up)}\" down=\"{Escape(l.Down)}\" left=\"{Escape(l.Left)}\" right=\"{Escape(l.Right)}\" />");
        }

        sb.AppendLine("    </spu>");
        sb.AppendLine("  </stream>");
        sb.AppendLine("</subpictures>");
        return sb.ToString();
    }

    public sealed record SdBox(int X0, int Y0, int X1, int Y1);

    /// <summary>A button rectangle in SD pixels: even rows (interlaced video), at least 4 px tall and 8 px wide, inside the picture.</summary>
    public static SdBox SdRect(MenuRect rect, MenuButtonShape shape, DvdSystem system)
    {
        _ = shape;
        var x0 = Math.Clamp(system.X(rect.X), 0, system.Width - 10);
        var x1 = Math.Clamp(Math.Max(system.X(rect.X + rect.W), x0 + 8), x0 + 8, system.Width - 2);
        var y0 = Math.Clamp(system.Y(rect.Y) & ~1, 0, system.Height - 6);
        var y1 = Math.Clamp(Math.Max(system.Y(rect.Y + rect.H), y0 + 4) | 1, y0 + 3, system.Height - 2);
        return new SdBox(x0, y0, x1, y1);
    }
}
