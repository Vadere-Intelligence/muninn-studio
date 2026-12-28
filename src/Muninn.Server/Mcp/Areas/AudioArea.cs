using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Muninn.Core.Audio;
using Muninn.Core.Localization;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp.Areas;

/// <summary>The voices and the sounds placed on a film, and how everything that is heard is mixed.</summary>
internal static class AudioArea
{
    /// <summary>The sounds of the interface of a computer, which the app does not offer either (<c>HIDDEN_CATEGORY</c> of its sounds tab).</summary>
    private const string InterfaceSounds = "ui";

    private const string AtHelp = "Second of the section where it begins, as in scene.list.";
    private const string PieceHelp = "The piece, by its id in audio.view.";

    // ---- arguments ----

    public sealed record SayArgs : FilmJobArgs
    {
        [Description("What to say. The voices Muninn has are of Spanish from Spain. Not needed with 'instead_of', to say the same with another voice or speed.")]
        [AgentText]
        [MinLength(1)]
        [MaxLength(20_000)]
        public string? Text { get; init; }

        [Description("The voice, by its id in audio.options. Without it, the first one.")]
        [AgentText]
        public string? Voice { get; init; }

        [Description("How fast, 0.7 to 1.4. 1 is normal.")]
        [Range(0.7, 1.4)]
        public double Speed { get; init; } = 1;

        [Description(AtHelp)]
        [Range(0.0, 1_000_000.0)]
        public double? At { get; init; }

        [Description("Instead of 'at', a piece that Muninn had read, by its id in audio.view: this takes its place and keeps its volume and the rest.")]
        [AgentText]
        public string? InsteadOf { get; init; }
    }

    public sealed record AddVoiceArgs : FilmEditArgs
    {
        [Description("Full paths of sound files with a voice, or with anything else that is to be heard over the music. They go one after the other, half a second apart.")]
        [AgentPath(PathRole.Song)]
        [MinLength(1)]
        [MaxLength(100)]
        public required IReadOnlyList<CheckedPath> Files { get; init; }

        [Description(AtHelp)]
        [Range(0.0, 1_000_000.0)]
        public required double At { get; init; }
    }

    public sealed record ListSoundsArgs
    {
        [Description("Words to look for in their names and tags, in English or Spanish.")]
        [AgentText]
        [MaxLength(100)]
        public string? Text { get; init; }

        [Description("Only this category, by its id in audio.options.")]
        [AgentText]
        public string? Category { get; init; }

        [Description("From which position, from 1.")]
        [Range(1, 1_000_000)]
        public int FromPosition { get; init; } = 1;

        [Description("How many at most, 1 to 200.")]
        [Range(1, 200)]
        public int Most { get; init; } = 40;
    }

    public sealed record AddSoundArgs : FilmEditArgs
    {
        [Description("The sound, by its id in sound.list.")]
        [AgentText]
        public required string Sound { get; init; }

        [Description("Seconds of the section where it is heard: once for each one.")]
        [MinLength(1)]
        [MaxLength(200)]
        [Range(0.0, 1_000_000.0)]
        public required IReadOnlyList<double> At { get; init; }
    }

    public sealed record BandArg
    {
        [Description("Which of the three bands, 1 to 3, from low to high.")]
        [Range(1, 3)]
        public required int Band { get; init; }

        [Description("Its frequency, 60 to 16000 Hz.")]
        [Range(60.0, 16_000.0)]
        public double? Hz { get; init; }

        [Description("How much more or less, -12 to 12 dB.")]
        [Range(-12.0, 12.0)]
        public double? Db { get; init; }

        [Description("How narrow, 0.3 (wide) to 4 (narrow).")]
        [Range(0.3, 4.0)]
        public double? Width { get; init; }
    }

    public sealed record EqualiserArg
    {
        [Description("One that is ready, by its id in audio.options. The rest is changed from it.")]
        [AgentText]
        public string? Preset { get; init; }

        [Description("Takes the equaliser off.")]
        public bool Off { get; init; }

        [Description("Where the low sounds end, 40 to 600 Hz.")]
        [Range(40.0, 600.0)]
        public double? LowHz { get; init; }

        [Description("How much more or less of them, -12 to 12 dB.")]
        [Range(-12.0, 12.0)]
        public double? LowDb { get; init; }

