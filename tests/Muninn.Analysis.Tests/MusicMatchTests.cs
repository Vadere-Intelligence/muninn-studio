using Muninn.Analysis.Music;
using Muninn.Core.Audio;
using Xunit;

namespace Muninn.Analysis.Tests;

public sealed class MusicMatchTests
{
    private const int Rate = AudioFeatureExtractor.SampleRate;

    private static float[] Tone(double seconds, double amplitude, params double[] hz)
    {
        var n = (int)(seconds * Rate);
        var x = new float[n];
        for (var i = 0; i < n; i++)
        {
            double v = 0;
            foreach (var f in hz)
            {
                // a few harmonics, like a real instrument
                v += Math.Sin(2 * Math.PI * f * i / Rate) + 0.4 * Math.Sin(2 * Math.PI * 2 * f * i / Rate) + 0.2 * Math.Sin(2 * Math.PI * 3 * f * i / Rate);
            }

            x[i] = (float)(amplitude * v / hz.Length / 1.6);
        }

        return x;
    }

    // ---- mood space

    [Fact]
    public void Normalize_sums_to_one_and_cosine_is_scale_free()
    {
        var v = Moods.Normalize(new double[] { 2, 2, 0, 0, 0, 0, 0 });
        Assert.Equal(1.0, v.Sum(), 6);
        Assert.Equal(1.0, Moods.Cosine(v, new double[] { 5, 5, 0, 0, 0, 0, 0 }), 6);
        Assert.Equal(0.0, Moods.Cosine(v, new double[] { 0, 0, 1, 0, 0, 0, 0 }), 6);
        Assert.Equal(1.0 / Moods.Count, Moods.Normalize(new double[Moods.Count])[3], 6);
    }

    // ---- mood of the photos

    private static (MoodPrompt[] Prompts, float[][] Embeddings) Synthetic()
    {
        var prompts = new[]
        {
            new MoodPrompt("beach", "de playa", ("joyful", 0.8), ("calm", 0.2)),
            new MoodPrompt("old photo", "antiguas", ("nostalgic", 1.0)),
            new MoodPrompt("wedding", "de boda", ("romantic", 1.0)),
        };
        var embeddings = new[] { Axis(0), Axis(1), Axis(2) };
        return (prompts, embeddings);
    }

    private static float[] Axis(int i)
    {
        var v = new float[8];
        v[i] = 1;
        return v;
    }

    [Fact]
    public void Photos_close_to_a_prompt_take_its_mood_and_phrase()
    {
        var (prompts, embeddings) = Synthetic();
        var analyzer = new PhotoMoodAnalyzer(prompts, embeddings);
        var beach = Enumerable.Range(0, 5).Select(_ => new PhotoSignal(Axis(0))).ToList();
        var mood = analyzer.Analyze(beach);
        Assert.Equal(Moods.Index("joyful"), Moods.Top(mood.Vector, 1)[0]);
        Assert.Equal("de playa", mood.Phrase);
        Assert.Equal(1.0, mood.Vector.Sum(), 6);
        Assert.Equal(5, mood.Photos);
    }

    [Fact]
    public void Old_capture_dates_push_towards_nostalgia()
    {
        var (prompts, embeddings) = Synthetic();
        var analyzer = new PhotoMoodAnalyzer(prompts, embeddings);
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var recent = Enumerable.Range(0, 4).Select(_ => new PhotoSignal(Axis(0), now.AddDays(-30))).ToList();
        var old = Enumerable.Range(0, 4).Select(_ => new PhotoSignal(Axis(0), new DateTimeOffset(1998, 7, 12, 0, 0, 0, TimeSpan.Zero))).ToList();
        var nostalgic = Moods.Index("nostalgic");
        Assert.True(analyzer.Analyze(old, 0, now).Vector[nostalgic] > analyzer.Analyze(recent, 0, now).Vector[nostalgic] + 0.1);
        Assert.Equal(1998, analyzer.Analyze(old, 0, now).MedianYear);
    }

    [Fact]
    public void December_photos_lean_festive_and_videos_raise_energy()
    {
        var (prompts, embeddings) = Synthetic();
        var analyzer = new PhotoMoodAnalyzer(prompts, embeddings);
        var december = Enumerable.Range(0, 4).Select(i => new PhotoSignal(Axis(0), new DateTimeOffset(2025, 12, 24 + i % 2, 0, 0, 0, TimeSpan.Zero))).ToList();
        var plain = Enumerable.Range(0, 4).Select(_ => new PhotoSignal(Axis(0), new DateTimeOffset(2025, 8, 3, 0, 0, 0, TimeSpan.Zero))).ToList();
        var festive = Moods.Index("festive");
        Assert.True(analyzer.Analyze(december).Vector[festive] > analyzer.Analyze(plain).Vector[festive]);
        Assert.True(analyzer.Analyze(plain, 1.0).Energy > analyzer.Analyze(plain, 0).Energy);
    }

