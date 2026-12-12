using System.Numerics;
using System.Text.Json;
using Muninn.Analysis.Contract;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Grouping;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Music;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Quality;
using Xunit;

namespace Muninn.Analysis.Tests;

internal static class Synth
{
    public static RgbImage Checker(int w, int h, int cell)
    {
        var d = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var v = ((x / cell + y / cell) % 2 == 0) ? (byte)40 : (byte)215;
                var o = (y * w + x) * 3;
                d[o] = d[o + 1] = d[o + 2] = v;
            }
        }

        return new RgbImage(w, h, d);
    }

    public static RgbImage Blur(RgbImage src, int passes)
    {
        var cur = src.Data.Select(b => (float)b).ToArray();
        var w = src.Width;
        var h = src.Height;
        for (var p = 0; p < passes * 3; p++)
        {
            var tmp = new float[cur.Length];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        float s = 0;
                        for (var k = -3; k <= 3; k++)
                        {
                            s += cur[(y * w + Math.Clamp(x + k, 0, w - 1)) * 3 + c];
                        }

                        tmp[(y * w + x) * 3 + c] = s / 7;
                    }
                }
            }

            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        float s = 0;
                        for (var k = -3; k <= 3; k++)
                        {
                            s += tmp[(Math.Clamp(y + k, 0, h - 1) * w + x) * 3 + c];
                        }

                        cur[(y * w + x) * 3 + c] = s / 7;
                    }
                }
            }
        }

        return new RgbImage(w, h, cur.Select(v => (byte)Math.Clamp(v + 0.5f, 0, 255)).ToArray());
    }

    public static RgbImage Gradient(int w, int h, double scale = 1.0, double offset = 0)
    {
        var d = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var v = (byte)Math.Clamp(((double)x / w * 255 * scale) + offset + Math.Sin(y * 0.2) * 8, 0, 255);
                var o = (y * w + x) * 3;
                d[o] = d[o + 1] = d[o + 2] = v;
            }
        }

        return new RgbImage(w, h, d);
    }

    public static RgbImage Noisy(RgbImage src, double sigma, int seed = 1)
    {
        var rng = new Random(seed);
        var d = (byte[])src.Data.Clone();
        for (var i = 0; i < d.Length; i += 3)
        {
            var g = (rng.NextDouble() + rng.NextDouble() + rng.NextDouble() - 1.5) * 2 * sigma;
            for (var c = 0; c < 3; c++)
            {
                d[i + c] = (byte)Math.Clamp(d[i + c] + g, 0, 255);
            }
        }

        return new RgbImage(src.Width, src.Height, d);
    }

    public static RgbImage Flat(int w, int h, byte v)
    {
        var d = new byte[w * h * 3];
        Array.Fill(d, v);
        return new RgbImage(w, h, d);
    }
}

public class QualityTests
{
    [Fact]
    public void Sharp_image_scores_higher_than_blurred()
    {
        var sharp = QualityAnalyzer.Analyze(Synth.Checker(600, 400, 4));
        var blurred = QualityAnalyzer.Analyze(Synth.Blur(Synth.Checker(600, 400, 4), 2));
        Assert.True(sharp.Sharpness > blurred.Sharpness + 0.3, $"{sharp.Sharpness} vs {blurred.Sharpness}");
        Assert.True(blurred.Sharpness < Selection.BlurryBelow);
    }

    [Fact]
    public void Sharpness_is_comparable_across_resolutions()
    {
        var small = QualityAnalyzer.Analyze(Synth.Checker(800, 600, 8));
        var big = QualityAnalyzer.Analyze(Synth.Checker(3200, 2400, 32));
        Assert.InRange(Math.Abs(small.Sharpness - big.Sharpness), 0, 0.15);
    }

