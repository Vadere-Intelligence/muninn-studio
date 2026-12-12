using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Muninn.Core.Tracking;

namespace Muninn.Core.Tests;

/// <summary>Lot 6d: object tracking (tracker, smoothing, baking), sound of the videos on top, speed and freeze frame.</summary>
public class Lot6dTests
{
    // ---- tracker ----

    private static TrackFrame Frame(int w, int h, int squareX, int squareY, int size = 24, byte background = 0, bool hidden = false)
    {
        var rgb = new byte[w * h * 3];
        var rnd = new Random(7);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                // A fixed textured background (same on every frame): a gradient with some noise.
                var o = (y * w + x) * 3;
                var n = (byte)(60 + (x * 3 + y * 2) % 90 + background);
                rgb[o] = n;
                rgb[o + 1] = (byte)(n / 2 + 20);
                rgb[o + 2] = (byte)(200 - n / 2);
            }
        }

        _ = rnd;
        if (!hidden)
        {
            for (var y = squareY - size / 2; y < squareY + size / 2; y++)
            {
                for (var x = squareX - size / 2; x < squareX + size / 2; x++)
                {
                    if (x < 0 || y < 0 || x >= w || y >= h)
                    {
                        continue;
                    }

                    var o = (y * w + x) * 3;
                    var edge = x == squareX - size / 2 || y == squareY - size / 2;
                    rgb[o] = 250;
                    rgb[o + 1] = edge ? (byte)250 : (byte)30;
                    rgb[o + 2] = 20;
                }
            }
        }

        return new TrackFrame(w, h, rgb);
    }

    [Fact]
    public void TrackerFollowsAMovingSquareWithinAFewPixels()
    {
        const int w = 240;
        const int h = 135;
        var frames = Enumerable.Range(0, 50).Select(i => Frame(w, h, 40 + i * 3, 60 + (int)(15 * Math.Sin(i / 6.0)))).ToList();
        var box = (X: (40 - 14.0) / w, Y: (60 - 14.0) / h, W: 28.0 / w, H: 28.0 / h);
        var result = ObjectTracker.Track(frames, 0, box, 20);
        Assert.Equal(50, result.Keyframes.Count);
        Assert.Null(result.LostAt);
        for (var i = 0; i < 50; i++)
        {
            var truthX = (40 + i * 3) / (double)w;
            var truthY = (60 + (int)(15 * Math.Sin(i / 6.0))) / (double)h;
            Assert.InRange(Math.Abs(result.Keyframes[i].X - truthX) * w, 0, 2.5);
            Assert.InRange(Math.Abs(result.Keyframes[i].Y - truthY) * h, 0, 2.5);
        }

        Assert.Equal(0.05, result.Keyframes[1].T, 4);
    }

    [Fact]
    public void TrackerGoesBackwardsFromAFrameInTheMiddle()
    {
        const int w = 240;
        const int h = 135;
        var frames = Enumerable.Range(0, 40).Select(i => Frame(w, h, 30 + i * 4, 70)).ToList();
        var box = (X: (30 + 20 * 4 - 14.0) / w, Y: (70 - 14.0) / h, W: 28.0 / w, H: 28.0 / h);
        var result = ObjectTracker.Track(frames, 20, box, 20);
        Assert.InRange(Math.Abs(result.Keyframes[0].X * w - 30), 0, 3);
        Assert.InRange(Math.Abs(result.Keyframes[39].X * w - (30 + 39 * 4)), 0, 3);
    }

    [Fact]
    public void TrackerReportsWhenTheObjectIsLostAndHoldsThePosition()
    {
        const int w = 240;
        const int h = 135;
        var frames = Enumerable.Range(0, 40).Select(i => Frame(w, h, 40 + i * 2, 60, hidden: i >= 15)).ToList();
        var box = (X: (40 - 14.0) / w, Y: (60 - 14.0) / h, W: 28.0 / w, H: 28.0 / h);
        var result = ObjectTracker.Track(frames, 0, box, 20);
        Assert.NotNull(result.LostAt);
        Assert.InRange(result.LostAt!.Value, 14 / 20.0, 17 / 20.0);
        // It stays where it was last seen (it does not run off).
        var held = result.Keyframes[39];
        Assert.InRange(Math.Abs(held.X * w - (40 + 14 * 2)), 0, 12);
    }

    [Fact]
    public void TrackerCopesWithAnEmptyFrameList()
    {
        var result = ObjectTracker.Track(Array.Empty<TrackFrame>(), 0, (0.4, 0.4, 0.2, 0.2), 20);
        Assert.Empty(result.Keyframes);
    }

    // ---- smoothing and baking ----

    [Fact]
    public void SmoothingKeepsConstantsAndCalmsJitter()
    {
        var flat = TrackBaker.Smooth(Enumerable.Repeat(0.5, 30).ToArray(), 3);
        Assert.All(flat, v => Assert.Equal(0.5, v, 9));

        var rnd = new Random(3);
        var noisy = Enumerable.Range(0, 100).Select(i => 0.002 * i + (rnd.NextDouble() - 0.5) * 0.02).ToArray();
        var smooth = TrackBaker.Smooth(noisy, 4);
        double Jitter(double[] v) => Enumerable.Range(1, v.Length - 1).Sum(i => Math.Abs(v[i] - v[i - 1]));
        Assert.True(Jitter(smooth) < Jitter(noisy) * 0.4);
        // Sigma 0 is the identity.
        Assert.Equal(noisy, TrackBaker.Smooth(noisy, 0));
    }

    private static Clip Video(string id = "v1", double seconds = 4, double @in = 0, double speed = 1, bool freeze = false)
    {
        return new Clip { Id = id, Kind = ClipKind.Video, Source = "/v/a.mp4", SourceWidth = 1920, SourceHeight = 1080, In = @in, Duration = seconds, HasAudio = true, Speed = speed, Freeze = freeze, Fit = FitMode.ContainBlur };
    }

    private static TrackSpec Line()
    {
        // The object goes from the left to the right in 4 s of source.
        return new TrackSpec
        {
            ClipId = "v1",
            Smoothing = 0,
            Keyframes = Enumerable.Range(0, 81).Select(i => new TrackKeyframe { T = i / 20.0, X = 0.1 + 0.8 * i / 80.0, Y = 0.5 }).ToList(),
        };
    }

    [Fact]
    public void BakingSamplesOnePointPerFrameAndAppliesTheOffset()
    {
        var path = TrackBaker.Bake(Line() with { OffsetY = -0.1 }, Video(), 0, 100, 25, 1920, 1080)!;
        Assert.Equal(100, path.Count);
        Assert.Equal(0.1, path[0].X, 3);
        Assert.Equal(0.4, path[0].Y, 3);
        Assert.Equal(0.1 + 0.8 * 2 / 4, path[50].X, 2);
        Assert.Equal(1.96, path[49].T, 2);
        Assert.True(path.Zip(path.Skip(1)).All(p => p.Second.X >= p.First.X));
    }

    [Fact]
    public void BakingFollowsTheSourceTimeWhenTheSceneIsTrimmedOrSped()
    {
        // The scene now starts 1 s into the source: the object is already a quarter of the way.
        var trimmed = TrackBaker.Bake(Line(), Video(@in: 1), 0, 10, 25, 1920, 1080)!;
        Assert.Equal(0.1 + 0.8 * 0.25, trimmed[0].X, 3);

        // Twice as fast: after 1 s on the film 2 s of the source went by.
        var fast = TrackBaker.Bake(Line(), Video(speed: 2), 1, 5, 25, 1920, 1080)!;
        Assert.Equal(0.1 + 0.8 * 0.5, fast[0].X, 3);

        // Frozen: it stays where it was at the in point.
        var frozen = TrackBaker.Bake(Line(), Video(@in: 2, freeze: true), 0, 50, 25, 1920, 1080)!;
        Assert.All(frozen, p => Assert.Equal(0.1 + 0.8 * 0.5, p.X, 3));
    }

    [Fact]
    public void BakingMapsThePictureThroughTheFit()
    {
        // A vertical video shown whole (contain) in a 16:9 frame: its left edge is not the frame's left edge.
        var portrait = Video() with { SourceWidth = 1080, SourceHeight = 1920 };
        var (x, y) = TrackBaker.ToFrame(0, 0.5, portrait.SourceWidth, portrait.SourceHeight, FitMode.ContainBlur, 1920, 1080);
        Assert.Equal(0.5 - 0.5 * (1080.0 / 1920 * 1080) / 1920 * 1920 / 1920, x, 2);
        Assert.Equal(0.5, y, 3);
        // Cover fills the frame: the left edge of the picture is beyond the frame's.
        var (cx, _) = TrackBaker.ToFrame(0.1, 0.5, 1080, 1920, FitMode.Cover, 1920, 1080);
        Assert.True(cx < 0.5 && cx > -5);
        // Same shape: identity.
        var (ix, iy) = TrackBaker.ToFrame(0.3, 0.7, 1920, 1080, FitMode.ContainBlur, 1920, 1080);
        Assert.Equal(0.3, ix, 6);
        Assert.Equal(0.7, iy, 6);
    }

    [Fact]
    public void NothingToFollowGivesNoPath()
    {
        Assert.Null(TrackBaker.Bake(Line() with { Keyframes = new List<TrackKeyframe>() }, Video(), 0, 10, 25, 1920, 1080));
        var photo = Video() with { Kind = ClipKind.Photo };
        Assert.Null(TrackBaker.Bake(Line(), photo, 0, 10, 25, 1920, 1080));
    }

    [Fact]
    public void TheResolverBakesThePathOfTextsAndOverlaysThatFollowAnObject()
    {
        var clip = Video();
        var other = new Clip { Id = "p1", Kind = ClipKind.Photo, Source = "/p.jpg", SourceWidth = 400, SourceHeight = 300, Duration = 3 };
        var text = new TextItem { Id = "t1", Text = "Hola", Anchor = TextAnchor.Clip, ClipId = "v1", Start = 1, Duration = 2, Track = Line() };
        var still = new TextItem { Id = "t2", Text = "Fijo", Anchor = TextAnchor.Clip, ClipId = "v1", Start = 1, Duration = 2 };
        var overlay = OverlayFactory_Item("o1") with { Anchor = TextAnchor.Clip, ClipId = "v1", Start = 0.5, Duration = 2, Track = Line() with { OffsetX = 0.05 } };
        var orphan = OverlayFactory_Item("o2") with { Anchor = TextAnchor.Clip, ClipId = "p1", Start = 0, Duration = 2, Track = Line() with { ClipId = "gone" } };
        var film = new Film
        {
            Id = "f",
            Name = "f",
            Tracks = new FilmTracks { Visual = new List<Clip> { clip, other } },
            Chapters = new List<Chapter> { new("a", 0) },
            TextItems = new List<TextItem> { text, still },
            Overlays = new List<OverlayItem> { overlay, orphan },
        };
        var plan = TimelineResolver.Resolve(film, new OutputSettings { Fps = new Fps(25) }, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
        var t = plan.Texts.Single(x => x.Id == "t1");
        Assert.Equal(50, t.Item.Path!.Count);
        Assert.Equal(0.1 + 0.8 * 1 / 4, t.Item.Path[0].X, 2);
        Assert.Null(plan.Texts.Single(x => x.Id == "t2").Item.Path);
        var o = plan.Overlays.Single(x => x.Id == "o1");
        Assert.Equal(0.1 + 0.8 * 0.5 / 4 + 0.05, o.Item.Path![0].X, 2);
        Assert.Null(plan.Overlays.Single(x => x.Id == "o2").Item.Path);

        // The project JSON keeps the track (the keyframes) and not a baked path.
        var json = ProjectJson.Serialize(new Project { Films = new List<Film> { film } });
        Assert.Contains("\"keyframes\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"path\"", json, StringComparison.Ordinal);
        var back = ProjectJson.Deserialize<Project>(json).Films[0];
        Assert.Equal(81, back.TextItems[0].Track!.Keyframes.Count);
    }

    private static OverlayItem OverlayFactory_Item(string id)
    {
        return Muninn.Core.Directing.OverlayFactory.Create(id, OverlayKind.Video, "/v/pip.mp4", 1920, 1080, "pip", new OutputSettings(), 6, false, true);
    }

    // ---- sound of the videos on top ----

    private static Film FilmWithPip(OverlayItem pip, params AudioTrack[] extra)
    {
        var tracks = new List<AudioTrack>
        {
            new() { Id = "original", Kind = AudioTrackKind.Original },
            new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = "/m/a.mp3", Duration = 20, Title = "a" } } },
        };
        tracks.AddRange(extra);
        return new Film
        {
            Id = "f",
            Name = "f",
            Tracks = new FilmTracks { Visual = new List<Clip> { new() { Id = "p1", Kind = ClipKind.Photo, Source = "/p.jpg", SourceWidth = 400, SourceHeight = 300, Duration = 10 } }, Audio = tracks },
            Chapters = new List<Chapter> { new("a", 0) },
            Overlays = new List<OverlayItem> { pip },
        };
    }

    private static string Graph(Film film)
    {
        var plan = TimelineResolver.Resolve(film, new OutputSettings { Width = 1280, Height = 720, Fps = new Fps(25) }, c => new ResolvedAsset(c.Source, 1920, 1080));
        var args = AudioMixer.BuildArgs(film, plan, "/out/a.wav");
        return string.Join(' ', args);
    }

    [Fact]
    public void TheSoundOfAVideoOnTopJoinsTheOriginalSoundWithItsVolumeAndPosition()
    {
        var pip = OverlayFactory_Item("o1") with { Anchor = TextAnchor.Time, Start = 2, Duration = 4, In = 1.5, Volume = 0.6 };
        var graph = Graph(FilmWithPip(pip));
        Assert.Contains("/v/pip.mp4", graph, StringComparison.Ordinal);
        // Seeked on the input (a quarter of a second early, for the decoder), then cut exactly.
        Assert.Contains("-ss 1.25 -t 4.75 -i /v/pip.mp4", graph, StringComparison.Ordinal);
        Assert.Contains("atrim=start=0.25:duration=4", graph, StringComparison.Ordinal);
        Assert.Contains("volume=0.6", graph, StringComparison.Ordinal);
        Assert.Contains("adelay=2000|2000", graph, StringComparison.Ordinal);
        // It is part of the original sound, so the music ducks under it like under any other video.
        Assert.Contains("sidechaincompress", graph, StringComparison.Ordinal);
    }

    [Fact]
    public void AMutedOrSilentOrphanVideoAddsNothing()
    {
        var pip = OverlayFactory_Item("o1") with { Anchor = TextAnchor.Time, Start = 2, Duration = 4 };
        Assert.DoesNotContain("/v/pip.mp4", Graph(FilmWithPip(pip with { Volume = 0 })), StringComparison.Ordinal);
        Assert.DoesNotContain("/v/pip.mp4", Graph(FilmWithPip(pip with { HasAudio = false })), StringComparison.Ordinal);
        Assert.DoesNotContain("/v/pip.mp4", Graph(FilmWithPip(pip with { Kind = OverlayKind.Photo })), StringComparison.Ordinal);
        Assert.False(AudioMixer.HasOriginalSound(FilmWithPip(pip with { Volume = 0 })));
        Assert.True(AudioMixer.HasOriginalSound(FilmWithPip(pip)));
    }

    [Fact]
    public void TheSoundCanGoToItsOwnEffectsTrackAndFollowsItsMute()
    {
        var pip = OverlayFactory_Item("o1") with { Anchor = TextAnchor.Time, Start = 1, Duration = 3, AudioTrack = "effects" };
        var fx = new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Volume = 0.5 };
        var graph = Graph(FilmWithPip(pip, fx));
        Assert.Contains("/v/pip.mp4", graph, StringComparison.Ordinal);
        Assert.Contains("volume=0.5", graph, StringComparison.Ordinal);
        Assert.DoesNotContain("/v/pip.mp4", Graph(FilmWithPip(pip, fx with { Muted = true })), StringComparison.Ordinal);
        // The original track is not where it went.
        Assert.False(AudioMixer.HasOriginalSound(FilmWithPip(pip with { AudioTrack = "effects" })));
        Assert.True(AudioMixer.HasOriginalSound(FilmWithPip(pip, fx)));
    }

    // ---- speed and freeze ----

    [Fact]
    public void SpeedChainsAtempoSteps()
    {
        Assert.Equal(string.Empty, AudioMixer.Tempo(1));
        Assert.Equal("atempo=1.5", AudioMixer.Tempo(1.5));
        Assert.Equal("atempo=0.5,atempo=0.5", AudioMixer.Tempo(0.25));
        Assert.Equal("atempo=2,atempo=2", AudioMixer.Tempo(4));
        Assert.Equal("atempo=0.5,atempo=0.8", AudioMixer.Tempo(0.4));
    }

    [Fact]
    public void ASlowedVideoTakesLessSourceAndItsSoundIsStretched()
    {
        var film = new Film
        {
            Id = "f",
            Name = "f",
            Tracks = new FilmTracks
            {
                Visual = new List<Clip> { Video(seconds: 6, @in: 2, speed: 0.5) },
                Audio = new List<AudioTrack> { new() { Id = "original", Kind = AudioTrackKind.Original } },
            },
            Chapters = new List<Chapter> { new("a", 0) },
        };
        var graph = Graph(film);
        Assert.Contains("-ss 1.75 -t 3.75 -i", graph, StringComparison.Ordinal);
        Assert.Contains("atrim=start=0.25:duration=3", graph, StringComparison.Ordinal);
        Assert.Contains("atempo=0.5", graph, StringComparison.Ordinal);
        var frozen = film with { Tracks = film.Tracks with { Visual = new List<Clip> { Video(seconds: 6, freeze: true) } } };
        Assert.DoesNotContain("/v/a.mp4", Graph(frozen), StringComparison.Ordinal);
    }

    [Fact]
    public void TheVideoFilterSlowsOrFreezes()
    {
        var output = new OutputSettings { Fps = new Fps(25) };
        Assert.DoesNotContain("setpts=PTS/", VideoNormalizer.BuildFilter(Video(), output), StringComparison.Ordinal);
        Assert.Contains("setpts=PTS/0.5", VideoNormalizer.BuildFilter(Video(speed: 0.5), output), StringComparison.Ordinal);
        Assert.Contains("setpts=PTS/2", VideoNormalizer.BuildFilter(Video(speed: 2), output), StringComparison.Ordinal);
        var freeze = VideoNormalizer.BuildFilter(Video(freeze: true), output);
        Assert.Contains("trim=end_frame=1", freeze, StringComparison.Ordinal);
        Assert.Contains("tpad=stop=-1", freeze, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCameraPassesThroughItsWaypoints()
    {
        var kb = new KenBurns
        {
            From = new Rect(0, 0, 1, 1),
            To = new Rect(0.2, 0.2, 0.6, 0.6),
            Easing = Easing.Linear,
            Via = new List<Rect> { new(0.5, 0.5, 0.5, 0.5) },
        };
        Assert.Equal(0.5, TimelineResolver.KenBurnsAt(kb, 50, 101).X, 6);
        Assert.Equal(0.25, TimelineResolver.KenBurnsAt(kb, 25, 101).X, 6);
        Assert.Equal(0.6, TimelineResolver.KenBurnsAt(kb, 100, 101).W, 6);
        var plain = kb with { Via = null };
        Assert.Equal(0.1, TimelineResolver.KenBurnsAt(plain, 50, 101).X, 6);
    }

    // ---- stabilisation ----

    [Fact]
    public void TheVideoFilterStabilisesOnlyWhenAskedAndPossible()
    {
        var output = new OutputSettings { Fps = new Fps(25) };
        Assert.DoesNotContain("vidstab", VideoNormalizer.BuildFilter(Video(), output, new VideoPrep(false, "/c/a.trf")), StringComparison.Ordinal);
        var shaky = Video() with { Stabilize = true };
        var filter = VideoNormalizer.BuildFilter(shaky, output, new VideoPrep(false, "/c/a b:c.trf"));
        Assert.StartsWith($"format=yuv420p,vidstabtransform=input={VideoFx.EscapeFilterPath("/c/a b:c.trf")}:smoothing=15", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("vidstab", VideoNormalizer.BuildFilter(shaky, output), StringComparison.Ordinal);
        // HDR is tone-mapped first and then stabilised; a frozen picture has nothing to stabilise.
        Assert.Contains("vidstab", VideoNormalizer.BuildFilter(shaky with { Hdr = true }, output, new VideoPrep(false, "/c/a.trf")), StringComparison.Ordinal);
        Assert.DoesNotContain("vidstab", VideoNormalizer.BuildFilter(shaky with { Freeze = true }, output, new VideoPrep(false, "/c/a.trf")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FilterPathsWithApostrophesColonsAndCommasReachFfmpegIntact()
    {
        // both ffmpeg parsers see the value: the option parser (\ ' :) and the filtergraph parser (\ ' [ ] , ;)
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(@"/c/O\\\'Br\\:ien\,\[1\].trf", VideoFx.EscapeFilterPath("/c/O'Br:ien,[1].trf"));
        }

        var root = Path.Combine(Path.GetTempPath(), "muninn-filterpath-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, OperatingSystem.IsWindows() ? "O'Brien, [x]" : "O'Br:ien, [x];y");
        Directory.CreateDirectory(folder);
        try
        {
            var trf = Path.Combine(folder, "a.trf");
            await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[]
            {
                "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=160x90:d=0.5", "-vf", $"format=yuv420p,vidstabdetect=shakiness=6:result={VideoFx.EscapeFilterPath(trf)}", "-f", "null", "-",
            });
            Assert.True(File.Exists(trf));
        }
        catch (Muninn.Core.Processing.ToolFailedException ex) when (Muninn.Core.Platforms.Platform.IsMac && ex.Message.Contains("Filter not found", StringComparison.OrdinalIgnoreCase))
        {
            // macOS only, the same convention as the macOS return in the stabilisation test below (a broken escape also ends in "Filter not found", so
            // Linux and Windows, whose builds have libvidstab, still fail on it): this ffmpeg build has no libvidstab (the macOS
            // build the app ships too), so there is no vidstabdetect to call. The app exports without stabilisation there (VideoFx.PrepareAsync).
            // xunit reports an early return as a pass, so the log line below states what was not checked.
            Console.WriteLine("SKIPPED FilterPathsWithApostrophesColonsAndCommasReachFfmpegIntact: ffmpeg has no vidstabdetect filter (no libvidstab in this build).");
        }
        finally
        {
            TestFiles.DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task TrackingAVideoWhileReadingItGivesWhatTrackingAllItsFramesGives()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-trackvideo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // a textured square crossing a dark gradient at 40 px/s for 6 s, at the tracker's own width
            var video = Path.Combine(dir, "moving.mp4");
            await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[]
            {
                "-v", "error", "-y", "-f", "lavfi", "-i", "gradients=s=480x270:r=25:d=6:c0=0x202020:c1=0x404060:speed=0", "-f", "lavfi", "-i", "testsrc2=s=48x48:r=25:d=6",
                "-filter_complex", "[0][1]overlay=x='20+t*40':y=111", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-g", "25", video,
            });
            const double Fps = 20;
            const int Start = 70; // 3.5 s: two backward windows and a forward stream
            var box = (X: (20 + 3.5 * 40) / 480.0, Y: 111 / 270.0, W: 48 / 480.0, H: 48 / 270.0);
            var frames = await FrameReader.ReadAsync(video, 0, 6, Fps, 480, 270, CancellationToken.None);
            var whole = ObjectTracker.Track(frames, Start, box, Fps);
            var (streamed, count) = await ObjectTracker.TrackVideoAsync(video, 0, 6, Fps, 480, 270, Start, box, CancellationToken.None);
            Assert.InRange(count, frames.Count - 1, frames.Count + 1);
            Assert.Equal(count, streamed.Keyframes.Count);
            for (var i = 0; i < Math.Min(count, frames.Count); i++)
            {
                Assert.InRange(Math.Abs(streamed.Keyframes[i].X - whole.Keyframes[i].X), 0, 0.02);
            }

            // and it really follows the square both ways
            var centreAt = (double t) => (20 + (t * 40) + 24) / 480.0;
            Assert.InRange(streamed.Keyframes[10].X, centreAt(0.5) - 0.03, centreAt(0.5) + 0.03);
            Assert.InRange(streamed.Keyframes[110].X, centreAt(5.5) - 0.03, centreAt(5.5) + 0.03);
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task AShakyVideoGetsItsMotionMeasuredOnceAndIsNormalisedSteadied()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-stab-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var video = Path.Combine(dir, "shaky.mp4");
            var info = new System.Diagnostics.ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=400x240:r=25:d=2", "-vf", "crop=320:180:x='40+14*sin(t*19)':y='30+10*cos(t*23)'", "-c:v", "libx264", "-pix_fmt", "yuv420p", video })
            {
                info.ArgumentList.Add(a);
            }

            using (var p = System.Diagnostics.Process.Start(info)!)
            {
                p.StandardError.ReadToEnd();
                p.WaitForExit();
            }

            var clip = Video() with { Source = video, SourceWidth = 320, SourceHeight = 180, Duration = 2, Stabilize = true, HasAudio = false };
            var trf = (await VideoFx.PrepareAsync(clip, dir, default)).StabilizeFile;
            if (trf is null && Muninn.Core.Platforms.Platform.IsMac)
            {
                return; // the macOS ffmpeg build has no libvidstab: stabilisation is skipped there
            }

            Assert.NotNull(trf);
            Assert.True(new FileInfo(trf!).Length > 100);
            Assert.Equal(trf, (await VideoFx.PrepareAsync(clip, dir, default)).StabilizeFile);
            Assert.Null((await VideoFx.PrepareAsync(clip with { Stabilize = false }, dir, default)).StabilizeFile);

            var asset = await VideoNormalizer.NormalizeAsync(clip, new OutputSettings { Width = 640, Height = 360, Fps = new Fps(25) }, 40, dir);
            Assert.True(File.Exists(asset.Path));
            Assert.Equal(640, asset.Width);
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}
