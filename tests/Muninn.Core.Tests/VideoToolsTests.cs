using Muninn.Core.Directing;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Pipeline;
using Muninn.Core.Timeline;
using Xunit;

namespace Muninn.Core.Tests;

public sealed class VideoToolsTests
{
    private static readonly OutputSettings Out720 = new() { Width = 1280, Height = 720, Fps = new Fps(25, 1) };

    private static Clip VideoClip(VideoEdit? edit = null, double @in = 2, double duration = 6)
    {
        return new Clip
        {
            Id = "c001",
            Kind = ClipKind.Video,
            Source = "/media/v.mp4",
            SourceWidth = 1920,
            SourceHeight = 1080,
            In = @in,
            Duration = duration,
            Fit = FitMode.Cover,
            HasAudio = true,
            Video = edit,
        };
    }

    // ---- filtergraph ----

    [Fact]
    public void A_clip_without_edits_keeps_the_plain_filter()
    {
        var plain = VideoNormalizer.BuildFilter(VideoClip(), Out720);
        var same = VideoNormalizer.BuildFilter(VideoClip(new VideoEdit()), Out720);
        Assert.Equal(plain, same);
        Assert.StartsWith("fps=25/1,scale=1280:720", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("minterpolate", plain, StringComparison.Ordinal);
    }

    [Fact]
    public void Slow_motion_stretches_time_and_interpolates_after_scaling()
    {
        var blend = VideoNormalizer.BuildFilter(VideoClip(new VideoEdit { Speed = 0.5 }), Out720);
        Assert.Contains("setpts=PTS/0.5,minterpolate=fps=25/1:mi_mode=blend", blend, StringComparison.Ordinal);
        Assert.True(blend.IndexOf("scale=", StringComparison.Ordinal) < blend.IndexOf("setpts=", StringComparison.Ordinal));

        var flow = VideoNormalizer.BuildFilter(VideoClip(new VideoEdit { Speed = 0.25, SlowQuality = SlowMotionQuality.Flow }), Out720);
        Assert.Contains("setpts=PTS/0.25,minterpolate=fps=25/1:mi_mode=mci", flow, StringComparison.Ordinal);
    }

    [Fact]
    public void Fast_motion_drops_frames_before_scaling()
    {
        var filter = VideoNormalizer.BuildFilter(VideoClip(new VideoEdit { Speed = 8 }), Out720);
        Assert.StartsWith("setpts=PTS/8,fps=25/1,scale=", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("minterpolate", filter, StringComparison.Ordinal);
    }

    [Fact]
    public void Reverse_comes_after_the_frames_are_final_and_before_the_hold()
    {
        var filter = VideoNormalizer.BuildFilter(VideoClip(new VideoEdit { Reverse = true }), Out720);
        Assert.True(filter.IndexOf("crop=", StringComparison.Ordinal) < filter.IndexOf(",reverse,", StringComparison.Ordinal));
        Assert.EndsWith("tpad=stop=-1:stop_mode=clone", filter, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(90, "transpose=1")]
    [InlineData(270, "transpose=2")]
    [InlineData(180, "hflip,vflip")]
    public void Rotation_and_flips_are_applied_before_the_scale(int degrees, string expected)
    {
        var filter = VideoNormalizer.BuildFilter(VideoClip(new VideoEdit { Rotate = degrees, FlipHorizontal = degrees == 270 }), Out720);
        Assert.Contains(expected, filter, StringComparison.Ordinal);
        Assert.True(filter.IndexOf(expected, StringComparison.Ordinal) < filter.IndexOf("scale=", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(StabilizeLevel.Soft, 8)]
    [InlineData(StabilizeLevel.Normal, 15)]
    [InlineData(StabilizeLevel.Strong, 30)]
    public void Stabilising_uses_the_analysis_and_the_level_sets_the_smoothing(StabilizeLevel level, int smoothing)
    {
        var clip = VideoClip(new VideoEdit { Stabilize = level });
        var filter = VideoNormalizer.BuildFilter(clip, Out720, new VideoPrep(false, "/cache/stabilize/ab12.trf"));
        Assert.Contains($"vidstabtransform=input={VideoFx.EscapeFilterPath("/cache/stabilize/ab12.trf")}:smoothing={smoothing}", filter, StringComparison.Ordinal);
        Assert.Contains("unsharp=", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("vidstab", VideoNormalizer.BuildFilter(clip, Out720), StringComparison.Ordinal);
    }

    [Fact]
    public void Interlaced_sources_are_cleaned_only_when_asked_and_found()
    {
        var clip = VideoClip(new VideoEdit { Denoise = DenoiseLevel.Light });
        Assert.Contains("yadif=mode=0:deint=interlaced", VideoNormalizer.BuildFilter(clip, Out720, new VideoPrep(true, null)), StringComparison.Ordinal);
        Assert.DoesNotContain("yadif", VideoNormalizer.BuildFilter(clip, Out720, new VideoPrep(false, null)), StringComparison.Ordinal);
        var off = clip with { Video = clip.Video! with { Deinterlace = false } };
        Assert.DoesNotContain("yadif", VideoFx.PrefixFilters(off, true).Aggregate(string.Empty, (a, b) => a + b), StringComparison.Ordinal);
        Assert.Contains("hqdn3d=2:1.5:3:2.5", VideoNormalizer.BuildFilter(clip, Out720), StringComparison.Ordinal);
    }

    [Fact]
    public void An_interlaced_clip_without_other_edits_is_still_cleaned()
    {
        var plain = VideoClip();
        var filter = VideoNormalizer.BuildFilter(plain, Out720, new VideoPrep(true, null));
        Assert.StartsWith("yadif=mode=0:deint=interlaced,fps=25/1,scale=1280:720", filter, StringComparison.Ordinal);
        Assert.StartsWith("fps=25/1", VideoNormalizer.BuildFilter(plain, Out720, new VideoPrep(false, null)), StringComparison.Ordinal);
    }

    [Fact]
    public void Hdr_is_tone_mapped_before_the_stabiliser()
    {
        var clip = VideoClip(new VideoEdit { Stabilize = StabilizeLevel.Normal }) with { Hdr = true };
        var filter = VideoNormalizer.BuildFilter(clip, Out720, new VideoPrep(false, "/c/x.trf"));
        Assert.True(filter.IndexOf("tonemap", StringComparison.Ordinal) < filter.IndexOf("vidstabtransform", StringComparison.Ordinal));
    }

    [Fact]
    public void Input_options_read_exactly_the_window_of_a_reversed_clip()
    {
        var forward = VideoFx.InputArgs(VideoClip(new VideoEdit { Speed = 2 }), 50, new Fps(25, 1));
        Assert.Equal(new[] { "-ss", "2.000", "-t", "5.000", "-i", "/media/v.mp4" }, forward);
        var backward = VideoFx.InputArgs(VideoClip(new VideoEdit { Speed = 2, Reverse = true }), 50, new Fps(25, 1));
        Assert.Equal("4.000", backward[3]);
        Assert.Equal(new[] { "-ss", "2.000", "-i", "/media/v.mp4" }, VideoFx.InputArgs(VideoClip(), 50, new Fps(25, 1)));
    }

    // ---- speed and duration maths ----

    [Fact]
    public void Speed_changes_keep_the_same_part_of_the_source_on_screen()
    {
        Assert.Equal(8, VideoFx.VisibleAfterSpeedChange(4, 1, 0.5, 100, 0), 6);
        Assert.Equal(1, VideoFx.VisibleAfterSpeedChange(4, 1, 4, 100, 0), 6);
        Assert.Equal(2, VideoFx.VisibleAfterSpeedChange(8, 0.5, 2, 100, 0), 6);
    }

    [Fact]
    public void A_slower_clip_cannot_outlast_its_source()
    {
        Assert.Equal(20, VideoFx.MaxVisibleSeconds(10, 0, 0.5), 6);
        Assert.Equal(12, VideoFx.MaxVisibleSeconds(10, 4, 0.5), 6);
        Assert.Equal(1.5, VideoFx.MaxVisibleSeconds(10, 4, 4), 6);
        // 6 s at 1x slowed to 0.25x wants 24 s, but 4 s of source only fill 16 s on screen.
        Assert.Equal(16, VideoFx.VisibleAfterSpeedChange(6, 1, 0.25, 4, 0), 6);
        Assert.Equal(24, VideoFx.VisibleAfterSpeedChange(6, 1, 0.25, 12, 0), 6);
    }

    [Fact]
    public void Source_seconds_scale_with_the_speed()
    {
        Assert.Equal(12, VideoFx.SourceSeconds(VideoClip(new VideoEdit { Speed = 2 }), 6), 6);
        Assert.Equal(1.5, VideoFx.SourceSeconds(VideoClip(new VideoEdit { Speed = 0.25 }), 6), 6);
        Assert.Equal(6, VideoFx.SourceSeconds(VideoClip(), 6), 6);
        Assert.Equal(VideoEdit.MaxSpeed, VideoFx.SpeedOf(VideoClip(new VideoEdit { Speed = 99 })));
        Assert.Equal(VideoEdit.MinSpeed, VideoFx.SpeedOf(VideoClip(new VideoEdit { Speed = 0.01 })));
    }

    [Fact]
    public void The_sound_follows_the_speed_and_goes_away_when_it_would_be_unpleasant()
    {
        Assert.Equal(string.Empty, VideoFx.AudioFilter(VideoClip()));
        Assert.Equal("atempo=2", VideoFx.AudioFilter(VideoClip(new VideoEdit { Speed = 2 })));
        Assert.Equal("areverse,atempo=0.5", VideoFx.AudioFilter(VideoClip(new VideoEdit { Speed = 0.5, Reverse = true })));
        Assert.Equal("atempo=0.5,atempo=0.5", VideoFx.AudioFilter(VideoClip(new VideoEdit { Speed = 0.25 })));
        Assert.Null(VideoFx.AudioFilter(VideoClip(new VideoEdit { Speed = 8 })));
        Assert.Null(VideoFx.AudioFilter(VideoClip(new VideoEdit { Freeze = true })));
    }

    [Fact]
    public void The_mix_uses_the_edited_sound_and_leaves_out_muted_clips()
    {
        var project = TestData.Project(3);
        var film = project.Films[0];
        var videos = film.Tracks.Visual.Where(c => c.Kind == ClipKind.Video && c.HasAudio).Take(2).ToList();
        Assert.Equal(2, videos.Count);
        var visual = film.Tracks.Visual.Select(c =>
            c.Id == videos[0].Id ? c with { Volume = 1, Video = new VideoEdit { Speed = 2 } } :
            c.Id == videos[1].Id ? c with { Volume = 1, Video = new VideoEdit { Speed = 8 } } : c with { Volume = c.Kind == ClipKind.Video ? 0 : c.Volume }).ToList();
        var edited = film with { Tracks = film.Tracks with { Visual = visual, Audio = film.Tracks.Audio.Any(t => t.Kind == AudioTrackKind.Original) ? film.Tracks.Audio : film.Tracks.Audio.Append(new AudioTrack { Id = "original", Kind = AudioTrackKind.Original }).ToList() } };
        var plan = TimelineResolver.Resolve(edited, project.Output, c => new ResolvedAsset(c.Source, c.SourceWidth, c.SourceHeight));
        var args = AudioMixer.BuildArgs(edited, plan, "mix.wav");
        var graph = args[args.IndexOf("-filter_complex") + 1];
        Assert.Contains("atempo=2", graph, StringComparison.Ordinal);
        Assert.DoesNotContain("atempo=8", graph, StringComparison.Ordinal);
        Assert.DoesNotContain(videos[1].Source, args);
        Assert.Contains(videos[0].Source, args);
    }

    // ---- rotation shape ----

    [Fact]
    public void A_quarter_turn_swaps_the_shown_size_and_reframes_the_clip()
    {
        var clip = VideoClip(new VideoEdit { Rotate = 90 });
        Assert.Equal((1080, 1920), VideoFx.DisplaySize(clip));
        Assert.Equal((1920, 1080), VideoFx.DisplaySize(VideoClip(new VideoEdit { Rotate = 180 })));
        var project = TestData.Project(5);
        var film = project.Films[0];
        var first = film.Tracks.Visual.First(c => c.Kind == ClipKind.Video && c.SourceWidth > c.SourceHeight) with { Video = new VideoEdit { Rotate = 90 }, Fit = FitMode.Cover };
        var turned = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == first.Id ? first : c).ToList() } };
        var normalised = ProjectEditor.Normalize(project with { Films = new List<Film> { turned } }, null, null, null);
        Assert.Equal(FitMode.ContainBlur, normalised.Films[0].Tracks.Visual.First(c => c.Id == first.Id).Fit);
    }

    // ---- caching keys ----

    [Fact]
    public void The_stabiliser_analysis_is_shared_by_every_strength_and_follows_the_part_of_the_file()
    {
        var file = Path.Combine(Path.GetTempPath(), $"claude-vfx-{Guid.NewGuid():N}.bin");
        File.WriteAllText(file, "x");
        try
        {
            var a = VideoClip(new VideoEdit { Stabilize = StabilizeLevel.Soft }) with { Source = file };
            var b = a with { Video = a.Video! with { Stabilize = StabilizeLevel.Strong } };
            Assert.Equal(VideoFx.StabilizeFilePath(a, false, "/c"), VideoFx.StabilizeFilePath(b, false, "/c"));
            Assert.NotEqual(VideoFx.StabilizeFilePath(a, false, "/c"), VideoFx.StabilizeFilePath(a with { In = 5 }, false, "/c"));
            Assert.NotEqual(VideoFx.StabilizeFilePath(a, false, "/c"), VideoFx.StabilizeFilePath(a, true, "/c"));
            Assert.NotEqual(VideoFx.StabilizeFilePath(a, false, "/c"), VideoFx.StabilizeFilePath(a with { Duration = 20 }, false, "/c"));
            // A small trim reuses the analysis (lengths are rounded up to 5 s).
            Assert.Equal(VideoFx.StabilizeFilePath(a, false, "/c"), VideoFx.StabilizeFilePath(a with { Duration = 5.5 }, false, "/c"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    // ---- source time, freeze and the flat fields of lot 6d ----

    [Fact]
    public void The_source_time_of_a_moment_follows_speed_direction_and_freeze()
    {
        Assert.Equal(2 + 3, VideoFx.SourceTimeAt(VideoClip(), 3), 6);
        Assert.Equal(2 + 6, VideoFx.SourceTimeAt(VideoClip(new VideoEdit { Speed = 2 }), 3), 6);
        Assert.Equal(2 + 3, VideoFx.SourceTimeAt(VideoClip(new VideoEdit { Reverse = true }), 3), 6);
        Assert.Equal(2 + 5, VideoFx.SourceTimeAt(VideoClip(new VideoEdit { Reverse = true }), 1), 6);
        Assert.Equal(2, VideoFx.SourceTimeAt(VideoClip(new VideoEdit { Freeze = true }), 4), 6);
    }

    [Fact]
    public void A_frozen_scene_shows_one_frame_and_drops_sound_stabiliser_and_reverse()
    {
        var clip = VideoClip(new VideoEdit { Freeze = true, Reverse = true, Stabilize = StabilizeLevel.Strong });
        var filter = VideoNormalizer.BuildFilter(clip, Out720, new VideoPrep(false, "/c/a.trf"));
        Assert.Contains("trim=end_frame=1,setpts=PTS-STARTPTS,fps=25/1", filter, StringComparison.Ordinal);
        Assert.Contains("tpad=stop=-1", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("vidstab", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("reverse", filter, StringComparison.Ordinal);
        Assert.Equal(0, VideoFx.SourceRate(clip));
        Assert.Equal(new[] { "-ss", "2.000", "-t", "1.000", "-i", "/media/v.mp4" }, VideoFx.InputArgs(clip, 50, new Fps(25, 1)));
    }

    [Fact]
    public void The_flat_fields_of_older_projects_read_through_and_move_into_the_video_edit()
    {
        var legacy = VideoClip() with { Speed = 0.5, Stabilize = true, Freeze = false };
        var edit = VideoFx.EditOf(legacy);
        Assert.Equal(0.5, edit.Speed);
        Assert.Equal(StabilizeLevel.Normal, edit.Stabilize);
        Assert.True(VideoFx.IsEdited(legacy));
        Assert.Contains("minterpolate", VideoNormalizer.BuildFilter(legacy, Out720), StringComparison.Ordinal);
        var migrated = VideoFx.Migrated(legacy);
        Assert.Null(migrated.Speed);
        Assert.Null(migrated.Stabilize);
        Assert.Null(migrated.Freeze);
        Assert.Equal(edit, migrated.Video);
        Assert.Same(migrated, VideoFx.Migrated(migrated));
        // Normalising a project does the move for every clip, and a speed of 1 leaves nothing behind.
        var project = TestData.Project(5);
        var film = project.Films[0];
        var first = film.Tracks.Visual.First(c => c.Kind == ClipKind.Video) with { Speed = 2, Freeze = true };
        var old = film with { Tracks = film.Tracks with { Visual = film.Tracks.Visual.Select(c => c.Id == first.Id ? first : c.Kind == ClipKind.Video ? c with { Speed = 1.0 } : c).ToList() } };
        var clean = ProjectEditor.Normalize(project with { Films = new List<Film> { old } }, null, null, null).Films[0].Tracks.Visual;
        Assert.All(clean, c => Assert.True(c.Speed is null && c.Stabilize is null && c.Freeze is null));
        Assert.True(clean.First(c => c.Id == first.Id).Video!.Freeze);
        Assert.All(clean.Where(c => c.Kind == ClipKind.Video && c.Id != first.Id), c => Assert.Null(c.Video));
    }

    // ---- speed ramps ----

    private static readonly List<SpeedKey> Centre = new() { new(0, 1), new(0.4, 0.25), new(0.6, 0.25), new(1, 1) };

    [Fact]
    public void A_ramp_is_cleaned_before_use()
    {
        var messy = new VideoEdit { Ramp = new List<SpeedKey> { new(0.8, 99), new(0.2, 0.01), new(0.2005, 2) } };
        var keys = VideoFx.RampOf(messy)!;
        Assert.Equal(0, keys[0].At);
        Assert.Equal(1, keys[^1].At);
        Assert.All(keys, k => Assert.InRange(k.Speed, VideoEdit.MinSpeed, VideoEdit.MaxSpeed));
        Assert.True(keys.Zip(keys.Skip(1)).All(p => p.Second.At > p.First.At));
        Assert.Null(VideoFx.RampOf(new VideoEdit { Ramp = new List<SpeedKey> { new(0, 2) } }));
        Assert.Null(VideoFx.RampOf(new VideoEdit { Ramp = Centre, Freeze = true }));
    }

    [Fact]
    public void The_speed_curve_is_linear_between_keys_and_its_area_is_the_source_it_uses()
    {
        var keys = VideoFx.RampOf(new VideoEdit { Ramp = new List<SpeedKey> { new(0, 1), new(1, 3) } })!;
        Assert.Equal(2, VideoFx.RampSpeedAt(keys, 0.5), 6);
        Assert.Equal(2, VideoFx.MeanSpeed(keys), 6);
        Assert.Equal(0.75, VideoFx.RampIntegral(keys, 0.5), 6);
        var centre = VideoFx.RampOf(new VideoEdit { Ramp = Centre })!;
        // 0.4 s going from 1x to 0.25x, 0.2 held at 0.25x, 0.4 coming back: 0.25 + 0.05 + 0.25 of the scene
        Assert.Equal((0.4 * 0.625 * 2) + (0.2 * 0.25), VideoFx.MeanSpeed(centre), 6);
    }

    [Fact]
    public void A_scene_with_a_ramp_consumes_its_mean_speed_and_follows_the_curve_in_time()
    {
        var clip = VideoClip(new VideoEdit { Ramp = new List<SpeedKey> { new(0, 1), new(1, 3) } }, duration: 4);
        Assert.Equal(2, VideoFx.SpeedOf(clip), 6);
        Assert.Equal(2 + 8, VideoFx.SourceTimeAt(clip, 4), 6);
        Assert.Equal(2 + (4 * 0.75), VideoFx.SourceTimeAt(clip, 2), 6);
        var back = clip with { Video = clip.Video! with { Reverse = true } };
        Assert.Equal(2 + 8, VideoFx.SourceTimeAt(back, 0), 6);
        Assert.Equal(2, VideoFx.SourceTimeAt(back, 4), 6);
        Assert.Equal(2 + (4 * 0.75), VideoFx.SourceTimeAt(back, 2), 6);
        Assert.Equal(new[] { "-ss", "2.000", "-t", "9.000", "-i", "/media/v.mp4" }, VideoFx.InputArgs(clip, 100, new Fps(25, 1)));
    }

    [Fact]
    public void The_ramp_filter_remaps_the_frames_and_interpolates_only_when_it_slows_down()
    {
        var fast = VideoClip(new VideoEdit { Ramp = new List<SpeedKey> { new(0, 1), new(1, 4) } }, duration: 4);
        var filter = VideoNormalizer.BuildFilter(fast, Out720);
        Assert.Contains("setpts='(if(lt(((PTS-STARTPTS)*TB),", filter, StringComparison.Ordinal);
        Assert.Contains(")/TB',fps=25/1,scale=", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("minterpolate", filter, StringComparison.Ordinal);
        var slow = VideoClip(new VideoEdit { Ramp = Centre, SlowQuality = SlowMotionQuality.Flow }, duration: 4);
        var slowFilter = VideoNormalizer.BuildFilter(slow, Out720);
        Assert.True(slowFilter.IndexOf("scale=", StringComparison.Ordinal) < slowFilter.IndexOf("setpts=", StringComparison.Ordinal));
        Assert.Contains("minterpolate=fps=25/1:mi_mode=mci", slowFilter, StringComparison.Ordinal);
        // Same expression for preview and export sizes (the picture is what changes, not the timing).
        var other = new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) };
        var expr = (string f) => f[f.IndexOf("setpts='", StringComparison.Ordinal)..(f.IndexOf("/TB'", StringComparison.Ordinal) + 4)];
        Assert.Equal(expr(slowFilter), expr(VideoNormalizer.BuildFilter(slow, other)));
        Assert.Contains(",reverse,", VideoNormalizer.BuildFilter(fast with { Video = fast.Video! with { Reverse = true } }, Out720), StringComparison.Ordinal);
    }

    [Fact]
    public void The_ramp_remaps_time_to_the_total_length_of_the_scene()
    {
        // At the end of the source window the timeline time is the whole duration: evaluate the expression piece by piece.
        var keys = VideoFx.RampOf(new VideoEdit { Ramp = Centre })!;
        var expr = VideoFx.RampSetpts(keys, 5);
        Assert.StartsWith("setpts='(", expr, StringComparison.Ordinal);
        var window = 5 * VideoFx.MeanSpeed(keys);
        Assert.True(window > 0 && window < 5);
        // 12 pieces: 11 conditions
        Assert.Equal(11, expr.Split("if(lt(").Length - 1);
    }

    [Fact]
    public void A_ramped_scene_has_no_original_sound_and_the_ramp_travels_in_json()
    {
        Assert.Null(VideoFx.AudioFilter(VideoClip(new VideoEdit { Ramp = Centre })));
        var json = ProjectJson.Serialize(VideoClip(new VideoEdit { Ramp = Centre }));
        Assert.Contains("\"ramp\": [", json, StringComparison.Ordinal);
        Assert.Contains("\"at\": 0.4", json, StringComparison.Ordinal);
        var back = ProjectJson.Deserialize<Clip>(json).Video!.Ramp!;
        Assert.Equal(4, back.Count);
        Assert.Equal(0.25, back[1].Speed);
        Assert.True(VideoFx.IsEdited(VideoClip(new VideoEdit { Ramp = Centre })));
    }

    [Fact]
    public async Task A_ramped_scene_is_normalised_to_exactly_the_frames_it_needs_and_the_picture_follows_the_curve()
    {
        var dir = Path.Combine(Path.GetTempPath(), "claude-ramp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "src.mp4");
            // A counter that grows with time: the pixel value says which source second is on screen.
            await Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "color=c=black:s=160x90:r=25:d=10,format=yuv420p,geq=lum='255*T/10':cb=128:cr=128", "-c:v", "libx264", "-pix_fmt", "yuv420p", source });
            var clip = VideoClip(new VideoEdit { Ramp = new List<SpeedKey> { new(0, 1), new(1, 3) } }, @in: 0, duration: 3) with { Source = source, SourceWidth = 160, SourceHeight = 90, Fit = FitMode.ContainBlur, HasAudio = false };
            var output = new OutputSettings { Width = 160, Height = 90, Fps = new Fps(25, 1) };
            var asset = await VideoNormalizer.NormalizeAsync(clip, output, 75, dir);
            var probe = await Processing.ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-count_frames", "-select_streams", "v:0", "-show_entries", "stream=nb_read_frames", "-of", "csv=p=0", asset.Path });
            Assert.Equal(75, int.Parse(probe.StdOut.Trim().TrimEnd(',')));
            // brightness at the first, middle and last frame follows the source second: 0, 3 * 0.75 = 2.25 and 3 * 2 = 6 s of 10
            double Luma(int frame)
            {
                var r = Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-i", asset.Path, "-vf", $"select=eq(n\\,{frame}),signalstats,metadata=mode=print:key=lavfi.signalstats.YAVG:file=-", "-frames:v", "1", "-f", "null", "-" }).GetAwaiter().GetResult();
                var line = r.StdOut.Split('\n').First(l => l.Contains("YAVG=", StringComparison.Ordinal));
                return double.Parse(line[(line.IndexOf('=', StringComparison.Ordinal) + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            }

            var mid = Luma(37);
            var end = Luma(74);
            Assert.InRange(end, 255 * 0.5, 255 * 0.7);
            Assert.InRange(mid, 255 * 0.15, 255 * 0.32);
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }

    [Fact]
    public void Video_edits_survive_the_project_json_and_default_ones_are_not_written()
    {
        var clip = VideoClip(new VideoEdit { Speed = 0.5, Stabilize = StabilizeLevel.Strong, SlowQuality = SlowMotionQuality.Flow, Rotate = 90 });
        var json = ProjectJson.Serialize(clip);
        Assert.Contains("\"stabilize\": \"strong\"", json, StringComparison.Ordinal);
        Assert.Contains("\"slowQuality\": \"flow\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("isDefault", json, StringComparison.Ordinal);
        Assert.Equal(clip.Video, ProjectJson.Deserialize<Clip>(json).Video);
        Assert.DoesNotContain("\"video\": {", ProjectJson.Serialize(VideoClip()), StringComparison.Ordinal);
    }
}
