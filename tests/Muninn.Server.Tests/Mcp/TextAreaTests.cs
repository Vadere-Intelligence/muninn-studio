using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The texts through the server. That they are what the app's own functions leave is in <c>app/test/agentText.test.ts</c>.</summary>
[Collection(AgentCollection.Name)]
public sealed class TextAreaTests : IDisposable
{
    private readonly RulesBundle _bundle;
    private readonly PictureWorld _film;

    public TextAreaTests(RulesBundle bundle)
    {
        _bundle = bundle;
        _film = new PictureWorld(bundle);
    }

    public void Dispose()
    {
        _film.Dispose();
    }

    [Fact]
    public async Task ATextIsPutChangedAndTakenAway()
    {
        await _film.UndoneInOneStep("text.add", new { template = "big-title", scene = "c002", words = "Un día\nde playa", position = "bottom", @in = "letters" });
        var second = await _film.Edit("text.add", new { template = "minimal-line", at = 1, words = "Al sol" });
        Assert.Equal("t002", second["result"]!["text"]!.GetValue<string>());
        await _film.UndoneInOneStep("text.set", new { text = "t001", font = "Oswald", size = 0.12, color = "#ffcc00", seconds = 2 });

        var texts = (await _film.Project()).Films[0].TextItems;
        Assert.Equal(("c002", 0.5, "Oswald", 0.12, 2.0, "letters"), (texts[0].ClipId, texts[0].Start, texts[0].Font, texts[0].Size, texts[0].Duration, texts[0].Animation.In));
        Assert.Equal("c001", texts[1].ClipId);
        var view = (await _film.Read("text.view", new { text = "t001" }))["view"]!["texts"]![0]!;
        Assert.Equal(new[] { "Un día", "de playa" }, view["words"]!["lines"]!.AsArray().Select(w => w!.GetValue<string>()));
        Assert.Equal("letters", view["in"]!.GetValue<string>());

        await _film.Edit("text.remove", new { texts = new[] { "t001", "t002" } });
        Assert.Empty((await _film.Project()).Films[0].TextItems);
    }

    [Theory]
    [InlineData("text.add", "unknown-choice", """{ "template": "none-like-it", "scene": "c001" }""")]
    [InlineData("text.add", "no-scene", """{ "template": "big-title", "scene": "c009" }""")]
    [InlineData("text.add", "out-of-range", """{ "template": "big-title", "scene": "c001", "size": 1 }""")]
    [InlineData("text.add", "wrong-form", """{ "template": "big-title", "scene": "c001", "color": "red" }""")]
    [InlineData("text.add", "invalid-arguments", """{ "template": "big-title", "scene": "c001", "in": "explode" }""")]
    [InlineData("text.add", "invalid-arguments", """{ "scene": "c001" }""")]
    [InlineData("text.add", "outside-film", """{ "template": "big-title", "at": 4000, "words": "x" }""")]
    [InlineData("text.set", "no-text", """{ "text": "t001", "words": "x" }""")]
    [InlineData("text.chapter_name", "no-item", """{ "chapter": 9, "title": "x" }""")]
    [InlineData("text.suggest", "off-by-configuration", """{ "for": "film" }""")]
    public async Task AWrongRequestSaysHowToPutItRight(string action, string code, string args)
    {
        if (action == "text.suggest")
        {
            var node = JsonNode.Parse(args)!;
            node["film"] = _film.FilmPath;
            Assert.Equal(code, (await _film.World.Refused(action, node)).Code);
            return;
        }

        Assert.Equal(code, await _film.Refused(action, JsonNode.Parse(args)!));
        Assert.Equal(1, _film.Revision);
    }

    [Fact]
    public async Task TheAutomaticTextsComeAndGoAndTheChapterTakesItsCaptionAlong()
    {
        await _film.UndoneInOneStep("text.automatic", new { captions = true, credits = new { enabled = true, closing = "Hasta pronto", lines = new[] { "Fotos: la familia" } } });
        var texts = (await _film.Project()).Films[0].TextItems;
        Assert.Contains(texts, t => t.Auto == "chapter-caption" && t.Text.StartsWith("Oviedo", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Auto == "credits" && t.Text.Contains("Hasta pronto", StringComparison.Ordinal));

        // what the captions say is a place: not told
        var view = await _film.Read("text.view", new { });
        Assert.DoesNotContain(PictureWorld.Place, view.ToJsonString());
        Assert.DoesNotContain("Oviedo", view.ToJsonString());

        await _film.UndoneInOneStep("text.chapter_name", new { chapter = 1, title = "El pueblo blanco" });
        var film = (await _film.Project()).Films[0];
        Assert.Equal("El pueblo blanco", film.Chapters[0].Title);
        Assert.Contains(film.TextItems, t => t.Auto == "chapter-caption" && t.Text == "El pueblo blanco" && t.Locked);
        await _film.Edit("text.automatic", new { captions = false, credits = new { enabled = false } });
        Assert.DoesNotContain((await _film.Project()).Films[0].TextItems, t => t.Auto == "credits");
    }

    [Fact]
    public async Task IdeasAndPlacesAreForWhoeverMayKnowThem()
    {
        using var film = new PictureWorld(_bundle, s => s with { PlaceNames = true });
        await film.Edit("text.add", new { template = "route-tag", scene = "c002" });
        Assert.Equal("Luarca", (await film.Read("text.view", new { }))["view"]!["texts"]![0]!["words"]!["naming_a_place"]![0]!.GetValue<string>());

        var ideas = await film.Read("text.suggest", new { @for = "scene", scene = "c002", count = 2 });
        Assert.Contains("Luarca", ideas["ideas"]!.ToJsonString());
        Assert.Equal("one-of", (await film.World.Refused("text.suggest", new { film = film.FilmPath, @for = "scene" })).Code);
    }
}
