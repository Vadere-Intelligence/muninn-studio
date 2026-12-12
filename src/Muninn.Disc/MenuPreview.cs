using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Muninn.Core.Localization;

namespace Muninn.Disc;

public sealed record MenuPreviewButton(string Id, string Label, string Role, int X, int Y, int W, int H, string? Target, string? FilmId, string? ContentRef, NavLinks Nav);

public sealed record MenuPreviewPage(string Id, string Name, string Png, string Shape, bool Animated, string? DefaultButton, IReadOnlyList<MenuPreviewButton> Buttons);

public sealed record MenuPreviewResult(MenuTheme Theme, IReadOnlyList<MenuPreviewPage> Pages, IReadOnlyList<string> Problems, string Summary = "");

/// <summary>
/// Renders the menus of a disc without encoding anything: the stills come straight from the project's photos and videos,
/// the pages are painted by the same <see cref="MenuLayout"/> and <see cref="MenuPainter"/> the disc uses, and the arrow-key links are those of the disc.
/// </summary>
public static class MenuPreview
{
    /// <summary>
    /// The media file (and the second inside it) that stands for time <paramref name="t"/> of the film in a menu picture. Clips without a file of their own
    /// (travel map, collage) are skipped for the nearest clip that has one; a collage lends its first photo.
    /// </summary>
    public static (string Path, double At) PickStillSource(RenderPlan plan, IReadOnlyDictionary<string, Clip> byId, double t)
    {
        var fps = plan.Fps.Value;
        var best = default((string Path, double At)?);
        var bestDistance = double.MaxValue;
        foreach (var clip in plan.Clips.Where(c => c.Intro is null))
        {
            string? path = null;
            double at = 0;
            var start = clip.StartFrame / fps;
            var end = (clip.StartFrame + clip.Frames) / fps;
            if (byId.TryGetValue(clip.Id, out var source))
            {
                if (source.Kind is ClipKind.Photo or ClipKind.Video && !string.IsNullOrWhiteSpace(source.Source))
                {
                    path = source.Source;
                    at = source.Kind == ClipKind.Video ? source.In + Math.Max(0, Math.Min(t, end) - start) : 0;
                }
                else if (source.Kind == ClipKind.Collage)
                {
                    path = source.Collage?.Cells.Select(c => c.Source).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
                }
            }
            else if (!string.IsNullOrWhiteSpace(clip.Asset))
            {
                path = clip.Asset;
            }

            if (path is null)
            {
                continue;
            }

            var distance = t < start ? start - t : (t >= end ? t - end : 0);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = (path, at);
            }
        }