    [Fact]
    public void Exposure_detects_black_and_blown_images()
    {
        Assert.True(QualityAnalyzer.Analyze(Synth.Flat(300, 200, 2)).ExposureScore < 0.2);
        Assert.True(QualityAnalyzer.Analyze(Synth.Flat(300, 200, 254)).ExposureScore < 0.2);
        var good = QualityAnalyzer.Analyze(Synth.Gradient(300, 200));
        Assert.True(good.ExposureScore > 0.7, good.ExposureScore.ToString());
        Assert.InRange(good.ClippedDark, 0, 0.1);
    }

    [Fact]
    public void Noise_estimate_grows_with_sigma()
    {
        var baseImage = Synth.Gradient(640, 480);
        var clean = QualityAnalyzer.Analyze(baseImage);
        var noisy = QualityAnalyzer.Analyze(Synth.Noisy(baseImage, 8));
        Assert.True(noisy.NoiseSigma > clean.NoiseSigma + 1.5, $"{noisy.NoiseSigma} vs {clean.NoiseSigma}");
        Assert.True(noisy.Noise > clean.Noise);
    }

    [Fact]
    public void Composite_rewards_quality()
    {
        Assert.True(Selection.Composite(0.9, 6.5, 0.95, 0.05) > Selection.Composite(0.3, 4.0, 0.5, 0.5));
    }
}

public class HashTests
{
    [Fact]
    public void Resized_and_brightened_copies_have_close_hashes()
    {
        var a = Synth.Gradient(512, 384);
        a = Synth.Noisy(a, 3);
        var small = a.ResizeArea(200, 150);
        Assert.True(PerceptualHash.Hamming(PerceptualHash.PHash(a), PerceptualHash.PHash(small)) <= 6);
        Assert.True(PerceptualHash.Hamming(PerceptualHash.DHash(a), PerceptualHash.DHash(small)) <= 8);
    }

    [Fact]
    public void Different_images_have_far_hashes()
    {
        var a = Synth.Checker(256, 256, 16);
        var b = Synth.Gradient(256, 256);
        Assert.True(PerceptualHash.Hamming(PerceptualHash.PHash(a), PerceptualHash.PHash(b)) > 12);
    }
}

public class GroupingTests
{
    private static float[] Unit(params float[] v)
    {
        double n = Math.Sqrt(v.Sum(x => x * x));
        return v.Select(x => (float)(x / n)).ToArray();
    }

    private static DupItem Item(string id, ulong ph, float[] emb, double seconds)
        => new(id, ph, ph, emb, new DateTimeOffset(2025, 8, 1, 10, 0, 0, TimeSpan.Zero).AddSeconds(seconds));

    [Fact]
    public void Groups_near_duplicates_and_keeps_different_photos_apart()
    {
        var a = Unit(1, 0.05f, 0);
        var a2 = Unit(1, 0.1f, 0);
        var b = Unit(0, 1, 0.1f);
        var c = Unit(0, 0, 1);
        var items = new[]
        {
            Item("a", 0xF0F0F0F0F0F0F0F0UL, a, 0),
            Item("a-copy", 0xF0F0F0F0F0F0F0F1UL, a2, 5000),
            Item("b", 0x0F0F0F0F0F0F0F0FUL, b, 100),
            Item("c", 0xAAAAAAAAAAAAAAAAUL, c, 200),
        };
        var groups = DuplicateGrouper.Group(items);
        Assert.Single(groups);
        Assert.Equal(new[] { 0, 1 }, groups[0].Members.OrderBy(i => i));
    }

    [Fact]
    public void Burst_is_detected_by_time_and_clip_even_with_different_hashes()
    {
        var items = new[]
        {
            Item("1", 0x00000000FFFFFFFFUL, Unit(1, 0.2f, 0), 0),
            Item("2", 0x0000FFFF0000FFFFUL, Unit(1, 0.3f, 0), 1),
            Item("3", 0xFFFF0000FFFF0000UL, Unit(1, 0.25f, 0.05f), 2),
            Item("x", 0x5555555555555555UL, Unit(0, 1, 0), 2),
        };
        var groups = DuplicateGrouper.Group(items);
        Assert.Single(groups);
        Assert.Equal("burst", groups[0].Kind);
        Assert.Equal(3, groups[0].Members.Count);
    }

