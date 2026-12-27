using Muninn.Core.Localization;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Model;
using Muninn.Disc;

namespace Muninn.Server;

/// <summary>A film of a disc: the project sent by the app, or a project file on disk. Every film of the project goes on the disc.</summary>
public sealed record DiscFilmRef(Project? Project = null, string? Path = null);

/// <param name="BurnSubtitles">Paint the films' selectable subtitles on the picture (a disc made by Muninn cannot carry a subtitle track). See <see cref="DiscOptions.BurnSubtitles"/>.</param>
public sealed record DiscEstimateParams(List<DiscFilmRef> Films, string Format = "bd", string? Media = null, bool BurnSubtitles = false);

public sealed record MenuPreviewParams(List<DiscFilmRef> Films, string? Title = null, MenuCustomization? Menu = null);

public sealed record ArtworkParams(Project Project, string OutDir, string What = "both", string Template = "cine", string? Title = null, string? Subtitle = null, string Case = "bd", bool Bleed = false, bool Preview = false);

/// <param name="BurnSubtitles">As in <see cref="DiscEstimateParams"/>.</param>
public sealed record DiscStartParams(List<DiscFilmRef> Films, string Out, string? Title = null, string Format = "bd", string? Hw = null, MenuCustomization? Menu = null, string? DvdSystem = null, bool BurnSubtitles = false);

public sealed partial class AppMethods
{
    /// <summary>Average video bit rate used to size a disc before it is encoded (kbit/s).</summary>
    public const int BdVideoKbps = 15000;
    public const int UhdVideoKbps = 30000;

    /// <summary>Folder of the cache that keeps the encoded streams of the disc films between builds (see <see cref="DiscOptions.StreamsDirectory"/>).</summary>
    internal const string DiscStreamsFolder = "disc-streams";

    /// <summary>Encoded streams that no disc build used for this long are removed.</summary>
    internal static readonly TimeSpan DiscStreamsAge = TimeSpan.FromDays(30);

    private readonly object _discLock = new();
    private CancellationTokenSource? _disc;

    private void RegisterDisc(RpcDispatcher rpc)
    {
        rpc.Register("disc.estimate", DiscEstimate);
        rpc.Register("disc.start", DiscStart);
        rpc.Register("disc.cancel", DiscCancel);
        rpc.Register("disc.themes", _ => Task.FromResult<object?>(new { themes = MenuThemes.All.Select(ThemeJson).ToList() }));
        rpc.Register("disc.menuPreview", MenuPreviewCall);
        rpc.Register("disc.artwork", ArtworkCall);
    }

    private static DiscFormat ParseFormat(string text)
    {
        return text.ToLowerInvariant() switch
        {
            "bd" or "bluray" => DiscFormat.Bd,
            "uhd" or "4k" => DiscFormat.Uhd,
            "dvd" => DiscFormat.Dvd,
            "avchd" => DiscFormat.Avchd,
            _ => throw new RpcException(-32602, $"Unknown disc format '{text}': use bd, uhd, dvd or avchd."),
        };
    }

    internal static List<DiscBuilder.FilmSource> LoadSources(List<DiscFilmRef> refs)
    {
        if (refs.Count == 0)
        {
            throw new RpcException(-32602, "Add at least one film.");
        }

        var sources = new List<DiscBuilder.FilmSource>();
        foreach (var r in refs)
        {
            Project project;
            if (r.Project is not null)
            {
                project = r.Project;
            }
            else if (r.Path is not null)
            {
                if (!File.Exists(r.Path))
                {
                    throw ErrorCatalog.Error(ErrorCatalog.ProjectMissing, r.Path, rpcCode: -32602);
                }

                try
                {
                    project = Project.Load(r.Path);
                }
                catch (Exception ex) when (ex is JsonException or InvalidDataException)
                {
                    throw ErrorCatalog.Error(ErrorCatalog.ProjectCode(ex), r.Path, ex.Message);
                }
            }
            else
            {
                throw new RpcException(-32602, "Each film needs a project or a path.");
            }

            // every section is a film of the disc, with its own style; one that is still empty is left out (unless there is nothing else, which is said below)
            var sections = ProjectSections.WithScenes(project);
            sources.AddRange((sections.Count > 0 ? sections : ProjectSections.Views(project)).Select(s => new DiscBuilder.FilmSource(s, s.Films[0])));
        }

        if (sources.Count == 0)
        {
            throw new RpcException(-32602, "The projects contain no film.");
        }

        return sources;
    }

    /// <summary>
    /// Size of the disc as an upper bound: the video rate is capped by what the medium holds (<see cref="DiscBudget"/>, the same cap the encoders get), so the real streams
    /// never come out bigger than <c>bytes</c>. <paramref name="mediaKey"/> null picks the smallest medium that keeps the normal quality.
    /// </summary>
    internal static object Estimate(List<DiscBuilder.FilmSource> sources, DiscFormat format, string? mediaKey = null, bool burnSubtitles = false)
    {
        // what the person can be offered: the films whose selectable subtitles only reach the disc burnt into the picture
        var softSubtitles = sources.Any(s => DiscBuilder.HasSoftSubtitles(s.Film));
        if (burnSubtitles)
        {
            sources = DiscBuilder.WithBurntSubtitles(sources);
        }

