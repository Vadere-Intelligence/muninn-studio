using Muninn.Core.Localization;
using System.Text;
using Muninn.Server;

// stdout carries only JSON-RPC lines. Anything else the libraries print goes to stderr.
var wire = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
Console.SetOut(Console.Error);
var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));

// The language of the messages: the app sets MUNINN_LANG when it starts the engine and can change it with app.setLocale. Spanish when nothing says otherwise.
Muninn.Core.Localization.Loc.Current = Environment.GetEnvironmentVariable("MUNINN_LANG") ?? "es";
var cacheDir = Muninn.Core.Platforms.PlatformPaths.AppCache();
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
Muninn.Core.Looks.PhotoErasers.Default = new Muninn.Analysis.Erase.LamaEraser();
Muninn.Core.Looks.PhotoDetailers.Default = new Muninn.Analysis.Erase.PhotoDetailer();
Muninn.Core.Looks.PhotoDepth3ds.Default = new Muninn.Analysis.Depth.Depth3dBaker();
Muninn.Core.Looks.PhotoRetouchers.Default = new Muninn.Analysis.Retouch.PhotoRetoucher();
Muninn.Core.Media.SoundSeparators.Default = new Muninn.Analysis.Audio.DemucsSeparator();
ServerLog.Configure(cacheDir);
var rpc = new RpcDispatcher(line =>
{
    try
    {
        wire.WriteLine(line);
    }
    catch (IOException)
    {
        // the client has gone; the shutdown below cancels what is still running
    }
});
Muninn.Core.Media.MotionInterpolation.Current = new Muninn.Analysis.Video.RifeInterpolator();
Muninn.Core.Media.MotionInterpolation.Progress += (clipId, fraction) => rpc.Notify("rife.progress", new { clipId, fraction });
var methods = new AppMethods(cacheDir, libraryPath);
methods.Register(rpc);

// interactive models leave the graphics card after a few idle minutes
Muninn.Analysis.Runtime.IdleModels.Start();

// When the app goes (window closed, Electron killed, SIGTERM) nothing may keep running for nobody: cancel every request and kill every
// ffmpeg, renderer and helper this server started (they would otherwise run to the end of a two-hour film without a window).
void Shutdown(string why)
{
    var cancelled = rpc.CancelAll();
    methods.ReleaseLocks();
    var killed = Muninn.Core.Processing.ChildProcesses.KillAll();
    if (cancelled > 0 || killed > 0)
    {
        Console.Error.WriteLine($"server: {why}: cancelled {cancelled} requests, killed {killed} child processes");
    }
}

using var sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, _ => Shutdown("SIGTERM"));
using var sighup = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGHUP, _ => Shutdown("SIGHUP"));
AppDomain.CurrentDomain.ProcessExit += (_, _) => Muninn.Core.Processing.ChildProcesses.KillAll();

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

// End of input: the client is gone. Cancel instead of finishing the work, give the handlers a moment to clean up, then make sure no child survives.
Shutdown("input closed");
Task[] rest;
lock (pending)
{
    rest = pending.ToArray();
}

await Task.WhenAny(Task.WhenAll(rest), Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
Muninn.Core.Processing.ChildProcesses.KillAll();
return 0;
