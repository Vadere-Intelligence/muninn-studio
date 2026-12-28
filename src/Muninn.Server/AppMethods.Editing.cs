using Muninn.Core.Localization;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muninn.Analysis.Integration;
using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

public sealed record SongsParams(List<string> Files);

public sealed record WaveformParams(string File, int Buckets = 400);

public sealed record SongPreviewParams(string File);

public sealed record InfoParams(string Path);

/// <param name="Theme">A film theme id to apply first (see <c>theme.list</c>), or <c>none</c> to take the current one off. Null leaves the theme as it is.</param>
public sealed record UpdateParams(Project Project, Dictionary<string, double?>? Durations = null, long? ShuffleTransitions = null, string? Style = null, bool UseAi = true, string? Theme = null, bool IncludePlan = true, bool FitNow = false, bool NewMusic = false);

public sealed record ProjectOnlyParams(Project Project);

/// <param name="SkipUnusable">A whole folder (from the editor, as «Empezar desde cero» does): unreadable files and the short videos of Live Photos are left
/// out and listed, and the progress is sent; without it the first file that cannot be used fails the call (files picked one by one).</param>
public sealed record AddMediaParams(Project Project, List<string> Sources, bool UseAi = true, bool SkipUnusable = false);

/// <summary>Editing and media-inspection methods of the app server (songs, waveform, transitions, project.update, excluded photos).</summary>
public sealed partial class AppMethods
{
    private readonly Dictionary<string, MediaInfo> _infoCache = new(StringComparer.Ordinal);

    /// <summary>Files read at the same time when photos and videos are added (each one is a small read or an ffprobe).</summary>
    private static readonly int ProbesAtOnce = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    private void RegisterEditing(RpcDispatcher rpc)
    {
        rpc.Register("media.songs", Songs);
        rpc.Register("media.waveform", Waveform);
        rpc.Register("media.songPreview", SongPreview);
        rpc.Register("media.info", Info);
        rpc.Register("transition.list", TransitionList);
        rpc.Register("transition.setPrefs", TransitionSetPrefs);
        rpc.Register("project.update", UpdateProject);
        rpc.Register("project.excluded", Excluded);
        rpc.Register("project.addMedia", AddMedia);
        RegisterText(rpc);
        RegisterSuggest(rpc);
        RegisterOverlay(rpc);
        RegisterPairs(rpc);
        RegisterStructure(rpc);
        RegisterShaders(rpc);
        RegisterVideo(rpc);
        RegisterClean(rpc);
    }

    private static string CleanTitle(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Replace('-', ' ').Trim();
        return name.Length == 0 ? file : name;
    }

    private static void RequireFile(string path)
    {
        if (!File.Exists(path))
        {
            throw MissingFileError(path);
        }
    }

    /// <summary>
    /// Writes a cache file under a name of its own and moves it into place when it is complete: two identical requests in flight, a cancel or a kill
    /// never leave a half-written file that later calls would take for finished. <paramref name="write"/> gets the temporary path (same extension).
    /// </summary>
    internal static void WriteCacheFile(string file, Action<string> write)
    {
        var partial = Muninn.Core.Processing.CacheFile.TempPath(file);
        try
        {
            write(partial);
            Muninn.Core.Processing.CacheFile.Commit(partial, file);
        }
        finally
        {
            Muninn.Core.Processing.CacheFile.DeleteQuietly(partial);
        }
    }

    /// <summary>The asynchronous <see cref="WriteCacheFile"/>.</summary>
    internal static async Task WriteCacheFileAsync(string file, Func<string, Task> write)
    {
        var partial = Muninn.Core.Processing.CacheFile.TempPath(file);
        try
        {
            await write(partial).ConfigureAwait(false);
            Muninn.Core.Processing.CacheFile.Commit(partial, file);
        }
        finally
        {
            Muninn.Core.Processing.CacheFile.DeleteQuietly(partial);
        }
    }

