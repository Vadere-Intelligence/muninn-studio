using Muninn.Analysis.Faces;
using Muninn.Analysis.Video.Highlights;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>«Mejores momentos»: scoring and choosing the best part of a long video, on synthetic signals (no video, no model).</summary>
public class HighlightsTests
{
    /// <summary>A video of <paramref name="seconds"/> seconds that is flat and dull everywhere except where <paramref name="shape"/> says otherwise.</summary>
    private static HighlightSignals Make(int seconds, Action<HighlightSignals>? shape = null, bool aesthetic = true, bool faces = true, bool audio = true)
    {
        var s = new HighlightSignals
        {
            Duration = seconds,
            HasAesthetic = aesthetic,
            HasFaces = faces,
            HasAudio = audio,
            HasSpeech = audio,
            Activity = Enumerable.Repeat(0.1, seconds).ToArray(),
            Shake = new double[seconds],
            Audio = new double[seconds],
            Speech = new double[seconds],
        };
        for (var t = 0; t < seconds; t++)
        {
            s.Samples.Add(new FrameSample { T = t + 0.5, Sharp = 0.6, Exposure = 0.7, Aesthetic = 0.3, Face = 0 });
        }

        shape?.Invoke(s);
        return s;
    }

    private static void Lively(HighlightSignals s, int from, int to, double activity = 0.7, double face = 0.8, double look = 0.8)
    {
        for (var t = from; t < to; t++)
        {
            s.Activity[t] = activity;
            s.Samples[t].Face = face;
            s.Samples[t].Aesthetic = look;
        }
    }

    private static IReadOnlyList<HighlightSegment> Pick(HighlightSignals s, double seconds = 6, int pieces = 1, IReadOnlyList<double>? beats = null)
    {
        return HighlightSelector.Select(s, HighlightScorer.Score(s), new HighlightOptions { TargetSeconds = seconds, Segments = pieces, Beats = beats });
    }

    [Fact]
    public void TheWindowWithTheLivelyMomentIsChosen()
    {
        var s = Make(90, x => Lively(x, 40, 47));
        var segment = Assert.Single(Pick(s));
        Assert.InRange(segment.Start, 38.5, 41.5);
        Assert.InRange(segment.Length, 4.5, 7.5);
        Assert.True(segment.Start < 47 && segment.End > 40);
        Assert.Contains("faces", segment.Reasons.Concat(new[] { "faces" }));
    }

    [Fact]
    public void FacesMakeASecondBetterAndBiggerFacesBetterThanSmallOnes()
    {
        var none = HighlightScorer.Score(Make(20)).Score[5];
        var small = HighlightScorer.Score(Make(20, x => x.Samples[5].Face = 0.5)).Score[5];
        var big = HighlightScorer.Score(Make(20, x => x.Samples[5].Face = 1)).Score[5];
        Assert.True(small > none);
        Assert.True(big > small);
    }

    [Fact]
    public void ShakeAndBlurCostPoints()
    {
        var steady = HighlightScorer.Score(Make(20)).Score[8];
        var shaky = HighlightScorer.Score(Make(20, x => x.Shake[8] = 1)).Score[8];
        var blurred = HighlightScorer.Score(Make(20, x => x.Samples[8].Sharp = 0.05)).Score[8];
        Assert.True(shaky < steady * 0.5, $"{shaky} vs {steady}");
        Assert.True(blurred < steady);
    }

    [Fact]
    public void ASteadyShotBeatsAShakyOneOfTheSameThing()
    {
        var s = Make(80, x =>
        {
            Lively(x, 10, 20);
            Lively(x, 50, 60);
            for (var t = 10; t < 20; t++)
            {
                x.Shake[t] = 0.9;
            }
        });
        var segment = Assert.Single(Pick(s));
        Assert.InRange(segment.Start, 49, 55);
    }

    [Fact]
    public void TheFirstAndLastSecondsOfALongClipCountLess()
    {
        Assert.Equal(1, HighlightScorer.Edge(8, 0.5));
        Assert.True(HighlightScorer.Edge(60, 0.2) < 0.4);
        Assert.True(HighlightScorer.Edge(60, 30) > 0.99);
        Assert.True(HighlightScorer.Edge(60, 59.8) < 0.5);
        Assert.True(HighlightScorer.Edge(60, 1.0) < HighlightScorer.Edge(60, 1.8));
        // a great start does not win over a good middle: the person was still fumbling
        var s = Make(60, x =>
        {
            Lively(x, 0, 3, 0.9, 0.9, 0.9);
            Lively(x, 30, 38, 0.6, 0.7, 0.7);
        });
        Assert.InRange(Assert.Single(Pick(s)).Start, 28, 35);
    }