    [Fact]
    public void Similar_scene_far_apart_in_time_is_not_merged()
    {
        var items = new[]
        {
            Item("1", 0x00000000FFFFFFFFUL, Unit(1, 0.45f, 0), 0),
            Item("2", 0x0000FFFF0000FFFFUL, Unit(1, 0.5f, 0), 86400),
        };
        Assert.Empty(DuplicateGrouper.Group(items));
    }

    [Fact]
    public void Group_score_prefers_open_eyes_and_uncut_faces()
    {
        PhotoEntry Photo(string id, bool closed, bool cut) => new()
        {
            Id = id, Quality = 0.7, Width = 4000, Height = 3000,
            Faces = new() { new FaceDto { EyesClosed = closed, CutOff = cut } },
        };
        Assert.True(Selection.GroupScore(Photo("ok", false, false)) > Selection.GroupScore(Photo("closed", true, false)));
        Assert.True(Selection.GroupScore(Photo("ok", false, false)) > Selection.GroupScore(Photo("cut", false, true)));
    }

    [Fact]
    public void Decide_excludes_losers_blurry_and_screenshots_with_reasons()
    {
        var best = new PhotoEntry { Id = "a", Path = "/x/a.jpg", Quality = 0.8, Sharpness = 0.9, Exposure = new ExposureDto { Score = 0.9 } };
        var loser = new PhotoEntry { Id = "b", Path = "/x/b.jpg", Quality = 0.5, Sharpness = 0.9, Exposure = new ExposureDto { Score = 0.9 } };
        var blurry = new PhotoEntry { Id = "c", Path = "/x/c.jpg", Sharpness = 0.1, Exposure = new ExposureDto { Score = 0.9 } };
        var shot = new PhotoEntry
        {
            Id = "d", Path = "/x/d.jpg", Sharpness = 0.9, Exposure = new ExposureDto { Score = 0.9 },
            Tags = new() { new TagScore { Label = "screenshot", Score = 0.8 } },
        };
        var group = new GroupDto { Id = "g1", Kind = "burst", MediaIds = new() { "a", "b" }, BestId = "a" };
        Selection.Decide(new[] { best, loser, blurry, shot }, new[] { group });
        Assert.True(best.Include);
        Assert.False(loser.Include);
        Assert.Contains(loser.Reasons, r => r.Contains("burst of a.jpg"));
        Assert.False(blurry.Include);
        Assert.Contains(blurry.Reasons, r => r.Contains("blurry"));
        Assert.False(shot.Include);
        Assert.Contains(shot.Reasons, r => r.Contains("screenshot"));
    }
}

public class FaceTests
{
    [Fact]
    public void Clustering_separates_identities()
    {
        var rng = new Random(3);
        float[] Person(int seed, int dim = 128)
        {
            var r = new Random(seed);
            return Enumerable.Range(0, dim).Select(_ => (float)(r.NextDouble() - 0.5)).ToArray();
        }

        float[] Perturb(float[] c)
        {
            var v = c.Select(x => x + (float)(rng.NextDouble() - 0.5) * 0.15f).ToArray();
            var n = (float)Math.Sqrt(v.Sum(x => x * x));
            return v.Select(x => x / n).ToArray();
        }

        var p1 = Person(1);
        var p2 = Person(2);
        var embeddings = new List<float[]>();
        for (var i = 0; i < 6; i++)
        {
            embeddings.Add(Perturb(p1));
        }

        for (var i = 0; i < 4; i++)
        {
            embeddings.Add(Perturb(p2));
        }

        var labels = FaceClustering.Cluster(embeddings);
        Assert.Equal(2, labels.Distinct().Count());
        Assert.Single(labels.Take(6).Distinct());
        Assert.Single(labels.Skip(6).Distinct());
        Assert.Equal(0, labels[0]); // largest cluster first
    }