        var budgetFilms = sources.Select(s => new BudgetFilm(PreviewPlanDuration(s), 1 + (Muninn.Core.Pipeline.AudioMixer.HasOriginalSound(s.Film) ? 1 : 0))).ToList();
        DiscPlan plan;
        try
        {
            plan = DiscBudget.Plan(format, budgetFilms, string.IsNullOrWhiteSpace(mediaKey) ? null : mediaKey);
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(-32602, ex.Message);
        }

        var films = budgetFilms.Zip(sources, (b, s) => new
        {
            name = s.Film.Name,
            seconds = b.Seconds,
            bytes = DiscSizing.EstimateStreamBytes(b.Seconds, plan.VideoKbps, b.AudioTracks),
        }).ToList();
        var media = plan.Media;
        var warnings = new List<string>();
        if (!plan.Fits)
        {
            warnings.Add(plan.Warning ?? Loc.T("server.disc.noFit", ("media", media.Name)));
        }
        else
        {
            if (plan.Warning is not null)
            {
                warnings.Add(plan.Warning);
            }

            if (format == DiscFormat.Bd && media.Key != "bd25")
            {
                warnings.Add(Loc.T("server.disc.needBd50Big"));
            }
            else if (format == DiscFormat.Uhd && media.Key == "bd50")
            {
                warnings.Add(Loc.T("server.disc.needBd50"));
            }
            else if (format == DiscFormat.Uhd && media.Key is "bd66" or "bd100")
            {
                warnings.Add(Loc.T("server.disc.bigPlayers", ("media", media.Name)));
            }

            if (format == DiscFormat.Dvd && media is { Key: "dvd9" })
            {
                warnings.Add(Loc.T("server.disc.needDvd9"));
            }
        }

        if (format == DiscFormat.Avchd)
        {
            warnings.Add(Loc.T("server.disc.avchdNoMenus"));
        }

        warnings.AddRange(DiscBuilder.FilmWarnings(sources));

        return new
        {
            films,
            bytes = plan.Bytes,
            media = new { key = media.Key, name = media.Name, usableBytes = media.UsableBytes },
            fits = plan.Fits,
            reduced = plan.Reduced,
            averageMbps = Math.Round(Math.Min(plan.BudgetKbps, DiscBudget.EncoderMaxKbps(format)) / 1000.0, 1),
            suggestedMedia = plan.Suggestion is null ? null : new { key = plan.Suggestion.Key, name = plan.Suggestion.Name, usableBytes = plan.Suggestion.UsableBytes },
            softSubtitles,
            warnings,
        };
    }

    private static double PreviewPlanDuration(DiscBuilder.FilmSource s)
    {
        return Muninn.Core.Pipeline.PreviewBuilder.SourcePlan(s.Film, s.Project.Output).Duration;
    }

    private static Task<object?> DiscEstimate(RpcContext ctx)
    {
        var p = ctx.Get<DiscEstimateParams>();
        var format = ParseFormat(p.Format);
        return Task.FromResult<object?>(Estimate(LoadSources(p.Films), format, p.Media, p.BurnSubtitles));
    }

    private static readonly Regex FilmTag = new(@"^\[film(\d+)\]", RegexOptions.Compiled);
    private static readonly Regex Normalised = new(@"normalised (\d+)/(\d+) inputs", RegexOptions.Compiled);
    private static readonly Regex Frame = new(@"frame (\d+)/(\d+)\s+([\d.]+) fps", RegexOptions.Compiled);

