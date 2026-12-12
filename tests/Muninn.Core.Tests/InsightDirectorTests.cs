using Muninn.Core.Beats;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;

namespace Muninn.Core.Tests;

public class InsightDirectorTests
{
    private static PhotoInsight Photo(string path, double quality = 0.7, bool include = true, string[]? people = null, FocusBox? focus = null, string[]? reasons = null, bool hardReject = false, int? faces = null, IReadOnlyList<FocusBox>? boxes = null)
    {
        var ids = people ?? Array.Empty<string>();
        return new PhotoInsight(path, quality, include, reasons ?? Array.Empty<string>(), ids, faces ?? ids.Length, focus, hardReject, null, boxes);
    }

    private static DirectorInsights Insights(IEnumerable<PhotoInsight> photos, IEnumerable<VideoInsight>? videos = null, IEnumerable<ChapterInsight>? chapters = null)
    {
        return new DirectorInsights(photos, videos ?? Array.Empty<VideoInsight>(), chapters);
    }

    private static Project Generate(DirectorInsights? insights, int seed = 3, int photos = 24, int videos = 3, Action<DirectorOptionsBuilder>? tweak = null, List<SongInput>? songs = null)
    {
        var builder = new DirectorOptionsBuilder(TestData.Options(seed, "travel") with { Insights = insights });
        tweak?.Invoke(builder);
        return Director.Generate(TestData.Media(photos, videos), songs ?? TestData.Songs(), builder.Options);
    }

    private sealed class DirectorOptionsBuilder
    {
        public DirectorOptionsBuilder(DirectorOptions options)
        {
            Options = options;
        }

        public DirectorOptions Options { get; set; }
    }

    private static string P(int i)
    {
        return $"/media/p{i:D2}.jpg";
    }

    private static List<PhotoInsight> AllPhotos(int count = 24, Func<int, PhotoInsight>? make = null)
    {
        return Enumerable.Range(0, count).Select(i => make?.Invoke(i) ?? Photo(P(i))).ToList();
    }

    [Fact]
    public void RejectedPhotosAreLeftOutWithTheirReasons()
    {
        var photos = AllPhotos(24, i => i is 2 or 5
            ? Photo(P(i), include: false, reasons: new[] { "excluded: blurry (sharpness 0.10)" })
            : i == 7 ? Photo(P(i), include: false, reasons: new[] { "excluded: duplicate of p06.jpg (g1), lower score" }) : Photo(P(i)));
        var film = Generate(Insights(photos)).Films[0];

        var used = film.Tracks.Visual.Select(c => c.Source).ToHashSet();
        Assert.DoesNotContain(P(2), used);
        Assert.DoesNotContain(P(5), used);
        Assert.DoesNotContain(P(7), used);
        Assert.Equal(new[] { P(2), P(5), P(7) }, film.Excluded.Select(e => e.Source).OrderBy(x => x).ToArray());
        Assert.Contains("blurry", film.Excluded.Single(e => e.Source == P(2)).Reasons[0]);
        Assert.Contains("duplicate", film.Excluded.Single(e => e.Source == P(7)).Reasons[0]);
    }

    [Fact]
    public void LockedPhotosSurviveARejection()
    {
        var first = Generate(null);
        var lockedClip = first.Films[0].Tracks.Visual.First(c => c.Kind == ClipKind.Photo);
        var previous = first with
        {
            Films = new List<Film> { first.Films[0] with { Tracks = first.Films[0].Tracks with { Visual = first.Films[0].Tracks.Visual.Select(c => c.Id == lockedClip.Id ? c with { Locked = true } : c).ToList() } } },
        };
        var photos = AllPhotos(24, i => P(i) == lockedClip.Source ? Photo(P(i), include: false, reasons: new[] { "excluded: blurry" }) : Photo(P(i)));
        var options = TestData.Options(3, "travel") with { Insights = Insights(photos) };
        var film = Director.Generate(TestData.Media(), TestData.Songs(), options, previous).Films[0];
        Assert.Contains(film.Tracks.Visual, c => c.Source == lockedClip.Source);
        Assert.DoesNotContain(film.Excluded, e => e.Source == lockedClip.Source);
    }