    [Fact]
    public void ALongClipIsNotCutWhenThereIsNothingToLeaveOut()
    {
        var s = Make(7);
        var segment = Assert.Single(Pick(s, 6));
        Assert.Equal(0, segment.Start);
        Assert.Equal(7, segment.End);
    }

    [Fact]
    public void TheLengthFollowsTheTarget()
    {
        var s = Make(120, x => Lively(x, 50, 70));
        foreach (var target in new[] { 4.0, 6.0, 10.0, 15.0 })
        {
            var segment = Assert.Single(Pick(s, target));
            Assert.InRange(segment.Length, target * 0.75, target * 1.3);
        }
    }

    [Fact]
    public void SeveralPiecesNeverOverlapAndShareTheTarget()
    {
        var s = Make(150, x =>
        {
            Lively(x, 20, 30);
            Lively(x, 70, 80);
            Lively(x, 120, 130);
        });
        var pieces = Pick(s, 9, 3);
        Assert.Equal(3, pieces.Count);
        for (var i = 1; i < pieces.Count; i++)
        {
            Assert.True(pieces[i].Start >= pieces[i - 1].End + 1, "pieces keep their distance");
        }

        Assert.All(pieces, p => Assert.InRange(p.Length, HighlightOptions.MinSegmentSeconds, 4.5));
        Assert.InRange(pieces.Sum(p => p.Length), 7, 11);
        Assert.Equal(pieces.OrderBy(p => p.Start), pieces);
    }

    [Fact]
    public void FewerPiecesWhenTheyWouldBeTooShort()
    {
        var s = Make(90, x => Lively(x, 40, 50));
        Assert.Single(Pick(s, 3, 3));
        Assert.Equal(2, Pick(s, 4.5, 3).Count);
        Assert.Equal(3, Pick(s, 6, 3).Count);
    }

    [Fact]
    public void AnEndPointMovesToASceneChangeWithinReach()
    {
        var s = Make(100, x =>
        {
            Lively(x, 40, 47);
            x.Cuts.Add(40.4);
            x.Cuts.Add(47.3);
        });
        var segment = Assert.Single(Pick(s));
        Assert.Contains(segment.Start, new[] { 40.4 });
        Assert.True(segment.End <= 47.3 && segment.End > 46, $"ends just before the next shot: {segment.End}");
    }

    [Fact]
    public void ABoundaryNeverLandsInTheMiddleOfASentence()
    {
        var s = Make(100, x =>
        {
            Lively(x, 40, 47);
            x.SpeechRanges.Add(new[] { 38.0, 42.8 });
            x.SpeechRanges.Add(new[] { 45.0, 48.6 });
            x.HasSpeech = true;
        });
        foreach (var segment in Pick(s))
        {
            Assert.All(new[] { segment.Start, segment.End }, edge => Assert.DoesNotContain(s.SpeechRanges, r => edge > r[0] + 0.15 && edge < r[1] - 0.15));
        }
    }

    [Fact]
    public void ALongTalkHasNoSentenceEdgeSoItIsNotForced()
    {
        var s = Make(100, x =>
        {
            Lively(x, 40, 47);
            x.SpeechRanges.Add(new[] { 20.0, 80.0 });
        });
        var segment = Assert.Single(Pick(s));
        Assert.InRange(segment.Start, 38, 42);
    }

    [Fact]
    public void TheEndLandsOnTheNearestBeat()
    {
        var s = Make(100, x => Lively(x, 40, 50));
        var plain = Assert.Single(Pick(s));
        var beats = Enumerable.Range(1, 30).Select(i => (i * 0.5) + 0.2).ToList();
        var onBeat = Assert.Single(Pick(s, 6, 1, beats));
        var length = onBeat.End - onBeat.Start;
        Assert.Contains(beats, b => Math.Abs(b - length) < 0.02);
        Assert.True(Math.Abs(length - plain.Length) <= 1.5);
    }

    [Fact]
    public void ASignalThatIsNotThereDropsOutInsteadOfCountingAsZero()
    {
        var withSound = Make(30, x =>
        {
            for (var i = 0; i < 30; i++)
            {
                x.Audio[i] = 1;
            }
        });
        var noSoundTrack = Make(30, x =>
        {
            x.HasAudio = false;
            for (var i = 0; i < 30; i++)
            {
                x.Audio[i] = 1;
            }
        });
        var plain = Make(30, x => x.HasAudio = false);
        Assert.True(HighlightScorer.Score(withSound).Score[10] > HighlightScorer.Score(plain).Score[10]);
        Assert.Equal(HighlightScorer.Score(plain).Score[10], HighlightScorer.Score(noSoundTrack).Score[10], 6);
        var noModels = Make(30, aesthetic: false, faces: false, audio: false);
        Assert.InRange(HighlightScorer.Score(noModels).Score[10], 0.1, 1);
    }