    [Fact]
    public void Cut_off_flag_triggers_only_when_face_leaves_the_frame()
    {
        Assert.False(FaceService.IsCutOff(new DetectedFace { X = 0.3f, Y = 0.2f, W = 0.2f, H = 0.3f }));
        Assert.True(FaceService.IsCutOff(new DetectedFace { X = -0.1f, Y = 0.2f, W = 0.2f, H = 0.3f }));
        Assert.True(FaceService.IsCutOff(new DetectedFace { X = 0.9f, Y = 0.2f, W = 0.2f, H = 0.3f }));
    }

    [Fact]
    public void Focus_region_contains_faces_with_margin()
    {
        var img = Synth.Flat(400, 300, 120);
        var face = new DetectedFace { X = 0.4f, Y = 0.3f, W = 0.1f, H = 0.15f, Score = 0.95f };
        var r = FocusRegionEstimator.Estimate(img, new[] { face });
        Assert.Equal("faces", r.Source);
        Assert.True(r.X <= 0.4 && r.Y <= 0.3 && r.X + r.W >= 0.5 && r.Y + r.H >= 0.45);
        Assert.InRange(r.X, 0, 1);
        Assert.InRange(r.X + r.W, 0, 1.0001);
    }

    [Fact]
    public void Focus_region_follows_a_salient_blob_without_faces()
    {
        var img = Synth.Flat(400, 300, 110);
        var d = img.Data;
        for (var y = 180; y < 260; y++)
        {
            for (var x = 280; x < 360; x++)
            {
                var o = (y * 400 + x) * 3;
                d[o] = 230;
                d[o + 1] = 40;
                d[o + 2] = 40;
            }
        }

        var r = FocusRegionEstimator.Estimate(img, Array.Empty<DetectedFace>());
        Assert.Equal("saliency", r.Source);
        var cx = r.X + r.W / 2;
        var cy = r.Y + r.H / 2;
        Assert.True(cx > 0.6, cx.ToString());
        Assert.True(cy > 0.55, cy.ToString());
    }

    [Fact]
    public void Eye_openness_is_low_for_flat_patch_and_high_for_dark_iris_on_bright_sclera()
    {
        var closed = Synth.Flat(112, 112, 150);
        Assert.True(FaceService.EyeOpenness(closed) < FaceService.EyeClosedThreshold);

        var open = Synth.Flat(112, 112, 150);
        foreach (var (cx, cy) in new[] { (38, 52), (73, 52) })
        {
            for (var y = cy - 5; y <= cy + 5; y++)
            {
                for (var x = cx - 9; x <= cx + 9; x++)
                {
                    var iris = Math.Abs(x - cx) <= 3;
                    var v = iris ? (byte)30 : (byte)235;
                    var o = (y * 112 + x) * 3;
                    open.Data[o] = open.Data[o + 1] = open.Data[o + 2] = v;
                }
            }
        }

        Assert.True(FaceService.EyeOpenness(open) > 0.8);
    }
}

public class GeoAndChapterTests
{
    [Fact]
    public void Haversine_madrid_barcelona()
    {
        Assert.InRange(Geo.HaversineKm(40.4168, -3.7038, 41.3874, 2.1686), 500, 510);
    }

    [Fact]
    public void Dbscan_finds_two_places_and_noise()
    {
        var pts = new List<(double, double)>
        {
            (43.36, -5.85), (43.361, -5.851), (43.362, -5.849),
            (40.41, -3.70), (40.411, -3.701),
            (10.0, 10.0),
        };
        var labels = Geo.Dbscan(pts, 3, 2);
        Assert.Equal(labels[0], labels[2]);
        Assert.Equal(labels[3], labels[4]);
        Assert.NotEqual(labels[0], labels[3]);
        Assert.Equal(-1, labels[5]);
    }