    [Fact]
    public void No_usable_photos_give_a_neutral_mood()
    {
        var (prompts, embeddings) = Synthetic();
        var mood = new PhotoMoodAnalyzer(prompts, embeddings).Analyze(new[] { new PhotoSignal(new float[3]) });
        Assert.Equal(0, mood.Photos);
    }

    [Fact]
    public void Default_prompts_only_use_known_moods()
    {
        foreach (var prompt in PhotoMoodAnalyzer.DefaultPrompts)
        {
            Assert.All(prompt.Moods, m => Assert.Contains(m.Mood, Moods.Ids));
        }
    }

    // ---- audio features on synthetic signals

    [Fact]
    public void Loud_bright_music_has_more_energy_than_quiet_dark_music()
    {
        var quiet = AudioFeatureExtractor.Compute(Tone(6, 0.03, 130.8), Rate, 60);
        var loud = AudioFeatureExtractor.Compute(Tone(6, 0.6, 1046.5, 1318.5, 1568), Rate, 140);
        Assert.True(loud.RmsDb > quiet.RmsDb + 10);
        Assert.True(loud.CentroidHz > quiet.CentroidHz);
        Assert.True(loud.Energy > quiet.Energy + 0.3);
        Assert.InRange(loud.Energy, 0, 1);
        Assert.InRange(quiet.Energy, 0, 1);
    }

    [Fact]
    public void A_major_chord_reads_major_and_a_minor_chord_reads_minor()
    {
        var major = AudioFeatureExtractor.Compute(Tone(6, 0.3, 261.63, 329.63, 392.00, 130.81), Rate, 0);
        var minor = AudioFeatureExtractor.Compute(Tone(6, 0.3, 220.00, 261.63, 329.63, 110.00), Rate, 0);
        Assert.True(major.Mode > 0, $"major mode {major.Mode}");
        Assert.True(minor.Mode < 0, $"minor mode {minor.Mode}");
    }

    [Fact]
    public void Silence_gives_zero_energy_without_failing()
    {
        var f = AudioFeatureExtractor.Compute(new float[Rate * 3], Rate, 0);
        Assert.True(f.RmsDb <= -60);
        Assert.True(f.Energy < 0.3);
    }

    [Fact]
    public void Features_place_slow_minor_music_as_calm_or_nostalgic_and_fast_loud_major_as_joyful_or_festive()
    {
        var slow = SongMood.FromFeatures(new AudioFeatures { Bpm = 62, RmsDb = -30, DynamicsDb = 3, CentroidHz = 900, Mode = -0.8, Energy = 0.12 });
        var fast = SongMood.FromFeatures(new AudioFeatures { Bpm = 150, RmsDb = -13, DynamicsDb = 3, CentroidHz = 2600, Mode = 0.8, Energy = 0.9 });
        var slowTop = Moods.Top(slow, 2).Select(i => Moods.Ids[i]).ToList();
        var fastTop = Moods.Top(fast, 2).Select(i => Moods.Ids[i]).ToList();
        Assert.Contains("nostalgic", slowTop);
        Assert.Contains("calm", slowTop);
        Assert.True(fastTop.Contains("joyful") || fastTop.Contains("festive") || fastTop.Contains("playful"), string.Join(",", fastTop));
        Assert.DoesNotContain("calm", fastTop);
    }

    [Fact]
    public void Manifest_tags_and_category_place_library_songs()
    {
        var wedding = SongMood.FromManifest("music-calm", new[] { "arpa", "clásica", "boda", "harp", "wedding" });
        Assert.Equal("calm", Moods.Ids[Moods.Top(wedding, 1)[0]]);
        Assert.True(wedding[Moods.Index("romantic")] > 0.2);
        var party = SongMood.FromManifest("music-happy", new[] { "fiesta", "celebración", "cumpleaños" });
        Assert.True(party[Moods.Index("festive")] > 0.3);
    }

    // ---- matching