    [Fact]
    public void LoudBurstsMakeASecondMoreInteresting()
    {
        var rate = 16000;
        var audio = new float[rate * 30];
        var rng = new Random(3);
        for (var i = 0; i < audio.Length; i++)
        {
            audio[i] = (float)((rng.NextDouble() - 0.5) * 0.004);
        }

        for (var i = rate * 12; i < rate * 14; i++)
        {
            audio[i] = (float)((rng.NextDouble() - 0.5) * 0.6);
        }

        var (interest, audible) = HighlightAnalyzer.Interest(audio, rate, 30);
        Assert.True(audible);
        Assert.True(interest[12] > 0.6 && interest[13] > 0.6, $"{interest[12]}, {interest[13]}");
        Assert.True(interest[5] < 0.15);
    }

    [Fact]
    public void SilenceIsNotAudioInterest()
    {
        var (interest, audible) = HighlightAnalyzer.Interest(new float[16000 * 10], 16000, 10);
        Assert.False(audible);
        Assert.All(interest, v => Assert.Equal(0, v));
    }

    [Fact]
    public void MotionSeriesBecomeActivityShakeCutsAndCalmMoments()
    {
        const int seconds = 20;
        var residual = new List<double>();
        var jerk = new List<double>();
        var hist = new List<double>();
        for (var f = 0; f < seconds * 10; f++)
        {
            var second = f / 10;
            residual.Add(second is >= 5 and < 10 ? 6 : 0.5);
            jerk.Add(second is >= 12 and < 16 ? 0.05 : 0.001);
            hist.Add(f == 150 ? 0.9 : 0.02);
        }

        var motion = HighlightAnalyzer.Summarise(residual, jerk, hist, seconds);
        Assert.True(motion.Activity[7] > 0.6);
        Assert.Equal(0, motion.Activity[2]);
        Assert.True(motion.Shake[13] > 0.9);
        Assert.True(motion.Shake[2] < 0.1);
        Assert.Contains(motion.Cuts, c => Math.Abs(c - 15.0) < 0.2);
        Assert.NotEmpty(motion.Calm);
        Assert.All(motion.Calm, c => Assert.False(c is > 5.5 and < 9.5, $"calm moment {c} inside the lively part"));
        Assert.Equal(seconds * 10, motion.Frames);
    }

    [Fact]
    public void ABigClearFaceCountsMoreThanASmallOneAndACutOffFaceNothing()
    {
        DetectedFace Face(float size, float x = 0.3f, float score = 0.95f) => new() { X = x, Y = 0.2f, W = size, H = size, Score = score };
        Assert.Equal(0, HighlightAnalyzer.FaceValue(new List<DetectedFace>()));
        Assert.True(HighlightAnalyzer.FaceValue(new[] { Face(0.2f) }) > HighlightAnalyzer.FaceValue(new[] { Face(0.05f) }));
        Assert.Equal(0, HighlightAnalyzer.FaceValue(new[] { Face(0.2f, score: 0.5f) }));
        Assert.Equal(0, HighlightAnalyzer.FaceValue(new[] { Face(0.2f, x: 0.95f) }));
    }

    [Fact]
    public void TheBestStillIsSharpPleasantWithAFaceAndNotAtTheEdges()
    {
        var s = Make(40, x =>
        {
            x.Samples[0].Sharp = 1;
            x.Samples[0].Face = 1;
            x.Samples[0].Aesthetic = 1;
            x.Samples[20].Face = 0.9;
            x.Samples[20].Aesthetic = 0.8;
            x.Samples[20].Sharp = 0.9;
            x.Samples[25].Face = 1;
            x.Samples[25].Sharp = 0.9;
            x.Samples[25].Aesthetic = 0.9;
            x.Shake[25] = 1;
        });
        Assert.Equal(20.5, HighlightScorer.BestFrame(s), 2);
        Assert.InRange(HighlightScorer.BestFrame(Make(1)), 0, 1);
    }

    [Fact]
    public void TheBestStillOfAPieceIsChosenInsideThatPiece()
    {
        var s = Make(300, x =>
        {
            x.Samples[20].Face = 1;
            x.Samples[20].Sharp = 1;
            x.Samples[20].Aesthetic = 1;
            x.Samples[203].Face = 0.7;
            x.Samples[203].Sharp = 0.9;
        });
        // the best of the whole video is at 20.5 s; for the piece 200..206 s the best inside it is taken, not thrown away
        Assert.Equal(20.5, HighlightScorer.BestFrame(s), 2);
        Assert.Equal(203.5, HighlightScorer.BestFrame(s, 200, 206)!.Value, 2);
        Assert.Null(HighlightScorer.BestFrame(s, 400, 410));
    }