    [Fact]
    public void ARejectedPhotoComesBackWhenItIsTheOnlyOneOfAPerson()
    {
        var photos = AllPhotos(24, i => i == 4
            ? Photo(P(4), quality: 0.5, include: false, people: new[] { "person9" }, reasons: new[] { "excluded: poor exposure" })
            : Photo(P(i)));
        var film = Generate(Insights(photos)).Films[0];
        var clip = film.Tracks.Visual.Single(c => c.Source == P(4));
        Assert.Contains(clip.Why, w => w.Contains("person9"));
        Assert.DoesNotContain(film.Excluded, e => e.Source == P(4));
    }

    [Fact]
    public void ScreenshotsAreNotBroughtBackForAPerson()
    {
        var photos = AllPhotos(24, i => i == 4
            ? Photo(P(4), quality: 0.9, include: false, people: new[] { "person9" }, reasons: new[] { "excluded: looks like screenshot (0.9)" }, hardReject: true)
            : Photo(P(i)));
        var film = Generate(Insights(photos)).Films[0];
        Assert.DoesNotContain(film.Tracks.Visual, c => c.Source == P(4));
    }

    [Fact]
    public void MaxPhotosKeepsTheBestAndAlwaysEveryPerson()
    {
        // p00..p23: quality rises with the index; person1 only in the worst photo, person2 only in p01.
        var photos = AllPhotos(24, i => Photo(P(i), quality: 0.3 + (i * 0.02), people: i == 0 ? new[] { "person1" } : i == 1 ? new[] { "person2" } : null, focus: null));
        var film = Generate(Insights(photos), tweak: b => b.Options = b.Options with { MaxPhotos = 8 }).Films[0];
        var used = film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo).Select(c => c.Source).ToList();
        Assert.Equal(8, used.Count);
        Assert.Contains(P(0), used);
        Assert.Contains(P(1), used);
        foreach (var best in new[] { 23, 22, 21, 20, 19, 18 })
        {
            Assert.Contains(P(best), used);
        }