    private static SongProfile Song(string id, string mood, double energy, double bpm = 100, double duration = 200, string? category = null, params string[] tags)
    {
        var v = new double[Moods.Count];
        v[Moods.Index(mood)] = 1;
        return new SongProfile(id, id, "library", duration, Moods.Normalize(v), energy, bpm, category, null, tags);
    }

    private static MoodProfile Film(string mood, double energy, int? year = null, string? phrase = null)
    {
        var v = new double[Moods.Count];
        v[Moods.Index(mood)] = 1;
        return new MoodProfile(Moods.Normalize(v), energy, year, phrase, 10);
    }

    [Fact]
    public void The_song_with_the_same_mood_wins()
    {
        var songs = new[] { Song("calm", "calm", 0.2, 70), Song("party", "festive", 0.9, 140), Song("old", "nostalgic", 0.3, 75) };
        var best = MusicMatcher.Suggest(Film("calm", 0.2), 0.25, 180, songs, 3);
        Assert.Equal("calm", best[0].Song.Id);
        var party = MusicMatcher.Suggest(Film("festive", 0.85), 0.85, 180, songs, 3);
        Assert.Equal("party", party[0].Song.Id);
    }

    [Fact]
    public void Tempo_and_energy_break_ties_between_equal_moods()
    {
        var songs = new[] { Song("fast", "joyful", 0.9, 150), Song("gentle", "joyful", 0.3, 80) };
        Assert.Equal("gentle", MusicMatcher.Suggest(Film("joyful", 0.3), 0.2, 180, songs, 1)[0].Song.Id);
        Assert.Equal("fast", MusicMatcher.Suggest(Film("joyful", 0.9), 0.9, 180, songs, 1)[0].Song.Id);
    }

    [Fact]
    public void Duration_fit_prefers_songs_that_cover_the_film()
    {
        Assert.True(MusicMatcher.DurationFit(240, 200) > MusicMatcher.DurationFit(60, 200));
        Assert.True(MusicMatcher.DurationFit(240, 200) >= MusicMatcher.DurationFit(900, 200));
        Assert.Equal(1.0, MusicMatcher.DurationFit(200, 200), 6);
    }

    [Fact]
    public void Topic_bonus_helps_a_song_tagged_for_the_subject()
    {
        var withTag = Song("beach", "joyful", 0.6, 100, 200, null, "playa", "beach");
        var without = Song("plain", "joyful", 0.6, 100, 200, null, "piano");
        var film = Film("joyful", 0.6, null, "de playa y verano");
        Assert.True(MusicMatcher.Score(film, 0.4, 200, withTag).Score > MusicMatcher.Score(film, 0.4, 200, without).Score);
    }

    [Fact]
    public void Suggestions_are_varied_and_never_repeat()
    {
        var songs = new[]
        {
            Song("a", "calm", 0.2, 70, 200, "music-calm"),
            Song("a2", "calm", 0.2, 70, 200, "music-calm"),
            Song("b", "calm", 0.2, 70, 200, "music-cinematic") with { Mood = Moods.Normalize(new double[] { 0.8, 0, 0, 0, 0.2, 0, 0 }) },
            Song("c", "nostalgic", 0.3, 75, 200, "music-nostalgic"),
        };
        var film = Film("calm", 0.2);
        var picks = MusicMatcher.Suggest(film, 0.25, 180, songs, 4);
        Assert.Equal(4, picks.Count);
        Assert.Equal(4, picks.Select(p => p.Song.Id).Distinct().Count());
        // the twin of the first pick is held back behind a song with a different feel
        var firstTwin = picks[0].Song.Id == "a" ? "a2" : "a";
        Assert.True(picks.FindIndex(p => p.Song.Id == firstTwin) > 1);
    }

    [Fact]
    public void Excluded_songs_are_not_suggested()
    {
        var songs = new[] { Song("a", "calm", 0.2), Song("b", "calm", 0.2) };
        var picks = MusicMatcher.Suggest(Film("calm", 0.2), 0.2, 180, songs, 5, new HashSet<string> { "a" });
        Assert.Equal(new[] { "b" }, picks.Select(p => p.Song.Id).ToArray());
    }

    [Fact]
    public void Segments_split_where_the_mood_changes()
    {
        var chapters = new[]
        {
            new MoodChapter(0, 60, Film("calm", 0.2)),
            new MoodChapter(60, 60, Film("calm", 0.2)),
            new MoodChapter(120, 90, Film("festive", 0.85)),
        };
        var segments = MusicMatcher.Segments(chapters);
        Assert.Equal(2, segments.Count);
        Assert.Equal(120, segments[0].Duration, 6);
        Assert.Equal(120, segments[1].Start, 6);
    }

