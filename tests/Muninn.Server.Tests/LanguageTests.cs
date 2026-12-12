using System.Text.Json.Nodes;
using Muninn.Core.Localization;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>
/// The engine speaks the language the app sets with <c>app.setLocale</c>. The language is one per process, so these tests run alone
/// (the collection is not parallel) and always leave Spanish behind, the default every other test reads.
/// </summary>
[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection
{
}

[Collection("Language")]
public sealed class LanguageTests : IDisposable
{
    private readonly List<string> _lines = new();
    private readonly RpcDispatcher _rpc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-lang-tests-" + Guid.NewGuid().ToString("N"));

    public LanguageTests()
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
        Loc.Current = Loc.Spanish;
        TestFiles.DeleteDirectory(_dir);
    }

    private JsonObject Last()
    {
        lock (_lines)
        {
            return JsonNode.Parse(_lines[^1])!.AsObject();
        }
    }

    [Fact]
    public async Task SetLocale_switches_the_language_of_errors_and_back()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"app.setLocale","params":{"locale":"en"}}""");
        Assert.Equal("en", Last()["result"]!["locale"]!.GetValue<string>());

        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":2,"method":"project.open","params":{"path":"/definitely/not/here.json"}}""");
        var english = Last()["error"]!;
        Assert.Contains("here.json", english["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotMatch("[áéíóúñ¿]|No encuentro", english["message"]!.GetValue<string>());
        Assert.True(english["data"]!["localized"]!.GetValue<bool>());

        Assert.Equal("Cancelled.", ErrorCatalog.Message(ErrorCatalog.Cancelled));
        Assert.Equal("There’s no space left on the disk. Free up some space or choose another disk.", ErrorCatalog.Message(ErrorCatalog.DiskFull));

        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":3,"method":"app.setLocale","params":{"locale":"es-ES"}}""");
        Assert.Equal("es", Last()["result"]!["locale"]!.GetValue<string>());
        Assert.Equal("Cancelado.", ErrorCatalog.Message(ErrorCatalog.Cancelled));
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":4,"method":"project.open","params":{"path":"/definitely/not/here.json"}}""");
        Assert.Contains("No encuentro", Last()["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Errors_a_person_reaches_are_in_their_language()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"app.setLocale","params":{"locale":"en"}}""");

        // a file that was deleted: the catalogue sentence with its name, and the code the app branches on
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":2,"method":"media.info","params":{"path":"/definitely/not/gone.jpg"}}""");
        var missing = Last()["error"]!;
        Assert.Contains("gone.jpg", missing["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("does not exist", missing["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("missing-file", missing["data"]!["code"]!.GetValue<string>());
        Assert.True(missing["data"]!["localized"]!.GetValue<bool>());

        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":3,"method":"preview.photos","params":{"token":"never-was"}}""");
        var replaced = Last()["error"]!;
        Assert.Equal(Loc.T("server.preview.jobReplaced"), replaced["message"]!.GetValue<string>());
        Assert.True(replaced["data"]!["localized"]!.GetValue<bool>());

        Loc.Current = Loc.Spanish;
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":4,"method":"media.info","params":{"path":"/definitely/not/gone.jpg"}}""");
        Assert.Contains("gone.jpg", Last()["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("does not exist", Last()["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_render_limit_is_sent_as_a_sentence_already_in_the_language()
    {
        await _rpc.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"app.setLocale","params":{"locale":"en"}}""");
        var project = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new Muninn.Core.Model.Project { Name = "Prueba" }, RpcJson.Options));
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "render.start",
            ["params"] = new JsonObject { ["project"] = project, ["out"] = Path.Combine(_dir, "eight.mp4"), ["resolution"] = "8k", ["codec"] = "h264" },
        };
        await _rpc.HandleLineAsync(request.ToJsonString());
        var error = Last()["error"]!;
        Assert.Contains(Loc.T("core.limits.8kNeedsHevc"), error["message"]!.GetValue<string>(), StringComparison.Ordinal);
        // the app shows a localised message as it is instead of its generic sentence (review 03, finding 16)
        Assert.True(error["data"]!["localized"]!.GetValue<bool>());
    }

    [Fact]
    public void Error_codes_do_not_depend_on_the_language()
    {
        foreach (var lang in new[] { "en", "es" })
        {
            Loc.Current = lang;
            Assert.Equal("disk-full", ((ErrorData)ErrorCatalog.Translate(new IOException("No space left on device : '/x'")).Data!).Code);
            Assert.Equal("missing-file", ((ErrorData)ErrorCatalog.Translate(new FileNotFoundException("Could not find file '/a/b.jpg'.", "/a/b.jpg")).Data!).Code);
            var many = ErrorCatalog.MissingFilesMessage(new[] { "/a/one.jpg", "/a/two.jpg" });
            Assert.Contains("one.jpg", many, StringComparison.Ordinal);
            Assert.Contains("2", many, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_catalogue_error_message_exists_in_both_languages()
    {
        foreach (var lang in new[] { "en", "es" })
        {
            Loc.Current = lang;
            Assert.All(ErrorCatalog.All, pair => Assert.NotEqual("errors." + pair.Key, pair.Value));
        }
    }

    [Fact]
    public void System_check_speaks_the_current_language()
    {
        Loc.Current = "en";
        var english = SystemCheck.Run(new FakeProbe());
        Assert.Equal("Video and sound (ffmpeg)", english.Single(i => i.Id == "ffmpeg").Label);
        Assert.Contains("Install it with:", english.Single(i => i.Id == "ffmpeg").Hint, StringComparison.Ordinal);
        Assert.Equal("Not found", english.Single(i => i.Id == "ffmpeg").Detail);
        Loc.Current = "es";
        var spanish = SystemCheck.Run(new FakeProbe());
        Assert.Equal("Vídeo y sonido (ffmpeg)", spanish.Single(i => i.Id == "ffmpeg").Label);
        Assert.Contains("Instálalo con:", spanish.Single(i => i.Id == "ffmpeg").Hint, StringComparison.Ordinal);
    }

    private sealed class FakeProbe : ISystemProbe
    {
        public bool CommandWorks(string command) => command != "ffmpeg";

        public string ModelsDirectory => "/models";

        public bool HasModel(string file) => true;

        public bool CudaLibrariesFound() => false;

        public bool GeoNamesFound() => false;

        public string? RendererProblem() => null;

        public string? DiscToolsProblem() => null;

        public string? HardwareEncoder() => null;

        public Muninn.Disc.Burning.BurnTools BurnTools() => new(true, false, false);

        public bool DvdToolsFound() => true;
    }
}
