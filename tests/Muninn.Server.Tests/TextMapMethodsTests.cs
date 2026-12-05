using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server;

namespace Muninn.Server.Tests;

public sealed class TextMapMethodsTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-textmap-tests-" + Guid.NewGuid().ToString("N"));

    public TextMapMethodsTests()
    {
        Directory.CreateDirectory(_dir);
        _rpc = new RpcDispatcher(line =>
        {
            lock (_lines)
            {
                _lines.Add(line);
            }
        });
        new AppMethods(Path.Combine(_dir, "cache")).Register(_rpc);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private async Task<JsonObject> Call(string method, JsonNode? p)
    {
        lock (_lines)
        {
            _lines.Clear();
        }

        await _rpc.HandleLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString());
        lock (_lines)
        {
            return JsonNode.Parse(_lines.Last())!.AsObject();
        }
    }

    private static JsonNode Node(Project project)
    {
        return JsonNode.Parse(JsonSerializer.Serialize(project, RpcJson.Options))!;
    }

    private string Song()
    {
        var path = Path.Combine(_dir, "s.mp3");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=330:duration=40", path })
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return path;
    }

    private Project Trip(bool far)
    {
        var towns = far
            ? new[] { ("Gijón", 43.53, -5.66), ("Gijón", 43.54, -5.67), ("Madrid", 40.41, -3.70), ("Madrid", 40.42, -3.71), ("Barcelona", 41.38, 2.17), ("Barcelona", 41.39, 2.18) }
            : new[] { ("Gijón", 43.53, -5.66), ("Gijón", 43.54, -5.67), ("Gijón", 43.53, -5.65), ("Gijón", 43.52, -5.66), ("Gijón", 43.53, -5.67), ("Gijón", 43.54, -5.66) };
        var visual = towns.Select((t, i) => new Clip
        {
            Id = $"c{i + 1:D3}",
            Kind = ClipKind.Photo,
            Source = $"/x/p{i}.jpg",
            SourceWidth = 640,
            SourceHeight = 480,
            Duration = 6,
            Fit = FitMode.Cover,
            Place = new ClipPlace(t.Item1, null, "ES", t.Item2, t.Item3),
            TakenAt = new DateTimeOffset(2026, 8, 10 + (i / 2), 10, 0, 0, TimeSpan.Zero),
            Transition = i < towns.Length - 1 ? new Transition { Name = "fade", Duration = 1 } : null,
        }).ToList();
        var music = new AudioTrack { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = Song(), Duration = 40, Title = "Tema", Artist = "Autora" } } };
        var film = new Film { Id = "f1", Name = "Viaje", Tracks = new FilmTracks { Visual = visual, Audio = new List<AudioTrack> { music } }, Chapters = new List<Chapter> { new("Uno", 0), new("Dos", 12) } };
        return new Project { Name = "Viaje", Films = new List<Film> { film } };
    }

    [Fact]
    public async Task Text_templates_are_listed_with_groups()
    {
        var reply = await Call("text.templates", new JsonObject());
        var list = reply["result"]!["templates"]!.AsArray();
        Assert.True(list.Count >= 20);
        Assert.Contains("Viaje", reply["result"]!["groups"]!.AsArray().Select(g => g!.GetValue<string>()));
        Assert.NotNull(list[0]!["item"]!["font"]);
    }

    [Fact]
    public async Task A_map_is_suggested_only_for_places_far_apart()
    {
        var far = await Call("map.suggest", new JsonObject { ["project"] = Node(Trip(true)) });
        Assert.Equal(3, far["result"]!["suggestion"]!["stops"]!.AsArray().Count);
        Assert.True(far["result"]!["spreadKm"]!.GetValue<double>() > 400);
        var near = await Call("map.suggest", new JsonObject { ["project"] = Node(Trip(false)) });
        Assert.Null(near["result"]!["suggestion"]);
    }

    [Fact]
    public async Task AutoText_adds_the_map_the_captions_and_the_credits_and_fits_the_film_to_the_music()
    {
        var project = Trip(true);
        project = project with
        {
            Films = new List<Film>
            {
                project.Films[0] with
                {
                    Map = new MapSettings { Mode = "auto" },
                    AutoText = new AutoTextSettings { ChapterCaptions = true, Credits = new CreditsSettings { Enabled = true } },
                },
            },
        };
        var reply = await Call("project.autoText", new JsonObject { ["project"] = Node(project), ["useAi"] = false });
        var result = JsonSerializer.Deserialize<Project>(reply["result"]!["project"]!.ToJsonString(), RpcJson.Options)!;
        var film = result.Films[0];
        Assert.Equal(ClipKind.Map, film.Tracks.Visual[0].Kind);
        Assert.True(film.TextItems.Count(t => t.Auto == "chapter-caption") >= 2);
        Assert.Contains(film.TextItems, t => t.Auto == "credits" && t.Text.Contains("Tema · Autora", StringComparison.Ordinal));
        var plan = reply["result"]!["plan"]!;
        Assert.Equal(ClipKind.Map.ToString().ToLowerInvariant(), plan["clips"]![0]!["kind"]!.GetValue<string>());
        Assert.NotEmpty(plan["texts"]!.AsArray());
        // the whole film still ends with the music (40 s)
        Assert.InRange(plan["duration"]!.GetValue<double>(), 36, 41);
    }
}