    [Fact]
    public void Playlist_changes_song_at_a_mood_change_without_repeating()
    {
        var songs = new[]
        {
            Song("calm1", "calm", 0.2, 70, 150), Song("calm2", "calm", 0.2, 70, 150),
            Song("party1", "festive", 0.9, 140, 150), Song("party2", "festive", 0.9, 140, 150),
        };
        var chapters = new[]
        {
            new MoodChapter(0, 150, Film("calm", 0.2)),
            new MoodChapter(150, 150, Film("festive", 0.85)),
        };
        var plan = MusicMatcher.Playlist(chapters, 0.5, 300, songs);
        Assert.Equal(2, plan.Count);
        Assert.StartsWith("calm", plan[0].Song.Id, StringComparison.Ordinal);
        Assert.StartsWith("party", plan[1].Song.Id, StringComparison.Ordinal);
        Assert.Equal(150, plan[1].Start, 6);
        Assert.Equal(plan.Count, plan.Select(p => p.Song.Id).Distinct().Count());
    }

    [Fact]
    public void Playlist_adds_more_songs_of_the_same_mood_for_a_long_segment_and_cuts_the_last_at_the_film_end()
    {
        var songs = new[] { Song("a", "calm", 0.2, 70, 100), Song("b", "calm", 0.2, 70, 100), Song("c", "calm", 0.2, 70, 100) };
        var plan = MusicMatcher.Playlist(new[] { new MoodChapter(0, 230, Film("calm", 0.2)) }, 0.25, 230, songs);
        Assert.Equal(3, plan.Count);
        Assert.Equal(30, plan[2].Duration, 6);
        Assert.Equal(200, plan[2].Start, 6);
    }

    // ---- reasons

    [Fact]
    public void Reason_names_the_shared_moods_and_the_year_of_old_photos()
    {
        var film = new MoodProfile(Moods.Normalize(new double[] { 0.4, 0.05, 0.5, 0, 0.05, 0, 0 }), 0.3, 1998, "antiguas", 8);
        var song = Song("x", "calm", 0.2);
        var mixed = song with { Mood = Moods.Normalize(new double[] { 0.5, 0, 0.5, 0, 0, 0, 0 }) };
        Assert.Equal("Nostálgica y tranquila, como tus fotos de 1998", Reasons.Explain(film, mixed, 2026));
    }

    [Fact]
    public void Reason_uses_the_subject_of_recent_photos_and_falls_back_to_a_plain_line()
    {
        var film = new MoodProfile(Moods.Normalize(new double[] { 0, 0.8, 0, 0, 0, 0.2, 0 }), 0.6, 2025, "de playa y verano", 8);
        var song = Song("x", "joyful", 0.6);
        Assert.Equal("Alegre, como tus fotos de playa y verano", Reasons.Explain(film, song, 2026));
        var bare = film with { Phrase = null };
        Assert.Equal("Alegre, como tus fotos", Reasons.Explain(bare, song, 2026));
    }

    [Fact]
    public void Reason_still_describes_the_song_when_nothing_is_shared()
    {
        var film = Film("festive", 0.85);
        var song = Song("x", "calm", 0.2);
        Assert.StartsWith("Tranquila", Reasons.Explain(film, song, 2026), StringComparison.Ordinal);
    }

    [Fact]
    public void Library_songs_without_features_are_placed_by_their_tags()
    {
        var item = new LibraryItem { Id = "x", Kind = "music", File = "music/x.mp3", Category = "music-nostalgic", Tags = new List<string> { "recuerdos", "piano" }, Duration = 180, Title = "X" };
        var profile = SongMood.ForLibrary(item, null);
        Assert.Equal("nostalgic", Moods.Ids[Moods.Top(profile.Mood, 1)[0]]);
        Assert.Equal(180, profile.Duration);
    }

    [Fact]
    public void Library_songs_are_suggested_by_their_own_title_never_a_translation()
    {
        var item = new LibraryItem { Id = "x", Kind = "music", File = "music/x.mp3", Title = "Carefree", TitleEs = "Despreocupado", Duration = 180 };
        Assert.Equal("Carefree", SongMood.ForLibrary(item, null).Title);
        Assert.Equal("Carefree", AudioLibrary.ToSong(item, "/lib/music/x.mp3").Title);
        Assert.Equal("Despreocupado", AudioLibrary.ToSong(item with { Title = "" }, "/lib/music/x.mp3").Title);
    }
}