    private async Task<object?> DiscStart(RpcContext ctx)
    {
        var p = ctx.Get<DiscStartParams>();
        var format = ParseFormat(p.Format);
        FreeIdleModels();
        if (string.IsNullOrWhiteSpace(p.Out))
        {
            throw new RpcException(-32602, "Missing the output path of the ISO.");
        }

        var sources = LoadSources(p.Films);
        // A read-only folder, an over-long name or a file open in another program shows now, not after hours of rendering and encoding.
        CheckWritable(p.Out);
        OpenBdAuthTools tools;
        try
        {
            // each format needs only its own tools: a DVD uses dvdauthor and an ISO tool, AVCHD tsMuxeR, Blu-ray and UHD OpenBDAuth too
            tools = OpenBdAuthTools.Locate(format: format);
            if (format == DiscFormat.Dvd)
            {
                _ = DvdTools.Locate();
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidOperationException)
        {
            throw RpcException.Say(-32000, "server.disc.toolsMissing", ("detail", ex.Message));
        }

        await PictureGivesWayAsync(ctx.Cancellation).ConfigureAwait(false);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.Cancellation);
        lock (_discLock)
        {
            if (_disc is not null)
            {
                throw ErrorCatalog.Error(ErrorCatalog.DiscBusy);
            }

            _disc = cts;
        }

        var work = Path.Combine(_cacheDir, "disc-work-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var index = 0;
            var stage = "render";
            void Send(string st, int done, int total, double? fps = null)
            {
                stage = st;
                var name = sources[Math.Clamp(index, 0, sources.Count - 1)].Film.Name;
                ctx.Notify("progress", new { requestId = ctx.Id, task = "disc", stage = st, done, total, current = name, film = index + 1, films = sources.Count, fps });
            }

            void Log(string line)
            {
                var t = line.Trim();
                var f = FilmTag.Match(t);
                if (f.Success)
                {
                    index = int.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture) - 1;
                }

                var frame = Frame.Match(t);
                var norm = Normalised.Match(t);
                if (frame.Success)
                {
                    Send("render", int.Parse(frame.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(frame.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(frame.Groups[3].Value, CultureInfo.InvariantCulture));
                }
                else if (norm.Success)
                {
                    Send("render", 0, 0);
                }
                else if (t.Contains("] wrote ", StringComparison.Ordinal) || t.Contains("reusing the encode", StringComparison.Ordinal))
                {
                    Send("encode", 0, 0);
                }
                else if (t.StartsWith("[menus]", StringComparison.Ordinal))
                {
                    Send("menus", 1, 1);
                }
                else if (t.StartsWith("[disc]", StringComparison.Ordinal) || t.StartsWith("[obda]", StringComparison.Ordinal))
                {
                    Send("authoring", 0, 0);
                }
                else if (t.StartsWith("[verify]", StringComparison.Ordinal) || t.StartsWith("[click]", StringComparison.Ordinal) || t.StartsWith("[chain]", StringComparison.Ordinal))
                {
                    Send("verify", 0, 0);
                }
                else
                {
                    ctx.Notify("log", new { requestId = ctx.Id, line = t });
                }
            }

            Send("render", 0, 0);
            sources = await DiscBuilder.RefreshProjectsAsync(sources, PutRight, cts.Token).ConfigureAwait(false);
            sources = await CheckFaceBlurAsync(sources, _cacheDir, cts.Token).ConfigureAwait(false);
            var options = new DiscOptions
            {
                Format = format,
                OutputIso = p.Out,
                Title = string.IsNullOrWhiteSpace(p.Title) ? null : p.Title,
                CacheDir = _cacheDir,
                WorkDirectory = work,
                StreamsDirectory = Path.Combine(_cacheDir, DiscStreamsFolder),
                Hardware = p.Hw,
                Verify = true,
                CleanWork = true,
                Tools = tools,
                Menu = p.Menu,
                DvdSystem = p.DvdSystem,
                BurnSubtitles = p.BurnSubtitles,
            };
            var started = DateTime.UtcNow;
            var result = await DiscBuilder.BuildAsync(sources, options, Log, cts.Token).ConfigureAwait(false);
            _ = stage;
            // Streams of films that no build has used for a month go; the ones of this disc stay for the next build of it.
            DiscBuilder.PruneStreams(options.StreamsDirectory, result.Films.Select(f => Path.GetDirectoryName(f.VideoStream)!).ToList(), DiscStreamsAge);
            ctx.Notify("progress", new { requestId = ctx.Id, task = "disc", stage = "done", done = 1, total = 1, film = sources.Count, films = sources.Count });
            return new
            {
                isoPath = result.IsoPath,
                bytes = result.IsoBytes,
                menuMotion = result.Menus?.Main.Motion is not null,
                media = result.Media is null ? null : new { key = result.Media.Key, name = result.Media.Name },
                warnings = result.Warnings ?? Array.Empty<string>(),
                problems = result.Problems,
                verified = result.Verified,
                menusWalked = result.MenusWalked,
                seconds = (DateTime.UtcNow - started).TotalSeconds,
            };
        }
        finally
        {
            lock (_discLock)
            {
                _disc = null;
            }

            // best effort: a leftover is swept at the next start, never the result of the build
            DeleteQuietly(work);
        }
    }

    /// <summary>
    /// Scenes that hide faces and whose search no longer covers what they show (lengthened, or never searched) are searched again before the
    /// films are rendered, as <c>render.start</c> does: a disc must not show a face the MP4 of the same project hides. Cached stretches cost nothing.
    /// </summary>
    internal static async Task<List<DiscBuilder.FilmSource>> CheckFaceBlurAsync(List<DiscBuilder.FilmSource> sources, string cacheDir, CancellationToken ct, Func<Project, string, CancellationToken, Task<Project>>? ensure = null)
    {
        ensure ??= Muninn.Analysis.Faces.FaceBlurWorkflow.EnsureAsync;
        return await DiscBuilder.RefreshProjectsAsync(sources, (project, token) => ensure(project, cacheDir, token), ct).ConfigureAwait(false);
    }

    private Task<object?> DiscCancel(RpcContext ctx)
    {
        _ = ctx;
        lock (_discLock)
        {
            _disc?.Cancel();
            return Task.FromResult<object?>(new { cancelled = _disc is not null });
        }
    }
}
