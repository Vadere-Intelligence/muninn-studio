using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Analysis.Integration;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;

namespace Muninn.Server;

public sealed record NewProjectParams
{
    public required string MediaFolder { get; init; }
    public required List<string> Songs { get; init; }
    public string Style { get; init; } = "soft";
    public long Seed { get; init; } = 1;
    public Timing? Timing { get; init; }
    public string Intro { get; init; } = "auto";
    public string? Name { get; init; }
    public string Resolution { get; init; } = "1080p";
    public bool UseAi { get; init; } = true;
}

public sealed record PathParams(string Path);

public sealed record ListParams(string Folder);

public sealed record SaveParams(string Path, Project Project);

public sealed record RetimeParams(Project Project, Timing? Timing = null, double? TargetDuration = null, bool UseAi = true);

public sealed record PreviewParams(Project Project, int Width = 960);

public sealed record ThumbnailParams(string Path, int Size = 240, double At = 0);

public sealed record RenderParams(Project Project, string Out, string Resolution = "1080p", string? Hw = null, int Crf = 18);

public sealed record ProjectReply(Project Project, RenderPlan Plan);

public sealed record RenderReply(string VideoPath, string ChaptersPath, double Seconds, double Fps);

/// <summary>The methods of the app server. The contract is documented in docs/APP_API.md.</summary>
public sealed partial class AppMethods
{
    public const string Version = "0.2.0";

    private readonly string _cacheDir;
    private readonly string _aiCache;
    private readonly object _renderLock = new();
    private CancellationTokenSource? _render;

    public AppMethods(string cacheDir)
    {
        _cacheDir = cacheDir;
        _aiCache = Path.Combine(cacheDir, "analysis");
        Directory.CreateDirectory(cacheDir);
    }

    public void Register(RpcDispatcher rpc)
    {
        rpc.Register("server.info", _ => Task.FromResult<object?>(new { version = Version, cacheDir = _cacheDir, methods = rpc.Methods.OrderBy(m => m).ToArray() }));
        rpc.Register("project.new", NewProject);
        rpc.Register("project.open", OpenProject);
        rpc.Register("project.save", SaveProject);
        rpc.Register("project.retime", Retime);
        rpc.Register("preview.prepare", PreparePreview);
        rpc.Register("media.list", ListMedia);
        rpc.Register("media.thumbnail", Thumbnail);
        rpc.Register("render.start", StartRender);
        rpc.Register("render.cancel", CancelRender);
        RegisterEditing(rpc);
        RegisterDisc(rpc);
    }

    private static Film FirstFilm(Project project)
    {
        return project.Films.FirstOrDefault() ?? throw new RpcException(-32602, "The project has no film.");
    }

    private static ProjectReply Reply(Project project)
    {
        return new ProjectReply(project, PreviewBuilder.SourcePlan(FirstFilm(project), project.Output));
    }

