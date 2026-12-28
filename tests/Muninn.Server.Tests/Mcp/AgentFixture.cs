using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Muninn.Core.Model;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>The editing rules of the app, built once for the whole run from the sources of the checkout (needs node and <c>npm ci</c>).</summary>
public sealed class RulesBundle : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory(TestRun.Prefix("rules")).FullName;

    public RulesBundle()
    {
        TestRun.ClearDeadOnes(System.IO.Path.GetTempPath());
        Path = System.IO.Path.Combine(_folder, "agent-rules.cjs");
        var script = System.IO.Path.Combine(Muninn.Core.Pipeline.RendererLocator.FindRepoRoot(), "app", "scripts", "build-agent-rules.mjs");
        using var build = Process.Start(new ProcessStartInfo("node") { ArgumentList = { script, Path }, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var said = build.StandardError.ReadToEnd();
        build.WaitForExit();
        Assert.True(build.ExitCode == 0, "The editing rules could not be built: " + said);
    }

    public string Path { get; }

    public ProcessStartInfo Command()
    {
        return new ProcessStartInfo("node") { ArgumentList = { Path } };
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_folder);
    }
}

/// <summary>
/// The temporary folders carry the number of the process of the tests. A run that somebody stops never gets to its <c>Dispose</c>: the next one removes what it left.
/// </summary>
internal static class TestRun
{
    public static string Prefix(string what)
    {
        return $"muninn-{what}-{Environment.ProcessId}-";
    }

    public static void ClearDeadOnes(string temp)
    {
        foreach (var folder in Directory.EnumerateDirectories(temp, "muninn-*"))
        {
            // other folders of Muninn have no number there, and those of a run that goes on are its own
            if (Path.GetFileName(folder).Split('-') is [_, "agent" or "rules", var number, _] && int.TryParse(number, out var pid) && !IsRunning(pid))
            {
                TestFiles.DeleteDirectory(folder);
            }
        }
    }

    internal static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}

[CollectionDefinition(Name)]
public sealed class AgentCollection : ICollectionFixture<RulesBundle>
{
    public const string Name = "Agent";
}

/// <summary>An agent server with folders of its own: <c>in</c> is allowed, <c>out</c> is the output folder and <c>private</c> is neither.</summary>
internal sealed class AgentWorld : IDisposable
{
    private readonly RulesBundle? _bundle;
    private readonly string? _rulesBefore = Environment.GetEnvironmentVariable(RulesHost.BundleEnv);
    private AgentServices? _services;

    public AgentWorld(RulesBundle? bundle = null, Func<McpSettings, McpSettings>? change = null, IEnumerable<AgentAction>? actions = null)
    {
        _bundle = bundle;
        if (bundle is not null)
        {
            // the processes of the jobs start the rules by themselves, and those of the app may not have been built
            Environment.SetEnvironmentVariable(RulesHost.BundleEnv, bundle.Path);
        }

        // the temporary folder of macOS is a link
        Root = PathGate.Real(Directory.CreateTempSubdirectory(TestRun.Prefix("agent")).FullName);
        In = Directory.CreateDirectory(Path.Combine(Root, "in")).FullName;
        Out = Directory.CreateDirectory(Path.Combine(Root, "out")).FullName;
        Private = Directory.CreateDirectory(Path.Combine(Root, "private")).FullName;
        Settings = new McpSettings { Allowed = new[] { In }, Output = Out, CacheDir = Path.Combine(Root, "cache") };
        Settings = change?.Invoke(Settings) ?? Settings;
        Registry = actions is null ? null : new AgentRegistry(actions);
    }

    public string Root { get; }

    public string In { get; }

    public string Out { get; }

    public string Private { get; }

    public McpSettings Settings { get; set; }

    public AgentRegistry? Registry { get; }

    public PathGate Gate => new(Settings);

    /// <summary>An existing film, as an action gets it.</summary>
    public CheckedPath Checked(string film)
    {
        return Gate.Check(PathRole.Film, film);
    }

    public AgentServices Services => _services ??= new AgentServices(Settings, Registry, rules: _bundle is null ? null : new RulesHost(_bundle.Command));

    /// <summary>As when the client closes and opens again: nothing is left but what is on disk.</summary>
    public void Restart()
    {
        _services?.Dispose();
        _services = null;
    }

    public async Task<JsonNode> Run(string action, object args, string? confirmation = null, AskPerson? ask = null)
    {
        var reply = await Services.Runner.RunAsync(action, JsonSerializer.SerializeToElement(args), confirmation, ask, CancellationToken.None);
        return JsonSerializer.SerializeToNode(reply.Data)!;
    }

    public async Task<AgentException> Refused(string action, object args, string? confirmation = null, AskPerson? ask = null)
    {
        var error = AgentException.From((await Record.ExceptionAsync(() => Run(action, args, confirmation, ask)))!);
        // a code without its sentence would show the key
        Assert.DoesNotContain("mcp.", error.Message);
        return error;
    }