        [Description("The bands in between.")]
        [MaxLength(3)]
        public IReadOnlyList<BandArg>? Bands { get; init; }

        [Description("Where the high sounds begin, 2000 to 16000 Hz.")]
        [Range(2_000.0, 16_000.0)]
        public double? HighHz { get; init; }

        [Description("How much more or less of them, -12 to 12 dB.")]
        [Range(-12.0, 12.0)]
        public double? HighDb { get; init; }
    }

    public enum Enhance
    {
        None,
        VoiceClear,
        Warm,
    }

    public sealed record CurvePointArg
    {
        [Description("Seconds from where the piece begins.")]
        [Range(0.0, 36_000.0)]
        public required double At { get; init; }

        [Description("Volume there, 0 to 2. 1 leaves it as it is.")]
        [Range(0.0, 2.0)]
        public required double Volume { get; init; }
    }

    public sealed record ChangeArgs : FilmEditArgs
    {
        [Description(PieceHelp)]
        [AgentText]
        public required string Piece { get; init; }

        [Description(AtHelp)]
        [Range(0.0, 1_000_000.0)]
        public double? At { get; init; }

        [Description("How loud, 0 to 2. 1 is as it is.")]
        [Range(0.0, 2.0)]
        public double? Volume { get; init; }

        [Description("Seconds it takes to come in: up to 5, and no more than half of the piece.")]
        [Range(0.0, 5.0)]
        public double? FadeIn { get; init; }

        [Description("Seconds it takes to leave: up to 5, and no more than half of the piece.")]
        [Range(0.0, 5.0)]
        public double? FadeOut { get; init; }

        [Description("How the volume goes up and down along the piece: two points or more. An empty list takes it off.")]
        [MaxLength(200)]
        public IReadOnlyList<CurvePointArg>? Curve { get; init; }

        [Description("Its name in the editor.")]
        [AgentText]
        [MaxLength(120)]
        public string? Name { get; init; }

        [Description("Takes the noise out of a voice.")]
        public bool? Clean { get; init; }

        [Description("Makes a voice clearer or warmer.")]
        public Enhance? Enhance { get; init; }

        [Description("Equaliser: what is not said stays as it was.")]
        public EqualiserArg? Equalizer { get; init; }
    }

    public sealed record RemoveArgs : FilmEditArgs
    {
        [Description("The pieces, by their id in audio.view.")]
        [AgentText]
        [MinLength(1)]
        public required IReadOnlyList<string> Pieces { get; init; }
    }

    public sealed record TrackArg
    {
        [Description("How loud all of it, 0 to 2. 1 is as it is.")]
        [Range(0.0, 2.0)]
        public double? Volume { get; init; }

        [Description("Not heard.")]
        public bool? Muted { get; init; }

        [Description("Only this one is heard, with the others that have it too.")]
        public bool? Alone { get; init; }
    }

    public sealed record MusicTrackArg
    {
        [Description("Not heard. The volume of each song is that of music.set.")]
        public bool? Muted { get; init; }

        [Description("Only this one is heard, with the others that have it too.")]
        public bool? Alone { get; init; }

        [Description("Equaliser: what is not said stays as it was.")]
        public EqualiserArg? Equalizer { get; init; }
    }

    public sealed record OriginalTrackArg
    {
        [Description("How loud all of it, 0 to 2. 1 is as it is.")]
        [Range(0.0, 2.0)]
        public double? Volume { get; init; }

        [Description("Not heard.")]
        public bool? Muted { get; init; }

        [Description("Only this one is heard, with the others that have it too.")]
        public bool? Alone { get; init; }

        [Description("Takes the noise out: wind, hum.")]
        public bool? Clean { get; init; }

        [Description("Makes the voices clearer or warmer.")]
        public Enhance? Enhance { get; init; }

        [Description("Equaliser: what is not said stays as it was.")]
        public EqualiserArg? Equalizer { get; init; }
    }

    public enum Amount
    {
        Soft,
        Normal,
        Strong,
    }

    public sealed record LowerMusicArg
    {
        [Description("The music goes down by itself when something else is heard.")]
        public bool? On { get; init; }

        [Description("How much.")]
        public Amount? Amount { get; init; }

        [Description("When a voice of the film speaks.")]
        public bool? ForVoices { get; init; }

        [Description("When a video sounds.")]
        public bool? ForVideos { get; init; }

        [Description("When a sound effect is heard.")]
        public bool? ForEffects { get; init; }
    }

