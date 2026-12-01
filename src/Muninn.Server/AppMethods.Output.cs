using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Disc;

namespace Muninn.Server;

public sealed record ExtraParams(string Kind, string Source, string Out, double Start = 0, double Seconds = 8, int Width = 480, int Fps = 12, double PerSecond = 1, string Format = "jpg");

public sealed record FrameParams(Project Project, double At, string Out);

/// <summary>Discs and output extras (lot 5): menu templates, the menu preview the app shows and simulates, printable artwork, GIF, frames, audio and still pictures.</summary>
public sealed partial class AppMethods
{
    private void RegisterOutput(RpcDispatcher rpc)
    {
        rpc.Register("export.extra", ExportExtra);
        rpc.Register("export.frame", ExportFrame);
    }

    private static object ThemeJson(MenuTheme t)
    {
        return new
        {
            id = t.Id,
            name = t.Name,
            description = t.Description,
            layout = t.Layout.ToString().ToLowerInvariant(),
            font = t.Font.ToString().ToLowerInvariant(),
            backdrop = t.Backdrop.ToString().ToLowerInvariant(),
            decor = t.Decor.ToString().ToLowerInvariant(),
            thumbs = t.Thumbs.ToString().ToLowerInvariant(),
            shape = t.Shape == MenuButtonShape.Line ? "line" : "triangle",
            light = t.Light,
            colors = new { text = t.Text, muted = t.Muted, accent = t.Accent, highlight = t.Highlight, top = t.Top, bottom = t.Bottom },
        };
    }

    private async Task<object?> MenuPreviewCall(RpcContext ctx)
    {
        var p = ctx.Get<MenuPreviewParams>();
        var sources = LoadSources(p.Films);
        var custom = p.Menu ?? new MenuCustomization();
        try
        {
            var title = string.IsNullOrWhiteSpace(p.Title) ? sources[0].Project.Name : p.Title!;
            var result = await MenuPreview.RenderAsync(sources, title, custom, _cacheDir, Path.Combine(_cacheDir, "menus"), ctx.Cancellation).ConfigureAwait(false);
            return new
            {
                theme = ThemeJson(result.Theme),
                pages = result.Pages.Select(pg => new
                {
                    id = pg.Id,
                    name = pg.Name,
                    png = pg.Png,
                    shape = pg.Shape,
                    animated = pg.Animated,
                    defaultButton = pg.DefaultButton,
                    buttons = pg.Buttons.Select(b => new { id = b.Id, label = b.Label, role = b.Role, x = b.X, y = b.Y, w = b.W, h = b.H, target = b.Target, filmId = b.FilmId, contentRef = b.ContentRef, up = b.Nav.Up, down = b.Nav.Down, left = b.Nav.Left, right = b.Nav.Right }),
                }),
                problems = result.Problems,
            };
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }
        catch (FileNotFoundException ex)
        {
            throw new RpcException(-32000, "Falta un fichero para dibujar el menú: " + ex.Message);
        }
    }