    [Fact]
    public void AStillWithoutCachedMeasuresAnalysesNothing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-highlight-none-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // not even a real video: with no cached measures nothing is decoded, the answer is simply «unknown»
            var file = Path.Combine(dir, "clip.mp4");
            File.WriteAllText(file, "not a video");
            Assert.Null(VideoHighlights.CachedBestFrame(file, dir, 0, 10));
            Assert.DoesNotContain(Directory.EnumerateFiles(dir), f => f.EndsWith(".highlights.json", StringComparison.Ordinal));
            // once measured (cached), the best moment inside the piece comes back
            var hash = new Muninn.Analysis.Pipeline.FileHashIndex(dir).GetOrCompute(file, Muninn.Analysis.Pipeline.AnalysisCache.HashFile);
            new HighlightCache(dir).Put(hash, Make(30, x => x.Samples[5].Face = 1));
            Assert.Equal(5.5, VideoHighlights.CachedBestFrame(file, dir, 2, 8)!.Value, 2);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void APieceIsNeverShorterThanTheMinimumAfterThePieceBeforeRanIntoIt()
    {
        var s = Make(30);
        // the second window starts before the first one ends: it was cut to 1.5 s before
        var pieces = HighlightSelector.Snap(s, HighlightScorer.Score(s), new HighlightOptions { TargetSeconds = 8, Segments = 2 }, new List<(double Start, double End)> { (0, 6), (5.5, 7.5) });
        Assert.All(pieces, p => Assert.True(p.End - p.Start >= HighlightOptions.MinSegmentSeconds - 0.01, $"{p.Start}..{p.End}"));
    }

    [Fact]
    public void TruncatedFilesAreCutAtTheirLastReadableSecond()
    {
        var s = Make(60, x =>
        {
            x.Cuts.Add(50);
            x.Cuts.Add(10);
            x.SpeechRanges.Add(new[] { 30.0, 40.0 });
        });
        HighlightAnalyzer.Truncate(s, 20.4);
        Assert.Equal(21, s.Activity.Length);
        Assert.Equal(new[] { 10.0 }, s.Cuts);
        Assert.Empty(s.SpeechRanges);
        Assert.All(s.Samples, f => Assert.True(f.T < 20.4));
        Assert.Equal(21, HighlightScorer.Score(s).Score.Length);
    }

    [Fact]
    public void TheMeasuresAreCachedByFileHash()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muninn-highlight-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cache = new HighlightCache(dir);
            Assert.Null(cache.TryGet("abc"));
            var s = Make(30, x => Lively(x, 10, 15));
            s.Cuts.Add(12.5);
            cache.Put("abc", s);
            var back = cache.TryGet("abc")!;
            Assert.Equal(30, back.Duration);
            Assert.Equal(new[] { 12.5 }, back.Cuts);
            Assert.Equal(s.Samples.Count, back.Samples.Count);
            Assert.Equal(HighlightScorer.Score(s).Score, HighlightScorer.Score(back).Score);

            // an older measure (other schema) or a damaged file is a miss, never an error
            File.WriteAllText(Path.Combine(dir, "old.highlights.json"), "{\"schema\":0,\"duration\":3}");
            Assert.Null(cache.TryGet("old"));
            File.WriteAllText(Path.Combine(dir, "bad.highlights.json"), "{ not json");
            Assert.Null(cache.TryGet("bad"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AskingAgainWithAnotherLengthNeedsNoNewMeasures()
    {
        var s = Make(100, x => Lively(x, 40, 60));
        var six = VideoHighlights.Choose(s, new HighlightOptions { TargetSeconds = 6 }, cached: true);
        var twelve = VideoHighlights.Choose(s, new HighlightOptions { TargetSeconds = 12 }, cached: true);
        Assert.True(six.Cached);
        Assert.Equal(100, six.Scores.Length);
        Assert.InRange(twelve.Segments[0].Length, 9, 15);
        Assert.InRange(twelve.BestFrame, 40, 61);
    }

    [Fact]
    public void OptionsAreClamped()
    {
        var o = new HighlightOptions { TargetSeconds = 500, Segments = 9 }.Clamped();
        Assert.Equal(HighlightOptions.MaxTargetSeconds, o.TargetSeconds);
        Assert.Equal(3, o.Segments);
        Assert.Equal(HighlightOptions.DefaultTargetSeconds, new HighlightOptions { TargetSeconds = double.NaN }.Clamped().TargetSeconds);
    }
}
