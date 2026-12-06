using Muninn.Core.Library;

namespace Muninn.Core.Tests;

/// <summary>The clock estimate of several devices, on synthetic trips: scenes are random vectors, a device sees a scene as the vector plus a little noise.</summary>
public sealed class ClockAlignmentTests
{
    private const int Dim = 96;
    private static readonly long Day0 = new DateTimeOffset(2026, 7, 14, 8, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    private long _id;

    private static float[] Scene(int seed)
    {
        var rng = new Random(seed);
        var v = new float[Dim];
        for (var i = 0; i < Dim; i++)
        {
            v[i] = (float)(rng.NextDouble() * 2 - 1);
        }

        return v;
    }

    private static float[] Seen(float[] scene, Random rng, double noise = 0.12)
    {
        var v = new float[scene.Length];
        for (var i = 0; i < v.Length; i++)
        {
            v[i] = scene[i] + (float)((rng.NextDouble() * 2 - 1) * noise);
        }

        return v;
    }

    /// <summary>The same scenes shot by two devices. <paramref name="behind"/> is how many seconds the second device's clock is behind the first (its times are smaller).</summary>
    private (List<AlignItem> A, List<AlignItem> B) Trip(int scenes, long behind, int seed = 1, double wrongShare = 0, Func<int, long, long>? clockOf = null, double jitter = 40, string a = "a", string b = "b")
    {
        var rng = new Random(seed);
        var listA = new List<AlignItem>();
        var listB = new List<AlignItem>();
        for (var k = 0; k < scenes; k++)
        {
            var scene = Scene(1000 + k);
            // the scenes are spread over three days
            var truth = Day0 + (long)(k * (3 * 86400.0 / scenes)) + rng.Next(0, 300);
            listA.Add(new AlignItem(++_id, a, truth, 43.36 + k * 0.001, -5.84, Seen(scene, rng)));
            var shotB = truth + (long)((rng.NextDouble() * 2 - 1) * jitter);
            if (wrongShare > 0 && rng.NextDouble() < wrongShare)
            {
                // the same scene seen again on another day: a match that says nothing about the clock
                shotB += rng.Next(2, 20) * 3600 + rng.Next(0, 3000);
            }

            var written = shotB - behind;
            if (clockOf is not null)
            {
                written = shotB - clockOf(k, shotB);
            }

            listB.Add(new AlignItem(++_id, b, written, 43.36 + k * 0.001 + 0.0002, -5.84, Seen(scene, rng)));
        }

        return (listA, listB);
    }

    private static List<AlignItem> Unrelated(string device, int count, int seed)
    {
        var rng = new Random(seed);
        return Enumerable.Range(0, count).Select(i => new AlignItem(900_000 + seed * 1000 + i, device, Day0 + rng.Next(0, 3 * 86400), null, null, Scene(50_000 + seed * 1000 + i))).ToList();
    }

    private static DeviceAlignment Of(AlignmentResult r, string key) => r.Devices.Single(d => d.Key == key);

    [Fact]
    public void ADeviceOneHourAndAHalfBehindIsFoundAndSnappedToTheHalfHour()
    {
        var (a, b) = Trip(40, behind: 5400, jitter: 30);
        var r = ClockAlignment.Align(a.Concat(b).ToList());
        Assert.Equal("a", r.Reference);
        var d = Of(r, "b");
        Assert.Equal("aligned", d.Status);
        Assert.Equal(5400, d.OffsetSeconds);
        Assert.True(d.Snapped);
        Assert.True(d.Confidence >= 0.8, d.Confidence.ToString());
        Assert.Equal(0, d.DriftSecondsPerDay);
    }

    [Theory]
    [InlineData(3600)]
    [InlineData(7200)]
    [InlineData(-18000)]
    [InlineData(-32400)]
    public void WholeHourTimeZoneOffsetsComeOutExact(long behind)
    {
        var (a, b) = Trip(30, behind, seed: 7);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("aligned", d.Status);
        Assert.Equal(behind, d.OffsetSeconds);
        Assert.True(d.Snapped);
    }

    [Fact]
    public void AClockAFewMinutesOffIsEstimatedToTheSecondsNotSnapped()
    {
        var (a, b) = Trip(35, behind: 7 * 60 + 20, jitter: 25);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("aligned", d.Status);
        Assert.InRange(d.OffsetSeconds, 420 + 10, 460 + 10);
        Assert.False(d.Snapped);
    }

    [Fact]
    public void ACameraOnItsFactoryDateIsEstimatedWithinWhatTheClocksKeep()
    {
        // a camera left on 2000-01-01: over twenty-six years behind. The estimate is offered and survives the clock checks
        var behind = Day0 - new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() + 1234;
        var (a, b) = Trip(30, behind, seed: 11, jitter: 20);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("aligned", d.Status);
        Assert.InRange(d.OffsetSeconds, behind - 60, behind + 60);
        Assert.True(Math.Abs(d.OffsetSeconds) <= Muninn.Core.Media.DeviceClock.MaxEstimateSeconds);
        var clock = new Muninn.Core.Media.DeviceClock("b", "B", d.OffsetSeconds);
        Assert.Equal(d.OffsetSeconds, clock.Sanitized().OffsetSeconds);
        Assert.Equal(d.OffsetSeconds, new Muninn.Core.Media.DeviceClockSet(new[] { clock }).Find("b")!.OffsetSeconds);
    }

    [Fact]
    public void AnOffsetNoClockCanHaveIsNotOffered()
    {
        // seventy years: beyond any factory date, a damaged value. The device is left as it is instead of getting an estimate nobody could save
        var behind = 70L * 366 * 86400;
        var (a, b) = Trip(30, behind, seed: 12, jitter: 20);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("none", d.Status);
        Assert.Equal(0, d.OffsetSeconds);
    }

    [Fact]
    public void TwoClocksThatAgreeGiveAZeroOffsetAndStillCountAsAligned()
    {
        var (a, b) = Trip(30, behind: 0);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("aligned", d.Status);
        Assert.Equal(0, d.OffsetSeconds);
    }

    [Fact]
    public void WrongMatchesAreOutvotedByTheConsensus()
    {
        // a third of the scenes were shot again on another day by the second phone: those measurements are noise
        var (a, b) = Trip(60, behind: 3600, seed: 3, wrongShare: 0.35);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("aligned", d.Status);
        Assert.Equal(3600, d.OffsetSeconds);
        Assert.InRange(d.Matches, 25, 60);
        Assert.InRange(d.Confidence, 0.45, 0.95);
    }

    [Fact]
    public void WithoutAnySharedSceneThereIsNoReliableMatchAndTheClockIsLeftAlone()
    {
        var a = Unrelated("a", 40, 1);
        var b = Unrelated("b", 40, 2);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("none", d.Status);
        Assert.Equal(0, d.OffsetSeconds);
        Assert.Equal(0, d.Confidence);
        Assert.Empty(d.Evidence);
    }

    [Fact]
    public void TwoSharedScenesAreNotEnough()
    {
        var (a, b) = Trip(2, behind: 7200);
        var d = Of(ClockAlignment.Align(a.Concat(Unrelated("a", 20, 5)).Concat(b).Concat(Unrelated("b", 20, 6)).ToList()), "b");
        Assert.Equal("none", d.Status);
    }

    [Fact]
    public void ScatteredMeasurementsThatAgreeOnNothingAreRefused()
    {
        // every shared scene was shot at a different, unrelated time by the two phones: the differences are all over the place
        var rng = new Random(11);
        var a = new List<AlignItem>();
        var b = new List<AlignItem>();
        for (var k = 0; k < 20; k++)
        {
            var scene = Scene(2000 + k);
            a.Add(new AlignItem(++_id, "a", Day0 + rng.Next(0, 3 * 86400), null, null, Seen(scene, rng)));
            b.Add(new AlignItem(++_id, "b", Day0 + rng.Next(0, 3 * 86400), null, null, Seen(scene, rng)));
        }

        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("none", d.Status);
        Assert.Equal(0, d.OffsetSeconds);
    }

    [Fact]
    public void ADeviceWithTooFewPhotosIsNotJudged()
    {
        var (a, b) = Trip(30, behind: 3600);
        var tiny = new List<AlignItem> { new(++_id, "chat", Day0, null, null, Scene(5)), new(++_id, "chat", Day0 + 5, null, null, Scene(6)) };
        var r = ClockAlignment.Align(a.Concat(b).Concat(tiny).ToList());
        Assert.Equal("few", Of(r, "chat").Status);
        Assert.Equal("aligned", Of(r, "b").Status);
    }

    [Fact]
    public void TheDeviceWithMostPhotosIsTheReferenceUnlessOneIsChosen()
    {
        var (a, b) = Trip(30, behind: 3600);
        var more = a.Concat(Unrelated("a", 30, 9)).Concat(b).ToList();
        Assert.Equal("a", ClockAlignment.Align(more).Reference);
        var r = ClockAlignment.Align(more, reference: "b");
        Assert.Equal("b", r.Reference);
        var d = Of(r, "a");
        Assert.Equal("aligned", d.Status);
        Assert.Equal(-3600, d.OffsetSeconds);
    }

    [Fact]
    public void ADeviceThatOnlyMatchesAnotherOneIsChainedThroughIt()
    {
        // b is 1 h behind a. c is 2 h ahead of b and only shot scenes that b shot (scenes a never saw): a and c share nothing.
        var (a, b) = Trip(40, behind: 3600, seed: 21);
        var rng = new Random(22);
        var c = new List<AlignItem>();
        for (var k = 0; k < 15; k++)
        {
            var scene = Scene(70_000 + k);
            var t = Day0 + k * 7000 + rng.Next(0, 500);
            b.Add(new AlignItem(++_id, "b", t, null, null, Seen(scene, rng)));
            c.Add(new AlignItem(++_id, "c", t + 7200 + rng.Next(-20, 20), null, null, Seen(scene, rng)));
        }

        c.AddRange(Unrelated("c", 6, 33));
        var r = ClockAlignment.Align(a.Concat(b).Concat(c).ToList(), reference: "a");
        var dc = Of(r, "c");
        Assert.Equal("aligned", dc.Status);
        // c to b: -7200; b to a: +3600  => c needs -3600 to agree with a
        Assert.Equal(-3600, dc.OffsetSeconds);
        Assert.Equal("b", dc.Via);
        Assert.Equal(3600, Of(r, "b").OffsetSeconds);
        Assert.Null(Of(r, "b").Via);
    }

    [Fact]
    public void ASmallClockDriftOverSeveralDaysIsFoundAsALine()
    {
        // b gains 4 minutes a day (the phone's clock has no network time): after three days it is 12 minutes ahead
        var (a, b) = Trip(60, behind: 0, seed: 5, jitter: 20, clockOf: (k, t) => -(long)((t - Day0) / 86400.0 * 240));
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.Equal("aligned", d.Status);
        Assert.InRange(d.DriftSecondsPerDay, -270, -210);
        Assert.NotEqual(0, d.AnchorUnix);
        // applied to the written times the clock lands on the real ones
        var clock = new Muninn.Core.Media.DeviceClock("b", "b", d.OffsetSeconds, d.DriftSecondsPerDay, d.AnchorUnix);
        var worst = b.Zip(a, (x, y) => Math.Abs(clock.CorrectionSeconds(x.Taken) + x.Taken - y.Taken)).OrderBy(v => v).ToList();
        Assert.True(worst[(int)(worst.Count * 0.8)] < 90, "most photos within a minute and a half: " + worst[(int)(worst.Count * 0.8)]);
    }

    [Fact]
    public void ADriftSeenFromTheOtherSideKeepsItsAnchorOnTheRightClock()
    {
        // b is three days behind and gains 4 minutes a day; b is the reference, so a's clock is the pair read the other way round
        var (a, b) = Trip(60, behind: 0, seed: 5, jitter: 20, clockOf: (k, t) => (3 * 86400) - (long)((t - Day0) / 86400.0 * 240));
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList(), reference: "b"), "a");
        Assert.Equal("aligned", d.Status);
        var clock = new Muninn.Core.Media.DeviceClock("a", "a", d.OffsetSeconds, d.DriftSecondsPerDay, d.AnchorUnix);
        var errors = a.Zip(b, (x, y) => Math.Abs(clock.CorrectionSeconds(x.Taken) + x.Taken - y.Taken)).OrderBy(v => v).ToList();
        // before, the anchor stayed on b's clock: every photo was off by slope x offset (about 12 minutes)
        Assert.True(errors[(int)(errors.Count * 0.8)] < 120, "most photos within two minutes: " + errors[(int)(errors.Count * 0.8)]);
    }

    [Fact]
    public void AnAlignmentStopsWhenItIsCancelled()
    {
        var (a, b) = Trip(40, behind: 3600, seed: 3);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => ClockAlignment.Align(a.Concat(b).ToList(), ct: cts.Token));
    }

    [Fact]
    public void GpsFarApartRulesAMatchOut()
    {
        // the same picture but one phone says it was shot 400 km away: not the same scene
        var rng = new Random(2);
        var scene = Scene(77);
        var a = Enumerable.Range(0, 5).Select(i => new AlignItem(++_id, "a", Day0 + i * 3600, 43.0, -5.0, Seen(scene, rng))).ToList();
        var b = Enumerable.Range(0, 5).Select(i => new AlignItem(++_id, "b", Day0 + i * 3600 + 600, 38.0, -9.0, Seen(scene, rng))).ToList();
        Assert.Equal("none", Of(ClockAlignment.Align(a.Concat(b).ToList()), "b").Status);
    }

    [Fact]
    public void EvidenceNamesThePhotosThatProveTheOffset()
    {
        var (a, b) = Trip(30, behind: 3600);
        var d = Of(ClockAlignment.Align(a.Concat(b).ToList()), "b");
        Assert.InRange(d.Evidence.Count, 1, 6);
        var aIds = a.Select(i => i.Id).ToHashSet();
        var bIds = b.Select(i => i.Id).ToHashSet();
        Assert.All(d.Evidence, e =>
        {
            Assert.Contains(e.ReferenceItem, aIds);
            Assert.Contains(e.OtherItem, bIds);
            Assert.InRange(e.DeltaSeconds, 3600 - 120, 3600 + 120);
            Assert.True(e.Similarity > 0.9);
        });
    }

    [Fact]
    public void ADeviceWithPhotosButNoEmbeddingsHasNoMatch()
    {
        var (a, b) = Trip(20, behind: 3600);
        var stripped = b.Select(i => i with { Embedding = null }).ToList();
        Assert.Equal("none", Of(ClockAlignment.Align(a.Concat(stripped).ToList()), "b").Status);
    }
}