        Assert.Equal(16, film.Excluded.Count);
        Assert.All(film.Excluded, e => Assert.Contains("dropped", e.Reasons[0]));
    }

    [Fact]
    public void WhenCuttingPhotosOfPeopleBeatSlightlyBetterLandscapes()
    {
        var photos = AllPhotos(24, i => i < 12
            ? Photo(P(i), quality: 0.60, people: new[] { "person" + ((i % 3) + 1) }, faces: 1)
            : Photo(P(i), quality: 0.68));
        var film = Generate(Insights(photos), tweak: b => b.Options = b.Options with { MaxPhotos = 12 }).Films[0];
        var used = film.Tracks.Visual.Where(c => c.Kind == ClipKind.Photo).Select(c => c.Source).ToList();
        Assert.Equal(12, used.Count);
        Assert.True(used.Count(u => string.CompareOrdinal(u, P(12)) < 0) >= 10, "photos with people should be kept first");
    }

    [Fact]
    public void WithoutAnalysisEveryPhotoIsKeptAsBefore()
    {
        var film = Generate(null).Films[0];
        Assert.Empty(film.Excluded);
        Assert.Equal(24, film.Tracks.Visual.Count(c => c.Kind == ClipKind.Photo));
    }

    [Fact]
    public void ProjectsWithInsightsAreDeterministic()
    {
        var photos = AllPhotos(24, i => Photo(P(i), quality: 0.4 + ((i * 7 % 24) * 0.02), people: i % 4 == 0 ? new[] { "person1" } : null, focus: i % 3 == 0 ? new FocusBox(0.4, 0.3, 0.2, 0.3, "faces") : null));
        var a = ProjectJson.Serialize(Generate(Insights(photos), 11, tweak: b => b.Options = b.Options with { MaxPhotos = 15 }));
        var b2 = ProjectJson.Serialize(Generate(Insights(photos), 11, tweak: b => b.Options = b.Options with { MaxPhotos = 15 }));
        Assert.Equal(a, b2);
    }

    // ---- Ken Burns toward faces ----

    [Theory]
    [InlineData(FitMode.ContainBlur, 1920, 1080)]
    [InlineData(FitMode.ContainBlur, 1200, 1800)]
    [InlineData(FitMode.ContainBlur, 1600, 1200)]
    [InlineData(FitMode.Cover, 1920, 1080)]
    [InlineData(FitMode.Cover, 1800, 1080)]
    public void FocusKenBurnsKeepsTheFocusInFrameForTheWholeMove(FitMode fit, int width, int height)
    {
        var style = StyleProfile.Travel;
        var image = FocusKenBurns.ImageRect(fit, width, height, 1920, 1080);
        var checkedMoves = 0;
        for (var seed = 1; seed <= 60; seed++)
        {
            var rng = new Prng(seed);
            var focus = new FocusBox(0.1 + (0.5 * rng.NextDouble()), 0.1 + (0.4 * rng.NextDouble()), 0.12 + (0.2 * rng.NextDouble()), 0.15 + (0.2 * rng.NextDouble()), "faces");
            var insight = Photo("/m/x.jpg", people: new[] { "person1" }, focus: focus, boxes: new[] { new FocusBox(focus.X + (focus.W * 0.2), focus.Y + (focus.H * 0.2), focus.W * 0.5, focus.H * 0.5, "faces") });
            var target = FocusKenBurns.Target(insight, image);
            Assert.NotNull(target);
            var kb = FocusKenBurns.Make(rng, style, target!.Value.MustKeep, target.Value.AimX, target.Value.AimY);
            if (kb is null)
            {
                continue;
            }

            checkedMoves++;
            for (var frame = 0; frame <= 100; frame++)
            {
                var window = TimelineResolver.KenBurnsAt(kb, frame, 101);
                Assert.True(FocusKenBurns.Contains(window, target.Value.MustKeep, 0.001), $"seed {seed} frame {frame}: window {window} loses {target.Value.MustKeep}");
                Assert.InRange(window.X, -0.0001, 1.0001);
                Assert.InRange(window.X + window.W, -0.0001, 1.0001);
                Assert.InRange(window.Y + window.H, -0.0001, 1.0001);
                Assert.Equal(window.W, window.H, 4);
            }
        }

        Assert.True(checkedMoves > 30);
    }

    [Fact]
    public void FaceMovesActuallyZoomTowardTheFaces()
    {
        var style = StyleProfile.Travel;
        var image = FocusKenBurns.ImageRect(FitMode.ContainBlur, 1920, 1080, 1920, 1080);
        var focus = new FocusBox(0.60, 0.25, 0.12, 0.2, "faces");
        var insight = Photo("/m/x.jpg", people: new[] { "person1" }, focus: focus, boxes: new[] { focus });
        var target = FocusKenBurns.Target(insight, image)!.Value;
        var zooms = 0;
        for (var seed = 1; seed <= 40; seed++)
        {
            var kb = FocusKenBurns.Make(new Prng(seed), style, target.MustKeep, target.AimX, target.AimY)!;
            var tight = kb.From.W < kb.To.W ? kb.From : kb.To;
            if (tight.W < 0.9 && kb.From.W != kb.To.W)
            {
                zooms++;
                // The tight end is centred as near the face as the frame allows.
                var centre = tight.X + (tight.W / 2);
                Assert.True(Math.Abs(centre - (focus.X + (focus.W / 2))) < 0.2, $"tight window centre {centre} is far from the face");
            }
        }

        Assert.True(zooms >= 25);
    }

    [Fact]
    public void ImageRectMatchesTheRendererLayout()
    {
        var contain = FocusKenBurns.ImageRect(FitMode.ContainBlur, 1200, 1800, 1920, 1080);
        Assert.Equal(1200.0 / 1800 / (1920.0 / 1080), contain.W, 6);
        Assert.Equal(1.0, contain.H, 6);
        Assert.Equal((1 - contain.W) / 2, contain.X, 6);

        var cover = FocusKenBurns.ImageRect(FitMode.Cover, 1800, 1080, 1920, 1080);
        Assert.True(cover.H > 1.0 && cover.W == 1.0);
        Assert.Equal((1 - cover.H) / 2, cover.Y, 6);

        var focus = FocusKenBurns.FocusInLayout(new FocusBox(0.0, 0.0, 1.0, 1.0, "faces"), cover)!;
        Assert.Equal(0, focus.Y, 6);
        Assert.Equal(1, focus.H, 6);
    }

    [Fact]
    public void ClipsExplainTheKenBurnsChoice()
    {
        var focus = new FocusBox(0.3, 0.2, 0.15, 0.25, "faces");
        var photos = AllPhotos(24, i => Photo(P(i), people: new[] { "person1" }, focus: focus, boxes: new[] { focus }, reasons: new[] { "best of 3 similar photos (g1)" }));
        var film = Generate(Insights(photos)).Films[0];
        var clip = film.Tracks.Visual.First(c => c.Kind == ClipKind.Photo);
        Assert.Contains(clip.Why, w => w.StartsWith("best of 3", StringComparison.Ordinal));
        Assert.Contains(clip.Why, w => w.Contains("Ken Burns") && w.Contains("person1"));
        Assert.NotNull(clip.KenBurns);
    }

    // ---- videos ----

    private static VideoInsight Video(string path, params (double s, double e, double score)[] segments)
    {
        return new VideoInsight(path, segments.Select(x => new VideoSegmentInsight(x.s, x.e, x.score, new[] { "sharp" })).ToList(), Array.Empty<SpeechRange>());
    }

    [Fact]
    public void VideosStartAtTheirBestSegment()
    {
        var videos = new[]
        {
            Video("/media/v0.mp4", (0, 3, 0.3), (6, 10, 0.8), (10, 12, 0.5)),
            Video("/media/v1.mp4", (2, 5, 0.9), (8, 12, 0.4)),
            Video("/media/v2.mp4", (0, 5, 0.5)),
        };
        var film = Generate(Insights(AllPhotos(), videos)).Films[0];
        var v0 = film.Tracks.Visual.Single(c => c.Source == "/media/v0.mp4");
        Assert.InRange(v0.In, 5.0, 8.0);
        Assert.Contains(v0.Why, w => w.StartsWith("best segment 6.0-10.0", StringComparison.Ordinal));
        var v1 = film.Tracks.Visual.Single(c => c.Source == "/media/v1.mp4");
        Assert.InRange(v1.In, 1.0, 4.0);
    }

    [Fact]
    public void SpeechSegmentsWinTheTieAndKeepTheirSound()
    {
        var speech = new VideoInsight("/media/v0.mp4",
            new[] { new VideoSegmentInsight(0, 4, 0.60, new[] { "sharp" }), new VideoSegmentInsight(7, 11, 0.50, new[] { "speech" }) },
            new[] { new SpeechRange(7.5, 10.0) });
        var quiet = Video("/media/v1.mp4", (2, 6, 0.8));
        var film = Generate(Insights(AllPhotos(), new[] { speech, quiet })).Films[0];
        var spoken = film.Tracks.Visual.Single(c => c.Source == "/media/v0.mp4");
        Assert.True(spoken.In >= 6.0, $"expected the speech segment, got In={spoken.In}");
        Assert.Equal(1.0, spoken.Volume);
        Assert.Contains(spoken.Why, w => w.Contains("music ducks"));
        var silent = film.Tracks.Visual.Single(c => c.Source == "/media/v1.mp4");
        Assert.Equal(0.0, silent.Volume);
        Assert.Contains(film.Tracks.Audio, t => t.Kind == AudioTrackKind.Original);
    }

    [Fact]
    public void PreferSpeechCanBeSwitchedOff()
    {
        var speech = new VideoInsight("/media/v0.mp4",
            new[] { new VideoSegmentInsight(0, 4, 0.60, new[] { "sharp" }), new VideoSegmentInsight(7, 11, 0.50, new[] { "speech" }) },
            new[] { new SpeechRange(7.5, 10.0) });
        var film = Generate(Insights(AllPhotos(), new[] { speech }), tweak: b => b.Options = b.Options with { PreferSpeech = false }).Films[0];
        Assert.True(film.Tracks.Visual.Single(c => c.Source == "/media/v0.mp4").In < 4.0);
    }

    [Fact]
    public void VideoCutsStayOnTheBeatGrid()
    {
        var videos = new[] { Video("/media/v0.mp4", (6, 10, 0.8)), Video("/media/v1.mp4", (2, 5, 0.9)), Video("/media/v2.mp4", (0, 5, 0.5)) };
        var film = Generate(Insights(AllPhotos(), videos)).Films[0];
        var starts = TimelineResolver.ClipStarts(film);
        var clips = film.Tracks.Visual;
        var songs = TestData.Songs();
        var songStart = film.Chapters[1].Time;
        for (var i = 1; i < clips.Count; i++)
        {
            if (clips[i].Kind != ClipKind.Video)
            {
                continue;
            }

            var cut = starts[i] + (clips[i - 1].Transition!.Duration / 2);
            var songIndex = cut >= songStart - 0.002 ? 1 : 0;
            var local = cut - (songIndex == 1 ? songStart : 0);
            Assert.Contains(songs[songIndex].Beats!.Beats, b => Math.Abs(b - local) < 0.02);
        }
    }

    // ---- chapters ----

    [Fact]
    public void SeveralSongsGiveOneChapterPerSongEvenWithSuggestedChapters()
    {
        var suggested = new[] { new ChapterInsight("Playa", new[] { P(0), P(1) }), new ChapterInsight("Ciudad", new[] { P(10), P(11) }) };
        var film = Generate(Insights(AllPhotos(), chapters: suggested)).Films[0];
        Assert.Equal(2, film.Chapters.Count);
        Assert.DoesNotContain(film.Chapters, c => c.Title is "Playa" or "Ciudad");
    }

    [Fact]
    public void SongChaptersDescribeTheirPhotosInsteadOfUsingTheSongName()
    {
        var meta = Enumerable.Range(0, 24).Select(i => new ChapterMeta(P(i), new DateTimeOffset(2026, 7, 12 + i % 3, 10, 0, 0, TimeSpan.Zero), new[] { "montaña", "ciudad" })).ToList();
        var insights = new DirectorInsights(AllPhotos(), Array.Empty<VideoInsight>(), null, meta);
        var film = Generate(insights).Films[0];
        Assert.Equal(2, film.Chapters.Count);
        foreach (var chapter in film.Chapters)
        {
            // no place is known: the dates in words, never an image tag
            Assert.EndsWith("de julio de 2026", chapter.Title);
            Assert.DoesNotContain("Montaña", chapter.Title);
        }

        Assert.All(film.Tracks.Audio[0].Songs, s => Assert.False(string.IsNullOrEmpty(s.Title)));
    }

    [Fact]
    public void SongChaptersWithoutAnalysisAreNumberedParts()
    {
        var film = Generate(null).Films[0];
        Assert.Equal(new[] { "Parte 1", "Parte 2" }, film.Chapters.Select(c => c.Title).ToArray());
    }

    [Fact]
    public void ChapterTitlesSayWhereAndWhenBeforeWhatThePhotosShow()
    {
        static ChapterMeta M(int day, int month, int year, PlaceInfo? place, params string[] tags) => new("/m/" + day + month + ".jpg", new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero), tags, place);
        var maracaibo = new PlaceInfo("Maracaibo", "Zulia", "VE");
        Assert.Equal("Maracaibo · 12–14 de julio de 2026", ChapterTitles.Describe(new[] { M(12, 7, 2026, maracaibo, "noche"), M(14, 7, 2026, maracaibo, "noche") }));
        Assert.Equal("3 de diciembre de 2016", ChapterTitles.Describe(new[] { M(3, 12, 2016, null, "ciudad", "comida"), M(3, 12, 2016, null, "comida", "ciudad") }));
        Assert.Equal("Maracaibo", ChapterTitles.Describe(new[] { new ChapterMeta("/a", null, new[] { "noche" }, maracaibo) }));
        Assert.Equal("30 de diciembre de 2026 – 2 de enero de 2027", ChapterTitles.Describe(new[] { new ChapterMeta("/a", new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero), Array.Empty<string>()), new ChapterMeta("/b", new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero), Array.Empty<string>()) }));
        // an image tag only when nothing says where or when
        Assert.Equal("Ciudad y comida", ChapterTitles.Describe(new[] { new ChapterMeta("/a", null, new[] { "ciudad", "comida" }), new ChapterMeta("/b", null, new[] { "comida", "ciudad" }) }));
        Assert.Null(ChapterTitles.Describe(Array.Empty<ChapterMeta>()));
    }

    [Fact]
    public void ChapterTitlesIgnoreItemsWithoutRealDate()
    {
        // The analysis passes a null date for mtime-sourced items.
        var items = new[]
        {
            new ChapterMeta("/a", null, new[] { "montaña" }),
            new ChapterMeta("/b", null, new[] { "montaña" }),
            new ChapterMeta("/c", new DateTimeOffset(2021, 6, 13, 0, 0, 0, TimeSpan.Zero), new[] { "montaña" }),
        };
        Assert.Equal("13 de junio de 2021", ChapterTitles.Describe(items));
        Assert.Equal("Montaña", ChapterTitles.Describe(items.Take(2).ToList()));
    }

    [Fact]
    public void ASingleSongUsesTheSuggestedChaptersAtLeastTenSecondsApart()
    {
        var all = TestData.Media().Where(m => m.Kind == ClipKind.Photo).OrderBy(m => m.CapturedAt).Select(m => m.Path).ToList();
        var suggested = new List<ChapterInsight>
        {
            new("Playa", all.Take(6).ToList()),
            new("Paseo", new List<string> { all[6] }),
            new("Ciudad", all.Skip(7).Take(8).ToList()),
            new("Noche", all.Skip(15).ToList()),
            new("Fantasma", new List<string> { "/media/not-in-film.jpg" }),
        };
        var oneSong = TestData.Songs().Take(1).ToList();
        var film = Generate(Insights(AllPhotos(), chapters: suggested), songs: oneSong).Films[0];
        Assert.True(film.Chapters.Count >= 2);
        Assert.Equal("Playa", film.Chapters[0].Title);
        Assert.Equal(0, film.Chapters[0].Time);
        Assert.DoesNotContain(film.Chapters, c => c.Title == "Fantasma");
        for (var i = 1; i < film.Chapters.Count; i++)
        {
            Assert.True(film.Chapters[i].Time - film.Chapters[i - 1].Time >= 10 - 1e-6);
        }
    }

    [Fact]
    public void ASingleSongWithoutSuggestedChaptersGetsOneChapterForTheSong()
    {
        var film = Generate(Insights(AllPhotos()), songs: TestData.Songs().Take(1).ToList()).Films[0];
        Assert.Single(film.Chapters);
        Assert.Equal(0, film.Chapters[0].Time);
    }
}