    private async Task<object?> ArtworkCall(RpcContext ctx)
    {
        var p = ctx.Get<ArtworkParams>();
        MenuTheme theme;
        try
        {
            theme = MenuThemes.Find(p.Template);
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        var film = FirstFilm(p.Project);
        var content = await MenuPreview.ArtworkAsync(p.Project, film, p.Title, p.Subtitle, theme, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        var kind = string.Equals(p.Case, "dvd", StringComparison.OrdinalIgnoreCase) ? CaseKind.Dvd : CaseKind.BluRay;
        var name = ObdaProject.SafeName(content.Title);
        var files = new List<string>();
        Directory.CreateDirectory(p.OutDir);
        await Task.Run(() =>
        {
            if (p.What is "label" or "both")
            {
                var png = Path.Combine(p.OutDir, name + "-etiqueta.png");
                var pdf = Path.Combine(p.OutDir, name + "-etiqueta.pdf");
                DiscArtwork.SaveLabelPng(content, png);
                DiscArtwork.SaveLabelPdf(content, pdf);
                files.Add(png);
                files.Add(pdf);
            }

            if (p.What is "cover" or "both")
            {
                var png = Path.Combine(p.OutDir, name + "-caratula.png");
                var pdf = Path.Combine(p.OutDir, name + "-caratula.pdf");
                DiscArtwork.SaveCoverPng(content, kind, png, 200, p.Bleed);
                DiscArtwork.SaveCoverPdf(content, kind, pdf, p.Bleed);
                files.Add(png);
                files.Add(pdf);
            }
        }, ctx.Cancellation).ConfigureAwait(false);
        return new { files };
    }

    private async Task<object?> ExportExtra(RpcContext ctx)
    {
        var p = ctx.Get<ExtraParams>();
        if (!Enum.TryParse<ExtraKind>(p.Kind, true, out var kind) || kind == ExtraKind.Frame)
        {
            throw new RpcException(-32602, $"Unknown kind '{p.Kind}': use gif, frames or audio (a single picture is export.frame).");
        }

        if (kind == ExtraKind.Audio && !OutputExtras.AudioFormats.Contains(p.Format))
        {
            throw new RpcException(-32602, $"Unknown audio format '{p.Format}': use {string.Join(", ", OutputExtras.AudioFormats)}.");
        }

        if (kind == ExtraKind.Frames && !OutputExtras.ImageFormats.Contains(p.Format))
        {
            throw new RpcException(-32602, $"Unknown picture format '{p.Format}': use {string.Join(", ", OutputExtras.ImageFormats)}.");
        }

        if (!File.Exists(p.Source))
        {
            throw new RpcException(-32602, $"The video does not exist: {p.Source}");
        }

        try
        {
            var path = await OutputExtras.RunAsync(kind, p.Source, p.Out, ctx.Cancellation, p.Start, p.Seconds, p.Width, p.Fps, p.PerSecond, p.Format).ConfigureAwait(false);
            var isFolder = kind == ExtraKind.Frames;
            return new { path, bytes = isFolder ? Directory.GetFiles(path).Sum(f => new FileInfo(f).Length) : new FileInfo(path).Length, files = isFolder ? Directory.GetFiles(path).Length : 1 };
        }
        catch (InvalidOperationException ex)
        {
            throw new RpcException(-32000, "No se ha podido crear: " + ex.Message.Split('\n')[0]);
        }
    }

    /// <summary>One picture of the film at a moment: the renderer draws the scene that is on screen then, no need to render the whole film.</summary>
    private async Task<object?> ExportFrame(RpcContext ctx)
    {
        var p = ctx.Get<FrameParams>();
        var film = FirstFilm(p.Project);
        var plan = PreviewBuilder.SourcePlan(film, p.Project.Output);
        var fps = plan.Fps.Value;
        var scenes = plan.Clips.Where(c => c.Intro is null).ToList();
        var clip = scenes.FirstOrDefault(c => c.StartFrame / fps <= p.At && p.At < (c.StartFrame + c.Frames) / fps) ?? scenes.LastOrDefault()
            ?? throw new RpcException(-32602, "La película no tiene escenas.");
        var fraction = Math.Clamp((p.At - (clip.StartFrame / fps)) / Math.Max(0.04, clip.Frames / fps), 0.02, 0.98);
        var dir = Path.Combine(_cacheDir, "frames-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var options = new RenderOptions { OutputPath = Path.Combine(dir, "unused.mp4"), CacheDir = _cacheDir, FilmId = film.Id, PreviewFrames = 1, PreviewDir = dir, PreviewClips = new[] { clip.Id }, PreviewFraction = fraction };
            var results = await RenderPipeline.RenderAsync(p.Project, options, _ => { }, ctx.Cancellation).ConfigureAwait(false);
            var file = results[0].PreviewFiles.FirstOrDefault() ?? throw new RpcException(-32000, "No se ha podido dibujar el fotograma.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p.Out))!);
            if (p.Out.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(file, p.Out, true);
            }
            else
            {
                await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-i", file, "-q:v", "2", p.Out }, cancellationToken: ctx.Cancellation).ConfigureAwait(false);
            }

            return new { path = p.Out };
        }
        finally
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}
