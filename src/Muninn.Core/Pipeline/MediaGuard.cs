using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Processing;
using SkiaSharp;
using Muninn.Core.Localization;

namespace Muninn.Core.Pipeline;

/// <summary>
/// Files a film depends on that may have gone missing (moved, renamed, on a disk that is not plugged in) and what to do about them:
/// the preview shows a «Falta el archivo» card in their place, the export refuses to start before drawing anything, and the silent track of a film without
/// music is simply made again.
/// </summary>
public static class MediaGuard
{
    private const string PlaceholderVersion = "m1";
    private const int PlaceholderWidth = 1280;
    private const int PlaceholderHeight = 720;

    /// <summary>Every file the film reads (distinct, in order of appearance): scene sources, collage cells, diptych companions, songs, sound clips and overlays.</summary>
    public static IReadOnlyList<string> Files(Film film)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? path)
        {
            if (!string.IsNullOrEmpty(path) && Path.IsPathRooted(path) && seen.Add(path))
            {
                files.Add(path);
            }
        }

        foreach (var clip in film.Tracks.Visual)
        {
            if (clip.Kind is ClipKind.Photo or ClipKind.Video)
            {
                Add(clip.Source);
            }

            foreach (var cell in clip.Collage?.Cells ?? new List<CollageCell>())
            {
                Add(cell.Source);
            }

            if (clip.Pair is { } pair)
            {
                Add(pair.Source);
            }
        }

        foreach (var track in film.Tracks.Audio)
        {
            foreach (var song in track.Songs)
            {
                Add(song.File);
            }

            foreach (var piece in track.Clips)
            {
                Add(piece.File);
            }
        }

        foreach (var overlay in film.Overlays)
        {
            if (overlay.Kind is OverlayKind.Photo or OverlayKind.Video)
            {
                Add(overlay.Source);
            }
        }

        return files;
    }

    /// <summary>Every file the film reads that does not exist (distinct, in order of appearance). Silent tracks are not counted: they can always be made again.</summary>
    public static IReadOnlyList<string> Missing(Film film)
    {
        return Files(film).Where(path => !File.Exists(path) && !SilentTrack.IsSilentTrack(path, out _)).ToList();
    }

    /// <summary>Every file of every film of the project that does not exist.</summary>
    public static IReadOnlyList<string> Missing(Project project)
    {
        return project.Films.SelectMany(Missing).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>How many files the project reads (distinct; silent tracks are not counted).</summary>
    public static int Count(Project project)
    {
        return project.Films.SelectMany(Files).Where(path => !SilentTrack.IsSilentTrack(path, out _)).Distinct(StringComparer.Ordinal).Count();
    }

    /// <summary>
    /// The Live Photo videos of the project that are gone. They are not «missing files» (a scene whose companion is gone stays a photo and the film still renders),
    /// but «Buscar archivos» looks for them together with the photos, so that a moved folder brings the moving part back.
    /// </summary>
    public static IReadOnlyList<string> MissingCompanions(Project project)
    {
        return project.Films
            .SelectMany(f => f.Tracks.Visual)
            .Where(c => c.Kind == ClipKind.Photo && c.Motion is { Kind: MotionKinds.Apple, Companion: { Length: > 0 } companion } && Path.IsPathRooted(companion) && !File.Exists(companion))
            .Select(c => c.Motion!.Companion!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Makes again the silent tracks (films without music) the film uses, when the cache was cleaned.</summary>
    public static async Task EnsureSilentTracksAsync(Film film, CancellationToken ct)
    {
        foreach (var song in film.Tracks.Audio.SelectMany(t => t.Songs))
        {
            if (!File.Exists(song.File) && SilentTrack.IsSilentTrack(song.File, out _))
            {
                await SilentTrack.EnsureAsync(song.File, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// The film as the preview can play it with files missing: a missing photo becomes the «Falta el archivo» card, a missing video the same card held still,
    /// a missing song as much silence, and missing voice or effect pieces are left out. Video start points beyond the end of their file go back to the start.
    /// </summary>
    public static async Task<Film> PlayableAsync(Film film, IReadOnlyCollection<string> missing, string cacheDir, CancellationToken ct)
    {
        film = await ClampInPointsAsync(film, cacheDir, ct).ConfigureAwait(false);
        if (missing.Count == 0)
        {
            return film;
        }

        var gone = new HashSet<string>(missing, StringComparer.Ordinal);
        var photo = await PlaceholderPhotoAsync(cacheDir, ct).ConfigureAwait(false);
        var video = await PlaceholderVideoAsync(photo, cacheDir, ct).ConfigureAwait(false);
        var visual = film.Tracks.Visual.Select(c =>
        {
            var clip = c;
            if (clip.Collage is { } collage && collage.Cells.Any(cell => gone.Contains(cell.Source)))
            {
                clip = clip with { Collage = collage with { Cells = collage.Cells.Select(cell => gone.Contains(cell.Source) ? cell with { Source = photo, SourceWidth = PlaceholderWidth, SourceHeight = PlaceholderHeight } : cell).ToList() } };
            }

            if (clip.Pair is { } pair && gone.Contains(pair.Source))
            {
                clip = clip with { Pair = pair with { Source = photo, SourceWidth = PlaceholderWidth, SourceHeight = PlaceholderHeight, Look = null } };
            }

            if (!gone.Contains(clip.Source))
            {
                return clip;
            }

            return clip.Kind switch
            {
                ClipKind.Photo => clip with { Source = photo, SourceWidth = PlaceholderWidth, SourceHeight = PlaceholderHeight, Look = null },
                ClipKind.Video => clip with { Source = video, SourceWidth = PlaceholderWidth, SourceHeight = PlaceholderHeight, In = 0, Speed = 1, Freeze = true, HasAudio = false, Stabilize = false, Hdr = false, Look = null },
                _ => clip,
            };
        }).ToList();

        var audio = new List<AudioTrack>();
        foreach (var track in film.Tracks.Audio)
        {
            var songs = new List<Song>();
            foreach (var song in track.Songs)
            {
                if (!gone.Contains(song.File))
                {
                    songs.Add(song);
                    continue;
                }

                var seconds = (int)Math.Ceiling(Math.Max(1, song.In + song.Duration + 1));
                var silence = SilentTrack.PathFor(seconds, cacheDir);
                await SilentTrack.EnsureAsync(silence, ct).ConfigureAwait(false);
                songs.Add(song with { File = silence });
            }

            audio.Add(track with { Songs = songs, Clips = track.Clips.Where(p => !gone.Contains(p.File)).ToList() });
        }

        var intro = film.Intro is { Backdrop: { } backdrop } i && gone.Contains(backdrop) ? i with { Backdrop = photo } : film.Intro;
        var overlays = film.Overlays.Where(o => string.IsNullOrEmpty(o.Source) || !gone.Contains(o.Source)).ToList();
        return film with { Tracks = film.Tracks with { Visual = visual, Audio = audio }, Intro = intro, Overlays = overlays };
    }

    /// <summary>A start point at or beyond the end of its video (a hand-edited project, a file replaced by a shorter one) goes back to the start of the video.</summary>
    public static async Task<Film> ClampInPointsAsync(Film film, string cacheDir, CancellationToken ct)
    {
        var changed = false;
        var visual = new List<Clip>(film.Tracks.Visual.Count);
        foreach (var clip in film.Tracks.Visual)
        {
            if (clip.Kind == ClipKind.Video && clip.In > 0 && File.Exists(clip.Source))
            {
                double length;
                try
                {
                    length = (await MediaProbe.ProbeAsync(clip.Source, cacheDir, ct).ConfigureAwait(false)).Duration;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    length = 0;
                }

                if (length > 0 && clip.In >= length - 0.05)
                {
                    visual.Add(clip with { In = 0 });
                    changed = true;
                    continue;
                }
            }

            visual.Add(clip);
        }

        return changed ? film with { Tracks = film.Tracks with { Visual = visual } } : film;
    }

    /// <summary>The «Falta el archivo» card (PNG, 1280×720), made once per cache.</summary>
    public static Task<string> PlaceholderPhotoAsync(string cacheDir, CancellationToken ct)
    {
        var dir = Path.Combine(cacheDir, "placeholders");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"missing-{PlaceholderVersion}-{Loc.Current}.png");
        if (File.Exists(file))
        {
            return Task.FromResult(file);
        }

        ct.ThrowIfCancellationRequested();
        using var surface = SKSurface.Create(new SKImageInfo(PlaceholderWidth, PlaceholderHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0x2a, 0x2a, 0x30));
        using var border = new SKPaint { Color = new SKColor(0x6a, 0x6a, 0x78), IsStroke = true, StrokeWidth = 6, IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(40, 40, PlaceholderWidth - 40, PlaceholderHeight - 40), 24, 24, border);
        using var font = new SKFont(SKTypeface.Default, 64);
        using var text = new SKPaint { Color = new SKColor(0xee, 0xee, 0xf2), IsAntialias = true };
        var label = Loc.T("core.media.missingFile");
        var width = font.MeasureText(label);
        canvas.DrawText(label, (PlaceholderWidth - width) / 2, PlaceholderHeight / 2f + 22, font, text);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var partial = CacheFile.TempPath(file);
        using (var stream = File.Create(partial))
        {
            data.SaveTo(stream);
        }

        CacheFile.Commit(partial, file);
        return Task.FromResult(file);
    }

    /// <summary>The same card as a one-second H.264 video (played frozen in place of a missing video).</summary>
    public static async Task<string> PlaceholderVideoAsync(string photo, string cacheDir, CancellationToken ct)
    {
        var file = Path.Combine(cacheDir, "placeholders", $"missing-{PlaceholderVersion}.mp4");
        if (File.Exists(file))
        {
            return file;
        }

        var partial = CacheFile.TempPath(file);
        var token = ct;
        try
        {
            await ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                new[] { "-v", "error", "-nostdin", "-y", "-loop", "1", "-i", photo, "-t", "1", "-r", "25", "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-movflags", "+faststart", partial },
                cancellationToken: token).ConfigureAwait(false);
            CacheFile.Commit(partial, file);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }

        return file;
    }
}

/// <summary>Files a film needs are not there (the export refuses to start; <see cref="Files"/> lists them all).</summary>
public sealed class MissingMediaException : FileNotFoundException
{
    public MissingMediaException(IReadOnlyList<string> files)
        : base(files.Count == 1 ? $"File not found: {files[0]}" : $"{files.Count} files not found, the first one: {files[0]}", files[0])
    {
        Files = files;
    }

    public IReadOnlyList<string> Files { get; }
}