    [Fact]
    public void Chapters_split_on_gaps_and_days_and_places()
    {
        var t0 = new DateTimeOffset(2025, 8, 10, 10, 0, 0, TimeSpan.Zero);
        var tags = new[] { new TagScore { Label = "beach", LabelEs = "playa", Score = 0.8 } };
        var items = new List<ChapterPlanner.Item>
        {
            new("1", t0, null, tags, null),
            new("2", t0.AddMinutes(20), null, tags, null),
            new("3", t0.AddMinutes(50), null, tags, null),
            new("4", t0.AddHours(30), null, tags, null),   // next day
            new("5", t0.AddHours(30.2), null, tags, null),
            new("6", t0.AddHours(60), null, tags, "place2", true, "Gijón"),
            new("7", t0.AddHours(60.1), null, tags, "place2", true, "Gijón"),
        };
        var chapters = ChapterPlanner.Plan(items);
        Assert.Equal(3, chapters.Count);
        Assert.Equal(3, chapters[0].MediaIds.Count);
        // named like the captions: town and dates in words; the tag only when neither is known
        Assert.Equal("10 de agosto de 2025", chapters[0].Title);
        Assert.Equal("Gijón · 12 de agosto de 2025", chapters[2].Title);
        Assert.All(chapters, c => Assert.DoesNotContain("Playa", c.Title));
        Assert.All(chapters, c => Assert.DoesNotContain("lugar", c.Title));
    }

    [Fact]
    public void Chapters_without_a_town_name_never_say_lugar()
    {
        var t0 = new DateTimeOffset(2025, 8, 10, 10, 0, 0, TimeSpan.Zero);
        var tags = new[] { new TagScore { Label = "beach", LabelEs = "playa", Score = 0.8 } };
        var chapters = ChapterPlanner.Plan(new List<ChapterPlanner.Item> { new("1", t0, null, tags, "place1"), new("2", t0.AddMinutes(5), null, tags, "place1") });
        Assert.DoesNotContain("lugar", chapters[0].Title);
    }

    [Fact]
    public void Chapter_titles_never_use_mtime_dates()
    {
        var t0 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var tags = new[] { new TagScore { Label = "beach", LabelEs = "playa", Score = 0.8 } };
        var chapters = ChapterPlanner.Plan(new List<ChapterPlanner.Item> { new("1", t0, null, tags, null, false), new("2", t0.AddMinutes(5), null, tags, null, false) });
        Assert.Single(chapters);
        Assert.Equal("Playa", chapters[0].Title);
        Assert.DoesNotContain("2026", chapters[0].Title);
    }

    [Fact]
    public void TakenAtSource_round_trips_in_contract_json()
    {
        var photo = new PhotoEntry { Id = "p1", TakenAt = new DateTimeOffset(2021, 6, 13, 0, 0, 0, TimeSpan.Zero), TakenAtSource = "exif" };
        var json = System.Text.Json.JsonSerializer.Serialize(photo, AnalysisJson.Options);
        Assert.Contains("\"takenAtSource\": \"exif\"", json);
        Assert.Equal("exif", System.Text.Json.JsonSerializer.Deserialize<PhotoEntry>(json, AnalysisJson.Options)!.TakenAtSource);
        var video = new VideoEntry { Id = "v1", TakenAtSource = "mtime" };
        Assert.Equal("mtime", System.Text.Json.JsonSerializer.Deserialize<VideoEntry>(System.Text.Json.JsonSerializer.Serialize(video, AnalysisJson.Options), AnalysisJson.Options)!.TakenAtSource);
    }
}