        return best ?? throw new FileNotFoundException("The film has no photo or video to draw the menu from.");
    }

    /// <summary>A film as the menus see it, with pictures taken from the project's own media (no encoded stream).</summary>
    public static async Task<DiscFilm> PreviewFilmAsync(Project project, Film film, string id, string cacheDir, CancellationToken ct, int thumbSize = 480)
    {
        var plan = PreviewBuilder.SourcePlan(film, project.Output);
        var chapters = DiscBuilder.DiscChapters(film, plan.Duration);
        var fps = plan.Fps.Value;
        var byId = film.Tracks.Visual.ToDictionary(c => c.Id, c => c);

        async Task<string> Still(double time, int size)
        {
            var t = DiscBuilder.StillTime(plan, time);
            var (path, at) = PickStillSource(plan, byId, t);
            return await Thumbnails.GetAsync(path, size, cacheDir, at, ct).ConfigureAwait(false);
        }

        var background = await Still(plan.Duration * 0.35, 1920).ConfigureAwait(false);
        var thumbs = new string[chapters.Count];
        var gate = new SemaphoreSlim(4);
        await Task.WhenAll(chapters.Select(async (chapter, i) =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                thumbs[i] = await Still(chapter.Time, thumbSize).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);

        var hasOriginal = AudioMixer.HasOriginalSound(film);
        var audio = new List<DiscAudioTrack> { new($"{id}_a1", string.Empty, DiscAudioTrack.DefaultLanguage, hasOriginal ? Loc.T("disc.audio.withMusic") : Loc.T("disc.audio.music")) };
        if (hasOriginal)
        {
            audio.Add(new DiscAudioTrack($"{id}_a2", string.Empty, DiscAudioTrack.DefaultLanguage, Loc.T("disc.audio.original")));
        }

        return new DiscFilm
        {
            Id = id,
            Title = film.Name,
            Duration = plan.Duration,
            Format = BluRayEncoding.ChooseFormat(project.Output.Fps),
            VideoStream = string.Empty,
            Audio = audio,
            Chapters = chapters,
            BackgroundFrame = background,
            ChapterThumbnails = thumbs,
        };
    }

    /// <summary>What goes on the label and the cover of a film: its title, pictures taken from its own media and its chapter list.</summary>
    public static async Task<DiscArtworkContent> ArtworkAsync(Project project, Film film, string? title, string? subtitle, MenuTheme theme, string cacheDir, CancellationToken ct)
    {
        var preview = await PreviewFilmAsync(project, film, "film1", cacheDir, ct, 1000).ConfigureAwait(false);
        var photos = new List<string> { preview.BackgroundFrame };
        photos.AddRange(preview.ChapterThumbnails);
        var chapters = preview.Chapters.Select(c => (c.Title, MenuLayout.FormatDuration(c.Time))).ToList();
        var minutes = Math.Max(1, (int)Math.Round(preview.Duration / 60));
        return new DiscArtworkContent(string.IsNullOrWhiteSpace(title) ? film.Name : title.Trim(), subtitle ?? $"{minutes} min", photos, chapters, theme);
    }

    /// <summary>Paints every page of the menu set to PNGs in <paramref name="outDir"/> and lists its buttons with their arrow-key links.</summary>
    public static async Task<MenuPreviewResult> RenderAsync(IReadOnlyList<DiscBuilder.FilmSource> sources, string title, MenuCustomization custom, string cacheDir, string outDir, CancellationToken ct, string? font = null)
    {
        var theme = MenuThemes.FindOrDefault(custom.Template);
        var films = new List<DiscFilm>();
        for (var i = 0; i < sources.Count; i++)
        {
            films.Add(await PreviewFilmAsync(sources[i].Project, sources[i].Film, $"film{i + 1}", cacheDir, ct).ConfigureAwait(false));
        }

        return await RenderAsync(new DiscSpec(title, films), custom, theme, cacheDir, outDir, ct, font).ConfigureAwait(false);
    }

    public static async Task<MenuPreviewResult> RenderAsync(DiscSpec spec, MenuCustomization custom, MenuTheme theme, string cacheDir, string outDir, CancellationToken ct, string? font = null)
    {
        var resolved = await DiscBuilder.ResolveCustomizationAsync(custom, theme, cacheDir, ct).ConfigureAwait(false);
        var playTargets = spec.Films.ToDictionary(f => f.Id, f => f.Id);
        var menus = MenuLayout.Build(spec, playTargets, ObdaProject.PlayAllTarget(spec), theme, resolved);
        Directory.CreateDirectory(outDir);
        var key = Hash(spec, resolved);
        var pages = new List<MenuPreviewPage>();
        using var painter = new MenuPainter(font);
        foreach (var page in menus.All())
        {
            ct.ThrowIfCancellationRequested();
            var png = Path.Combine(outDir, $"menu-{key}-{page.Id}.png");
            if (!File.Exists(png))
            {
                painter.Paint(page, png);
            }

            var links = MenuNav.Links(page.Buttons);
            pages.Add(new MenuPreviewPage(
                page.Id,
                page.Name,
                png,
                page.Shape == MenuButtonShape.Line ? "line" : "triangle",
                page.Id == MenuLayout.MainId && resolved.Animated,
                page.Buttons.FirstOrDefault()?.Id,
                page.Buttons.Select(b => new MenuPreviewButton(b.Id, b.Label, b.Role.ToString().ToLowerInvariant(), b.Rect.X, b.Rect.Y, b.Rect.W, b.Rect.H, b.Target, b.FilmId, b.ContentRef, links[b.Id])).ToList()));
        }

        var problems = MenuNav.Verify(menus, spec.Films.SelectMany(f => new[] { f.Id, f.Id + "_all" }));
        return new MenuPreviewResult(theme, pages, problems, MenuLayout.Summary(spec));
    }

    private static string Hash(DiscSpec spec, MenuCustomization custom)
    {
        var sb = new StringBuilder();
        sb.Append("m3|").Append(spec.Title);
        foreach (var f in spec.Films)
        {
            sb.Append('|').Append(f.Id).Append(':').Append(f.Title).Append(':').Append(f.Duration.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(':').Append(f.BackgroundFrame);
            sb.Append(':').Append(string.Join(',', f.ChapterThumbnails)).Append(':').Append(string.Join(',', f.Chapters.Select(c => c.Title)));
            sb.Append(':').Append(string.Join(',', f.Audio.Select(a => a.Label)));
        }

        sb.Append('|').Append(JsonSerializer.Serialize(custom));
        foreach (var path in new[] { custom.BackgroundImage }.Concat(custom.ChapterImages?.Values ?? Enumerable.Empty<string>()).Where(p => p is not null))
        {
            var info = new FileInfo(path!);
            sb.Append('|').Append(path).Append(info.Exists ? info.Length : -1);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..14].ToLowerInvariant();
    }
}