    /// <summary>What a job gives, once it is sure that it is done. One that is not fails with its log, which says why.</summary>
    public JsonNode Done(JsonNode job)
    {
        if (job["status"]?.GetValue<string>() != "done")
        {
            var log = job["job_id"] is { } id ? Path.Combine(Settings.StateDir, "jobs", id.GetValue<string>(), "job.log") : null;
            Assert.Fail(job.ToJsonString() + "\n" + (System.IO.File.Exists(log) ? ReadShared(log) : "(no log)"));
        }

        return job["result"]!;
    }

    /// <summary>The process of the job may still have its log open.</summary>
    private static string ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    public string File(string folder, string name, string text = "x")
    {
        // with the separators of the system, as the ones that come out
        var path = Path.GetFullPath(Path.Combine(folder, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    /// <summary>Real photos and songs, as small as they can be.</summary>
    public void Media(int photos = 4, int songs = 2)
    {
        for (var i = 1; i <= photos; i++)
        {
            Ffmpeg("-f", "lavfi", "-i", $"testsrc2=s=320x240,hue=h={i * 40}", "-frames:v", "1", Path.Combine(In, $"photo{i}.jpg"));
        }

        for (var i = 1; i <= songs; i++)
        {
            Ffmpeg("-f", "lavfi", "-i", $"sine=frequency={200 * i}:duration={5 + i}", "-metadata", $"title=Song {i}", Path.Combine(In, $"song{i}.mp3"));
        }
    }

    /// <summary>A film of the photos and songs of <see cref="Media"/>, saved in the output folder.</summary>
    public string Film(string name = "film.muninn", Func<Project, Project>? change = null)
    {
        var project = new Project
        {
            Name = "Summer",
            Films = new List<Film>
            {
                new()
                {
                    Id = "f1",
                    Name = "Summer",
                    Tracks = new FilmTracks
                    {
                        Visual = Enumerable.Range(1, 4).Select(i => new Clip { Id = $"c{i:000}", Kind = ClipKind.Photo, Source = Path.Combine(In, $"photo{i}.jpg"), SourceWidth = 320, SourceHeight = 240, Duration = 3 }).ToList(),
                        Audio = new List<AudioTrack>
                        {
                            new() { Id = "music", Kind = AudioTrackKind.Music, Songs = Enumerable.Range(1, 2).Select(i => new Song { File = Path.Combine(In, $"song{i}.mp3"), Duration = 5 + i, Title = $"Song {i}" }).ToList() },
                        },
                    },
                    Chapters = new List<Chapter> { new("Cudillero", 0) },
                },
            },
        };
        var path = Path.Combine(Out, name);
        ProjectPackage.Save(change?.Invoke(project) ?? project, path, new PackageSaveOptions());
        return path;
    }

    public void Dispose()
    {
        _services?.Dispose();
        StopJobs();
        TestFiles.DeleteDirectory(Root);
        Environment.SetEnvironmentVariable(RulesHost.BundleEnv, _rulesBefore);
    }

    /// <summary>A job lives in a process of its own, which outlives the test: it would write in the folder that is being deleted, and make it again.</summary>
    private void StopJobs()
    {
        foreach (var state in Directory.EnumerateDirectories(Root).Select(cache => Path.Combine(cache, "agent")).Where(state => Directory.Exists(Path.Combine(state, "jobs"))))
        {
            var store = new JobStore(Settings with { CacheDir = Path.GetDirectoryName(state)! });
            // the last ones first: none of them gets a turn while the others stop
            foreach (var job in store.All().Reverse().Where(j => j.Process is not null))
            {
                store.CancelAsync(job, TimeSpan.FromSeconds(10), CancellationToken.None).GetAwaiter().GetResult();
                for (var i = 0; i < 100 && job.Process is { } process && process.Pid != Environment.ProcessId && TestRun.IsRunning(process.Pid); i++)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }

    /// <summary>The first bytes of a PNG of any size, and nothing else: enough for whoever asks how big it is.</summary>
    public string HugePicture(string folder, string name, int side = 30_000)
    {
        static byte[] Chunk(string kind, byte[] data)
        {
            var body = System.Text.Encoding.ASCII.GetBytes(kind).Concat(data).ToArray();
            var crc = uint.MaxValue;
            foreach (var b in body)
            {
                crc ^= b;
                for (var k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
                }
            }

            return Big((uint)data.Length).Concat(body).Concat(Big(~crc)).ToArray();
        }

        static byte[] Big(uint value) => new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
        var path = Path.Combine(folder, name);
        System.IO.File.WriteAllBytes(path, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
            .Concat(Chunk("IHDR", Big((uint)side).Concat(Big((uint)side)).Concat(new byte[] { 8, 0, 0, 0, 0 }).ToArray()))
            .Concat(Chunk("IDAT", new byte[] { 0x78, 0x9C, 0x63, 0, 0 })).ToArray());
        return path;
    }

    public static void Ffmpeg(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("ffmpeg", new[] { "-v", "error", "-y" }.Concat(args)))!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