    public sealed record MixArgs : FilmEditArgs
    {
        [Description("The sound the videos were recorded with. Each video has its own volume too (scene.sound).")]
        public OriginalTrackArg? Original { get; init; }

        [Description("The songs.")]
        public MusicTrackArg? Music { get; init; }

        [Description("The voices put on the film.")]
        public TrackArg? Voice { get; init; }

        [Description("The sounds of sound.add.")]
        public TrackArg? Effects { get; init; }

        [Description("The music gives way to what is said.")]
        public LowerMusicArg? LowerMusic { get; init; }

        [Description("How loud the music is while a video is on screen, 0 to 1. A video can have its own (scene.sound).")]
        [Range(0.0, 1.0)]
        public double? MusicUnderVideos { get; init; }
    }

    // ---- answers ----

    private sealed record BandView(int Band, double Hz, double Db, double Width);

    private sealed record EqualiserView(double LowHz, double LowDb, IReadOnlyList<BandView> Bands, double HighHz, double HighDb);

    private sealed record PointView(double At, double Volume);

    private sealed record PieceView(string Id, string Track, ToldView? Name, string? Made, string File, double Start, double Seconds, ToldView? Says, string? Voice, double Volume, double? FadeIn, double? FadeOut, IReadOnlyList<PointView>? Curve, EqualiserView? Equalizer, bool? Clean, string? Enhance, double? SecondsAfterTheEnd, bool? Silent, IReadOnlyList<string>? OverOtherVoices);

    private sealed record PiecesView(int Count, int? Next, IReadOnlyList<PieceView> Pieces);

    private sealed record TrackView(double? Volume, bool Heard, bool? Muted, bool? Alone, bool? Clean, string? Enhance, EqualiserView? Equalizer);

    private sealed record LowerView(bool On, string Amount, bool ForVoices, bool ForVideos, bool ForEffects);

    private sealed record MixView(TrackView? Original, TrackView? Music, TrackView? Voice, TrackView? Effects, LowerView LowerMusic, double MusicUnderVideos, IReadOnlyList<string> Credits);

    private sealed record SpokenView(string Text, string? Voice);

    public static IEnumerable<AgentAction> Actions()
    {
        yield return AgentAction.Create<NoArgs>("audio.options", "What there is for the sound: voices that read, automatic subtitles, categories of sounds and equalisers that are ready, and what is not installed.", AgentEffect.Reads, OptionsAsync);
        yield return AgentAction.Create<SceneArea.PageArgs>("audio.view", "The voices and sounds placed on a section, with their ids and times, how everything is mixed, and the credits that the songs and sounds ask for.", AgentEffect.Reads, ViewAsync);
        yield return AgentAction.Planned<SayArgs>("voice.say", "Has a voice of Muninn read a text over the film. It is made on this computer.", AgentEffect.Edits, longJob: true, PlanSayAsync);
        yield return AgentAction.Create<AddVoiceArgs>("voice.add", "Puts sound files with a voice over the film. (A voice cannot be recorded from here.)", AgentEffect.Edits, AddVoiceAsync);
        yield return AgentAction.Create<ListSoundsArgs>("sound.list", "The sound effects and ambiences Muninn brings (the extra 'sounds'), free to use, with their id for sound.add.", AgentEffect.Reads, ListSoundsAsync);
        yield return AgentAction.Create<AddSoundArgs>("sound.add", "Puts a sound of sound.list on the film, once or several times.", AgentEffect.Edits, AddSoundAsync);
        yield return AgentAction.Create<ChangeArgs>("audio.change", "Moves a voice or a sound, or changes how it is heard: volume, fades, curve, noise, equaliser. For what is seen, text.set and layer.set.", AgentEffect.Edits, ChangeAsync);
        yield return AgentAction.Create<RemoveArgs>("audio.remove", "Takes voices or sounds out of the film.", AgentEffect.Edits, (c, a, ct) => PictureSupport.EditAsync(c, a.Film, a.Revision, a.Section, "audio.remove", new { a.Pieces }, ct));
        yield return AgentAction.Create<MixArgs>("audio.mix", "How the sound of the videos, the music, the voices and the effects are heard together. The answer says how the mix is left.", AgentEffect.Edits, MixAsync);
    }

    // ---- looking ----