    /// <summary>A file the request names is gone (moved or deleted): the catalogue sentence in the language in use, with its name.</summary>
    private static RpcException MissingFileError(string path)
    {
        return ErrorCatalog.Error(ErrorCatalog.MissingFile, path, detail: $"The file does not exist: {path}", rpcCode: -32602);
    }

    private async Task<object?> Songs(RpcContext ctx)
    {
        var p = ctx.Get<SongsParams>();

        // One answer per file: a damaged or vanished song is marked in its row (error, errorCode) instead of failing the whole list.
        var result = new List<object>();
        foreach (var file in p.Files)
        {
            if (!File.Exists(file))
            {
                result.Add(new { file, title = CleanTitle(file), artist = (string?)null, duration = (double?)null, errorCode = ErrorCatalog.MissingSong, error = ErrorCatalog.Message(ErrorCatalog.MissingSong, file) });
                continue;
            }

            try
            {
                var tags = await MediaProbe.ProbeAudioTagsAsync(file, ctx.Cancellation).ConfigureAwait(false);
                if (!double.IsFinite(tags.Duration) || tags.Duration <= 0)
                {
                    throw new InvalidDataException($"Cannot read the duration of {file}.");
                }

                result.Add(new { file, title = tags.Title ?? CleanTitle(file), artist = tags.Artist, duration = (double?)tags.Duration, errorCode = (string?)null, error = (string?)null });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ServerLog.Write($"media.songs: cannot read {file}", ex.Message);
                result.Add(new { file, title = CleanTitle(file), artist = (string?)null, duration = (double?)null, errorCode = ErrorCatalog.UnreadableSong, error = ErrorCatalog.Message(ErrorCatalog.UnreadableSong, file) });
            }
        }

        return new { songs = result };
    }

    private async Task<object?> Info(RpcContext ctx)
    {
        var p = ctx.Get<InfoParams>();
        RequireFile(p.Path);
        var full = Path.GetFullPath(p.Path);
        var key = full + "|" + File.GetLastWriteTimeUtc(full).Ticks;
        lock (_infoCache)
        {
            if (_infoCache.TryGetValue(key, out var cached))
            {
                return cached with { };
            }
        }

        var info = await MediaProbe.ProbeInfoAsync(full, _cacheDir, ctx.Cancellation).ConfigureAwait(false);
        lock (_infoCache)
        {
            _infoCache[key] = info;
        }

        return info;
    }