public class MusicTests
{
    [Fact]
    public void Fft_matches_naive_dft()
    {
        var rng = new Random(5);
        var x = Enumerable.Range(0, 64).Select(_ => new Complex(rng.NextDouble(), 0)).ToArray();
        var y = (Complex[])x.Clone();
        MelSpectrogram.Fft(y);
        for (var k = 0; k < 64; k++)
        {
            Complex s = 0;
            for (var n = 0; n < 64; n++)
            {
                s += x[n] * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * n / 64);
            }

            Assert.True((s - y[k]).Magnitude < 1e-9);
        }
    }

    [Fact]
    public void Peaks_are_local_maxima_above_zero_and_adjacent_peaks_are_averaged()
    {
        var logits = new float[40];
        Array.Fill(logits, -5f);
        logits[10] = 3;
        logits[11] = 3; // plateau of two equal frames
        logits[25] = 1;
        logits[30] = -1; // below threshold
        var peaks = BeatPostProcessor.PickPeaks(logits);
        Assert.Equal(new[] { 10, 11, 25 }, peaks);
        var dedup = BeatPostProcessor.Deduplicate(peaks);
        Assert.Equal(new[] { 10.5, 25.0 }, dedup);
    }

    [Fact]
    public void Downbeats_snap_to_nearest_beat()
    {
        var beat = new float[200];
        var down = new float[200];
        Array.Fill(beat, -5f);
        Array.Fill(down, -5f);
        foreach (var f in new[] { 20, 45, 70, 95 })
        {
            beat[f] = 4;
        }

        down[46] = 2; // 1 frame off
        var (beats, downbeats) = BeatPostProcessor.Process(beat, down);
        Assert.Equal(4, beats.Length);
        Assert.Equal(new[] { 0.9 }, downbeats);
    }

    [Fact]
    public void Bpm_from_regular_beats()
    {
        var beats = Enumerable.Range(0, 40).Select(i => i * 0.5).ToArray();
        Assert.Equal(120, MusicAnalyzer.EstimateBpm(beats), 1);
    }

    [Fact]
    public void Energy_curve_is_normalised_per_half_second()
    {
        var sr = 22050;
        var audio = new float[sr * 4];
        for (var i = 0; i < audio.Length; i++)
        {
            var amp = i < sr * 2 ? 0.1f : 0.5f;
            audio[i] = amp * (float)Math.Sin(2 * Math.PI * 440 * i / sr);
        }

        var curve = MusicAnalyzer.EnergyCurve(audio, sr);
        Assert.Equal(8, curve.Count);
        Assert.Equal(0.5, curve[1].T);
        Assert.True(curve[0].V < 0.4 && curve[7].V > 0.95);
        Assert.All(curve, p => Assert.InRange(p.V, 0, 1));
    }

    [Fact]
    public void Beat_json_matches_the_director_contract()
    {
        var a = new BeatAnalysis
        {
            File = "/x/song.mp3", Duration = 10.5, Bpm = 120,
            Beats = new() { 0.5, 1 }, Downbeats = new() { 0.5 },
            Energy = new() { new EnergyPoint { T = 0, V = 0.2 } },
        };
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(a, AnalysisJson.Options));
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "version", "file", "duration", "bpm", "beats", "downbeats", "energy" }, names);
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        var e = doc.RootElement.GetProperty("energy")[0];
        Assert.Equal(new[] { "t", "v" }, e.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void Analysis_json_uses_camel_case_and_version_1()
    {
        var doc = new AnalysisDocument();
        doc.Photos.Add(new PhotoEntry { Id = "p1", Path = "/a.jpg", Hash = "abc", Width = 10, Height = 5, Gps = new Gps { Lat = 1, Lon = 2 } });
        var json = JsonSerializer.Serialize(doc, AnalysisJson.Options);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(1, parsed.RootElement.GetProperty("version").GetInt32());
        var p = parsed.RootElement.GetProperty("photos")[0];
        foreach (var key in new[] { "path", "hash", "width", "height", "takenAt", "gps", "sharpness", "exposure", "noise", "aesthetic", "tags", "faces", "focusRegion", "duplicateGroupId", "isBestInGroup", "include", "reasons" })
        {
            if (key is "takenAt" or "focusRegion" or "duplicateGroupId")
            {
                continue; // nullable: omitted when null
            }

            Assert.True(p.TryGetProperty(key, out _), key);
        }

        Assert.True(parsed.RootElement.TryGetProperty("suggestedChapters", out _));
        Assert.True(parsed.RootElement.TryGetProperty("people", out _));
        Assert.True(parsed.RootElement.TryGetProperty("groups", out _));
    }
}
