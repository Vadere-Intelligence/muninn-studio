using System.Text;
using Muninn.Server;

// stdout carries only JSON-RPC lines. Anything else the libraries print goes to stderr.
var wire = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
Console.SetOut(Console.Error);
var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));

var cacheDir = Environment.GetEnvironmentVariable("MUNINN_APP_CACHE")
    ?? Path.Combine(Environment.GetEnvironmentVariable("XDG_CACHE_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"), "muninn", "app");
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--cache")
    {
        cacheDir = args[i + 1];
    }
}

string? libraryPath = null;
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--library")
    {
        libraryPath = args[i + 1];
    }
}

Muninn.Core.Looks.PhotoEnhancers.Default = new Muninn.Analysis.Enhance.RealEsrganUpscaler();
Muninn.Core.Looks.PhotoRestorers.Default = new Muninn.Analysis.Enhance.FaceRestorer();
Muninn.Core.Looks.PhotoColorizers.Default = new Muninn.Analysis.Enhance.DdColorizer();
Muninn.Core.Looks.PhotoStylizers.Default = new Muninn.Analysis.Style.OnnxStylizer();
var rpc = new RpcDispatcher(line => wire.WriteLine(line));
new AppMethods(cacheDir, libraryPath).Register(rpc);

var pending = new List<Task>();
string? text;
while ((text = await input.ReadLineAsync().ConfigureAwait(false)) is not null)
{
    var line = text;
    var task = Task.Run(() => rpc.HandleLineAsync(line));
    lock (pending)
    {
        pending.RemoveAll(t => t.IsCompleted);
        pending.Add(task);
    }
}

Task[] rest;
lock (pending)
{
    rest = pending.ToArray();
}

await Task.WhenAll(rest).ConfigureAwait(false);
return 0;
