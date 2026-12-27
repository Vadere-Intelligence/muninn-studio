using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Directing;
using Muninn.Core.Model;
using Muninn.Core.Timeline;
using static Muninn.Core.Tests.NewMusicStabilityTests;
using static Muninn.Core.Tests.NewMusicTests;

namespace Muninn.Core.Tests;

/// <summary>Random films (photos, videos, hand-set scenes, a slide, voices, texts, subtitles) through random edits with changes of music in between: what must always hold.</summary>
public class NewMusicRandomTests
{
    /// <summary>A cut goes at most this far to land on a beat.</summary>
    private const double Beat = 0.8;

    private sealed class Run
    {
        private readonly Random _random;
        private readonly bool _photosOnly;
        private readonly Dictionary<string, string> _homes = new(StringComparer.Ordinal);
        private readonly List<string> _log = new();
        private int _next = 500;

        public Run(int seed)
        {
            _random = new Random(seed);
            _photosOnly = seed % 3 == 0;
            Film = Start(seed);
        }

        public Project Film { get; private set; }

        private Project Start(int seed)
        {
            var media = TestData.Media(_random.Next(15, 70), _photosOnly ? 0 : _random.Next(1, 9));
            var songs = new[] { A, B, C, D }.OrderBy(_ => _random.Next()).Take(_random.Next(1, 4)).ToArray();
            var made = Director.Generate(media, songs, TestData.Options(seed, _random.Next(3) == 0 ? "energetic" : "soft") with { Intro = false });
            if (_random.Next(2) == 0)
            {
                made = WithFilm(made, f => f with { Intro = new Intro { Place = "Gijón", Duration = 5, Transition = new Transition { Name = "fade", Duration = 1 } } });
            }

            made = Refit(made, true);
            var count = made.Films[0].Tracks.Visual.Count;
            var over = Enumerable.Range(1, count - 2).Where(i => i % 3 == 1 && Scene(made, i).To - Scene(made, i).From > 2.4).ToList();
            var film = WithVoices(made, over.Select(i => Voice(i, Scene(made, i).From + 0.2, 1 + _random.NextDouble())));
            film = Refit(WithFilm(film, f => f with
            {
                Tracks = f.Tracks with { Audio = f.Tracks.Audio.Append(new AudioTrack { Id = "fx", Kind = AudioTrackKind.Effects, Clips = over.Select(i => Voice(i, Scene(made, i).From + 0.1, 12) with { Id = $"fx{i}" }).ToList() }).ToList() },
                TextItems = over.Select(i => new TextItem { Id = $"t{i}", Text = "x", Anchor = TextAnchor.Time, Start = Math.Round(Scene(made, i).From + 0.5, 3), Duration = 3 }).ToList(),
                Overlays = new List<OverlayItem> { new() { Id = "logo", Anchor = TextAnchor.Time, Start = 0, Duration = Math.Round(Length(made), 1) } },
                // some are the words of a voice, others what a scene says
                Subtitles = new SubtitleTrack { Cues = over.SelectMany(i => new[] { Cue($"w{i}", Scene(made, i).From + 0.3, 0.8), Cue($"s{i}", Scene(made, i + 1).From + 0.1, 0.9) }).Where(c => c.Id[0] == 'w' || !over.Contains(int.Parse(c.Id[1..]) + 1)).ToList() },
            }));
            Assert.Equal(over.Select(i => film.Films[0].Tracks.Visual[i].Id), Sounds(film).Select(c => c.Hook!.To));
            Assert.Equal(over.Select(i => film.Films[0].Tracks.Visual[i].Id), film.Films[0].TextItems.Select(c => c.Hook!.To));
            return film;
        }

        private static SubtitleCue Cue(string id, double start, double seconds)
        {
            return new SubtitleCue { Id = id, Text = id, Start = Math.Round(start, 3), End = Math.Round(start + seconds, 3), Words = new List<SubtitleWord> { new(id, Math.Round(start, 3), Math.Round(start + seconds, 3)) } };
        }

        private Project Scenes(Action<List<Clip>> change)
        {
            var clips = Film.Films[0].Tracks.Visual.ToList();
            change(clips);
            return WithFilm(Film, f => f with { Tracks = f.Tracks with { Visual = clips } });
        }