    private async Task<object?> NewProject(RpcContext ctx)
    {
        var p = ctx.Get<NewProjectParams>();
        if (!Directory.Exists(p.MediaFolder))
        {
            throw new RpcException(-32602, $"The media folder does not exist: {p.MediaFolder}");
        }

        if (p.Songs.Count == 0)
        {
            throw new RpcException(-32602, "Add at least one song.");
        }

        var request = new AutoRequest
        {
            MediaFolder = p.MediaFolder,
            Songs = p.Songs,
            Style = p.Style,
            Seed = p.Seed,
            Timing = p.Timing,
            Intro = p.Intro,
            Name = p.Name,
            Resolution = p.Resolution,
            UseAi = p.UseAi,
            AiCache = _aiCache,
            CacheDir = _cacheDir,
        };
        var project = await AutoMontage.BuildAsync(
            request,
            progress => ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage = progress.Stage, done = progress.Done, total = progress.Total, current = progress.Current }),
            line => ctx.Notify("log", new { requestId = ctx.Id, line }),
            ctx.Cancellation).ConfigureAwait(false);
        return Reply(project);
    }

    private Task<object?> OpenProject(RpcContext ctx)
    {
        var p = ctx.Get<PathParams>();
        if (!File.Exists(p.Path))
        {
            throw new RpcException(-32602, $"The project file does not exist: {p.Path}");
        }

        try
        {
            return Task.FromResult<object?>(Reply(Project.Load(p.Path)));
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new RpcException(-32000, "This is not a valid Muninn project: " + ex.Message);
        }
    }

    private Task<object?> SaveProject(RpcContext ctx)
    {
        var p = ctx.Get<SaveParams>();
        p.Project.Save(p.Path);
        return Task.FromResult<object?>(new { path = Path.GetFullPath(p.Path) });
    }

    private async Task<object?> Retime(RpcContext ctx)
    {
        var p = ctx.Get<RetimeParams>();
        var project = await AutoMontage.RetimeAsync(p.Project, p.Timing, p.TargetDuration, p.UseAi, _aiCache, null, ctx.Cancellation).ConfigureAwait(false);
        return Reply(project);
    }

    private async Task<object?> PreparePreview(RpcContext ctx)
    {
        var p = ctx.Get<PreviewParams>();
        var film = FirstFilm(p.Project);
        var result = await PreviewBuilder.BuildAsync(
            film,
            p.Project.Output,
            p.Width,
            _cacheDir,
            progress => ctx.Notify("progress", new { requestId = ctx.Id, task = "preview", stage = progress.Stage, done = progress.Done, total = progress.Total, current = progress.Current }),
            ctx.Cancellation).ConfigureAwait(false);
        return new { plan = result.Plan, audio = result.AudioPath, thumbnails = result.Thumbnails };
    }

    private static Task<object?> ListMedia(RpcContext ctx)
    {
        var p = ctx.Get<ListParams>();
        if (!Directory.Exists(p.Folder))
        {
            throw new RpcException(-32602, $"The folder does not exist: {p.Folder}");
        }

        var files = MediaProbe.FindMedia(p.Folder).ToList();
        return Task.FromResult<object?>(new { photos = files.Where(MediaProbe.IsPhoto).ToList(), videos = files.Where(MediaProbe.IsVideo).ToList() });
    }

    private async Task<object?> Thumbnail(RpcContext ctx)
    {
        var p = ctx.Get<ThumbnailParams>();
        try
        {
            return new { path = await Thumbnails.GetAsync(p.Path, p.Size, _cacheDir, p.At, ctx.Cancellation).ConfigureAwait(false) };
        }
        catch (Exception ex) when (ex is FileNotFoundException or ArgumentOutOfRangeException)
        {
            throw new RpcException(-32602, ex.Message);
        }
    }

    private static readonly Regex NormalisedLine = new(@"normalised (\d+)/(\d+) inputs", RegexOptions.Compiled);
    private static readonly Regex FrameLine = new(@"frame (\d+)/(\d+)\s+([\d.]+) fps", RegexOptions.Compiled);

    private async Task<object?> StartRender(RpcContext ctx)
    {
        var p = ctx.Get<RenderParams>();
        if (!OutputSettings.TryParseResolution(p.Resolution, out _, out _))
        {
            throw new RpcException(-32602, $"Unknown resolution '{p.Resolution}'.");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.Cancellation);
        lock (_renderLock)
        {
            if (_render is not null)
            {
                throw new RpcException(-32000, "A render is already running.");
            }

            _render = cts;
        }

        try
        {
            var project = p.Project with { Output = p.Project.Output.WithResolution(p.Resolution) };
            var options = new RenderOptions { OutputPath = p.Out, CacheDir = _cacheDir, Hardware = p.Hw, Crf = p.Crf, FilmId = FirstFilm(project).Id };
            void Log(string line)
            {
                var n = NormalisedLine.Match(line);
                if (n.Success)
                {
                    ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "preparing", done = int.Parse(n.Groups[1].Value, CultureInfo.InvariantCulture), total = int.Parse(n.Groups[2].Value, CultureInfo.InvariantCulture) });
                    return;
                }

                var f = FrameLine.Match(line);
                if (f.Success)
                {
                    ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "rendering", done = int.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture), total = int.Parse(f.Groups[2].Value, CultureInfo.InvariantCulture), fps = double.Parse(f.Groups[3].Value, CultureInfo.InvariantCulture) });
                    return;
                }

                ctx.Notify("log", new { requestId = ctx.Id, line });
            }

            ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "preparing", done = 0, total = project.Films[0].Tracks.Visual.Count });
            var results = await RenderPipeline.RenderAsync(project, options, Log, cts.Token).ConfigureAwait(false);
            var r = results[0];
            ctx.Notify("progress", new { requestId = ctx.Id, task = "render", stage = "done", done = 1, total = 1 });
            var video = r.VideoPath ?? throw new InvalidOperationException("The render produced no file.");
            return new RenderReply(video, Path.ChangeExtension(video, ".chapters.json"), r.RenderSeconds, r.RenderFps);
        }
        finally
        {
            lock (_renderLock)
            {
                _render = null;
            }
        }
    }

    private Task<object?> CancelRender(RpcContext ctx)
    {
        lock (_renderLock)
        {
            _render?.Cancel();
            return Task.FromResult<object?>(new { cancelled = _render is not null });
        }
    }
}