    private static async Task<AgentReply> OptionsAsync(AgentContext context, NoArgs args, CancellationToken ct)
    {
        var tools = await context.Engine.CallAsync("audio.tools", args, null, ct).ConfigureAwait(false);
        var speech = tools.GetProperty("speech");
        var subtitles = tools.GetProperty("subtitles");
        var library = new AudioLibrary();
        var missing = new List<SentenceText?>
        {
            speech.GetProperty("available").GetBoolean() ? null : Out.Say(Loc.T("mcp.error.no-voices", ("page", Remedies.Page))),
            subtitles.GetProperty("available").GetBoolean() ? null : Out.Say(Loc.T("mcp.error.no-listener", ("page", Remedies.Page))),
            library.Installed ? null : Out.Say(Loc.T("mcp.error.no-sounds")),
        };
        return new AgentReply(new
        {
            voices = speech.GetProperty("voices").EnumerateArray().Select(v => new { voice = v.Str("id"), name = v.Str("name"), gender = v.Str("gender") }).ToList(),
            // the better a model hears, the slower it is
            subtitle_models = subtitles.GetProperty("models").EnumerateArray().Select(m => m.GetString()).ToList(),
            sounds = Sounds(library, null, null).GroupBy(i => i.Category).Select(g => new { category = g.Key, sounds = g.Count() }).ToList(),
            equalizers = Equalisers(tools).Select(p => new { preset = p.Str("id"), name = p.Str("label") }).ToList(),
            not_installed = missing.Any(m => m is not null) ? missing.Where(m => m is not null) : null,
        });
    }

    private static async Task<AgentReply> ViewAsync(AgentContext context, SceneArea.PageArgs args, CancellationToken ct)
    {
        var film = await context.OpenAsync(args.Film, ct).ConfigureAwait(false);
        var pieces = await PictureSupport.ReadAsync<PiecesView>(context, "audio.pieces", film, args.Section, new { args.FromPosition, args.Most, filmSeconds = PictureSupport.FilmSeconds(film, args.Section) }, ct).ConfigureAwait(false);
        var mix = await PictureSupport.ReadAsync<MixView>(context, "audio.mix", film, args.Section, new { }, ct).ConfigureAwait(false);
        return new AgentReply(new { film = film.Handle, film.Revision, duration_seconds = Math.Round(PictureSupport.FilmSeconds(film, args.Section), 2), pieces_in_all = pieces.Count, next_position = pieces.Next, pieces = pieces.Pieces.Select(Told), mix });
    }

    private static Task<AgentReply> ListSoundsAsync(AgentContext context, ListSoundsArgs args, CancellationToken ct)
    {
        var library = Library();
        var known = Sounds(library, null, null).Select(i => i.Category).Distinct().ToList();
        if (args.Category is not null && !known.Contains(args.Category))
        {
            throw AgentException.Say("unknown-option", ("name", "category"), ("value", Untrusted.Text(args.Category)), ("known", string.Join(", ", known)));
        }

        var found = Sounds(library, args.Text, args.Category);
        var page = found.Skip(args.FromPosition - 1).Take(args.Most).ToList();
        return Task.FromResult(new AgentReply(new
        {
            sounds_found = found.Count,
            next_position = args.FromPosition - 1 + page.Count < found.Count ? args.FromPosition + page.Count : (int?)null,
            sounds = page.Select(i => new { sound = i.Id, name = AudioLibrary.TitleOf(i), i.Category, seconds = Math.Round(i.Duration, 1), i.Kind, asks_for_credit = string.IsNullOrWhiteSpace(i.Credit) ? (bool?)null : true }),
        }));
    }

    // ---- voices and sounds ----

    private static async Task<AgentPlan> PlanSayAsync(AgentContext context, SayArgs args, CancellationToken ct)
    {
        var film = await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false);
        if ((args.At is null) == (args.InsteadOf is null))
        {
            throw AgentException.Say("one-of", ("fields", "at, instead_of"));
        }

        var voices = new PiperSynthesizer().Voices();
        if (voices.Count == 0)
        {
            throw AgentException.Say("no-voices", ("page", Remedies.Page));
        }