        public void Step()
        {
            var clips = Film.Films[0].Tracks.Visual;
            var at = _random.Next(clips.Count);
            var before = Film;
            var music = false;
            var (name, edited) = _random.Next(24) switch
            {
                0 when clips.Count > 8 => ("remove", Scenes(c => c.RemoveAt(at))),
                1 => ("add", Scenes(c => c.Insert(at, ProjectEditor.CreateClip(TestData.Media(1, 0)[0] with { Path = $"/media/n{_next}.jpg" }, $"c{_next++}", "soft", Film.Output, _next)))),
                2 => ("move", Scenes(c =>
                {
                    c.RemoveAt(at);
                    c.Insert(_random.Next(c.Count), clips[at]);
                })),
                3 => ("duplicate", Scenes(c => c.Insert(at + 1, clips[at] with { Id = $"c{_next++}" }))),
                4 when clips[at].Duration > 2 => ("split", Scenes(c =>
                {
                    var half = Math.Round(c[at].Duration * 0.4, 3);
                    c[at] = clips[at] with { Duration = half, DurationLocked = true, Transition = new Transition { Name = "fade", Duration = 0, Locked = true } };
                    c.Insert(at + 1, clips[at] with { Id = $"c{_next++}", Duration = clips[at].Duration - half, DurationLocked = true, In = clips[at].Kind == ClipKind.Video ? clips[at].In + half : 0 });
                })),
                5 => ("trim", clips[at].Kind == ClipKind.Video ? Scenes(c => c[at] = c[at] with { Duration = Math.Max(2.5, c[at].Duration - 1), In = c[at].In + 1 }) : Film),
                6 when at < clips.Count - 1 => ("transition", Scenes(c => c[at] = c[at] with { Transition = c[at].Transition! with { Duration = Math.Round(Math.Min(_random.NextDouble() * 3, c[at].Duration / 2), 2), Locked = true } })),
                6 or 7 => ("lock", ProjectEditor.Normalize(Film, new Dictionary<string, double?> { [clips[at].Id] = clips[at].DurationLocked ? null : Math.Round(1 + (_random.NextDouble() * 9), 1) }, null, null)),
                8 => ("photo time", WithTiming(Film, t => t with { PhotoSeconds = t.FixedPhoto is null ? TimeSetting.Fixed(_random.Next(3, 9)) : TimeSetting.Auto })),
                9 => ("slide", WithFilm(Film, f => f with { Intro = f.Intro is null ? null : f.Intro with { Enabled = !f.Intro.Enabled } })),
                10 => ("style", Film with { Style = Film.Style == "soft" ? "travel" : "soft" }),
                11 => ("move a voice", WithFilm(Film, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Voice && t.Clips.Count > 0 ? t with { Clips = t.Clips.Select((c, i) => i == at % t.Clips.Count ? c with { Start = Math.Round(Free(t.Clips, i), 3) } : c).ToList() } : t).ToList() } })),
                12 => ("nothing", Film),
                13 => ("pairs", (at % 2 == 0 ? PortraitPairs.Join(Film, clips[at].Id, null) : PortraitPairs.Split(Film, clips[at].Id, null)) ?? Film),
                14 => ("fit", WithTiming(Film, t => t with { FitToMusic = !t.FitToMusic, FitScope = new[] { FitScopes.Both, FitScopes.Photos, FitScopes.Transitions }[at % 3] })),
                15 => ("fit once", Film),
                16 => ("wanted length", Film),
                17 => ("longer voice", WithFilm(Film, f => f with { Tracks = f.Tracks with { Audio = f.Tracks.Audio.Select(t => t.Kind == AudioTrackKind.Voice && t.Clips.Count > 0 ? t with { Clips = t.Clips.Select((c, i) => i == at % t.Clips.Count ? c with { Duration = c.Duration + 3 } : c).ToList() } : t).ToList() } })),
                _ => ("music", Songs()),
            };
            music = name == "music";
            _log.Add(name);
            if (name == "wanted length")
            {
                // it lasts until the next re-fit, and leaves nothing behind (the songs it does not reach are left out)
                var other = Retimer.Retime(Film, SongFor, target: _random.Next(60, 500));
                if (Film.Films[0].Timing.FitStamp is null && Music(other).Songs.Count(s => !s.Repeat) == Music(Film).Songs.Count(s => !s.Repeat))
                {
                    Same(Film, Refit(other), "after a wanted length: ");
                }

                return;
            }

            Film = Refit(edited, music && _random.Next(2) == 0, name == "fit once");
            Check(before, edited, music);
        }

        /// <summary>A moment where a voice fits without meeting another one.</summary>
        private double Free(List<AudioClip> voices, int index)
        {
            for (var k = 0; k < 30; k++)
            {
                var start = _random.NextDouble() * Math.Max(1, Length(Film) - 3);
                if (voices.Where((_, i) => i != index).All(v => v.Start > start + voices[index].Duration || v.Start + v.Duration < start))
                {
                    return start;
                }
            }

            return voices[index].Start;
        }

        private Project Songs()
        {
            var many = Music(Film).Songs.Count;
            return Listed(Film, l => _random.Next(4) switch
            {
                0 when many > 1 => l.Where((_, i) => i != _random.Next(l.Count)).DefaultIfEmpty(l[0]),
                1 when many < 6 => l.With(_random.Next(l.Count + 1), Added(new[] { A, B, C, D }[_random.Next(4)])),
                _ => l.OrderBy(_ => _random.Next()),
            });
        }

        private string Story => $"{string.Join(", ", _log)}\n";

        private void Check(Project before, Project edited, bool music)
        {
            var film = Film.Films[0];
            var clips = film.Tracks.Visual;
            var visible = ClipTimes.Visible(film);
            var end = Length(Film);
            var fitted = film.Timing.FitStamp is not null;

            Same(Film, Refit(Film), "a second re-fit changes something: ");
            Same(Film, Refit(Refit(Refit(Film))), "a fourth re-fit changes something: ");

            var shortest = 0.0;
            for (var i = 0; i < clips.Count; i++)
            {
                var automatic = clips[i].Kind != ClipKind.Video && (!clips[i].DurationLocked || fitted);
                shortest += automatic ? fitted ? MusicFit.MinPhotoSeconds : TimingCutter.MinSlot : visible[i];
                if (automatic)
                {
                    // (a fit that only touches the transitions leaves a photo at least a quarter of its own time)
                    var least = fitted && film.Timing.FitScope == FitScopes.Transitions ? Math.Min(0.19, 0.24 * (clips[i].FitWeight ?? 1)) : 0.19;
                    Assert.True(visible[i] > least && visible[i] < MusicFit.MaxPhotoSeconds + (2 * Beat), Story + $"scene {i} of {clips.Count} lasts {visible[i]:0.00}");
                }
            }

            // the film ends with its music, unless its scenes cannot be that short (or a fit cannot stretch them that long, or may only shorten the transitions and they are at zero)
            var song = MusicLength(Film);
            var lead = ClipTimes.Lead(film);
            Assert.True(Math.Abs(end - song) < 0.06 || (end > song && lead + shortest > song - (Beat * 2)) || (fitted && end < song) || (end > song && film.Timing is { FitScope: FitScopes.Transitions, FitTransitionFactor: 0 }), Story + $"film {end:0.00}, music {song:0.00}, shortest {lead + shortest:0.00}");

            CheckItems(edited, end);
            if (_photosOnly)
            {
                CheckHome(before, music);
            }
        }

        private void CheckItems(Project edited, double end)
        {
            var film = Film.Films[0];
            Assert.True(film.Overlays[0].Start == 0 && Math.Abs(end - film.Overlays[0].Duration) < 0.02, Story + $"over the whole film: {film.Overlays[0].Start:0.00}+{film.Overlays[0].Duration:0.00} of {end:0.00}, {film.Overlays[0].Hook}");
            var texts = edited.Films[0].TextItems.Zip(film.TextItems).Select(t => (t.First.Id, t.First.Start, t.First.Duration, Now: t.Second.Start, NowLasts: t.Second.Duration)).ToList();
            var voices = Voices(edited).Zip(Voices(Film)).Select(t => (t.First.Id, t.First.Start, t.First.Duration, Now: t.Second.Start, NowLasts: t.Second.Duration)).ToList();
            var sounds = Sounds(edited).Zip(Sounds(Film)).Select(t => (t.First.Id, t.First.Start, t.First.Duration, Now: t.Second.Start, NowLasts: t.Second.Duration)).ToList();
            var cues = edited.Films[0].Subtitles!.Cues.Zip(film.Subtitles!.Cues).Select(t => (t.First.Id, t.First.Start, Duration: t.First.End - t.First.Start, Now: t.Second.Start, NowLasts: t.Second.End - t.Second.Start)).ToList();
            foreach (var (items, waits) in new[] { (texts, false), (voices, true), (sounds, false), (cues, true) })
            {
                var room = items.Sum(i => i.Duration) < end;
                var scene = Where(items == voices ? Voices(Film).Select(v => v.Hook) : items == sounds ? Sounds(Film).Select(v => v.Hook) : items == texts ? film.TextItems.Select(t => t.Hook) : film.Subtitles.Cues.Select(c => c.Hook)).ToList();
                var sorted = items.Select((x, i) => (x.Id, x.Now, End: x.Now + x.NowLasts, Scene: scene[i])).OrderBy(x => x.Now).ToList();
                foreach (var item in items)
                {
                    Assert.Equal(item.Duration, item.NowLasts, 2);
                    Assert.True(item.Now >= 0 && (item.Now + item.NowLasts <= end + 0.01 || item.NowLasts > end), Story + $"{item.Id} at {item.Now:0.00} ends after the film ({end:0.00})");
                }

                for (var i = 0; i < sorted.Count; i++)
                {
                    if (waits && room && i > 0)
                    {
                        Assert.True(sorted[i].Now >= sorted[i - 1].End - 0.004, Story + $"{sorted[i - 1].Id} and {sorted[i].Id} at once: {sorted[i - 1].End:0.00}, {sorted[i].Now:0.00}");
                    }

                    // on its scene, or right after the one before it, or as late as it can be before the next one or the end
                    if (sorted[i].Scene is not { } place)
                    {
                        continue;
                    }

                    var onIt = sorted[i].Now >= place.From - 0.06 && sorted[i].Now <= place.To + 0.01;
                    var waited = waits && i > 0 && sorted[i].Now > place.From && sorted[i].Now - sorted[i - 1].End < 0.01;
                    var limit = waits && i < sorted.Count - 1 ? sorted[i + 1].Now : end;
                    var gaveWay = sorted[i].Now < place.To && (Math.Abs(sorted[i].End - limit) < 0.01 || Math.Abs(sorted[i].End - end) < 0.01);
                    Assert.True(onIt || waited || gaveWay || !room, Story + $"{sorted[i].Id} at {sorted[i].Now:0.00}-{sorted[i].End:0.00} is not on its scene {place.From:0.00}-{place.To:0.00}");
                }
            }

            // it is still the scene it was, unless that one is gone or was cut in two, or somebody moved the item
            foreach (var (was, now) in Hooks(edited).Zip(Hooks(Film)).Where(h => h.First.Hook is { } hook && Math.Abs(hook.Start - h.First.Start) < 0.002 && hook.To[0] == 'c' && !hook.To.Contains('/')))
            {
                var clips = edited.Films[0].Tracks.Visual;
                var i = clips.FindIndex(c => c.Id == was.Hook!.To);
                var split = i >= 0 && i + 1 < clips.Count && clips[i].Transition is { Duration: 0 } && clips[i + 1].Source == clips[i].Source;
                Assert.True(i < 0 || split || was.Hook!.To == now.Hook!.To || now.Hook.To.Contains('/'), Story + $"from {was.Hook} to {now.Hook}");
            }

            // the words of a voice are said when the voice says them
            foreach (var cue in film.Subtitles.Cues.Where(c => c.Hook!.To.StartsWith("clip/", StringComparison.Ordinal)))
            {
                Assert.Equal(cue.Start, cue.Words[0].Start, 2);
            }
        }

        private static List<(SceneHook? Hook, double Start)> Hooks(Project project)
        {
            var film = project.Films[0];
            return Voices(project).Concat(Sounds(project)).Select(c => (c.Hook, c.Start)).Concat(film.TextItems.Select(t => (t.Hook, t.Start))).Concat(film.Subtitles!.Cues.Select(c => (c.Hook, c.Start))).ToList();
        }

        private static List<AudioClip> Sounds(Project project)
        {
            return project.Films[0].Tracks.Audio.First(t => t.Kind == AudioTrackKind.Effects).Clips;
        }

        /// <summary>The scene every item says it is on.</summary>
        private IEnumerable<(double From, double To)?> Where(IEnumerable<SceneHook?> hooks)
        {
            var clips = Film.Films[0].Tracks.Visual;
            return hooks.Select(h => clips.FindIndex(c => c.Id == h!.To) is var i && i >= 0 ? Scene(Film, i) : ((double, double)?)null);
        }

        /// <summary>The songs a film had, in the order they had, give the film it was: after every edit that is not of the music the film of now is remembered.</summary>
        private void CheckHome(Project before, bool music)
        {
            // (a fit that is turned off stays until the songs change)
            var unfitted = before.Films[0].Timing is { FitToMusic: false, FitStamp: not null } && Film.Films[0].Timing.FitStamp is null;
            if (!music || unfitted)
            {
                _homes.Clear();
            }

            var songs = Music(Film).Songs.Where(s => !s.Repeat || Film.Films[0].Timing.FitStamp is not null).ToList();
            var key = string.Join("|", songs.Select(s => $"{s.File}@{s.In}+{(s.Own is { } own && Film.Films[0].Timing.FitStamp is null ? own.Seconds : s.Duration):0.0}{s.Whole}"));
            var picture = string.Join("|", Film.Films[0].Tracks.Visual.Select(c => $"{c.Id} {c.Duration:0.0} {c.Transition?.Duration:0.0}"))
                + string.Join("|", Voices(Film).Select(v => v.Start)) + string.Join("|", Film.Films[0].Subtitles!.Cues.Select(v => v.Start)) + string.Join("|", Film.Films[0].TextItems.Select(v => v.Start));
            if (_homes.TryGetValue(key, out var known))
            {
                Assert.True(known == picture, Story + $"the same songs give another film ({key}): " + string.Join(" ", known.Split("|").Zip(picture.Split("|")).Where(x => x.First != x.Second).Take(4)));
            }

            _homes[key] = picture;
            if (music && !unfitted)
            {
                // straight back to the list of before
                var back = Refit(Listed(Film, _ => Music(before).Songs));
                Same(before, back, "back to the songs of before: ");
            }
        }

        /// <summary>Everything in the two films is the same, to a thousandth of a second (the names of the chapters aside: they are those of the pictures a song had last).</summary>
        private void Same(Project a, Project b, string what)
        {
            var (one, two) = (JsonSerializer.SerializeToNode(a.Films[0], ProjectJson.Options), JsonSerializer.SerializeToNode(b.Films[0], ProjectJson.Options));
            var difference = Difference(one, two, string.Empty);
            Assert.True(difference is null, Story + what + difference);
        }

        private static string? Difference(JsonNode? a, JsonNode? b, string path)
        {
            if (a is JsonObject one && b is JsonObject two)
            {
                return one.Select(p => p.Key).Union(two.Select(p => p.Key)).Where(k => !(path.StartsWith("/chapters", StringComparison.Ordinal) && k == "title") && path != "/titles" && k != "ownCrossfade")
                    .Select(k => Difference(one[k], two[k], $"{path}/{k}")).FirstOrDefault(d => d is not null);
            }

            if (a is JsonArray first && b is JsonArray second)
            {
                return first.Count != second.Count ? $"{path} has {first.Count} and {second.Count}" : first.Zip(second).Select((p, i) => Difference(p.First, p.Second, path is "/chapters" ? path : $"{path}/{i}")).FirstOrDefault(d => d is not null);
            }

            var near = a is JsonValue x && b is JsonValue y && x.TryGetValue<double>(out var m) && y.TryGetValue<double>(out var n) && Math.Abs(m - n) < 0.0035;
            return near || JsonNode.DeepEquals(a, b) || path is "/timing/fitStamp" ? null : $"{path}: {a?.ToJsonString() ?? "nothing"} -> {b?.ToJsonString() ?? "nothing"}";
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhateverIsEditedBetweenChangesOfMusic(int part)
    {
        for (var seed = part * 10; seed < (part + 1) * 10; seed++)
        {
            var run = new Run(seed);
            for (var step = 0; step < 25; step++)
            {
                try
                {
                    run.Step();
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"seed {seed}, step {step}: {ex.Message}", ex);
                }
            }
        }
    }
}

internal static class ListEdits
{
    public static List<T> With<T>(this List<T> list, int index, T item)
    {
        list.Insert(index, item);
        return list;
    }
}