    /// <summary>What the interface (Chromium) plays as it is, by extension: the container and the codecs. Anything else (ALAC, WMA, a file with the wrong extension) is decoded to FLAC.</summary>
    private static readonly Dictionary<string, (string Container, string[] Codecs)> PlayableSongs = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = ("mp3", ["mp3"]),
        [".m4a"] = ("mov,mp4,m4a,3gp,3g2,mj2", ["aac"]),
        [".aac"] = ("aac", ["aac"]),
        [".flac"] = ("flac", ["flac"]),
        [".wav"] = ("wav", ["pcm_s16le", "pcm_s24le", "pcm_f32le", "pcm_u8"]),
        [".ogg"] = ("ogg", ["vorbis", "opus", "flac"]),
        [".opus"] = ("ogg", ["opus"]),
    };

    /// <summary>A copy of one of the person's songs in the app's cache, where the interface can play it (it reads nothing outside its cache).</summary>
    private async Task<object?> SongPreview(RpcContext ctx)
    {
        var p = ctx.Get<SongPreviewParams>();
        RequireFile(p.File);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(FileKey(p.File)))).ToLowerInvariant()[..20];
        var dir = Path.Combine(_cacheDir, "library-preview");
        Directory.CreateDirectory(dir);
        var extension = Path.GetExtension(p.File).ToLowerInvariant();
        var copy = Path.Combine(dir, "song-" + key + extension);
        var decoded = Path.Combine(dir, "song-" + key + "-decoded.flac");
        if (new[] { copy, decoded }.FirstOrDefault(File.Exists) is { } ready)
        {
            Muninn.Core.Processing.CacheFile.Touch(ready);
            return new { path = ready };
        }

        var (container, codec) = await MediaProbe.ProbeAudioKindAsync(p.File, ctx.Cancellation).ConfigureAwait(false);
        if (codec is null)
        {
            throw ErrorCatalog.Error(ErrorCatalog.UnreadableSong, p.File);
        }

        if (PlayableSongs.TryGetValue(extension, out var playable) && playable.Container == container && playable.Codecs.Contains(codec))
        {
            WriteCacheFile(copy, partial => Muninn.Core.Processing.CacheFile.CopyIn(p.File, partial));
            return new { path = copy };
        }

        await WriteCacheFileAsync(decoded, partial => Muninn.Core.Processing.ProcessRunner.RunCheckedAsync(
            "ffmpeg",
            new[] { "-v", "error", "-y", "-i", p.File, "-map", "0:a:0", "-vn", "-ac", "2", "-ar", "48000", "-sample_fmt", "s16", "-c:a", "flac", "-compression_level", "0", partial },
            cancellationToken: ctx.Cancellation)).ConfigureAwait(false);
        return new { path = decoded };
    }

    private async Task<object?> Waveform(RpcContext ctx)
    {
        var p = ctx.Get<WaveformParams>();
        RequireFile(p.File);
        var buckets = Math.Clamp(p.Buckets, 8, 4000);
        var info = new FileInfo(p.File);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{buckets}"))).ToLowerInvariant()[..20];
        var dir = Path.Combine(_cacheDir, "waveforms");
        Directory.CreateDirectory(dir);
        var cache = Path.Combine(dir, key + ".json");
        if (File.Exists(cache))
        {
            return JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(cache));
        }

        var duration = await MediaProbe.ProbeAudioDurationAsync(p.File, ctx.Cancellation).ConfigureAwait(false);
        var peaks = await PeaksAsync(p.File, buckets, duration, ctx.Cancellation).ConfigureAwait(false);
        var reply = new { peaks, duration };
        var partial = Muninn.Core.Processing.CacheFile.TempPath(cache);
        try
        {
            File.WriteAllText(partial, JsonSerializer.Serialize(reply, RpcJson.Options));
            File.Move(partial, cache, overwrite: true);
        }
        finally
        {
            Muninn.Core.Processing.CacheFile.DeleteQuietly(partial);
        }

        return reply;
    }

    /// <summary>Peak level (0..1) of <paramref name="buckets"/> equal slices of a song, from a mono 8 kHz decode.</summary>
    internal static async Task<double[]> PeaksAsync(string file, int buckets, double duration, CancellationToken ct)
    {
        const int Rate = 8000;
        var start = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-i", file, "-vn", "-ac", "1", "-ar", Rate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "-" })
        {
            start.ArgumentList.Add(a);
        }

        using var process = Muninn.Core.Processing.ChildProcesses.Start(start) ?? throw new InvalidOperationException("Cannot start ffmpeg.");
        using var reg = ct.Register(() =>
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }
        });
        var errors = process.StandardError.ReadToEndAsync(ct);
        var total = Math.Max(1, (long)(duration * Rate));
        var peaks = new double[buckets];
        var buffer = new byte[65536];
        long sample = 0;
        int read;
        var carry = 0;
        while ((read = await process.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(carry, buffer.Length - carry), ct).ConfigureAwait(false)) > 0)
        {
            var bytes = carry + read;
            var pairs = bytes / 2;
            for (var i = 0; i < pairs; i++)
            {
                // widened first: Math.Abs(short.MinValue) overflows, and clipped material is full of -32768
                var v = Math.Abs((int)BitConverter.ToInt16(buffer, i * 2)) / 32768.0;
                var bucket = (int)Math.Min(buckets - 1, sample * buckets / total);
                if (v > peaks[bucket])
                {
                    peaks[bucket] = v;
                }

                sample++;
            }

            carry = bytes - (pairs * 2);
            if (carry > 0)
            {
                buffer[0] = buffer[bytes - 1];
            }
        }

        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            // A failed decode must not turn into a flat waveform that then sits in the cache.
            var tail = string.Join('\n', (await errors.ConfigureAwait(false)).Split('\n').TakeLast(15)).Trim();
            throw new Muninn.Core.Processing.ToolFailedException("ffmpeg", process.ExitCode, $"ffmpeg -i {file} (waveform)", tail, file);
        }

        var max = peaks.Max();
        return peaks.Select(v => Math.Round(max > 0 ? v / max : 0, 3)).ToArray();
    }

    /// <summary>Stores the person's favourite / banned transitions (names or families) for every automatic pick.</summary>
    private static Task<object?> TransitionSetPrefs(RpcContext ctx)
    {
        TransitionPrefs.Current = ctx.Get<TransitionPrefs>();
        return Task.FromResult<object?>(new { ok = true });
    }

    private static Task<object?> TransitionList(RpcContext ctx)
    {
        _ = ctx;
        var soft = StyleProfile.Soft;
        var travel = StyleProfile.Travel;
        var energetic = StyleProfile.Energetic;
        var list = TransitionCatalog.Default.All.Select(t =>
        {
            var weights = new { soft = soft.WeightOf(t), travel = travel.WeightOf(t), energetic = energetic.WeightOf(t) };
            return new { name = t.Name, labelEs = t.LabelEs ?? t.Name, family = t.Family ?? "Efectos", mask = t.Texture is null ? null : LumaMasks.Extract(t.Texture), tags = t.Tags, weights, banned = weights.soft <= 0 && weights.travel <= 0 && weights.energetic <= 0 };
        }).ToList();
        foreach (var user in UserShaders.List().Where(u => u.Kind == "transition"))
        {
            list.Add(new { name = user.Id, labelEs = user.Label, family = "Mis efectos", mask = user.Mask, tags = Array.Empty<string>(), weights = new { soft = 0.0, travel = 0.0, energetic = 0.0 }, banned = false });
        }

        return Task.FromResult<object?>(new { transitions = list });
    }

    /// <summary>Songs the client added with a zero length play in full.</summary>
    /// <param name="skipMissing">A song whose file is not there keeps no length instead of being an error.</param>
    private static async Task<Project> FillSongLengths(Project project, CancellationToken ct, bool skipMissing = false)
    {
        var films = new List<Film>();
        foreach (var film in project.Films)
        {
            var audio = new List<AudioTrack>();
            foreach (var track in film.Tracks.Audio)
            {
                if (track.Kind != AudioTrackKind.Music || track.Songs.All(s => s.Duration > 0))
                {
                    audio.Add(track);
                    continue;
                }

                var songs = new List<Song>();
                foreach (var song in track.Songs)
                {
                    if (song.Duration > 0)
                    {
                        songs.Add(song);
                        continue;
                    }

                    if (skipMissing && !File.Exists(song.File))
                    {
                        songs.Add(song);
                        continue;
                    }

                    RequireFile(song.File);
                    var tags = await MediaProbe.ProbeAudioTagsAsync(song.File, ct).ConfigureAwait(false);
                    songs.Add(song with { Duration = Math.Round(Math.Max(1, tags.Duration - song.In), 3), Title = song.Title ?? tags.Title ?? CleanTitle(song.File), Artist = song.Artist ?? tags.Artist });
                }

                audio.Add(track with { Songs = songs });
            }

            films.Add(film with { Tracks = film.Tracks with { Audio = audio } });
        }

        return project with { Films = films };
    }

    /// <summary>A film as it goes in or out of the editor: one left halfway through an edit is put together first (<see cref="AutoMontage.PutRightAsync"/>).</summary>
    private async Task<Project> PutRight(Project project, CancellationToken ct)
    {
        try
        {
            project = await FillSongLengths(project, ct, skipMissing: true).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ServerLog.Write("a song could not be read", ex.Message);
        }

        return await AutoMontage.PutRightAsync(project, true, _aiCache, line => ServerLog.Write(line), ct).ConfigureAwait(false);
    }

    private async Task<Project> NormalizeAndRetime(Project project, Dictionary<string, double?>? durations, long? shuffle, string? style, bool useAi, CancellationToken ct, bool fitNow = false, bool newMusic = false)
    {
        try
        {
            project = await FillSongLengths(Retimer.Adopt(project), ct).ConfigureAwait(false);
            var film = FirstFilm(project);
            if (film.AutoText.ChapterCaptions || film.Map.Mode == "auto")
            {
                project = await Task.Run(() => _places.Enrich(project), ct).ConfigureAwait(false);
            }

            project = MapPlanner.Refresh(project);
            project = ProjectEditor.Normalize(project, durations, shuffle, style);
        }
        catch (ArgumentException ex)
        {
            throw ex.Message.StartsWith("The film has no clips", StringComparison.Ordinal) ? RpcException.Say(-32602, "server.film.noScenes") : new RpcException(-32602, ex.Message);
        }

        project = await AutoMontage.RetimeAsync(project, null, null, useAi, _aiCache, null, ct, fitNow, newMusic).ConfigureAwait(false);
        return AutoText.Refresh(project);
    }

    private async Task<object?> UpdateProject(RpcContext ctx)
    {
        var p = ctx.Get<UpdateParams>();
        var start = p.Project;
        var shuffle = p.ShuffleTransitions;
        if (p.Theme is not null)
        {
            var theme = FilmThemes.Find(p.Theme);
            if (theme is null && !string.Equals(p.Theme, "none", StringComparison.Ordinal))
            {
                throw RpcException.Say(-32602, "server.theme.unknown", ("name", p.Theme));
            }

            start = theme is null ? FilmThemes.Clear(start) : FilmThemes.Apply(start, theme);
            shuffle ??= ThemeShuffle(theme, start);
        }

        var project = await NormalizeAndRetime(start, p.Durations, shuffle, p.Style, p.UseAi, ctx.Cancellation, p.FitNow, p.NewMusic).ConfigureAwait(false);
        return Reply(project, p.IncludePlan);
    }

    /// <param name="fileTime">Whether the time of the file stands for a date that is nowhere. It is good to put photos in order, and not to say when they were taken.</param>
    private async Task<DateTimeOffset?> CapturedAsync(string path, CancellationToken ct, DeviceClockSet? clocks = null, bool fileTime = true)
    {
        var raw = await CapturedRawAsync(path, fileTime, ct).ConfigureAwait(false);
        return clocks is { All.Count: > 0 } && raw is not null ? clocks.Correct(clocks.KeyOf(path, f => Muninn.Analysis.Pipeline.MediaMetadata.ReadDevice(f).Key), raw) : raw;
    }

    private async Task<DateTimeOffset?> CapturedRawAsync(string path, bool fileTime, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var probed = await MediaProbe.ProbeAsync(path, _cacheDir, ct).ConfigureAwait(false);
            return fileTime ? CaptureClock.OrFileTime(probed.CapturedAt, probed.Modified) : probed.CapturedAt;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return fileTime ? CaptureClock.FromUtc(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero)) : null;
        }
    }

    private async Task<object?> Excluded(RpcContext ctx)
    {
        var p = ctx.Get<ProjectOnlyParams>();
        var film = FirstFilm(p.Project);
        var kept = film.Tracks.Visual.Select(c => c.Source).ToList();
        var items = new List<object>();
        // capture dates of thousands of left-out photos: read on several threads (each one is a small EXIF read)
        var captured = await CapturedAsync(p.Project, film.Excluded.Select(e => e.Source).ToList(), true, ctx.Cancellation).ConfigureAwait(false);
        var keptByName = kept.GroupBy(k => Path.GetFileName(k)).ToDictionary(g => g.Key, g => g.First());
        var excludedByName = film.Excluded.GroupBy(x => Path.GetFileName(x.Source)).ToDictionary(g => g.Key, g => g.First().Source);
        for (var index = 0; index < film.Excluded.Count; index++)
        {
            var e = film.Excluded[index];
            var described = e.Reasons.Select(ExcludedReasons.Describe).ToList();
            if (described.Count == 0)
            {
                described.Add(ExcludedReasons.Describe(string.Empty));
            }

            var of = described.Select(d => d.DuplicateOf).FirstOrDefault(d => d is not null);
            var duplicateOf = of is null ? null : keptByName.GetValueOrDefault(of) ?? excludedByName.GetValueOrDefault(of);
            var when = captured[index];
            items.Add(new
            {
                source = e.Source,
                kind = e.Kind == ClipKind.Video ? "video" : "photo",
                reasonCodes = described.Select(d => d.Code).Distinct().ToList(),
                reasons = described.Select(d => d.Text).Distinct().ToList(),
                duplicateOf,
                capturedAt = when,
            });
        }

        return new { items };
    }

    /// <summary>When these files of a project were taken, by the clocks it has.</summary>
    private async Task<DateTimeOffset?[]> CapturedAsync(Project project, IReadOnlyList<string> files, bool fileTime, CancellationToken ct)
    {
        var captured = new DateTimeOffset?[files.Count];
        var clocks = new DeviceClockSet(project.Devices, project.DeviceFiles);
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (i, token) =>
        {
            captured[i] = await CapturedAsync(files[i], token, clocks, fileTime).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return captured;
    }

    private async Task<object?> AddMedia(RpcContext ctx)
    {
        var p = ctx.Get<AddMediaParams>();
        var before = FirstFilm(p.Project).Tracks.Visual.Count;
        var (project, skipped) = await InsertMediaAsync(
            p.Project,
            p.Sources,
            p.UseAi,
            p.SkipUnusable,
            (stage, done, total, current) => ctx.Notify("progress", new { requestId = ctx.Id, task = "analysis", stage, done, total, current }),
            ctx.Cancellation).ConfigureAwait(false);
        foreach (var s in skipped)
        {
            ServerLog.Write($"project.addMedia skipped [{s.Reason}] {s.File}", s.Detail);
        }

        var leftOut = skipped.Where(u => u.Kind is not null).Select(u => new ExcludedMedia(u.File, u.Kind!.Value, new List<string> { u.Reason })).ToList();
        if (leftOut.Count > 0)
        {
            project = project with { Films = project.Films.Select((f, i) => i == 0 ? f with { Excluded = f.Excluded.Concat(leftOut).ToList() } : f).ToList() };
        }

        project = await NormalizeAndRetime(project, null, null, null, p.UseAi, ctx.Cancellation).ConfigureAwait(false);
        // how many scenes really went in (files already in the film, unreadable ones and Live Photo videos are not)
        var added = FirstFilm(project).Tracks.Visual.Count - before;
        return new { project, plan = Muninn.Core.Pipeline.PreviewBuilder.SourcePlan(FirstFilm(project), project.Output), added, skipped = SkippedReply(skipped) };
    }

    /// <summary>
    /// Puts photos and videos into the first film, each in its place by capture date (the ones already there stay). With <paramref name="skipUnusable"/> a file
    /// that cannot be read is left out and listed (a whole folder, «Empezar desde cero»), and the short video of a Live Photo stays out as the director leaves it;
    /// without it the first such file fails the call (files the person picked one by one).
    /// </summary>
    private async Task<(Project Project, List<SkippedMedia> Skipped)> InsertMediaAsync(Project start, IReadOnlyList<string> sources, bool useAi, bool skipUnusable, Action<string, int, int, string?>? progress, CancellationToken ct)
    {
        var film = FirstFilm(start);
        var present = film.Tracks.Visual.Select(c => c.Source).ToHashSet(StringComparer.Ordinal);
        var added = new List<(MediaItem Media, Clip Clip)>();
        var skipped = new List<SkippedMedia>();
        var ids = ProjectEditor.IdsInUse(film).ToList();
        var fresh = sources.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).Where(s => !present.Contains(s)).ToList();
        var deviceClocks = new DeviceClockSet(start.Devices, start.DeviceFiles);
        if (!skipUnusable)
        {
            foreach (var source in fresh)
            {
                RequireFile(source);
            }
        }

        // Face / saliency framing for the photos the user adds (cached by file hash, so a photo seen before is free).
        var insights = useAi
            ? await Task.Run(() => PhotoFocusService.Analyze(fresh.Where(MediaProbe.IsPhoto).ToList(), _aiCache, null, ct, (done, total, current) => progress?.Invoke("photos", done, total, current), framingOnly: true), ct).ConfigureAwait(false)
            : new Dictionary<string, PhotoInsight>();
        // Each file is read on its own (ffprobe, EXIF): several at once, and the answers are then taken in the order the files came in.
        var read = new (MediaItem? Media, Exception? Failure)[fresh.Count];
        var finished = 0;
        progress?.Invoke("probing", 0, fresh.Count, null);
        await Parallel.ForEachAsync(Enumerable.Range(0, fresh.Count), new ParallelOptions { MaxDegreeOfParallelism = ProbesAtOnce, CancellationToken = ct }, async (i, token) =>
        {
            var source = fresh[i];
            if (!MediaProbe.IsPhoto(source) && !MediaProbe.IsVideo(source))
            {
                read[i] = (null, skipUnusable ? null : new RpcException(-32602, $"Not a photo or video: {source}"));
                return;
            }

            try
            {
                RequireFile(source);
                read[i] = (MediaProbe.ToMediaItem(await MediaProbe.ProbeAsync(source, _cacheDir, token).ConfigureAwait(false)), null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                read[i] = (null, ex);
            }

            progress?.Invoke("probing", Interlocked.Increment(ref finished), fresh.Count, source);
        }).ConfigureAwait(false);
        var probed = new List<MediaItem>();
        for (var i = 0; i < fresh.Count; i++)
        {
            if (read[i].Media is { } media)
            {
                probed.Add(media);
            }
            else if (read[i].Failure is { } failure)
            {
                if (!skipUnusable)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
                }

                skipped.Add(SkippedMedia.From(fresh[i], failure));
            }
        }

        progress?.Invoke("probing", fresh.Count, fresh.Count, null);
        if (skipUnusable)
        {
            var liveVideos = LivePhotos.CompanionVideos(probed);
            probed = probed.Where(m => !liveVideos.Contains(m.Path)).ToList();
        }

        foreach (var probedMedia in probed)
        {
            var media = probedMedia;
            var source = media.Path;
            if (start.Devices.Count > 0)
            {
                // a photo from one of the film's phones is dated by that phone's corrected clock, like the ones already in the film
                media = media with { CapturedAt = deviceClocks.Correct(deviceClocks.KeyOf(source, f => Muninn.Analysis.Pipeline.MediaMetadata.ReadDevice(f).Key), media.CapturedAt) };
            }

            if (media.Motion is not null && MotionModes.Normalize(film.MotionPhotos) != MotionModes.Still)
            {
                // the film plays motion photos: a clip that does not really move stays a photo, as the director would have left it
                media = (await MotionAnalysis.AnalyseItemsAsync(new[] { media }, _cacheDir, ct).ConfigureAwait(false))[0];
                media = media with { Motion = media.Motion! with { Mode = media.Motion.Moving == true ? null : MotionModes.Still } };
            }

            var id = ProjectEditor.NextClipId(ids);
            ids.Add(id);
            added.Add((media, ProjectEditor.CreateClip(media, id, start.Style, start.Output, start.Seed + added.Count, insights.GetValueOrDefault(source), start.Films.FirstOrDefault()?.Theme, film.Manual)));
        }

        var existing = new Dictionary<string, DateTimeOffset?>(StringComparer.Ordinal);
        if (added.Count > 0)
        {
            var known = film.Tracks.Visual.Select(c => c.Source).Distinct(StringComparer.Ordinal).ToList();
            var dates = new DateTimeOffset?[known.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, known.Count), new ParallelOptions { MaxDegreeOfParallelism = ProbesAtOnce, CancellationToken = ct }, async (i, token) =>
            {
                dates[i] = await CapturedAsync(known[i], token, deviceClocks).ConfigureAwait(false);
            }).ConfigureAwait(false);
            for (var i = 0; i < known.Count; i++)
            {
                existing[known[i]] = dates[i];
            }
        }

        return (ProjectEditor.InsertByDate(start, added, s => existing.GetValueOrDefault(s)), skipped);
    }
}