        var before = args.InsteadOf is null ? null : await PictureSupport.ReadAsync<SpokenView>(context, "voice.spoken", film, args.Section, new { piece = args.InsteadOf }, ct).ConfigureAwait(false);
        var text = args.Text ?? before?.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw AgentException.Say("empty-value", ("name", "text"));
        }

        var voice = args.Voice ?? before?.Voice;
        if (args.Voice is not null && voices.All(v => v.Id != args.Voice))
        {
            throw AgentException.Say("unknown-option", ("name", "voice"), ("value", Untrusted.Text(args.Voice)), ("known", string.Join(", ", voices.Select(v => v.Id))));
        }

        RequireInside(film, args.Section, args.At);
        return PictureSupport.Plan(film, async work =>
        {
            context.Progress(new JobProgress("speaking", 0, 0));
            var made = await context.Engine.CallAsync("tts.speak", new { text, voice, args.Speed }, null, work).ConfigureAwait(false);
            var sound = new { file = made.GetProperty("file").GetString(), duration = made.GetProperty("duration").GetDouble(), origin = "speech", text, voice = made.GetProperty("voice").GetString(), credit = made.Str("credit") };
            return await PlaceAsync(context, args.Film, args.Revision, args.Section, "voice.place", new { sounds = new[] { sound }, args.At, args.InsteadOf }, args.InsteadOf, work).ConfigureAwait(false);
        });
    }

    private static async Task<AgentReply> AddVoiceAsync(AgentContext context, AddVoiceArgs args, CancellationToken ct)
    {
        Preflight.Require(Preflight.Media());
        RequireInside(await PictureSupport.ForEditAsync(context, args.Film, args.Revision, ct).ConfigureAwait(false), args.Section, args.At);
        var items = (await context.Engine.CallAsync("audio.import", new { files = args.Files }, null, ct).ConfigureAwait(false)).GetProperty("items").EnumerateArray().ToList();
        if (items.FindIndex(i => !(Number(i, "duration") > 0)) is >= 0 and var wrong)
        {
            throw AgentException.Say("no-sound-in-file", ("path", Untrusted.Text(args.Files[wrong].Value, 300)));
        }

        var sounds = items.Select(i => new { file = i.Str("file"), duration = Number(i, "duration"), label = i.Str("title"), origin = "import" }).ToList();
        return await PlaceAsync(context, args.Film, args.Revision, args.Section, "voice.place", new { sounds, args.At }, null, ct).ConfigureAwait(false);
    }

    private static async Task<AgentReply> AddSoundAsync(AgentContext context, AddSoundArgs args, CancellationToken ct)
    {
        if (Library().Find(args.Sound) is not { } sound || sound.Kind == "music" || sound.Category == InterfaceSounds)
        {
            throw AgentException.Say("unknown-sound", ("sound", Untrusted.Text(args.Sound)));
        }

        var clip = (await context.Engine.CallAsync("library.use", new { id = sound.Id }, null, ct).ConfigureAwait(false)).GetProperty("clip");
        return await PlaceAsync(context, args.Film, args.Revision, args.Section, "sound.place", new { clip, args.At }, null, ct).ConfigureAwait(false);
    }

    private static async Task<AgentReply> ChangeAsync(AgentContext context, ChangeArgs args, CancellationToken ct)
    {
        if (args is { At: null, Volume: null, FadeIn: null, FadeOut: null, Curve: null, Name: null, Clean: null, Enhance: null, Equalizer: null })
        {
            throw AgentException.Say("one-of", ("fields", "at, volume, fade_in, fade_out, curve, name, clean, enhance, equalizer"));
        }

        Check(args.Equalizer);
        var presets = Equalisers(await context.Engine.CallAsync("audio.tools", new { }, null, ct).ConfigureAwait(false));
        return await PlaceAsync(context, args.Film, args.Revision, args.Section, "audio.change", new { args.Piece, args.At, args.Volume, args.FadeIn, args.FadeOut, args.Curve, args.Name, args.Clean, args.Enhance, args.Equalizer, presets }, args.Piece, ct).ConfigureAwait(false);
    }

    /// <summary>An edit of the pieces, and how the ones it was about are left.</summary>
    /// <param name="piece">The one it changes; without it, the ones that are new.</param>
    private static async Task<AgentReply> PlaceAsync(AgentContext context, CheckedPath film, long revision, int? section, string rule, object given, string? piece, CancellationToken ct)
    {
        PiecesView? left = null;
        return await MontageSupport.EditAsync(context, film, revision, async draft =>
        {
            var before = Pieces(draft.Section(section)).ToHashSet(StringComparer.Ordinal);
            var filmSeconds = PictureSupport.FilmSeconds(draft.Film, section);
            var args = JsonSerializer.SerializeToNode(given, given.GetType(), AgentJson.Rule)!.AsObject();
            args["filmSeconds"] = filmSeconds;
            await draft.RuleAsync(section, rule, args, ct).ConfigureAwait(false);
            var pieces = piece is null ? Pieces(draft.Section(section)).Where(id => !before.Contains(id)).ToList() : new List<string> { piece };
            left = ReadViews.To<PiecesView>(await draft.ReadAsync(section, "audio.pieces", new { pieces, filmSeconds, most = 200 }, ct).ConfigureAwait(false));
        }, ct, _ => new { pieces = left!.Pieces.Select(Told) }).ConfigureAwait(false);
    }

    private static async Task<AgentReply> MixAsync(AgentContext context, MixArgs args, CancellationToken ct)
    {
        if (args is { Original: null, Music: null, Voice: null, Effects: null, LowerMusic: null, MusicUnderVideos: null })
        {
            throw AgentException.Say("one-of", ("fields", "original, music, voice, effects, lower_music, music_under_videos"));
        }

        Check(args.Original?.Equalizer);
        Check(args.Music?.Equalizer);
        var presets = Equalisers(await context.Engine.CallAsync("audio.tools", new { }, null, ct).ConfigureAwait(false));
        MixView? left = null;
        return await MontageSupport.EditAsync(context, args.Film, args.Revision, async draft =>
        {
            await draft.RuleAsync(args.Section, "audio.mix", new { args.Original, args.Music, args.Voice, args.Effects, args.LowerMusic, args.MusicUnderVideos, presets }, ct).ConfigureAwait(false);
            left = ReadViews.To<MixView>(await draft.ReadAsync(args.Section, "audio.mix", new { }, ct).ConfigureAwait(false));
        }, ct, _ => new { mix = left }).ConfigureAwait(false);
    }

    // ---- shared ----

    /// <summary>Said before minutes of work, and again by the rule when it puts the piece there.</summary>
    private static void RequireInside(OpenFilm film, int? section, double? at)
    {
        var seconds = PictureSupport.FilmSeconds(film, section);
        if (at >= seconds)
        {
            throw AgentException.Say("outside-film", ("at", at), ("seconds", Math.Round(seconds, 1)));
        }
    }

    private static void Check(EqualiserArg? equaliser)
    {
        if (equaliser is { Off: true } and not { Preset: null, LowHz: null, LowDb: null, Bands: null, HighHz: null, HighDb: null })
        {
            throw AgentException.Say("one-of", ("fields", "off, preset, low_hz, low_db, bands, high_hz, high_db"));
        }
    }

    private static object Told(PieceView p)
    {
        return new
        {
            piece = p.Id,
            p.Track,
            p.Name,
            made_by = p.Made,
            file = Path.GetFileName(p.File),
            start_seconds = p.Start,
            p.Seconds,
            p.Says,
            p.Voice,
            p.Volume,
            p.FadeIn,
            p.FadeOut,
            p.Curve,
            p.Equalizer,
            p.Clean,
            p.Enhance,
            // what goes on after the last picture is not heard
            seconds_after_the_end = p.SecondsAfterTheEnd,
            // its track is muted, or another one is alone
            not_heard_in_the_mix = p.Silent,
            at_the_same_time_as = p.OverOtherVoices,
        };
    }

    private static IEnumerable<string> Pieces(Film film)
    {
        return film.Tracks.Audio.SelectMany(t => t.Clips).Select(c => c.Id);
    }

    private static AudioLibrary Library()
    {
        var library = new AudioLibrary();
        return library.Installed ? library : throw AgentException.Say("no-sounds");
    }

    private static IReadOnlyList<LibraryItem> Sounds(AudioLibrary library, string? text, string? category)
    {
        return library.Search(text, "sound", category).Where(i => i.Category != InterfaceSounds).ToList();
    }

    private static List<JsonElement> Equalisers(JsonElement tools)
    {
        return tools.GetProperty("presets").EnumerateArray().Where(p => p.TryGetProperty("eq", out var eq) && eq.ValueKind == JsonValueKind.Object).ToList();
    }

    private static double? Number(JsonElement value, string name)
    {
        return value.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.Number ? found.GetDouble() : null;
    }
}
